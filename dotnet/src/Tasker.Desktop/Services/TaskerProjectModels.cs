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

public sealed record TaskerBoardDropStatus(Guid StatusSetId, Guid StatusId);

public sealed record TaskerBoardColumnData(
    Guid Id,
    string Name,
    IReadOnlyList<Guid> StatusIds,
    string? Query,
    IReadOnlyList<TaskerTaskSummary> Tasks,
    IReadOnlyList<TaskerBoardDropStatus>? DropStatuses = null,
    int TotalCount = 0);

public sealed record TaskerBoardData(
    Guid Id,
    Guid ProjectId,
    string Name,
    IReadOnlyList<Guid> StatusSetIds,
    IReadOnlyList<TaskerBoardColumnData> Columns,
    string Version = "");

/// <summary>One page of column tasks plus the total number of cards in the column.</summary>
public sealed record TaskerBoardColumnPage(
    IReadOnlyList<TaskerTaskSummary> Tasks,
    int TotalCount,
    int Offset,
    int Limit);

/// <summary>A column as the board editor sends it to POST/PATCH boards.</summary>
public sealed record TaskerBoardColumnDraft(
    Guid? Id,
    string Name,
    IReadOnlyList<Guid> StatusIds,
    IReadOnlyDictionary<Guid, Guid> DropStatuses,
    string? Query);

public sealed record TaskerBoardDraft(
    string Name,
    IReadOnlyList<Guid> StatusSetIds,
    IReadOnlyList<TaskerBoardColumnDraft> Columns);

public sealed record TaskerBoardMoveResult(
    Guid TaskId,
    Guid StatusId,
    string Version,
    Guid TypeId);

public sealed record TaskerProjectDetails(
    Guid Id,
    string Name,
    string? Version,
    TaskerProjectStats Stats,
    IReadOnlyList<TaskerBoardSummary> Boards);

/// <summary>Project list and the selected project's details, without the task list.</summary>
public sealed record TaskerProjectMetadata(
    IReadOnlyList<TaskerProjectSummary> Projects,
    TaskerProjectDetails Details);

public sealed record TaskerStatusSummary(Guid Id, string Name, string Color, string Icon);

public sealed record TaskerStatusSetSummary(Guid Id, string Name, IReadOnlyList<Guid> StatusIds);

public sealed record TaskerSeriesSummary(Guid Id, string Name, string Prefix);

public sealed record TaskerSeriesNumber(Guid SeriesId, int Number);

public sealed record TaskerTaskFieldSummary(Guid FieldId, IReadOnlyList<string> Values);

public sealed record TaskerTaskSummary(
    Guid Id,
    string Title,
    Guid StatusId,
    Guid TypeId,
    IReadOnlyList<TaskerSeriesNumber> SeriesNumbers,
    DateTimeOffset UpdatedAt,
    string? Description = null,
    IReadOnlyList<TaskerTaskFieldSummary>? Fields = null,
    string? Version = null,
    DateTimeOffset? CreatedAt = null);

public sealed record TaskerTaskListData(
    IReadOnlyList<TaskerStatusSummary> Statuses,
    IReadOnlyList<TaskerStatusSetSummary> StatusSets,
    IReadOnlyList<TaskerSeriesSummary> Series,
    IReadOnlyList<TaskerTaskSummary> Tasks,
    int? TotalCount = null)
{
    public int TotalTasks => TotalCount ?? Tasks.Count;

    public bool HasMoreTasks => Tasks.Count < TotalTasks;
}

public sealed record TaskerTaskListPage(
    IReadOnlyList<TaskerTaskSummary> Tasks,
    int TotalCount,
    int Offset,
    int Limit);

    public sealed record TaskerTaskListQuery(
        string? Search = null,
        IReadOnlyList<Guid>? StatusIds = null,
        IReadOnlyList<Guid>? TypeIds = null,
        IReadOnlyList<Guid>? SeriesIds = null,
        IReadOnlyList<string>? FieldFilters = null,
        string? Sort = null,
        string? Query = null);

    /// <summary>One row of <c>project.taskTree</c>: a task with its visible depth in the hierarchy.</summary>
    public sealed record TaskerTaskTreeItem(
        TaskerTaskSummary Task,
        int Depth,
        bool Repeated,
        int TreeChildCount,
        IReadOnlyList<Guid> ParentIds);

    public sealed record TaskerTaskTreePage(
        IReadOnlyList<TaskerTaskTreeItem> Items,
        int TotalCount,
        int TopLevelCount,
        int Offset,
        int Limit);

