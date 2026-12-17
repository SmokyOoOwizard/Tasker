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
using Tasker.Core.Comments;
using Tasker.Core.Users;
using Tasker.Core.Agents;
using Tasker.Core.Projects;

namespace Tasker.Mcp;

// Only stable tool names and typed identifiers are retained; request and error text are never logged.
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

    // The workspace and agent are known here, but no project can safely be attributed.
    // Project-less records are retained internally and intentionally excluded from the activity API.
    internal static async Task RecordProjectSelectionFailure(IServiceProvider services, string? tool)
    {
        if (tool is null || !ActivityTools.Mutations.Contains(tool)) return;
        try
        {
            if (services.GetRequiredService<ICurrentUser>().Id is not { } agent) return;
            using var timeout = new CancellationTokenSource(WriteTimeout);
            await services.GetRequiredService<IAgentActivityStorage>().Append(new(
                agent, null, null, TaskActivityOperation.Other, TaskActivityOutcome.Error,
                DateTimeOffset.UtcNow, Tool: tool, EntityKind: EntityKind(tool)), timeout.Token);
        }
        catch
        {
            services.GetService<ILoggerFactory>()?.CreateLogger("Tasker.Mcp.TaskActivityAudit")
                .LogWarning("Could not record MCP task activity.");
        }
    }

    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Filter(McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, ct) =>
        {
            var tool = context.Params?.Name;
            if (tool is null || !ActivityTools.Mutations.Contains(tool)) return await next(context, ct);
            var operation = tool switch
            {
                "create_task" => TaskActivityOperation.Create,
                "update_task" or "move_task" or "add_task_to_series" or "remove_task_from_series" or "renumber_task" => TaskActivityOperation.Update,
                "delete_task" => TaskActivityOperation.Delete,
                _ => TaskActivityOperation.Other
            };

            var services = (context.Services ?? context.Server.Services)!;
            var args = context.Params?.Arguments;
            Guid? project = ReadGuid(args, "projectId");
            Guid? task = null;
            var kind = EntityKind(tool);
            var entity = ReadGuid(args, kind switch {
                "project" => "projectId", "status" => "statusId", "status_set" => "statusSetId",
                "task_type" => "taskTypeId", "board" => "boardId", "link_type" => "linkTypeId",
                "series" => "seriesId", "field" => "fieldId", "enum" => "enumId",
                "comment" => "commentId", "lock" => "entityId", _ => "taskId"
            });
            var linkMutation = tool is "link_tasks" or "unlink_tasks";
            var linkBefore = new Dictionary<Guid, TaskContentSnapshot>();
            TaskContentSnapshot? before = null;
            string? commentBefore = null;
            // Resolve short IDs before delete. A failed lookup must never affect the actual call.
            if (operation != TaskActivityOperation.Create && project is { } p && args != null
                && args.TryGetValue("taskId", out var raw) && raw.ValueKind == JsonValueKind.String)
            {
                try
                {
                    task = await services.GetRequiredService<TaskService>().ResolveId(p, raw.GetString()!, ct);
                    if (operation is TaskActivityOperation.Update or TaskActivityOperation.Delete && task is { } tid && args.TryGetValue("version", out var version) && version.ValueKind == JsonValueKind.String)
                    {
                        var current = await services.GetRequiredService<ITaskStorage>().GetById(p, tid, ct);
                        if (current != null && current.Version == version.GetString())
                            before = TaskContentSnapshot.FromTask(current);
                    }
                }
                catch { /* The tool reports its own error. */ }
            }
            if (linkMutation && project is { } linkProject && args != null)
            {
                try
                {
                    await McpCall.RequireProject(services.GetRequiredService<ProjectService>(), linkProject, ct);
                    await services.GetRequiredService<AgentGuard>().Require(linkProject, AgentRight.EditTasks, ct);
                    var taskService = services.GetRequiredService<TaskService>();
                    foreach (var key in new[] { "taskId", "otherTaskId" })
                    {
                        if (!args.TryGetValue(key, out var value) || value.ValueKind != JsonValueKind.String) continue;
                        try
                        {
                            var id = await taskService.ResolveId(linkProject, value.GetString()!, ct);
                            if (id is { } resolved && await services.GetRequiredService<ITaskStorage>().GetById(linkProject, resolved, ct) is { } item)
                                linkBefore[resolved] = TaskContentSnapshot.FromTask(item);
                        }
                        catch { /* Preserve the other side if this lookup fails. */ }
                    }
                }
                catch { linkBefore.Clear(); /* Never interfere with the tool or capture unauthorized content. */ }
            }
            if (kind == "comment" && project is { } commentProject && task is { } commentTask
                && args != null && args.TryGetValue("commentId", out var commentRef) && commentRef.ValueKind == JsonValueKind.String)
            {
                try
                {
                    entity = await services.GetRequiredService<TaskCommentService>().ResolveId(commentProject, commentTask, commentRef.GetString()!, ct);
                    if (entity is { } commentId && args.TryGetValue("version", out var version) && version.ValueKind == JsonValueKind.String)
                    {
                        var current = await services.GetRequiredService<ITaskCommentStorage>().GetById(commentProject, commentId, ct);
                        if (current is { Deleted: false } && current.TaskId == commentTask && current.Version == version.GetString())
                            commentBefore = current.Body;
                    }
                }
                catch { /* The tool reports its own error. */ }
            }
            if (kind == "task") entity = task ?? entity;

            CallToolResult? result = null;
            try
            {
                result = await next(context, ct);
                if (result.IsError != true)
                {
                    var resultId = ResultId(result);
                    if (tool is "create_task" or "update_task") task = resultId ?? task;
                    if (tool == "create_project") project = resultId;
                    if (tool.StartsWith("create_", StringComparison.Ordinal) || tool == "add_task_comment") entity = resultId ?? entity;
                    if (kind == "task") entity = task ?? entity;
                }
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
                        var linkRecorded = false;
                        if (linkMutation && linkBefore.Count > 0 && project is { } afterProject)
                        {
                            foreach (var (taskId, snapshot) in linkBefore)
                            {
                                var current = await services.GetRequiredService<ITaskStorage>().GetById(afterProject, taskId, timeout.Token);
                                if (current is null) continue;
                                var after = TaskContentSnapshot.FromTask(current);
                                var success = result != null && result.IsError != true;
                                // On failure, retain content only where a persisted link change is observable.
                                if (!success && snapshot.Links!.SequenceEqual(after.Links!)) continue;
                                await services.GetRequiredService<IAgentActivityStorage>().Append(new(
                                    id, project, taskId, TaskActivityOperation.Update,
                                    success ? TaskActivityOutcome.Success : TaskActivityOutcome.Error, DateTimeOffset.UtcNow,
                                    snapshot, after, tool, "task", taskId), timeout.Token);
                                linkRecorded = true;
                            }
                        }
                        if (!linkRecorded)
                        {
                            var entry = new TaskActivityEntry(id, project, task, operation,
                                result != null && result.IsError != true ? TaskActivityOutcome.Success : TaskActivityOutcome.Error, DateTimeOffset.UtcNow,
                                result != null && result.IsError != true ? before : null,
                                result != null && result.IsError != true && operation is TaskActivityOperation.Create or TaskActivityOperation.Update ? ResultSnapshot(result, project, task) : null,
                                tool, kind, entity,
                                result != null && result.IsError != true ? commentBefore : null,
                                result != null && result.IsError != true && kind == "comment" && tool != "delete_task_comment" ? ResultComment(result, entity, task) : null);
                            await services.GetRequiredService<IAgentActivityStorage>().Append(entry, timeout.Token);
                        }
                    }
                }
                catch
                {
                    services.GetService<ILoggerFactory>()?.CreateLogger("Tasker.Mcp.TaskActivityAudit")
                        .LogWarning("Could not record MCP task activity.");
                }
            }
        };

    private static string? ResultComment(CallToolResult result, Guid? id, Guid? task)
    {
        foreach (var block in result.Content.OfType<TextContentBlock>())
        {
            try
            {
                using var json = JsonDocument.Parse(block.Text);
                var root = json.RootElement;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("id", out var itemId)
                    && root.TryGetProperty("taskId", out var taskId) && root.TryGetProperty("body", out var body)
                    && itemId.ValueKind == JsonValueKind.String && taskId.ValueKind == JsonValueKind.String && body.ValueKind == JsonValueKind.String
                    && Guid.TryParse(itemId.GetString(), out var parsedId) && parsedId == id
                    && Guid.TryParse(taskId.GetString(), out var parsedTask) && parsedTask == task)
                    return body.GetString();
            }
            catch (JsonException) { }
        }
        return null;
    }

    private static string EntityKind(string tool) => tool switch
    {
        "create_project" or "update_project" => "project",
        "create_status" or "update_status" or "delete_status" => "status",
        "create_status_set" or "update_status_set" or "delete_status_set" => "status_set",
        "create_task_type" or "update_task_type" or "delete_task_type" => "task_type",
        "create_board" or "update_board" or "delete_board" => "board",
        "create_link_type" or "update_link_type" or "delete_link_type" => "link_type",
        "create_series" or "update_series" or "delete_series" => "series",
        "create_field" or "update_field" or "delete_field" => "field",
        "create_enum" or "update_enum" or "delete_enum" => "enum",
        "add_task_comment" or "update_task_comment" or "delete_task_comment" => "comment",
        "lock_entity" or "unlock_entity" => "lock",
        _ => "task"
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
