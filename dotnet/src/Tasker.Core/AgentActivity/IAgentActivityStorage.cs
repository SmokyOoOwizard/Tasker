namespace Tasker.Core.AgentActivity;

// This initial contract covers only the three basic task calls. It is not yet the complete MCP audit.
public enum TaskActivityOperation { Create = 1, Update = 2, Delete = 3 }
public enum TaskActivityOutcome { Success = 1, Error = 2 }
public sealed record TaskActivityEntry(Guid AgentId, Guid? ProjectId, Guid? TaskId,
    TaskActivityOperation Operation, TaskActivityOutcome Outcome, DateTimeOffset At,
    TaskContentSnapshot? Before = null, TaskContentSnapshot? After = null);
public sealed record TaskActivityPageItem(long Sequence, TaskActivityEntry Entry);

public interface IAgentActivityStorage
{
    Task Append(TaskActivityEntry entry, CancellationToken ct = default);
    /// <param name="visibleProjects">null means all projects; project-less records are never exposed here.</param>
    Task<IReadOnlyList<TaskActivityPageItem>> VisiblePage(Guid agentId, IReadOnlyCollection<Guid>? visibleProjects,
        long? beforeSequence, int limit, CancellationToken ct = default);
}
