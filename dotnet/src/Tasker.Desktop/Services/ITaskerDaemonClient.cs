namespace Tasker.Desktop.Services;

public interface ITaskerDaemonClient : IAsyncDisposable
{
    Task<TaskerDaemonStatus?> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TaskerProjectSummary>> GetProjectsAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default);

    Task<TaskerProjectDetails?> GetProjectAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskListData> GetTaskListAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default);
}