public sealed record TaskerTaskQueryParam(string Name, string Value);

public sealed record TaskerTaskQueryError(
    string Code,
    string Message,
    IReadOnlyList<TaskerTaskQueryParam> Params,
    int Start,
    int End);

public sealed record TaskerTaskQuerySuggestion(
    string Kind,
    string Label,
    string Insert,
    int Start,
    int End,
    int Caret,
    string? Detail);

public sealed record TaskerTaskQueryAnalysis(
    bool Valid,
    bool HasSort,
    IReadOnlyList<TaskerTaskQueryError> Errors,
    IReadOnlyList<TaskerTaskQuerySuggestion> Suggestions);

public sealed record TaskerChangeAuthor(string Key, string Name);

public sealed record TaskerWorkspaceChange(
    string Entity,
    Guid? ProjectId,
    Guid? Id,
    TaskerChangeAuthor? Author);

public enum TaskerLiveEventKind
{
    Connected,
    Disconnected,
    Change,
}

public sealed record TaskerLiveEvent(
    TaskerLiveEventKind Kind,
    TaskerWorkspaceChange? Change = null,
    bool Reconnected = false)
{
    public static TaskerLiveEvent Connected(bool reconnected = false) =>
        new(TaskerLiveEventKind.Connected, null, reconnected);

    public static TaskerLiveEvent Disconnected() => new(TaskerLiveEventKind.Disconnected);

    public static TaskerLiveEvent ForChange(TaskerWorkspaceChange change) =>
        new(TaskerLiveEventKind.Change, change);
}

public sealed record TaskerTaskFieldView(
    Guid FieldId,
    string Name,
    string Type,
    bool Multiple,
    bool Required,
    string Source,
    string[] Values,
    string[] Texts,
    Guid? EnumId = null);

public sealed record TaskerLinkedTask(
    Guid Id,
    string Title,
    Guid StatusId,
    IReadOnlyList<TaskerSeriesNumber> SeriesNumbers);

public sealed record TaskerTaskLinkView(
    Guid TypeId,
    string TypeName,
    string Direction,
    string Name,
    TaskerLinkedTask Task);

public sealed record TaskerTaskDetails(
    Guid Id,
    Guid ProjectId,
    string Title,
    string? Description,
    Guid TypeId,
    Guid StatusId,
    IReadOnlyList<TaskerSeriesNumber> SeriesNumbers,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string Version,
    IReadOnlyList<TaskerTaskFieldView> FieldViews,
    IReadOnlyList<TaskerTaskLinkView> LinkViews);

public sealed record TaskerTaskFieldChange(Guid FieldId, IReadOnlyList<string> Values);

public sealed record TaskerNewOwnField(
    string Name,
    string Type,
    IReadOnlyList<string>? Values = null,
    bool Required = false,
    bool Multiple = false,
    Guid? EnumId = null);

public sealed record TaskerTaskFieldChanges(
    IReadOnlyList<TaskerTaskFieldChange>? Values = null,
    IReadOnlyList<Guid>? AddFields = null,
    IReadOnlyList<TaskerNewOwnField>? NewOwnFields = null,
    IReadOnlyList<Guid>? RemoveFields = null);

public sealed record TaskerTaskTypeField(Guid FieldId, bool Required);

public sealed record TaskerTaskTypeSummary(
    Guid Id,
    string Name,
    Guid StatusSetId,
    IReadOnlyList<Guid> FieldIds,
    IReadOnlyList<TaskerTaskTypeField>? Fields = null)
{
    public bool IsFieldRequired(Guid fieldId)
    {
        return Fields?.Any(field => field.FieldId == fieldId && field.Required) == true;
    }
}

