using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Tasker.Desktop.Services;

public enum TaskerDaemonState
{
    Starting,
    Running,
    Error,
    Stopped,
}

/// <summary>Why a server-backed source cannot show its projects right now.</summary>
public enum TaskerServerGate
{
    None,

    LoginRequired,

    SessionExpired,

    Unavailable,
}

public sealed record TaskerWorkspaceSnapshot(
    TaskerDaemonState State,
    string? DaemonVersion,
    string? DaemonBuild,
    string? WorkspaceKey,
    string? WorkspacePath,
    string? WorkspaceState,
    string? WorkspaceError,
    IReadOnlyList<TaskerProjectSummary> Projects,
    TaskerProjectDetails? SelectedProject,
    string? ErrorMessage,
    TaskerTaskListData? TaskList = null,
    TaskerServerGate ServerGate = TaskerServerGate.None)
{
    public static TaskerWorkspaceSnapshot Starting { get; } = new(
        TaskerDaemonState.Starting,
        null,
        null,
        null,
        null,
        null,
        null,
        [],
        null,
        null);

    public static TaskerWorkspaceSnapshot Stopped(string? errorMessage = null)
    {
        return new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Stopped,
            null,
            null,
            null,
            null,
            null,
            null,
            [],
            null,
            errorMessage);
    }
}

public interface ITaskerWorkspaceSource
{
    Task<TaskerWorkspaceSnapshot> RefreshAsync(
        string? preferredWorkspacePath,
        Guid? preferredProjectId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Pointwise project metadata for live `project`/`board` events: the project list and the
/// selected project's details (name, version, stats, board choices) without the task list.
/// </summary>
public interface ITaskerProjectMetadataSource
{
    Task<TaskerProjectMetadata?> GetProjectMetadataAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default);
}

public interface ITaskerTaskDetailSource
{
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

public interface ITaskerBoardSource
{
    Task<TaskerBoardData?> GetBoardAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        CancellationToken cancellationToken = default);

    /// <summary>Board metadata plus only the first page of every column (lazy board).</summary>
    Task<TaskerBoardData?> GetBoardPageAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        int columnLimit,
        string? query,
        CancellationToken cancellationToken = default);

    /// <summary>Board metadata without any tasks — used for cheap incremental refreshes.</summary>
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
}

public interface ITaskerAdministrationSource
{
    Task<TaskerProjectSettings?> GetProjectSettingsAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default);

    Task<TaskerAdminData?> GetAdminDataAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Current user of the server (<c>query { me }</c>). The local daemon answers that
    /// <c>me</c> is available only on the server; callers must not request it for local sources.
    /// </summary>
    async Task<TaskerAdminUser?> GetMeAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default)
    {
        var data = await GetAdminDataAsync(workspaceKey, cancellationToken).ConfigureAwait(false);
        return data?.Me;
    }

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
}

public interface ITaskerSettingsCatalogEditor
{
    Task<TaskerSettingsStatus> CreateStatusAsync(
        string workspaceKey, Guid projectId, TaskerSettingsStatusEdit input, CancellationToken cancellationToken = default);

    Task<TaskerSettingsStatus> UpdateStatusAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsStatusEdit input, string version, CancellationToken cancellationToken = default);

    Task DeleteStatusAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default);

    Task<TaskerSettingsStatusSet> CreateStatusSetAsync(
        string workspaceKey, Guid projectId, TaskerSettingsStatusSetEdit input, CancellationToken cancellationToken = default);

    Task<TaskerSettingsStatusSet> UpdateStatusSetAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsStatusSetEdit input, string version, CancellationToken cancellationToken = default);

    Task DeleteStatusSetAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default);

    Task<TaskerSettingsTaskType> CreateTaskTypeAsync(
        string workspaceKey, Guid projectId, TaskerSettingsTaskTypeEdit input, CancellationToken cancellationToken = default);

    Task<TaskerSettingsTaskType> UpdateTaskTypeAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsTaskTypeEdit input, string version, CancellationToken cancellationToken = default);

    Task DeleteTaskTypeAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default);

    Task<TaskerSettingsSeries> CreateSeriesAsync(
        string workspaceKey, Guid projectId, TaskerSettingsSeriesEdit input, CancellationToken cancellationToken = default);

    Task<TaskerSettingsSeries> UpdateSeriesAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsSeriesEdit input, string version, CancellationToken cancellationToken = default);

    Task DeleteSeriesAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default);

    Task<TaskerSettingsField> CreateFieldAsync(
        string workspaceKey, Guid projectId, TaskerSettingsFieldEdit input, CancellationToken cancellationToken = default);

    Task<TaskerSettingsField> UpdateFieldAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsFieldEdit input, string version, CancellationToken cancellationToken = default);

    Task DeleteFieldAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default);

    Task<TaskerSettingsEnum> CreateEnumAsync(
        string workspaceKey, Guid projectId, TaskerSettingsEnumEdit input, CancellationToken cancellationToken = default);

    Task<TaskerSettingsEnum> UpdateEnumAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsEnumEdit input, string version, CancellationToken cancellationToken = default);

    Task DeleteEnumAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default);

    Task<TaskerSettingsLinkType> CreateLinkTypeAsync(
        string workspaceKey, Guid projectId, TaskerSettingsLinkTypeEdit input, CancellationToken cancellationToken = default);

    Task<TaskerSettingsLinkType> UpdateLinkTypeAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsLinkTypeEdit input, string version, CancellationToken cancellationToken = default);

    Task DeleteLinkTypeAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default);
}

