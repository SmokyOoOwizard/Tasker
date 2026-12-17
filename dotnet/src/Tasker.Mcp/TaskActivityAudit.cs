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
using Tasker.Core.Dto;
using Tasker.Core.Users;
using Tasker.Core.Agents;
using Tasker.Core.Projects;
using Tasker.Core.Statuses;
using Tasker.Core.Boards;
using Tasker.Core.Links;
using Tasker.Core.TaskSeries;
using Tasker.Core.Locks;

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
                "create_task" or "create_tasks" => TaskActivityOperation.Create,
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
            TaskContentSnapshot? taskContext = null;
            string? taskContextVersion = null;
            string? commentBefore = null;
            JsonElement? entityBefore = null;
            // Resolve short IDs before delete. A failed lookup must never affect the actual call.
            if (operation != TaskActivityOperation.Create && project is { } p && args != null
                && args.TryGetValue("taskId", out var raw) && raw.ValueKind == JsonValueKind.String)
            {
                try
                {
                    task = await services.GetRequiredService<TaskService>().ResolveId(p, raw.GetString()!, ct);
                    if (operation is TaskActivityOperation.Update or TaskActivityOperation.Delete && task is { } tid && args.TryGetValue("version", out var version) && version.ValueKind == JsonValueKind.String)
                    {
                        await McpCall.RequireProject(services.GetRequiredService<ProjectService>(), p, ct);
                        await services.GetRequiredService<AgentGuard>().Require(p, operation == TaskActivityOperation.Delete ? AgentRight.DeleteTasks : tool == "renumber_task" ? AgentRight.ManageSeries : AgentRight.EditTasks, ct);
                        var current = await services.GetRequiredService<ITaskStorage>().GetById(p, tid, ct);
                        if (current != null && current.Version == version.GetString())
                            before = await CaptureReferences(services, TaskContentSnapshot.FromTask(current), ct);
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
                                linkBefore[resolved] = await CaptureReferences(services, TaskContentSnapshot.FromTask(item), ct);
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
                    await McpCall.RequireProject(services.GetRequiredService<ProjectService>(), commentProject, ct);
                    await services.GetRequiredService<AgentGuard>().Require(commentProject, tool == "delete_task_comment" ? AgentRight.DeleteTasks : AgentRight.EditTasks, ct);
                    entity = await services.GetRequiredService<TaskCommentService>().ResolveId(commentProject, commentTask, commentRef.GetString()!, ct);
                    if (entity is { } commentId && args.TryGetValue("version", out var version) && version.ValueKind == JsonValueKind.String)
                    {
                        var current = await services.GetRequiredService<ITaskCommentStorage>().GetById(commentProject, commentId, ct);
                        if (current is { Deleted: false } && current.TaskId == commentTask && current.Version == version.GetString()
                            && current.AuthorId == services.GetRequiredService<ICurrentUser>().Id)
                        {
                            commentBefore = current.Body;
                            entityBefore = Serialize(current, SnapshotJson.TaskComment);
                        }
                    }
                }
                catch { /* The tool reports its own error. */ }
            }
            if (kind == "task") entity = task ?? entity;

            if (kind == "lock" && project is { } lp && args != null && args.TryGetValue("entity", out var lockArg)
                && lockArg.ValueKind == JsonValueKind.String)
            {
                try
                {
                    await McpCall.RequireProject(services.GetRequiredService<ProjectService>(), lp, ct);
                    await services.GetRequiredService<AgentGuard>().Require(lp, AgentRight.EditTasks, ct);
                    var lockKind = EntityLockService.ParseEntity(lockArg.GetString());
                    var lockId = entity ?? (lockKind == LockedEntity.Project ? lp : (Guid?)null);
                    if (lockId is { } lid && (lockKind != LockedEntity.Project || lid == lp))
                    {
                        entity = lid;
                        if (lockKind == LockedEntity.Task) task = lid;
                        var held = await services.GetRequiredService<EditLockService>().Get(lockKind, lid, ct);
                        var identity = await services.GetRequiredService<IEditorIdentity>().Current(ct);
                        if (held != null && held.ProjectId == lp && held.Holder.Key == identity.Key)
                            entityBefore = Serialize(new LockInfo(held.Entity, held.Id, held.Holder.Name, true, held.AcquiredAt, held.ExpiresAt), SnapshotJson.LockInfo);
                    }
                }
                catch { /* Snapshot is best-effort and must not expose another project. */ }
            }
            // Context is captured before the call, but retained only after success and only if
            // the task and the resolved prefixes were stable across the operation.
            if (kind is "comment" or "lock" && project is { } contextProject && task is { } contextTask)
            {
                try
                {
                    await McpCall.RequireProject(services.GetRequiredService<ProjectService>(), contextProject, ct);
                    await services.GetRequiredService<AgentGuard>().Require(contextProject,
                        tool == "delete_task_comment" ? AgentRight.DeleteTasks : AgentRight.EditTasks, ct);
                    var item = await services.GetRequiredService<ITaskStorage>().GetById(contextProject, contextTask, ct);
                    if (item != null)
                    {
                        taskContextVersion = item.Version;
                        taskContext = await CaptureReferences(services, TaskContentSnapshot.FromTask(item), ct);
                    }
                }
                catch { taskContext = null; }
            }
            if (kind is not ("task" or "comment" or "lock") && project is { } ep && entity is { } ei
                && args != null && args.TryGetValue("version", out var ev) && ev.ValueKind == JsonValueKind.String)
            {
                try
                {
                    await McpCall.RequireProject(services.GetRequiredService<ProjectService>(), ep, ct);
                    await services.GetRequiredService<AgentGuard>().Require(ep,
                        kind == "series" ? AgentRight.ManageSeries : AgentRight.ConfigureProject, ct);
                    var snapshot = await EntitySnapshot(services, kind, ep, ei, ct);
                    if (snapshot is { } value && value.TryGetProperty("version", out var v) && v.GetString() == ev.GetString())
                        entityBefore = value;
                }
                catch { /* Audit cannot affect the operation or retain unauthorized content. */ }
            }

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
                                var after = await CaptureReferences(services, TaskContentSnapshot.FromTask(current), timeout.Token);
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
                            JsonElement? entityAfter = null;
                            if (result != null && result.IsError != true && kind is not ("task" or "comment" or "lock")
                                && project is { } ap && entity is { } ae && !tool.StartsWith("delete_", StringComparison.Ordinal))
                            {
                                try
                                {
                                    await McpCall.RequireProject(services.GetRequiredService<ProjectService>(), ap, timeout.Token);
                                    await services.GetRequiredService<AgentGuard>().Require(ap,
                                        kind == "series" ? AgentRight.ManageSeries : AgentRight.ConfigureProject, timeout.Token);
                                    var candidate = await EntitySnapshot(services, kind, ap, ae, timeout.Token);
                                    // Only accept the returned version, never a later concurrent edit.
                                    var returned = ResultEntity(result, ae);
                                    if (candidate is { } c && returned is { } r
                                        && c.TryGetProperty("version", out var cv) && r.TryGetProperty("version", out var rv)
                                        && cv.GetString() == rv.GetString()) entityAfter = c;
                                }
                                catch { /* Snapshot is best-effort. */ }
                            }
                            if (result != null && result.IsError != true && kind == "comment" && tool != "delete_task_comment"
                                && project is { } cp && task is { } taskId && entity is { } commentId)
                            {
                                try
                                {
                                    var returned = ResultEntity(result, commentId);
                                    var current = await services.GetRequiredService<ITaskCommentStorage>().GetById(cp, commentId, timeout.Token);
                                    if (current != null && current.TaskId == taskId && current.AuthorId == id && returned is { } r
                                        && r.TryGetProperty("version", out var version) && version.GetString() == current.Version)
                                        entityAfter = Serialize(current, SnapshotJson.TaskComment);
                                }
                                catch { /* Snapshot is best-effort. */ }
                            }
                            if (result != null && result.IsError != true && kind == "lock" && tool == "lock_entity" && entity is { } lockId)
                                entityAfter = ResultEntity(result, lockId);
                            // An idempotent unlock may not release anything (including after a race).
                            if (kind == "lock" && tool == "unlock_entity" && (result == null || !result.Content.OfType<TextContentBlock>().Any(x => x.Text.Trim().Trim('"') == "unlocked")))
                                entityBefore = null;
                            var resultSnapshot = result != null && result.IsError != true && operation is TaskActivityOperation.Create or TaskActivityOperation.Update ? ResultSnapshot(result, project, task) : null;
                            if (resultSnapshot != null) resultSnapshot = await CaptureReferences(services, resultSnapshot, timeout.Token);
                            if (result != null && result.IsError != true && taskContext != null && project is { } verifyProject && task is { } verifyTask
                                && (tool != "unlock_entity" || entityBefore != null))
                            {
                                try
                                {
                                    var current = await services.GetRequiredService<ITaskStorage>().GetById(verifyProject, verifyTask, timeout.Token);
                                    if (current != null && current.Version == taskContextVersion)
                                    {
                                        var verified = await CaptureReferences(services, TaskContentSnapshot.FromTask(current), timeout.Token);
                                        if (taskContext.SeriesReferences!.SequenceEqual(verified.SeriesReferences!))
                                            resultSnapshot = taskContext;
                                    }
                                }
                                catch { /* Concurrent changes or lookup failures leave context absent. */ }
                            }
                            var entry = new TaskActivityEntry(id, project, task, operation,
                                result != null && result.IsError != true ? TaskActivityOutcome.Success : TaskActivityOutcome.Error, DateTimeOffset.UtcNow,
                                result != null && result.IsError != true ? before : null,
                                resultSnapshot,
                                tool, kind, entity,
                                result != null && result.IsError != true ? commentBefore : null,
                                result != null && result.IsError != true && kind == "comment" && tool != "delete_task_comment" ? ResultComment(result, entity, task) : null,
                                result != null && result.IsError != true ? entityBefore : null, entityAfter);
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

    private static JsonElement? ResultEntity(CallToolResult result, Guid id)
    {
        foreach (var block in result.Content.OfType<TextContentBlock>())
        {
            try
            {
                using var doc = JsonDocument.Parse(block.Text);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                if (!root.TryGetProperty("id", out _) && root.TryGetProperty("value", out var item)) root = item;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("id", out var value)
                    && value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var parsed) && parsed == id)
                    return root.Clone();
            }
            catch (JsonException) { }
        }
        return null;
    }

    private static async Task<JsonElement?> EntitySnapshot(IServiceProvider s, string kind, Guid project, Guid id, CancellationToken ct)
    {
        // Serialize only known entity types using generated metadata (NativeAOT-safe).
        return kind switch
        {
            "project" when id == project => Serialize(await s.GetRequiredService<IProjectStorage>().GetById(id, ct), SnapshotJson.Project),
            "status" => Serialize(await s.GetRequiredService<IStatusStorage>().GetById(project, id, ct), SnapshotJson.Status),
            "status_set" => Serialize(await s.GetRequiredService<IStatusSetStorage>().GetById(project, id, ct), SnapshotJson.StatusSet),
            "task_type" => Serialize(await s.GetRequiredService<ITaskTypeStorage>().GetById(project, id, ct), SnapshotJson.TaskType),
            "board" => Serialize(await s.GetRequiredService<IBoardStorage>().GetById(project, id, ct), SnapshotJson.Board),
            "link_type" => Serialize(await s.GetRequiredService<ILinkTypeStorage>().GetById(project, id, ct), SnapshotJson.LinkType),
            "series" => Serialize(await s.GetRequiredService<ISeriesStorage>().GetById(project, id, ct), SnapshotJson.Series),
            "field" => Serialize(await s.GetRequiredService<IFieldStorage>().GetById(project, id, ct), SnapshotJson.FieldDefinition),
            "enum" => Serialize(await s.GetRequiredService<IFieldEnumStorage>().GetById(project, id, ct), SnapshotJson.FieldEnum),
            _ => null
        };
    }

    private static JsonElement? Serialize<T>(T? value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : class =>
        value is null ? null : JsonSerializer.SerializeToElement(value, type);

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

    // Never resolve these references at read time: prefixes can be renamed or deleted.
    private static async Task<TaskContentSnapshot> CaptureReferences(IServiceProvider services, TaskContentSnapshot snapshot, CancellationToken ct)
    {
        var project = snapshot.ProjectId;
        var references = await ResolveSeries(services, project, snapshot.SeriesNumbers, ct);
        string? typeName = null;
        if (snapshot.TypeId is { } typeId)
        {
            try { typeName = (await services.GetRequiredService<ITaskTypeStorage>().GetById(project, typeId, ct))?.Name; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { /* A missing or unreadable entity must not erase the rest of the snapshot. */ }
        }
        string? statusName = null;
        if (snapshot.StatusId is { } statusId)
        {
            try { statusName = (await services.GetRequiredService<IStatusStorage>().GetById(project, statusId, ct))?.Name; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }
        var linkReferences = new List<TaskLinkReferenceSnapshot>();
        foreach (var link in snapshot.Links ?? [])
        {
            string? linkName = null;
            try
            {
                var linkType = await services.GetRequiredService<ILinkTypeStorage>().GetById(project, link.TypeId, ct);
                linkName = string.IsNullOrWhiteSpace(linkType?.OutwardName) ? linkType?.Name : linkType?.OutwardName;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
            string? targetTitle = null;
            List<TaskSeriesReferenceSnapshot>? targetReferences = null;
            try
            {
                if (await services.GetRequiredService<ITaskStorage>().GetById(project, link.TargetId, ct) is { } target)
                {
                    targetTitle = target.Title;
                    targetReferences = await ResolveSeries(services, project, target.SeriesNumbers, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
            linkReferences.Add(new(link.TypeId, link.TargetId, linkName, targetTitle, targetReferences));
        }
        var fieldReferences = new List<TaskFieldReferenceSnapshot>(snapshot.Fields.Count);
        foreach (var field in snapshot.Fields)
        {
            string? name = field.Own?.Name;
            FieldType? type = field.Own?.Type;
            bool? required = field.Own?.Required;
            bool? multiple = field.Own?.Multiple;
            Guid? enumId = field.Own?.EnumId;
            if (field.Own == null)
            {
                try
                {
                    if (await services.GetRequiredService<IFieldStorage>().GetById(project, field.FieldId, ct) is { } definition)
                    {
                        name = definition.Name;
                        type = definition.Type;
                        multiple = definition.Multiple;
                        enumId = definition.EnumId;
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { }
            }
            IReadOnlyList<string> texts = field.Values;
            if (type == FieldType.Enum && enumId is { } enumValueId)
            {
                try
                {
                    if (await services.GetRequiredService<IFieldEnumStorage>().GetById(project, enumValueId, ct) is { } values)
                    {
                        var names = values.Values.GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First().Name);
                        texts = field.Values.Select(value => Guid.TryParse(value, out var id) && names.TryGetValue(id, out var label) ? label : value).ToArray();
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { }
            }
            if (type == FieldType.Person)
            {
                try
                {
                    var users = await services.GetRequiredService<IUserStorage>().GetRange(null, new Page(0, Page.MaxLimit), ct);
                    var names = users.Data.ToDictionary(x => x.Id, x => x.Username);
                    texts = field.Values.Select(value => Guid.TryParse(value, out var id) && names.TryGetValue(id, out var username) ? username : value).ToArray();
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { }
            }
            fieldReferences.Add(new(field.FieldId, name, type, required, multiple, enumId, texts.ToArray()));
        }
        return snapshot with { SeriesReferences = references, TypeName = typeName, StatusName = statusName,
            LinkReferences = linkReferences, FieldReferences = fieldReferences };
    }

    private static async Task<List<TaskSeriesReferenceSnapshot>> ResolveSeries(IServiceProvider services, Guid project, IReadOnlyList<TaskSeriesNumber>? numbers, CancellationToken ct)
    {
        var references = new List<TaskSeriesReferenceSnapshot>(numbers?.Count ?? 0);
        foreach (var number in numbers ?? [])
        {
            string? prefix = null;
            try { prefix = (await services.GetRequiredService<ISeriesStorage>().GetById(project, number.SeriesId, ct))?.Prefix; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { /* A missing or unreadable series must not erase the rest of the snapshot. */ }
            references.Add(new(number.SeriesId, number.Number, prefix));
        }
        return references;
    }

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
