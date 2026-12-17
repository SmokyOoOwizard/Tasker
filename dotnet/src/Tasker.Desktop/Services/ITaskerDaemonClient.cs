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

    Task<TaskerTaskListData> GetTaskListFirstPageAsync(
        string workspaceKey,
        Guid projectId,
        int limit,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskListPage> GetTaskListPageAsync(
        string workspaceKey,
        Guid projectId,
        int offset,
        int limit,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<TaskerLiveEvent> WatchWorkspaceChangesAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default);

    Task<TaskerBoardData?> GetBoardAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        CancellationToken cancellationToken = default);

    Task<TaskerBoardMoveResult> MoveTaskToBoardColumnAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        Guid columnId,
        Guid taskId,
        string? version,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskDetails?> GetTaskAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskDetails> CreateTaskAsync(
        string workspaceKey,
        Guid projectId,
        TaskerCreateTaskRequest request,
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

    Task<TaskerTaskDetails> UpdateTaskFieldsAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        IReadOnlyList<TaskerTaskFieldChange> changes,
        string version,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskDetails> UpdateTaskFieldChangesAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        TaskerTaskFieldChanges changes,
        string version,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskDetails> UpdateTaskTypeAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid typeId,
        Guid? statusId,
        string version,
        CancellationToken cancellationToken = default);

    Task DeleteTaskAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string version,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskVocabulary?> GetTaskVocabularyAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default);

    Task<TaskerProjectSettings?> GetProjectSettingsAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default);

    Task<TaskerAdminData?> GetAdminDataAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default);

    Task<TaskerAdminUser> CreateAgentAsync(
        string workspaceKey,
        string username,
        CancellationToken cancellationToken = default);

    Task<TaskerAdminUser> UpdateAgentAsync(
        string workspaceKey,
        Guid agentId,
        string? username,
        TaskerUserRights? rights,
        string version,
        CancellationToken cancellationToken = default);

    Task DeleteAgentAsync(
        string workspaceKey,
        Guid agentId,
        string version,
        CancellationToken cancellationToken = default);

    Task<TaskerIssuedAgentToken> CreateAgentTokenAsync(
        string workspaceKey,
        Guid agentId,
        string name,
        DateTimeOffset? expiresAt,
        CancellationToken cancellationToken = default);

    Task RevokeAgentTokenAsync(
        string workspaceKey,
        Guid agentId,
        Guid tokenId,
        CancellationToken cancellationToken = default);

    Task<TaskerAdminUser> UpdateUserAsync(
        string workspaceKey,
        Guid userId,
        string? username,
        string? email,
        string version,
        CancellationToken cancellationToken = default);

    Task ChangeUserPasswordAsync(
        string workspaceKey,
        Guid userId,
        string? currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskSummary?> ResolveTaskReferenceAsync(
        string workspaceKey,
        Guid projectId,
        string reference,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TaskerTaskComment>?> GetTaskCommentsAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskComment> AddTaskCommentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string body,
        Guid? parentId = null,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskComment> UpdateTaskCommentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid commentId,
        string body,
        string version,
        CancellationToken cancellationToken = default);

    Task DeleteTaskCommentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid commentId,
        string version,
        CancellationToken cancellationToken = default);
}
