using Tasker.Desktop.Services;

namespace Tasker.Desktop.Tests;

internal sealed class TaskListQueryTestSource : ITaskerTaskListQuerySource, ITaskerTaskDetailSource
{
    public Func<string, Guid, string, int?, CancellationToken, Task<TaskerTaskQueryAnalysis?>> OnAnalyze { get; set; } =
        (_, _, _, _, _) => Task.FromResult<TaskerTaskQueryAnalysis?>(
            new TaskerTaskQueryAnalysis(true, false, [], []));

    public Func<string, Guid, TaskerTaskListQuery, int, CancellationToken, Task<TaskerTaskListData?>> OnFirstPage
    {
        get;
        set;
    } = (_, _, _, _, _) => Task.FromResult<TaskerTaskListData?>(null);

    public Func<string, Guid, TaskerTaskListQuery, int, int, CancellationToken, Task<TaskerTaskListPage?>> OnPage
    {
        get;
        set;
    } = (_, _, _, _, _, _) => Task.FromResult<TaskerTaskListPage?>(null);

    public TaskerTaskVocabulary? Vocabulary { get; set; } = TaskerTaskVocabulary.Empty;

    public Func<string, Guid, Guid, CancellationToken, Task<TaskerTaskDetails?>>? OnGetTask { get; set; }

    public List<Guid> TaskDetailIds { get; } = [];

    public List<(string WorkspaceKey, Guid ProjectId, TaskerTaskListQuery Query, int Limit)> FirstPageRequests { get; } = [];

    public List<(string WorkspaceKey, Guid ProjectId, TaskerTaskListQuery Query, int Offset, int Limit)>
        PageRequests { get; } = [];

    public List<(string WorkspaceKey, Guid ProjectId, string Text, int? Cursor)> AnalyzeRequests { get; } = [];

    public Task<TaskerTaskListData?> QueryTaskListAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        FirstPageRequests.Add((workspaceKey, projectId, query, limit));
        return OnFirstPage(workspaceKey, projectId, query, limit, cancellationToken);
    }

    public Task<TaskerTaskListPage?> QueryTaskListPageAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int offset,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        PageRequests.Add((workspaceKey, projectId, query, offset, limit));
        return OnPage(workspaceKey, projectId, query, offset, limit, cancellationToken);
    }

    public Task<TaskerTaskQueryAnalysis?> AnalyzeTaskQueryAsync(
        string workspaceKey,
        Guid projectId,
        string text,
        int? cursor = null,
        CancellationToken cancellationToken = default)
    {
        AnalyzeRequests.Add((workspaceKey, projectId, text, cursor));
        return OnAnalyze(workspaceKey, projectId, text, cursor, cancellationToken);
    }

    public Task<TaskerTaskVocabulary?> GetTaskVocabularyAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Vocabulary);

    public Task<TaskerTaskDetails?> GetTaskAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken = default)
    {
        TaskDetailIds.Add(taskId);
        return OnGetTask is { } handler
            ? handler(workspaceKey, projectId, taskId, cancellationToken)
            : Task.FromResult<TaskerTaskDetails?>(null);
    }

    public Task<TaskerTaskDetails> CreateTaskAsync(
        string workspaceKey,
        Guid projectId,
        TaskerCreateTaskRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<TaskerTaskDetails> UpdateTaskStatusAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid statusId,
        string version,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<TaskerTaskDetails> UpdateTaskContentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string title,
        string description,
        string version,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<TaskerTaskDetails> UpdateTaskFieldsAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        IReadOnlyList<TaskerTaskFieldChange> changes,
        string version,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<TaskerTaskDetails> UpdateTaskFieldChangesAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        TaskerTaskFieldChanges changes,
        string version,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<TaskerTaskDetails> UpdateTaskTypeAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid typeId,
        Guid? statusId,
        string version,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task DeleteTaskAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string version,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<TaskerTaskSummary?> ResolveTaskReferenceAsync(
        string workspaceKey,
        Guid projectId,
        string reference,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<TaskerTaskComment>?> GetTaskCommentsAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<TaskerTaskComment> AddTaskCommentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string body,
        Guid? parentId = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<TaskerTaskComment> UpdateTaskCommentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid commentId,
        string body,
        string version,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task DeleteTaskCommentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid commentId,
        string version,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}
