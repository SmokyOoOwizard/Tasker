using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tasker.Core.AgentActivity;
using Tasker.Core;
using Tasker.Core.Tasks;
using Tasker.Core.Fields;
using Tasker.Core.Users;

namespace Tasker.Mcp;

// Deliberately limited to the three basic task mutations. No argument or exception text is logged.
internal static class TaskActivityAudit
{
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(2);
    private static readonly ActivityJson SnapshotJson = CreateSnapshotJson();

    private static ActivityJson CreateSnapshotJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter<FieldType>(JsonNamingPolicy.CamelCase));
        TaskerJson.Configure(options);
        return new ActivityJson(options);
    }

    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Filter(McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, ct) =>
        {
            var operation = context.Params?.Name switch
            {
                "create_task" => TaskActivityOperation.Create,
                "update_task" => TaskActivityOperation.Update,
                "delete_task" => TaskActivityOperation.Delete,
                _ => (TaskActivityOperation?)null
            };
            if (operation == null) return await next(context, ct);

            var services = (context.Services ?? context.Server.Services)!;
            var args = context.Params?.Arguments;
            Guid? project = ReadGuid(args, "projectId");
            Guid? task = null;
            TaskContentSnapshot? before = null;
            // Resolve short IDs before delete. A failed lookup must never affect the actual call.
            if (operation != TaskActivityOperation.Create && project is { } p && args != null
                && args.TryGetValue("taskId", out var raw) && raw.ValueKind == JsonValueKind.String)
            {
                try
                {
                    task = await services.GetRequiredService<TaskService>().ResolveId(p, raw.GetString()!, ct);
                    if (task is { } tid && args.TryGetValue("version", out var version) && version.ValueKind == JsonValueKind.String)
                    {
                        var current = await services.GetRequiredService<ITaskStorage>().GetById(p, tid, ct);
                        if (current != null && current.Version == version.GetString())
                            before = TaskContentSnapshot.FromTask(current);
                    }
                }
                catch { /* The tool reports its own error. */ }
            }

            CallToolResult? result = null;
            try
            {
                result = await next(context, ct);
                if (result.IsError != true && operation != TaskActivityOperation.Delete)
                    task = ResultId(result) ?? task;
                return result;
            }
            finally
            {
                try
                {
                    var agent = services.GetRequiredService<ICurrentUser>().Id;
                    if (agent is { } id)
                    {
                        using var timeout = new CancellationTokenSource(WriteTimeout);
                        var entry = new TaskActivityEntry(id, project, task, operation.Value,
                            result != null && result.IsError != true ? TaskActivityOutcome.Success : TaskActivityOutcome.Error, DateTimeOffset.UtcNow,
                            result != null && result.IsError != true ? before : null,
                            result != null && result.IsError != true && operation != TaskActivityOperation.Delete ? ResultSnapshot(result, project, task) : null);
                        await services.GetRequiredService<IAgentActivityStorage>().Append(entry, timeout.Token);
                    }
                }
                catch
                {
                    services.GetService<ILoggerFactory>()?.CreateLogger("Tasker.Mcp.TaskActivityAudit")
                        .LogWarning("Could not record MCP task activity.");
                }
            }
        };

    private static TaskContentSnapshot? ResultSnapshot(CallToolResult result, Guid? project, Guid? task)
    {
        foreach (var block in result.Content.OfType<TextContentBlock>())
        {
            try
            {
                var item = JsonSerializer.Deserialize(block.Text, SnapshotJson.TaskItem);
                if (item != null && item.Id == task && item.ProjectId == project)
                    return TaskContentSnapshot.FromTask(item);
            }
            catch (JsonException) { }
        }
        return null;
    }

    private static Guid? ReadGuid(IDictionary<string, JsonElement>? args, string key) =>
        args != null && args.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String
        && Guid.TryParse(value.GetString(), out var id) ? id : null;

    private static Guid? ResultId(CallToolResult result)
    {
        // SDK tools return JSON in a text block; no content is retained in the audit.
        foreach (var block in result.Content.OfType<TextContentBlock>())
        {
            try
            {
                using var json = JsonDocument.Parse(block.Text);
                if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("id", out var id)
                    && id.ValueKind == JsonValueKind.String && Guid.TryParse(id.GetString(), out var parsed)) return parsed;
            }
            catch (JsonException) { }
        }
        return null;
    }
}