public interface ITaskerLiveSource
{
    IAsyncEnumerable<TaskerLiveEvent> WatchAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default);
}

/// <summary>Full-text search of the project's tasks (used by the command palette).</summary>
public interface ITaskerTaskSearchSource
{
    /// <returns>null when the connected client does not support task search.</returns>
    Task<IReadOnlyList<TaskerTaskSearchHit>?> SearchTasksAsync(
        string workspaceKey,
        Guid projectId,
        string query,
        int limit,
        CancellationToken cancellationToken = default);
}

public interface ITaskerProjectMembersSource
{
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
}

public interface ITaskerTaskListPager
{
    Task<TaskerTaskListData?> LoadMoreTasksAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Accepts the task list the view model assembled from targeted live patches. The next
    /// <see cref="LoadMoreTasksAsync"/> then continues after these tasks instead of refetching
    /// the first page (the live subscription invalidates the cached pages on every change).
    /// </summary>
    void SyncLoadedTaskList(string workspaceKey, Guid projectId, TaskerTaskListData taskList)
    {
    }
}

public interface ITaskerTaskListQuerySource
{
    Task<TaskerTaskListData?> QueryTaskListAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskListPage?> QueryTaskListPageAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int offset,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<TaskerTaskQueryAnalysis?> AnalyzeTaskQueryAsync(
        string workspaceKey,
        Guid projectId,
        string text,
        int? cursor = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Hierarchy rows (project.taskTree) for the task list's Tree view mode.</summary>
public interface ITaskerTaskTreeSource
{
    Task<TaskerTaskTreePage?> GetTaskTreeAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int offset,
        int limit,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Owns the local daemon connection. Every refresh re-reads daemon.json so a restarted daemon
/// (new port/token/pid) is picked up without restarting the Avalonia app.
/// </summary>
public sealed class TaskerWorkspaceConnection :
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
    private static readonly TimeSpan TaskListCacheTtl = TimeSpan.FromSeconds(10);
    private const int TaskListPageSize = 100;

    private readonly Func<TaskerDaemonInfo?> _infoProvider;
    private readonly Func<TaskerDaemonInfo, ITaskerDaemonClient> _clientFactory;
    private readonly TaskerLiveReconnectPolicy _liveReconnectPolicy;
    private readonly TaskerServerSession? _serverSession;
    private ITaskerDaemonClient? _client;
    private TaskerDaemonInfo? _clientInfo;
    private string? _taskListCacheKey;
    private TaskerTaskListData? _taskListCache;
    private DateTimeOffset _taskListFetchedAt;

    public TaskerWorkspaceConnection()
        : this(TaskerDaemonInfoReader.Read, TaskerDaemonClient.Create)
    {
    }

    public TaskerWorkspaceConnection(
        Func<TaskerDaemonInfo?> infoProvider,
        Func<TaskerDaemonInfo, ITaskerDaemonClient> clientFactory,
        TaskerLiveReconnectPolicy? liveReconnectPolicy = null)
    {
        _infoProvider = infoProvider;
        _clientFactory = clientFactory;
        _liveReconnectPolicy = liveReconnectPolicy ?? TaskerLiveReconnectPolicy.Default;
    }

    /// <summary>
    /// Server-backed source: the shared daemon client talks to the remote server through
    /// <see cref="TaskerServerSession"/> (bearer token, no /w/{key} prefix, own caches).
    /// </summary>
    public TaskerWorkspaceConnection(
        TaskerServerSession session,
        TaskerLiveReconnectPolicy? liveReconnectPolicy = null)
        : this(() => null, _ => throw new InvalidOperationException("Server sources do not use a local daemon"), liveReconnectPolicy)
    {
        _serverSession = session;
    }

    public async Task<TaskerWorkspaceSnapshot> RefreshAsync(
        string? preferredWorkspacePath,
        Guid? preferredProjectId,
        CancellationToken cancellationToken = default)
    {
        if (_serverSession is { } serverSession)
        {
            return await RefreshServerAsync(serverSession, preferredProjectId, cancellationToken).ConfigureAwait(false);
        }

        var info = _infoProvider();
        if (info is null)
        {
            await ResetClientAsync().ConfigureAwait(false);
            return TaskerWorkspaceSnapshot.Stopped();
        }

        if (_client is null || !Equals(_clientInfo, info))
        {
            await ResetClientAsync().ConfigureAwait(false);
            _clientInfo = info;
            _client = _clientFactory(info);
        }

        TaskerDaemonStatus? status;
        try
        {
            status = await _client.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            await ResetClientAsync().ConfigureAwait(false);
            return TaskerWorkspaceSnapshot.Stopped(exception.Message);
        }

        if (status is null)
        {
            await ResetClientAsync().ConfigureAwait(false);
            return TaskerWorkspaceSnapshot.Stopped();
        }

        var workspace = SelectWorkspace(status.Workspaces, preferredWorkspacePath);
        if (workspace is null)
        {
            return new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                status.Version,
                status.Build,
                null,
                null,
                null,
                null,
                [],
                null,
                null);
        }

        if (!string.Equals(workspace.State, "open", StringComparison.OrdinalIgnoreCase))
        {
            return new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                status.Version,
                status.Build,
                workspace.Key,
                workspace.Path,
                workspace.State,
                workspace.Error,
                [],
                null,
                null);
        }

        var key = workspace.Key;
        if (string.IsNullOrWhiteSpace(key))
        {
            return new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Error,
                status.Version,
                status.Build,
                null,
                workspace.Path,
                workspace.State,
                workspace.Error,
                [],
                null,
                "The daemon did not return a workspace key");
        }