public sealed record TaskerCreateTaskRequest(
    string Title,
    string? Description,
    Guid TypeId,
    Guid? StatusId = null,
    IReadOnlyList<Guid>? SeriesIds = null,
    IReadOnlyList<TaskerTaskFieldChange>? Fields = null,
    IReadOnlyList<TaskerNewTaskLink>? Links = null);

public sealed record TaskerNewTaskLink(
    Guid TypeId,
    Guid TaskId,
    bool Outward);

public sealed record TaskerLinkTypeSummary(
    Guid Id,
    string Name,
    string OutwardName,
    string InwardName,
    bool AllowCycles,
    bool Hierarchical,
    bool IsSymmetric);

public sealed record TaskerFieldDefinition(
    Guid Id,
    string Name,
    string Type,
    bool Multiple,
    Guid? EnumId);

public sealed record TaskerFieldEnumValue(Guid Id, string Name);

public sealed record TaskerFieldEnum(
    Guid Id,
    string Name,
    IReadOnlyList<TaskerFieldEnumValue> Values);

public sealed record TaskerTaskVocabulary(
    IReadOnlyList<TaskerTaskTypeSummary> TaskTypes,
    IReadOnlyList<TaskerFieldDefinition> Fields,
    IReadOnlyList<TaskerFieldEnum> Enums,
    IReadOnlyList<TaskerLinkTypeSummary>? LinkTypes = null,
    IReadOnlyList<TaskerOwnField>? OwnFields = null)
{
    public static TaskerTaskVocabulary Empty { get; } = new([], [], [], []);

    public IReadOnlyList<TaskerLinkTypeSummary> AllLinkTypes => LinkTypes ?? [];

    public IReadOnlyList<TaskerOwnField> AllOwnFields => OwnFields ?? [];
}

public sealed record TaskerOwnField(string Name, string Type, bool Required, bool Multiple, Guid? EnumId);

public sealed record TaskerSettingsProject(Guid Id, string Name, DateTimeOffset CreatedAt, string Version);

public sealed record TaskerSettingsStatus(
    Guid Id,
    string Name,
    string Color,
    string Description,
    string Icon,
    string Version);

public sealed record TaskerSettingsStatusSet(
    Guid Id,
    string Name,
    IReadOnlyList<Guid> StatusIds,
    string Version);

public sealed record TaskerSettingsTaskType(
    Guid Id,
    string Name,
    string Description,
    Guid StatusSetId,
    IReadOnlyList<TaskerTaskTypeField> Fields,
    string Version);

public sealed record TaskerSettingsSeries(Guid Id, string Name, string Prefix, string Version);

public sealed record TaskerSettingsField(
    Guid Id,
    string Name,
    string Type,
    bool Multiple,
    Guid? EnumId,
    string Version);

public sealed record TaskerSettingsEnum(
    Guid Id,
    string Name,
    IReadOnlyList<TaskerFieldEnumValue> Values,
    string Version);

public sealed record TaskerSettingsLinkType(
    Guid Id,
    string Name,
    string OutwardName,
    string InwardName,
    bool AllowCycles,
    bool Hierarchical,
    bool IsSymmetric,
    string Version);

public sealed record TaskerProjectSettings(
    TaskerSettingsProject Project,
    IReadOnlyList<TaskerSettingsStatus> Statuses,
    IReadOnlyList<TaskerSettingsStatusSet> StatusSets,
    IReadOnlyList<TaskerSettingsTaskType> TaskTypes,
    IReadOnlyList<TaskerSettingsSeries> Series,
    IReadOnlyList<TaskerSettingsField> Fields,
    IReadOnlyList<TaskerSettingsEnum> Enums,
    IReadOnlyList<TaskerSettingsLinkType> LinkTypes);

public sealed record TaskerSettingsStatusEdit(
    string Name,
    string Color,
    string Description,
    string Icon);

