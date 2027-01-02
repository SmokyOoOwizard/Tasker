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

    Task<TaskerTaskListData> QueryTaskListFirstPageAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int limit,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskListPage> QueryTaskListPageAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int offset,
        int limit,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskQueryAnalysis?> AnalyzeTaskQueryAsync(
        string workspaceKey,
        Guid projectId,
        string text,
        int? cursor = null,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskTreePage?> GetTaskTreeAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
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

    Task<TaskerBoardData?> GetBoardPageAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        int columnLimit,
        string? query,
        CancellationToken cancellationToken = default);

    Task<TaskerBoardData?> GetBoardInfoAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        CancellationToken cancellationToken = default);

    Task<TaskerBoardColumnPage> GetBoardColumnTasksAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        Guid columnId,
        string? query,
        int offset,
        int limit,
        CancellationToken cancellationToken = default);

    Task<int> GetProjectTaskCountAsync(
        string workspaceKey,
        Guid projectId,
        IReadOnlyList<Guid> typeIds,
        CancellationToken cancellationToken = default);

    Task<TaskerBoardColumnPage> GetProjectTasksByTypesAsync(
        string workspaceKey,
        Guid projectId,
        IReadOnlyList<Guid> typeIds,
        int offset,
        int limit,
        CancellationToken cancellationToken = default);

    Task<TaskerBoardSummary> CreateBoardAsync(
        string workspaceKey,
        Guid projectId,
        TaskerBoardDraft draft,
        CancellationToken cancellationToken = default);

    Task<TaskerBoardSummary> UpdateBoardAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        TaskerBoardDraft draft,
        string version,
        CancellationToken cancellationToken = default);

    Task DeleteBoardAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        string version,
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

    /// <summary>Current user of the server (<c>query { me }</c>). Local daemons have no <c>me</c>.</summary>
    Task<TaskerAdminUser?> GetMeAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default) =>
        Task.FromException<TaskerAdminUser?>(new NotSupportedException("GetMeAsync is not supported"));

    Task<IReadOnlyList<TaskerAdminUser>> GetProjectMembersAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TaskerAdminUser>> GetProjectMemberCandidatesAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default);

    Task<TaskerAdminUser> AddProjectMemberAsync(
        string workspaceKey,
        Guid projectId,
        Guid userId,
        TaskerUserRights? rights,
        CancellationToken cancellationToken = default);

    Task<TaskerAdminUser> UpdateProjectMemberAsync(
        string workspaceKey,
        Guid projectId,
        Guid userId,
        TaskerUserRights rights,
        CancellationToken cancellationToken = default);

    Task RemoveProjectMemberAsync(
        string workspaceKey,
        Guid projectId,
        Guid userId,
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

    /// <summary>
    /// Full-text task search (<c>project.taskSearch</c>). The default implementation returns
    /// null ("not supported") so test clients written before the palette keep working and the
    /// palette can fall back to searching the loaded task rows.
    /// </summary>
    Task<IReadOnlyList<TaskerTaskSearchHit>?> SearchTasksAsync(
        string workspaceKey,
        Guid projectId,
        string query,
        int limit,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<TaskerTaskSearchHit>?>(null);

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

    Task<TaskerSettingsStatus> CreateStatusAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsStatusEdit input,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsStatus> UpdateStatusAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsStatusEdit input,
        string version,
        CancellationToken cancellationToken = default);

    Task DeleteStatusAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsStatusSet> CreateStatusSetAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsStatusSetEdit input,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsStatusSet> UpdateStatusSetAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsStatusSetEdit input,
        string version,
        CancellationToken cancellationToken = default);

    Task DeleteStatusSetAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsTaskType> CreateTaskTypeAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsTaskTypeEdit input,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsTaskType> UpdateTaskTypeAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsTaskTypeEdit input,
        string version,
        CancellationToken cancellationToken = default);

    Task DeleteTaskTypeAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsSeries> CreateSeriesAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsSeriesEdit input,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsSeries> UpdateSeriesAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsSeriesEdit input,
        string version,
        CancellationToken cancellationToken = default);

    Task DeleteSeriesAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsField> CreateFieldAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsFieldEdit input,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsField> UpdateFieldAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsFieldEdit input,
        string version,
        CancellationToken cancellationToken = default);

    Task DeleteFieldAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsEnum> CreateEnumAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsEnumEdit input,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsEnum> UpdateEnumAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsEnumEdit input,
        string version,
        CancellationToken cancellationToken = default);

    Task DeleteEnumAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsLinkType> CreateLinkTypeAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsLinkTypeEdit input,
        CancellationToken cancellationToken = default);

    Task<TaskerSettingsLinkType> UpdateLinkTypeAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsLinkTypeEdit input,
        string version,
        CancellationToken cancellationToken = default);

    Task DeleteLinkTypeAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default);
}
