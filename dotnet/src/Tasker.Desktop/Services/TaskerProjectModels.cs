namespace Tasker.Desktop.Services;

public sealed record TaskerDaemonWorkspace(
    string Path,
    string State,
    string? Key = null,
    string? Error = null);

public sealed record TaskerDaemonStatus(
    int Pid,
    int Port,
    string? Version,
    string? Build,
    TaskerDaemonWorkspace[] Workspaces);

public sealed record TaskerProjectSummary(Guid Id, string Name, string? Version);

public sealed record TaskerProjectStats(
    int Tasks,
    int Boards,
    int Statuses,
    int StatusSets,
    int TaskTypes,
    int Series,
    int LinkTypes);

public sealed record TaskerBoardSummary(Guid Id, string Name);

public sealed record TaskerProjectDetails(
    Guid Id,
    string Name,
    string? Version,
    TaskerProjectStats Stats,
    IReadOnlyList<TaskerBoardSummary> Boards);

public sealed class TaskerApiException : Exception
{
    public TaskerApiException(string message)
        : base(message)
    {
    }
}