        try
        {
            var projects = await _client.GetProjectsAsync(key, cancellationToken).ConfigureAwait(false);
            if (projects.Count == 0)
            {
                return new TaskerWorkspaceSnapshot(
                    TaskerDaemonState.Running,
                    status.Version,
                    status.Build,
                    key,
                    workspace.Path,
                    workspace.State,
                    workspace.Error,
                    projects,
                    null,
                    null);
            }

            var selected = projects.FirstOrDefault(project => project.Id == preferredProjectId) ?? projects[0];
            var details = await _client.GetProjectAsync(key, selected.Id, cancellationToken).ConfigureAwait(false);
            if (details is null)
            {
                return new TaskerWorkspaceSnapshot(
                    TaskerDaemonState.Error,
                    status.Version,
                    status.Build,
                    key,
                    workspace.Path,
                    workspace.State,
                    workspace.Error,
                    projects,
                    null,
                    "The project was not found in the workspace response");
            }

            var taskListKey = $"{key}:{selected.Id:N}";
            var now = DateTimeOffset.UtcNow;
            if (_taskListCache is null ||
                !string.Equals(_taskListCacheKey, taskListKey, StringComparison.Ordinal) ||
                now - _taskListFetchedAt >= TaskListCacheTtl)
            {
                _taskListCache = await _client.GetTaskListFirstPageAsync(
                    key, selected.Id, TaskListPageSize, cancellationToken).ConfigureAwait(false);
                _taskListCacheKey = taskListKey;
                _taskListFetchedAt = now;
            }

            return new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                status.Version,
                status.Build,
                key,
                workspace.Path,
                workspace.State,
                workspace.Error,
                projects,
                details,
                null,
                _taskListCache);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            return new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Error,
                status.Version,
                status.Build,
                key,
                workspace.Path,
                workspace.State,
                workspace.Error,
                [],
                null,
                exception.Message);
        }
    }

    private async Task<TaskerWorkspaceSnapshot> RefreshServerAsync(
        TaskerServerSession session,
        Guid? preferredProjectId,
        CancellationToken cancellationToken)
    {
        var workspaceKey = session.WorkspaceKey;
        if (!await session.EnsureSessionAsync(cancellationToken).ConfigureAwait(false))
        {
            _taskListCache = null;
            _taskListCacheKey = null;
            return CreateServerGateSnapshot(session, GateForSession(session));
        }

        var client = EnsureClient();
        if (client is null)
        {
            return CreateServerGateSnapshot(session, TaskerServerGate.Unavailable);
        }

        try
        {
            var projects = await client.GetProjectsAsync(workspaceKey, cancellationToken).ConfigureAwait(false);
            if (projects.Count == 0)
            {
                session.MarkReady();
                return new TaskerWorkspaceSnapshot(
                    TaskerDaemonState.Running,
                    null,
                    null,
                    workspaceKey,
                    workspaceKey,
                    "open",
                    null,
                    projects,
                    null,
                    null);
            }

            var selected = projects.FirstOrDefault(project => project.Id == preferredProjectId) ?? projects[0];
            var details = await client.GetProjectAsync(workspaceKey, selected.Id, cancellationToken).ConfigureAwait(false);
            if (details is null)
            {
                return new TaskerWorkspaceSnapshot(
                    TaskerDaemonState.Error,
                    null,
                    null,
                    workspaceKey,
                    workspaceKey,
                    "open",
                    null,
                    projects,
                    null,
                    "The project was not found on the server");
            }

            var taskListKey = $"{workspaceKey}:{selected.Id:N}";
            var now = DateTimeOffset.UtcNow;
            if (_taskListCache is null ||
                !string.Equals(_taskListCacheKey, taskListKey, StringComparison.Ordinal) ||
                now - _taskListFetchedAt >= TaskListCacheTtl)
            {
                _taskListCache = await client.GetTaskListFirstPageAsync(
                    workspaceKey, selected.Id, TaskListPageSize, cancellationToken).ConfigureAwait(false);
                _taskListCacheKey = taskListKey;
                _taskListFetchedAt = now;
            }

            session.MarkReady();
            return new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                null,
                null,
                workspaceKey,
                workspaceKey,
                "open",
                null,
                projects,
                details,
                null,
                _taskListCache);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskerApiException exception) when (exception.StatusCode == 401)
        {
            session.MarkExpired();
            _taskListCache = null;
            _taskListCacheKey = null;
            return CreateServerGateSnapshot(session, TaskerServerGate.SessionExpired);
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            session.MarkOffline();
            return CreateServerGateSnapshot(session, TaskerServerGate.Unavailable, exception.Message);
        }
    }

    private static TaskerServerGate GateForSession(TaskerServerSession session)
    {
        return session.State switch
        {
            ServerSessionState.SignedOut => TaskerServerGate.LoginRequired,
            ServerSessionState.Expired => TaskerServerGate.SessionExpired,
            ServerSessionState.Offline => TaskerServerGate.Unavailable,
            _ => TaskerServerGate.LoginRequired,
        };
    }

    private static TaskerWorkspaceSnapshot CreateServerGateSnapshot(
        TaskerServerSession session,
        TaskerServerGate gate,
        string? error = null)
    {
        return new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            null,
            null,
            session.WorkspaceKey,
            session.WorkspaceKey,
            "gate",
            null,
            [],
            null,
            error,
            null,
            gate);
    }

    public async Task<TaskerProjectMetadata?> GetProjectMetadataAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        if (client is null)
        {
            return null;
        }

        var projects = await client.GetProjectsAsync(workspaceKey, cancellationToken).ConfigureAwait(false);
        var details = await client.GetProjectAsync(workspaceKey, projectId, cancellationToken).ConfigureAwait(false);
        return details is null ? null : new TaskerProjectMetadata(projects, details);
    }

    public async ValueTask DisposeAsync()
    {
        await ResetClientAsync().ConfigureAwait(false);
    }

    public async Task<TaskerTaskDetails?> GetTaskAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        if (client is null)
        {
            return null;
        }

        return await client.GetTaskAsync(workspaceKey, projectId, taskId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerTaskDetails> CreateTaskAsync(
        string workspaceKey,
        Guid projectId,
        TaskerCreateTaskRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        var details = await client.CreateTaskAsync(workspaceKey, projectId, request, cancellationToken)
            .ConfigureAwait(false);
        _taskListCache = null;
        _taskListCacheKey = null;
        return details;
    }

    public async Task<TaskerBoardData?> GetBoardAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        return client is null
            ? null
            : await client.GetBoardAsync(workspaceKey, projectId, boardId, cancellationToken)
                .ConfigureAwait(false);
    }

    public async Task<TaskerBoardData?> GetBoardPageAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        int columnLimit,
        string? query,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        return client is null
            ? null
            : await client.GetBoardPageAsync(workspaceKey, projectId, boardId, columnLimit, query, cancellationToken)
                .ConfigureAwait(false);
    }

    public async Task<TaskerBoardData?> GetBoardInfoAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        return client is null
            ? null
            : await client.GetBoardInfoAsync(workspaceKey, projectId, boardId, cancellationToken)
                .ConfigureAwait(false);
    }

    public async Task<TaskerBoardColumnPage> GetBoardColumnTasksAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        Guid columnId,
        string? query,
        int offset,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.GetBoardColumnTasksAsync(
            workspaceKey,
            projectId,
            boardId,
            columnId,
            query,
            offset,
            limit,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> GetProjectTaskCountAsync(
        string workspaceKey,
        Guid projectId,
        IReadOnlyList<Guid> typeIds,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        return client is null
            ? 0
            : await client.GetProjectTaskCountAsync(workspaceKey, projectId, typeIds, cancellationToken)
                .ConfigureAwait(false);
    }

    public async Task<TaskerBoardColumnPage> GetProjectTasksByTypesAsync(
        string workspaceKey,
        Guid projectId,
        IReadOnlyList<Guid> typeIds,
        int offset,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.GetProjectTasksByTypesAsync(
            workspaceKey,
            projectId,
            typeIds,
            offset,
            limit,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerBoardSummary> CreateBoardAsync(
        string workspaceKey,
        Guid projectId,
        TaskerBoardDraft draft,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.CreateBoardAsync(workspaceKey, projectId, draft, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerBoardSummary> UpdateBoardAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        TaskerBoardDraft draft,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.UpdateBoardAsync(workspaceKey, projectId, boardId, draft, version, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task DeleteBoardAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        await client.DeleteBoardAsync(workspaceKey, projectId, boardId, version, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerBoardMoveResult> MoveTaskToBoardColumnAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        Guid columnId,
        Guid taskId,
        string? version,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        var moved = await client.MoveTaskToBoardColumnAsync(
            workspaceKey,
            projectId,
            boardId,
            columnId,
            taskId,
            version,
            cancellationToken).ConfigureAwait(false);
        _taskListCache = null;
        _taskListCacheKey = null;
        return moved;
    }

    public async Task<TaskerProjectSettings?> GetProjectSettingsAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        return client is null
            ? null
            : await client.GetProjectSettingsAsync(workspaceKey, projectId, cancellationToken)
                .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TaskerAdminUser>> GetProjectMembersAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.GetProjectMembersAsync(workspaceKey, projectId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TaskerAdminUser>> GetProjectMemberCandidatesAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.GetProjectMemberCandidatesAsync(workspaceKey, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerAdminUser> AddProjectMemberAsync(
        string workspaceKey,
        Guid projectId,
        Guid userId,
        TaskerUserRights? rights,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.AddProjectMemberAsync(
            workspaceKey,
            projectId,
            userId,
            rights,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerAdminUser> UpdateProjectMemberAsync(
        string workspaceKey,
        Guid projectId,
        Guid userId,
        TaskerUserRights rights,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.UpdateProjectMemberAsync(
            workspaceKey,
            projectId,
            userId,
            rights,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveProjectMemberAsync(
        string workspaceKey,
        Guid projectId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        await client.RemoveProjectMemberAsync(workspaceKey, projectId, userId, cancellationToken).ConfigureAwait(false);
    }

    public Task<TaskerSettingsStatus> CreateStatusAsync(
        string workspaceKey, Guid projectId, TaskerSettingsStatusEdit input, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.CreateStatusAsync(workspaceKey, projectId, input, cancellationToken));

    public Task<TaskerSettingsStatus> UpdateStatusAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsStatusEdit input, string version, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.UpdateStatusAsync(workspaceKey, projectId, id, input, version, cancellationToken));

    public Task DeleteStatusAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        RunSettingsDeleteAsync(client => client.DeleteStatusAsync(workspaceKey, projectId, id, version, cancellationToken));

    public Task<TaskerSettingsStatusSet> CreateStatusSetAsync(
        string workspaceKey, Guid projectId, TaskerSettingsStatusSetEdit input, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.CreateStatusSetAsync(workspaceKey, projectId, input, cancellationToken));

    public Task<TaskerSettingsStatusSet> UpdateStatusSetAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsStatusSetEdit input, string version, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.UpdateStatusSetAsync(workspaceKey, projectId, id, input, version, cancellationToken));

    public Task DeleteStatusSetAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        RunSettingsDeleteAsync(client => client.DeleteStatusSetAsync(workspaceKey, projectId, id, version, cancellationToken));

    public Task<TaskerSettingsTaskType> CreateTaskTypeAsync(
        string workspaceKey, Guid projectId, TaskerSettingsTaskTypeEdit input, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.CreateTaskTypeAsync(workspaceKey, projectId, input, cancellationToken));

    public Task<TaskerSettingsTaskType> UpdateTaskTypeAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsTaskTypeEdit input, string version, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.UpdateTaskTypeAsync(workspaceKey, projectId, id, input, version, cancellationToken));

    public Task DeleteTaskTypeAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        RunSettingsDeleteAsync(client => client.DeleteTaskTypeAsync(workspaceKey, projectId, id, version, cancellationToken));

    public Task<TaskerSettingsSeries> CreateSeriesAsync(
        string workspaceKey, Guid projectId, TaskerSettingsSeriesEdit input, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.CreateSeriesAsync(workspaceKey, projectId, input, cancellationToken));

    public Task<TaskerSettingsSeries> UpdateSeriesAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsSeriesEdit input, string version, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.UpdateSeriesAsync(workspaceKey, projectId, id, input, version, cancellationToken));

    public Task DeleteSeriesAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        RunSettingsDeleteAsync(client => client.DeleteSeriesAsync(workspaceKey, projectId, id, version, cancellationToken));

    public Task<TaskerSettingsField> CreateFieldAsync(
        string workspaceKey, Guid projectId, TaskerSettingsFieldEdit input, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.CreateFieldAsync(workspaceKey, projectId, input, cancellationToken));

    public Task<TaskerSettingsField> UpdateFieldAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsFieldEdit input, string version, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.UpdateFieldAsync(workspaceKey, projectId, id, input, version, cancellationToken));

    public Task DeleteFieldAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        RunSettingsDeleteAsync(client => client.DeleteFieldAsync(workspaceKey, projectId, id, version, cancellationToken));

    public Task<TaskerSettingsEnum> CreateEnumAsync(
        string workspaceKey, Guid projectId, TaskerSettingsEnumEdit input, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.CreateEnumAsync(workspaceKey, projectId, input, cancellationToken));

    public Task<TaskerSettingsEnum> UpdateEnumAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsEnumEdit input, string version, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.UpdateEnumAsync(workspaceKey, projectId, id, input, version, cancellationToken));

    public Task DeleteEnumAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        RunSettingsDeleteAsync(client => client.DeleteEnumAsync(workspaceKey, projectId, id, version, cancellationToken));

    public Task<TaskerSettingsLinkType> CreateLinkTypeAsync(
        string workspaceKey, Guid projectId, TaskerSettingsLinkTypeEdit input, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.CreateLinkTypeAsync(workspaceKey, projectId, input, cancellationToken));

    public Task<TaskerSettingsLinkType> UpdateLinkTypeAsync(
        string workspaceKey, Guid projectId, Guid id, TaskerSettingsLinkTypeEdit input, string version, CancellationToken cancellationToken = default) =>
        RunSettingsMutationAsync(client => client.UpdateLinkTypeAsync(workspaceKey, projectId, id, input, version, cancellationToken));

    public Task DeleteLinkTypeAsync(
        string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
        RunSettingsDeleteAsync(client => client.DeleteLinkTypeAsync(workspaceKey, projectId, id, version, cancellationToken));

    private async Task<T> RunSettingsMutationAsync<T>(Func<ITaskerDaemonClient, Task<T>> mutation)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        var result = await mutation(client).ConfigureAwait(false);
        _taskListCache = null;
        _taskListCacheKey = null;
        return result;
    }

    private async Task RunSettingsDeleteAsync(Func<ITaskerDaemonClient, Task> mutation)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        await mutation(client).ConfigureAwait(false);
        _taskListCache = null;
        _taskListCacheKey = null;
    }

    public async Task<TaskerAdminData?> GetAdminDataAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        return client is null
            ? null
            : await client.GetAdminDataAsync(workspaceKey, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerAdminUser?> GetMeAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        return client is null
            ? null
            : await client.GetMeAsync(workspaceKey, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerAdminUser> CreateAgentAsync(
        string workspaceKey,
        string username,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.CreateAgentAsync(workspaceKey, username, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerAdminUser> UpdateAgentAsync(
        string workspaceKey,
        Guid agentId,
        string? username,
        TaskerUserRights? rights,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.UpdateAgentAsync(workspaceKey, agentId, username, rights, version, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task DeleteAgentAsync(
        string workspaceKey,
        Guid agentId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        await client.DeleteAgentAsync(workspaceKey, agentId, version, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerIssuedAgentToken> CreateAgentTokenAsync(
        string workspaceKey,
        Guid agentId,
        string name,
        DateTimeOffset? expiresAt,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.CreateAgentTokenAsync(workspaceKey, agentId, name, expiresAt, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task RevokeAgentTokenAsync(
        string workspaceKey,
        Guid agentId,
        Guid tokenId,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        await client.RevokeAgentTokenAsync(workspaceKey, agentId, tokenId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerAdminUser> UpdateUserAsync(
        string workspaceKey,
        Guid userId,
        string? username,
        string? email,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.UpdateUserAsync(workspaceKey, userId, username, email, version, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task ChangeUserPasswordAsync(
        string workspaceKey,
        Guid userId,
        string? currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        await client.ChangeUserPasswordAsync(workspaceKey, userId, currentPassword, newPassword, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<TaskerTaskDetails> UpdateTaskStatusAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid statusId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = _client ?? throw new TaskerApiException("The daemon connection is not ready");
        var details = await client.UpdateTaskStatusAsync(
            workspaceKey,
            projectId,
            taskId,
            statusId,
            version,
            cancellationToken).ConfigureAwait(false);
        _taskListCache = null;
        _taskListCacheKey = null;
        return details;
    }

    public async Task<TaskerTaskDetails> UpdateTaskContentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string title,
        string description,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = _client ?? throw new TaskerApiException("The daemon connection is not ready");
        var details = await client.UpdateTaskContentAsync(
            workspaceKey,
            projectId,
            taskId,
            title,
            description,
            version,
            cancellationToken).ConfigureAwait(false);
        _taskListCache = null;
        _taskListCacheKey = null;
        return details;
    }

    public async Task<TaskerTaskDetails> UpdateTaskFieldsAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        IReadOnlyList<TaskerTaskFieldChange> changes,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        var details = await client.UpdateTaskFieldsAsync(
            workspaceKey,
            projectId,
            taskId,
            changes,
            version,
            cancellationToken).ConfigureAwait(false);
        _taskListCache = null;
        _taskListCacheKey = null;
        return details;
    }

    public async Task<TaskerTaskDetails> UpdateTaskFieldChangesAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        TaskerTaskFieldChanges changes,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        var details = await client.UpdateTaskFieldChangesAsync(
            workspaceKey,
            projectId,
            taskId,
            changes,
            version,
            cancellationToken).ConfigureAwait(false);
        _taskListCache = null;
        _taskListCacheKey = null;
        return details;
    }

    public async Task<TaskerTaskDetails> UpdateTaskTypeAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid typeId,
        Guid? statusId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        var details = await client.UpdateTaskTypeAsync(
            workspaceKey,
            projectId,
            taskId,
            typeId,
            statusId,
            version,
            cancellationToken).ConfigureAwait(false);
        _taskListCache = null;
        _taskListCacheKey = null;
        return details;
    }

    public async Task DeleteTaskAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        await client.DeleteTaskAsync(workspaceKey, projectId, taskId, version, cancellationToken)
            .ConfigureAwait(false);
        _taskListCache = null;
        _taskListCacheKey = null;
    }

    public async Task<TaskerTaskVocabulary?> GetTaskVocabularyAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        return client is null
            ? null
            : await client.GetTaskVocabularyAsync(workspaceKey, projectId, cancellationToken)
                .ConfigureAwait(false);
    }

    public async Task<TaskerTaskSummary?> ResolveTaskReferenceAsync(
        string workspaceKey,
        Guid projectId,
        string reference,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        return client is null
            ? null
            : await client.ResolveTaskReferenceAsync(workspaceKey, projectId, reference, cancellationToken)
                .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TaskerTaskSearchHit>?> SearchTasksAsync(
        string workspaceKey,
        Guid projectId,
        string query,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        if (client is null)
        {
            return null;
        }

        return await client.SearchTasksAsync(workspaceKey, projectId, query, limit, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TaskerTaskComment>?> GetTaskCommentsAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        return client is null
            ? null
            : await client.GetTaskCommentsAsync(workspaceKey, projectId, taskId, cancellationToken)
                .ConfigureAwait(false);
    }

    public async Task<TaskerTaskComment> AddTaskCommentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string body,
        Guid? parentId = null,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.AddTaskCommentAsync(workspaceKey, projectId, taskId, body, parentId, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<TaskerTaskComment> UpdateTaskCommentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid commentId,
        string body,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        return await client.UpdateTaskCommentAsync(
            workspaceKey,
            projectId,
            taskId,
            commentId,
            body,
            version,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteTaskCommentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid commentId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
        await client.DeleteTaskCommentAsync(workspaceKey, projectId, taskId, commentId, version, cancellationToken)
            .ConfigureAwait(false);
    }

    public async IAsyncEnumerable<TaskerLiveEvent> WatchAsync(
        string workspaceKey,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var liveEvent in TaskerLiveUpdateStream.WatchAsync(
            token =>
            {
                var client = EnsureClient() ?? throw new TaskerApiException("The daemon connection is not ready");
                return client.WatchWorkspaceChangesAsync(workspaceKey, token);
            },
            _liveReconnectPolicy,
            cancellationToken).ConfigureAwait(false))
        {
            if (liveEvent.Kind == TaskerLiveEventKind.Connected && liveEvent.Reconnected)
            {
                _taskListCache = null;
                _taskListCacheKey = null;
            }

            if (liveEvent.Kind == TaskerLiveEventKind.Change &&
                liveEvent.Change is { } change &&
                !string.Equals(change.Entity, "lock", StringComparison.OrdinalIgnoreCase))
            {
                var sameProject = change.ProjectId is not Guid changedProjectId ||
                    string.Equals(
                        _taskListCacheKey,
                        $"{workspaceKey}:{changedProjectId:N}",
                        StringComparison.Ordinal);
                if (sameProject)
                {
                    _taskListCache = null;
                    _taskListCacheKey = null;
                }
            }

            yield return liveEvent;
        }
    }

    public async Task<TaskerTaskListData?> QueryTaskListAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        if (client is null)
        {
            return null;
        }

        return await client.QueryTaskListFirstPageAsync(
            workspaceKey,
            projectId,
            query,
            Math.Clamp(limit, 1, 200),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerTaskListPage?> QueryTaskListPageAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int offset,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        if (client is null)
        {
            return null;
        }

        return await client.QueryTaskListPageAsync(
            workspaceKey,
            projectId,
            query,
            Math.Max(0, offset),
            Math.Clamp(limit, 1, 200),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerTaskQueryAnalysis?> AnalyzeTaskQueryAsync(
        string workspaceKey,
        Guid projectId,
        string text,
        int? cursor = null,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        return client is null
            ? null
            : await client.AnalyzeTaskQueryAsync(
                workspaceKey,
                projectId,
                text,
                cursor,
                cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerTaskTreePage?> GetTaskTreeAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int offset,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        if (client is null)
        {
            return null;
        }

        return await client.GetTaskTreeAsync(
            workspaceKey,
            projectId,
            query,
            Math.Max(0, offset),
            Math.Clamp(limit, 1, 1000),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerTaskListData?> LoadMoreTasksAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var client = EnsureClient();
        if (client is null)
        {
            return null;
        }

        var taskListKey = $"{workspaceKey}:{projectId:N}";
        if (_taskListCache is null || !string.Equals(_taskListCacheKey, taskListKey, StringComparison.Ordinal))
        {
            _taskListCache = await client.GetTaskListFirstPageAsync(
                workspaceKey, projectId, TaskListPageSize, cancellationToken).ConfigureAwait(false);
            _taskListCacheKey = taskListKey;
            _taskListFetchedAt = DateTimeOffset.UtcNow;
            return _taskListCache;
        }

        var current = _taskListCache;
        if (!current.HasMoreTasks)
        {
            return current;
        }

        var page = await client.GetTaskListPageAsync(
            workspaceKey,
            projectId,
            current.Tasks.Count,
            TaskListPageSize,
            cancellationToken).ConfigureAwait(false);
        var known = current.Tasks.Select(task => task.Id).ToHashSet();
        var merged = current.Tasks.Concat(page.Tasks.Where(task => known.Add(task.Id))).ToArray();
        _taskListCache = current with
        {
            Tasks = merged,
            TotalCount = Math.Max(current.TotalTasks, page.TotalCount),
        };
        _taskListFetchedAt = DateTimeOffset.UtcNow;
        return _taskListCache;
    }

    public void SyncLoadedTaskList(string workspaceKey, Guid projectId, TaskerTaskListData taskList)
    {
        _taskListCache = taskList;
        _taskListCacheKey = $"{workspaceKey}:{projectId:N}";
        _taskListFetchedAt = DateTimeOffset.UtcNow;
    }

    private ITaskerDaemonClient? EnsureClient()
    {
        var client = _client;
        if (client is not null)
        {
            return client;
        }

        if (_serverSession is { } serverSession)
        {
            _client = serverSession.CreateClient();
            return _client;
        }

        if (_infoProvider() is not { } info)
        {
            return null;
        }

        _clientInfo = info;
        _client = _clientFactory(info);
        return _client;
    }

    private async ValueTask ResetClientAsync()
    {
        var client = _client;
        _client = null;
        _clientInfo = null;
        _taskListCache = null;
        _taskListCacheKey = null;
        if (client is not null)
        {
            await client.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static TaskerDaemonWorkspace? SelectWorkspace(
        IReadOnlyList<TaskerDaemonWorkspace> workspaces,
        string? preferredPath)
    {
        if (workspaces.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(preferredPath))
        {
            var normalized = NormalizePath(preferredPath);
            if (normalized is not null)
            {
                var comparison = OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;
                var match = workspaces.FirstOrDefault(
                    workspace => string.Equals(NormalizePath(workspace.Path), normalized, comparison));
                if (match is not null)
                {
                    return match;
                }
            }
        }

        return workspaces.FirstOrDefault(
                   workspace => string.Equals(workspace.State, "open", StringComparison.OrdinalIgnoreCase)) ??
               workspaces[0];
    }

    private static string? NormalizePath(string path)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static bool IsConnectionFailure(Exception exception)
    {
        return exception is HttpRequestException
            or TaskerApiException
            or JsonException
            or IOException
            or SocketException
            or TaskCanceledException;
    }
}
