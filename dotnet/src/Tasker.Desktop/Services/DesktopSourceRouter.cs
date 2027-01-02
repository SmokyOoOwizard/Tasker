using System.Runtime.CompilerServices;
using Tasker.Desktop.Models;

namespace Tasker.Desktop.Services;

/// <summary>
/// Routes every data call to the local daemon connection or to the per-server connection
/// identified by the synthetic <c>srv://{serverId}</c> workspace key. Each source keeps its
/// own client, caches and live stream, so nothing mixes between sources.
/// </summary>
public sealed class DesktopSourceRouter :
    ITaskerWorkspaceSource,
    ITaskerTaskDetailSource,
    ITaskerBoardSource,
    ITaskerAdministrationSource,
    ITaskerProjectMembersSource,
    ITaskerSettingsCatalogEditor,
    ITaskerLiveSource,
    ITaskerTaskSearchSource,
    ITaskerTaskListPager,
    ITaskerTaskListQuerySource,
    ITaskerTaskTreeSource,
    ITaskerProjectMetadataSource,
    IAsyncDisposable
{
    private readonly object _local;
    private readonly ServerHub _hub;

    public DesktopSourceRouter(object local, ServerHub hub)
    {
        _local = local ?? throw new ArgumentNullException(nameof(local));
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
    }

    public ServerHub Hub => _hub;

    public Task<TaskerWorkspaceSnapshot> RefreshAsync(
        string? preferredWorkspacePath,
        Guid? preferredProjectId,
        CancellationToken cancellationToken = default)
    {
        if (ServerKeys.TryParse(preferredWorkspacePath, out _))
        {
            var server = _hub.ConnectionForKey(preferredWorkspacePath!)
                ?? throw new TaskerApiException("The server has been removed");
            return server.RefreshAsync(preferredWorkspacePath, preferredProjectId, cancellationToken);
        }

        var local = _local as ITaskerWorkspaceSource
            ?? throw new TaskerApiException("The local workspace source is not available");
        return local.RefreshAsync(preferredWorkspacePath, preferredProjectId, cancellationToken);
    }

    public Task<TaskerTaskDetails?> GetTaskAsync(string workspaceKey, Guid projectId, Guid taskId, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).GetTaskAsync(workspaceKey, projectId, taskId, cancellationToken);

    public Task<TaskerTaskDetails> CreateTaskAsync(string workspaceKey, Guid projectId, TaskerCreateTaskRequest request, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).CreateTaskAsync(workspaceKey, projectId, request, cancellationToken);

    public Task<TaskerTaskDetails> UpdateTaskStatusAsync(string workspaceKey, Guid projectId, Guid taskId, Guid statusId, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).UpdateTaskStatusAsync(workspaceKey, projectId, taskId, statusId, version, cancellationToken);

    public Task<TaskerTaskDetails> UpdateTaskContentAsync(string workspaceKey, Guid projectId, Guid taskId, string title, string description, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).UpdateTaskContentAsync(workspaceKey, projectId, taskId, title, description, version, cancellationToken);

    public Task<TaskerTaskDetails> UpdateTaskFieldsAsync(string workspaceKey, Guid projectId, Guid taskId, IReadOnlyList<TaskerTaskFieldChange> changes, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).UpdateTaskFieldsAsync(workspaceKey, projectId, taskId, changes, version, cancellationToken);

    public Task<TaskerTaskDetails> UpdateTaskFieldChangesAsync(string workspaceKey, Guid projectId, Guid taskId, TaskerTaskFieldChanges changes, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).UpdateTaskFieldChangesAsync(workspaceKey, projectId, taskId, changes, version, cancellationToken);

    public Task<TaskerTaskDetails> UpdateTaskTypeAsync(string workspaceKey, Guid projectId, Guid taskId, Guid typeId, Guid? statusId, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).UpdateTaskTypeAsync(workspaceKey, projectId, taskId, typeId, statusId, version, cancellationToken);

    public Task DeleteTaskAsync(string workspaceKey, Guid projectId, Guid taskId, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).DeleteTaskAsync(workspaceKey, projectId, taskId, version, cancellationToken);

    public Task<TaskerTaskVocabulary?> GetTaskVocabularyAsync(string workspaceKey, Guid projectId, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).GetTaskVocabularyAsync(workspaceKey, projectId, cancellationToken);

    public Task<TaskerTaskSummary?> ResolveTaskReferenceAsync(string workspaceKey, Guid projectId, string reference, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).ResolveTaskReferenceAsync(workspaceKey, projectId, reference, cancellationToken);

    public Task<IReadOnlyList<TaskerTaskComment>?> GetTaskCommentsAsync(string workspaceKey, Guid projectId, Guid taskId, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).GetTaskCommentsAsync(workspaceKey, projectId, taskId, cancellationToken);

    public Task<TaskerTaskComment> AddTaskCommentAsync(string workspaceKey, Guid projectId, Guid taskId, string body, Guid? parentId = null, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).AddTaskCommentAsync(workspaceKey, projectId, taskId, body, parentId, cancellationToken);

    public Task<TaskerTaskComment> UpdateTaskCommentAsync(string workspaceKey, Guid projectId, Guid taskId, Guid commentId, string body, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).UpdateTaskCommentAsync(workspaceKey, projectId, taskId, commentId, body, version, cancellationToken);

    public Task DeleteTaskCommentAsync(string workspaceKey, Guid projectId, Guid taskId, Guid commentId, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskDetailSource>(workspaceKey).DeleteTaskCommentAsync(workspaceKey, projectId, taskId, commentId, version, cancellationToken);

    public Task<TaskerBoardData?> GetBoardAsync(string workspaceKey, Guid projectId, Guid boardId, CancellationToken cancellationToken = default) =>
        Target<ITaskerBoardSource>(workspaceKey).GetBoardAsync(workspaceKey, projectId, boardId, cancellationToken);

    public Task<TaskerBoardData?> GetBoardPageAsync(string workspaceKey, Guid projectId, Guid boardId, int columnLimit, string? query, CancellationToken cancellationToken = default) =>
        Target<ITaskerBoardSource>(workspaceKey).GetBoardPageAsync(workspaceKey, projectId, boardId, columnLimit, query, cancellationToken);

    public Task<TaskerBoardData?> GetBoardInfoAsync(string workspaceKey, Guid projectId, Guid boardId, CancellationToken cancellationToken = default) =>
        Target<ITaskerBoardSource>(workspaceKey).GetBoardInfoAsync(workspaceKey, projectId, boardId, cancellationToken);

    public Task<TaskerBoardColumnPage> GetBoardColumnTasksAsync(string workspaceKey, Guid projectId, Guid boardId, Guid columnId, string? query, int offset, int limit, CancellationToken cancellationToken = default) =>
        Target<ITaskerBoardSource>(workspaceKey).GetBoardColumnTasksAsync(workspaceKey, projectId, boardId, columnId, query, offset, limit, cancellationToken);

    public Task<int> GetProjectTaskCountAsync(string workspaceKey, Guid projectId, IReadOnlyList<Guid> typeIds, CancellationToken cancellationToken = default) =>
        Target<ITaskerBoardSource>(workspaceKey).GetProjectTaskCountAsync(workspaceKey, projectId, typeIds, cancellationToken);

    public Task<TaskerBoardColumnPage> GetProjectTasksByTypesAsync(string workspaceKey, Guid projectId, IReadOnlyList<Guid> typeIds, int offset, int limit, CancellationToken cancellationToken = default) =>
        Target<ITaskerBoardSource>(workspaceKey).GetProjectTasksByTypesAsync(workspaceKey, projectId, typeIds, offset, limit, cancellationToken);

    public Task<TaskerBoardSummary> CreateBoardAsync(string workspaceKey, Guid projectId, TaskerBoardDraft draft, CancellationToken cancellationToken = default) =>
        Target<ITaskerBoardSource>(workspaceKey).CreateBoardAsync(workspaceKey, projectId, draft, cancellationToken);

    public Task<TaskerBoardSummary> UpdateBoardAsync(string workspaceKey, Guid projectId, Guid boardId, TaskerBoardDraft draft, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerBoardSource>(workspaceKey).UpdateBoardAsync(workspaceKey, projectId, boardId, draft, version, cancellationToken);

    public Task DeleteBoardAsync(string workspaceKey, Guid projectId, Guid boardId, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerBoardSource>(workspaceKey).DeleteBoardAsync(workspaceKey, projectId, boardId, version, cancellationToken);

    public Task<TaskerBoardMoveResult> MoveTaskToBoardColumnAsync(string workspaceKey, Guid projectId, Guid boardId, Guid columnId, Guid taskId, string? version, CancellationToken cancellationToken = default) =>
        Target<ITaskerBoardSource>(workspaceKey).MoveTaskToBoardColumnAsync(workspaceKey, projectId, boardId, columnId, taskId, version, cancellationToken);

    public Task<TaskerProjectSettings?> GetProjectSettingsAsync(string workspaceKey, Guid projectId, CancellationToken cancellationToken = default) =>
        Target<ITaskerAdministrationSource>(workspaceKey).GetProjectSettingsAsync(workspaceKey, projectId, cancellationToken);

    public Task<TaskerAdminData?> GetAdminDataAsync(string workspaceKey, CancellationToken cancellationToken = default) =>
        Target<ITaskerAdministrationSource>(workspaceKey).GetAdminDataAsync(workspaceKey, cancellationToken);

    public Task<TaskerAdminUser?> GetMeAsync(string workspaceKey, CancellationToken cancellationToken = default) =>
        Target<ITaskerAdministrationSource>(workspaceKey).GetMeAsync(workspaceKey, cancellationToken);

    public Task<TaskerAdminUser> CreateAgentAsync(string workspaceKey, string username, CancellationToken cancellationToken = default) =>
        Target<ITaskerAdministrationSource>(workspaceKey).CreateAgentAsync(workspaceKey, username, cancellationToken);

    public Task<TaskerAdminUser> UpdateAgentAsync(string workspaceKey, Guid agentId, string? username, TaskerUserRights? rights, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerAdministrationSource>(workspaceKey).UpdateAgentAsync(workspaceKey, agentId, username, rights, version, cancellationToken);

    public Task DeleteAgentAsync(string workspaceKey, Guid agentId, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerAdministrationSource>(workspaceKey).DeleteAgentAsync(workspaceKey, agentId, version, cancellationToken);

    public Task<TaskerIssuedAgentToken> CreateAgentTokenAsync(string workspaceKey, Guid agentId, string name, DateTimeOffset? expiresAt, CancellationToken cancellationToken = default) =>
        Target<ITaskerAdministrationSource>(workspaceKey).CreateAgentTokenAsync(workspaceKey, agentId, name, expiresAt, cancellationToken);

    public Task RevokeAgentTokenAsync(string workspaceKey, Guid agentId, Guid tokenId, CancellationToken cancellationToken = default) =>
        Target<ITaskerAdministrationSource>(workspaceKey).RevokeAgentTokenAsync(workspaceKey, agentId, tokenId, cancellationToken);

    public Task<TaskerAdminUser> UpdateUserAsync(string workspaceKey, Guid userId, string? username, string? email, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerAdministrationSource>(workspaceKey).UpdateUserAsync(workspaceKey, userId, username, email, version, cancellationToken);

    public Task ChangeUserPasswordAsync(string workspaceKey, Guid userId, string? currentPassword, string newPassword, CancellationToken cancellationToken = default) =>
        Target<ITaskerAdministrationSource>(workspaceKey).ChangeUserPasswordAsync(workspaceKey, userId, currentPassword, newPassword, cancellationToken);

    public Task<IReadOnlyList<TaskerAdminUser>> GetProjectMembersAsync(string workspaceKey, Guid projectId, CancellationToken cancellationToken = default) =>
        Target<ITaskerProjectMembersSource>(workspaceKey).GetProjectMembersAsync(workspaceKey, projectId, cancellationToken);

    public Task<IReadOnlyList<TaskerAdminUser>> GetProjectMemberCandidatesAsync(string workspaceKey, CancellationToken cancellationToken = default) =>
        Target<ITaskerProjectMembersSource>(workspaceKey).GetProjectMemberCandidatesAsync(workspaceKey, cancellationToken);

    public Task<TaskerAdminUser> AddProjectMemberAsync(string workspaceKey, Guid projectId, Guid userId, TaskerUserRights? rights, CancellationToken cancellationToken = default) =>
        Target<ITaskerProjectMembersSource>(workspaceKey).AddProjectMemberAsync(workspaceKey, projectId, userId, rights, cancellationToken);

    public Task<TaskerAdminUser> UpdateProjectMemberAsync(string workspaceKey, Guid projectId, Guid userId, TaskerUserRights rights, CancellationToken cancellationToken = default) =>
        Target<ITaskerProjectMembersSource>(workspaceKey).UpdateProjectMemberAsync(workspaceKey, projectId, userId, rights, cancellationToken);

    public Task RemoveProjectMemberAsync(string workspaceKey, Guid projectId, Guid userId, CancellationToken cancellationToken = default) =>
        Target<ITaskerProjectMembersSource>(workspaceKey).RemoveProjectMemberAsync(workspaceKey, projectId, userId, cancellationToken);

    public Task<TaskerSettingsStatus> CreateStatusAsync(string workspaceKey, Guid projectId, TaskerSettingsStatusEdit input, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).CreateStatusAsync(workspaceKey, projectId, input, cancellationToken);

    public Task<TaskerSettingsStatus> UpdateStatusAsync(string workspaceKey, Guid projectId, Guid id, TaskerSettingsStatusEdit input, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).UpdateStatusAsync(workspaceKey, projectId, id, input, version, cancellationToken);

    public Task DeleteStatusAsync(string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).DeleteStatusAsync(workspaceKey, projectId, id, version, cancellationToken);

    public Task<TaskerSettingsStatusSet> CreateStatusSetAsync(string workspaceKey, Guid projectId, TaskerSettingsStatusSetEdit input, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).CreateStatusSetAsync(workspaceKey, projectId, input, cancellationToken);

    public Task<TaskerSettingsStatusSet> UpdateStatusSetAsync(string workspaceKey, Guid projectId, Guid id, TaskerSettingsStatusSetEdit input, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).UpdateStatusSetAsync(workspaceKey, projectId, id, input, version, cancellationToken);

    public Task DeleteStatusSetAsync(string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).DeleteStatusSetAsync(workspaceKey, projectId, id, version, cancellationToken);

    public Task<TaskerSettingsTaskType> CreateTaskTypeAsync(string workspaceKey, Guid projectId, TaskerSettingsTaskTypeEdit input, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).CreateTaskTypeAsync(workspaceKey, projectId, input, cancellationToken);

    public Task<TaskerSettingsTaskType> UpdateTaskTypeAsync(string workspaceKey, Guid projectId, Guid id, TaskerSettingsTaskTypeEdit input, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).UpdateTaskTypeAsync(workspaceKey, projectId, id, input, version, cancellationToken);

    public Task DeleteTaskTypeAsync(string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).DeleteTaskTypeAsync(workspaceKey, projectId, id, version, cancellationToken);

    public Task<TaskerSettingsSeries> CreateSeriesAsync(string workspaceKey, Guid projectId, TaskerSettingsSeriesEdit input, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).CreateSeriesAsync(workspaceKey, projectId, input, cancellationToken);

    public Task<TaskerSettingsSeries> UpdateSeriesAsync(string workspaceKey, Guid projectId, Guid id, TaskerSettingsSeriesEdit input, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).UpdateSeriesAsync(workspaceKey, projectId, id, input, version, cancellationToken);

    public Task DeleteSeriesAsync(string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).DeleteSeriesAsync(workspaceKey, projectId, id, version, cancellationToken);

    public Task<TaskerSettingsField> CreateFieldAsync(string workspaceKey, Guid projectId, TaskerSettingsFieldEdit input, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).CreateFieldAsync(workspaceKey, projectId, input, cancellationToken);

    public Task<TaskerSettingsField> UpdateFieldAsync(string workspaceKey, Guid projectId, Guid id, TaskerSettingsFieldEdit input, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).UpdateFieldAsync(workspaceKey, projectId, id, input, version, cancellationToken);

    public Task DeleteFieldAsync(string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).DeleteFieldAsync(workspaceKey, projectId, id, version, cancellationToken);

    public Task<TaskerSettingsEnum> CreateEnumAsync(string workspaceKey, Guid projectId, TaskerSettingsEnumEdit input, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).CreateEnumAsync(workspaceKey, projectId, input, cancellationToken);

    public Task<TaskerSettingsEnum> UpdateEnumAsync(string workspaceKey, Guid projectId, Guid id, TaskerSettingsEnumEdit input, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).UpdateEnumAsync(workspaceKey, projectId, id, input, version, cancellationToken);

    public Task DeleteEnumAsync(string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).DeleteEnumAsync(workspaceKey, projectId, id, version, cancellationToken);

    public Task<TaskerSettingsLinkType> CreateLinkTypeAsync(string workspaceKey, Guid projectId, TaskerSettingsLinkTypeEdit input, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).CreateLinkTypeAsync(workspaceKey, projectId, input, cancellationToken);

    public Task<TaskerSettingsLinkType> UpdateLinkTypeAsync(string workspaceKey, Guid projectId, Guid id, TaskerSettingsLinkTypeEdit input, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).UpdateLinkTypeAsync(workspaceKey, projectId, id, input, version, cancellationToken);

    public Task DeleteLinkTypeAsync(string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        Target<ITaskerSettingsCatalogEditor>(workspaceKey).DeleteLinkTypeAsync(workspaceKey, projectId, id, version, cancellationToken);

    public IAsyncEnumerable<TaskerLiveEvent> WatchAsync(string workspaceKey, CancellationToken cancellationToken = default)
    {
        return Target<ITaskerLiveSource>(workspaceKey).WatchAsync(workspaceKey, cancellationToken);
    }

    public Task<IReadOnlyList<TaskerTaskSearchHit>?> SearchTasksAsync(string workspaceKey, Guid projectId, string query, int limit, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskSearchSource>(workspaceKey).SearchTasksAsync(workspaceKey, projectId, query, limit, cancellationToken);

    public Task<TaskerTaskListData?> LoadMoreTasksAsync(string workspaceKey, Guid projectId, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskListPager>(workspaceKey).LoadMoreTasksAsync(workspaceKey, projectId, cancellationToken);

    public void SyncLoadedTaskList(string workspaceKey, Guid projectId, TaskerTaskListData taskList)
    {
        Target<ITaskerTaskListPager>(workspaceKey).SyncLoadedTaskList(workspaceKey, projectId, taskList);
    }

    public Task<TaskerTaskListData?> QueryTaskListAsync(string workspaceKey, Guid projectId, TaskerTaskListQuery query, int limit = 100, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskListQuerySource>(workspaceKey).QueryTaskListAsync(workspaceKey, projectId, query, limit, cancellationToken);

    public Task<TaskerTaskListPage?> QueryTaskListPageAsync(string workspaceKey, Guid projectId, TaskerTaskListQuery query, int offset, int limit = 100, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskListQuerySource>(workspaceKey).QueryTaskListPageAsync(workspaceKey, projectId, query, offset, limit, cancellationToken);

    public Task<TaskerTaskQueryAnalysis?> AnalyzeTaskQueryAsync(string workspaceKey, Guid projectId, string text, int? cursor = null, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskListQuerySource>(workspaceKey).AnalyzeTaskQueryAsync(workspaceKey, projectId, text, cursor, cancellationToken);

    public Task<TaskerTaskTreePage?> GetTaskTreeAsync(string workspaceKey, Guid projectId, TaskerTaskListQuery query, int offset, int limit, CancellationToken cancellationToken = default) =>
        Target<ITaskerTaskTreeSource>(workspaceKey).GetTaskTreeAsync(workspaceKey, projectId, query, offset, limit, cancellationToken);

    public Task<TaskerProjectMetadata?> GetProjectMetadataAsync(string workspaceKey, Guid projectId, CancellationToken cancellationToken = default) =>
        Target<ITaskerProjectMetadataSource>(workspaceKey).GetProjectMetadataAsync(workspaceKey, projectId, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_local is IAsyncDisposable disposable)
        {
            await disposable.DisposeAsync().ConfigureAwait(false);
        }

        await _hub.DisposeAsync().ConfigureAwait(false);
    }

    private object Resolve(string workspaceKey)
    {
        if (ServerKeys.TryParse(workspaceKey, out _))
        {
            return _hub.ConnectionForKey(workspaceKey)
                ?? throw new TaskerApiException("The server has been removed");
        }

        return _local;
    }

    private T Target<T>(string workspaceKey) where T : class =>
        Resolve(workspaceKey) as T
        ?? throw new TaskerApiException("The source does not support this operation");
}
