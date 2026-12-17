namespace Tasker.Core.AgentActivity;

// Typed audit metadata. Older rows may have no tool or entity fields.
public enum TaskActivityOperation { Create = 1, Update = 2, Delete = 3, Other = 4 }
public enum TaskActivityOutcome { Success = 1, Error = 2 }
public sealed record TaskActivityEntry(Guid AgentId, Guid? ProjectId, Guid? TaskId,
    TaskActivityOperation Operation, TaskActivityOutcome Outcome, DateTimeOffset At,
    TaskContentSnapshot? Before = null, TaskContentSnapshot? After = null,
    string? Tool = null, string? EntityKind = null, Guid? EntityId = null,
    string? CommentBefore = null, string? CommentAfter = null,
    System.Text.Json.JsonElement? EntityBefore = null, System.Text.Json.JsonElement? EntityAfter = null);
/// <summary>Errors never retain content except a verified persisted change from a link operation.</summary>
public static class TaskActivitySnapshotPolicy
{
    public static bool MayStore(TaskActivityEntry entry) => entry.Outcome == TaskActivityOutcome.Success ||
        (entry.Outcome == TaskActivityOutcome.Error && entry.Operation == TaskActivityOperation.Update
         && entry.Tool is "link_tasks" or "unlink_tasks" && entry.EntityKind == "task"
         && entry.ProjectId is { } project && entry.TaskId is { } task && entry.EntityId == task
         && entry.Before is { } before && entry.After is { } after
         && before.ProjectId == project && after.ProjectId == project && before.TaskId == task && after.TaskId == task
         && before.Links is { } oldLinks && after.Links is { } newLinks && !oldLinks.SequenceEqual(newLinks));
}

public sealed record TaskActivityPageItem(long Sequence, TaskActivityEntry Entry, string? ProjectName = null, string? TaskTitle = null);

public interface IAgentActivityStorage
{
    Task Append(TaskActivityEntry entry, CancellationToken ct = default);
    /// <param name="visibleProjects">null means all projects; project-less records are never exposed here.</param>
    Task<IReadOnlyList<TaskActivityPageItem>> VisiblePage(Guid agentId, IReadOnlyCollection<Guid>? visibleProjects,
        long? beforeSequence, int limit, CancellationToken ct = default);
}
