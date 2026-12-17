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

    Task<TaskerTaskDetails?> GetTaskAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskDetails> UpdateTaskStatusAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid statusId,
        string version,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskDetails> UpdateTaskContentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string title,
        string description,
        string version,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskSummary?> ResolveTaskReferenceAsync(
        string workspaceKey,
        Guid projectId,
        string reference,
        CancellationToken cancellationToken = default);
}