public sealed record TaskerSettingsStatusSetEdit(
    string Name,
    IReadOnlyList<Guid> StatusIds);

public sealed record TaskerSettingsTaskTypeField(Guid FieldId, bool Required);

public sealed record TaskerSettingsTaskTypeEdit(
    string Name,
    string Description,
    Guid StatusSetId,
    IReadOnlyList<TaskerSettingsTaskTypeField> Fields,
    string? RemovedFields = null);

public sealed record TaskerSettingsSeriesEdit(string Name, string Prefix);

public sealed record TaskerSettingsFieldEdit(
    string Name,
    string Type,
    bool Multiple,
    Guid? EnumId,
    TaskerSettingsFieldChangeChoice? Choice = null);

public sealed record TaskerSettingsFieldChangeChoice(
    bool ClearUnconvertible,
    string? Several = null,
    IReadOnlyList<TaskerSettingsFieldMapping>? Mapping = null);

public sealed record TaskerSettingsFieldMapping(string From, string To);

public sealed record TaskerSettingsEnumValueEdit(Guid? Id, string Name);

public sealed record TaskerSettingsEnumEdit(
    string Name,
    IReadOnlyList<TaskerSettingsEnumValueEdit> Values,
    TaskerSettingsEnumRemoval? Removed = null);

public sealed record TaskerSettingsEnumRemoval(bool Clear = false, Guid? ReassignTo = null);

public sealed record TaskerSettingsLinkTypeEdit(
    string Name,
    string OutwardName,
    string InwardName,
    bool AllowCycles,
    bool Hierarchical);

public sealed record TaskerUserRights(
    bool EditTasks,
    bool DeleteTasks,
    bool ConfigureProject,
    bool ManageSeries)
{
    public int Count =>
        (EditTasks ? 1 : 0) + (DeleteTasks ? 1 : 0) + (ConfigureProject ? 1 : 0) + (ManageSeries ? 1 : 0);

    public bool IsFull => Count == 4;

    public bool IsReadOnly => Count == 0;
}

public sealed record TaskerAdminUser(
    Guid Id,
    string Username,
    string Kind,
    Guid? OwnerId,
    string? Email,
    bool IsAdmin,
    DateTimeOffset CreatedAt,
    string Version,
    bool IsAgent,
    TaskerUserRights? Rights = null);

public sealed record TaskerAgentToken(
    Guid Id,
    Guid AgentId,
    string Name,
    string Prefix,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? RevokedAt);

/// <summary>The secret value is returned by the server only once, when the token is issued.</summary>
public sealed record TaskerIssuedAgentToken(string Token, TaskerAgentToken Info);

public sealed record TaskerAdminAgent(
    Guid Id,
    string Username,
    DateTimeOffset CreatedAt,
    string Version,
    TaskerUserRights? Rights,
    IReadOnlyList<TaskerAgentToken> Tokens);

public sealed record TaskerAdminData(
    TaskerAdminUser? Me,
    IReadOnlyList<TaskerAdminUser> Users,
    IReadOnlyList<TaskerAdminAgent> Agents,
    bool TokensAvailable = true);

public sealed record TaskerCommentAuthor(Guid Id, string Name, string Kind);

public sealed record TaskerTaskComment(
    Guid Id,
    Guid TaskId,
    Guid? ParentId,
    int Depth,
    TaskerCommentAuthor? Author,
    string Body,
    DateTimeOffset CreatedAt,
    DateTimeOffset? EditedAt,
    bool Deleted,
    bool Mine,
    string Version);

/// <summary>One hit of <c>project.taskSearch</c>: full-text search with a match snippet.</summary>
public sealed record TaskerTaskSearchHit(
    TaskerTaskSummary Task,
    double Score,
    string Field,
    string Match,
    string? SnippetText);

public sealed class TaskerApiException : Exception
{
    public TaskerApiException(string message, string? code = null, int? statusCode = null)
        : base(message)
    {
        Code = code;
        StatusCode = statusCode;
    }

    public string? Code { get; }

    public int? StatusCode { get; }
}
