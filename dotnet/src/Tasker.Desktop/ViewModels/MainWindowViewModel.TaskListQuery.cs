using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.ViewModels;

public partial class MainWindowViewModel
{
    private readonly ITaskerTaskListQuerySource? _taskListQuerySource;
    private string _taskListTaskQuery = string.Empty;
    private string _appliedTaskListTaskQuery = string.Empty;
    private string _taskListQueryError = string.Empty;
    private bool _taskListQueryHasSort;
    private bool _taskListQueryAnalysisRequired;
    private bool _taskListQueryValid = true;
    private IReadOnlyList<string> _taskListFieldFilters = [];
    private IReadOnlyList<TaskListFieldFilterItem> _taskListFieldFilterItems = [];
    private IReadOnlyList<TaskListFieldFilterFieldOption> _taskListFieldFilterFieldOptions = [];
    private TaskListFieldFilterFieldOption? _selectedTaskListFieldFilterField;
    private IReadOnlyList<TaskListFieldFilterOperatorOption> _taskListFieldFilterOperatorOptions = [];
    private TaskListFieldFilterOperatorOption? _selectedTaskListFieldFilterOperator;
    private string _taskListFieldFilterValueDraft = string.Empty;
    private string _taskListFieldFilterError = string.Empty;
    private bool _isTaskListFieldFilterEditorOpen;
    private bool _isTaskListServerQueryLoading;
    private CancellationTokenSource? _taskListServerQueryCts;
    private CancellationTokenSource? _taskListQueryAnalysisCts;
    private TaskerTaskListData? _serverTaskListData;
    private TaskerTaskListData? _taskListUnfilteredData;
    private bool _taskListServerResultApplied;
    private TaskerTaskListQuery? _appliedServerTaskListQuery;
    private string? _appliedServerTaskListQueryKey;

    private bool HasActiveServerTaskListCriteria =>
        _taskListStatusFilterId is not null ||
        _taskListTypeFilterId is not null ||
        _appliedTaskListSearchQuery.Length > 0 ||
        _taskListFieldFilters.Count > 0 ||
        _appliedTaskListTaskQuery.Length > 0 ||
        _taskListSortMode != TaskListSortMode.Default;

    public bool CanUseTaskListServerQuery => _taskListQuerySource is not null;

    public string TaskListQueryLabel => T(L10nKeys.QueryLabel);

    public string TaskListQueryPlaceholder => T(L10nKeys.QueryPlaceholder);

    public string TaskListQueryApplyLabel => T(L10nKeys.SettingsChangeApply);

    public string TaskListQueryClearLabel => T(L10nKeys.QueryClear);

    public string TaskListQueryText
    {
        get => _taskListTaskQuery;
        set
        {
            if (SetProperty(ref _taskListTaskQuery, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasTaskListQueryDraft));
                OnPropertyChanged(nameof(CanApplyTaskListQuery));
                OnPropertyChanged(nameof(HasTaskListQueryClearable));
            }
        }
    }

    public bool HasTaskListQueryDraft => _taskListTaskQuery.Trim().Length > 0;

    public bool HasAppliedTaskListTaskQuery => _appliedTaskListTaskQuery.Length > 0;

    public bool HasTaskListQueryError => _taskListQueryError.Length > 0;

    public string TaskListQueryError => _taskListQueryError;

    public bool HasTaskListQuerySort => _taskListQueryHasSort;

    public bool CanChangeTaskListSort => !_taskListQueryHasSort;

    public string TaskListSortLockedHint => T(L10nKeys.TaskListQuerySortLocked);

    public bool CanApplyTaskListQuery =>
        _taskListQuerySource is not null &&
        !_isTaskListServerQueryLoading &&
        HasTaskListQueryDraft &&
        !string.Equals(_taskListTaskQuery.Trim(), _appliedTaskListTaskQuery, StringComparison.Ordinal);

    public bool HasTaskListQueryClearable =>
        HasTaskListQueryDraft || _appliedTaskListTaskQuery.Length > 0 || _taskListQueryError.Length > 0;

    public bool IsTaskListServerQueryLoading => _isTaskListServerQueryLoading;

    public IReadOnlyList<TaskListFieldFilterItem> TaskListFieldFilters => _taskListFieldFilterItems;

    public bool HasTaskListFieldFilters => _taskListFieldFilterItems.Count > 0;

    public string TaskListFieldFilterButtonLabel =>
        _taskListFieldFilterItems.Count > 0
            ? string.Format(T(L10nKeys.TaskListFilterFieldsActive), _taskListFieldFilterItems.Count)
            : T(L10nKeys.TaskListFilterFieldButton);

    public string TaskListFieldFilterTitle => T(L10nKeys.TaskListFilterFieldTitle);

    public string TaskListFieldFilterFieldLabel => T(L10nKeys.TaskListFilterField);

    public string TaskListFieldFilterOperatorLabel => T(L10nKeys.TaskListFilterOperator);

    public string TaskListFieldFilterValueLabel => T(L10nKeys.TaskListFilterValue);

    public string TaskListFieldFilterValuePlaceholder => T(L10nKeys.TaskListFilterFieldValuePlaceholder);

    public string TaskListFieldFilterAddLabel => T(L10nKeys.TaskListFilterFieldAdd);

    public string TaskListFieldFilterRemoveLabel => T(L10nKeys.TaskListFilterFieldRemove);

    public string TaskListFieldFilterNoFieldsText => T(L10nKeys.TaskListFilterFieldNoFields);

    public string TaskListFieldFilterPresenceHint => T(L10nKeys.TaskListFilterFieldPresenceHint);

    public IReadOnlyList<TaskListFieldFilterFieldOption> TaskListFieldFilterFieldOptions =>
        _taskListFieldFilterFieldOptions;

    public TaskListFieldFilterFieldOption? SelectedTaskListFieldFilterField
    {
        get => _selectedTaskListFieldFilterField;
        set
        {
            if (value is null)
            {
                return;
            }

            if (ReferenceEquals(_selectedTaskListFieldFilterField, value) ||
                _selectedTaskListFieldFilterField?.Id == value.Id)
            {
                _selectedTaskListFieldFilterField = value;
                return;
            }

            _selectedTaskListFieldFilterField = value;
            RebuildTaskListFieldFilterOperatorOptions();
            ClearTaskListFieldFilterError();
            OnPropertyChanged();
            NotifyTaskListQueryChanged();
        }
    }

    public IReadOnlyList<TaskListFieldFilterOperatorOption> TaskListFieldFilterOperatorOptions =>
        _taskListFieldFilterOperatorOptions;

    public TaskListFieldFilterOperatorOption? SelectedTaskListFieldFilterOperator
    {
        get => _selectedTaskListFieldFilterOperator;
        set
        {
            if (value is null)
            {
                return;
            }

            if (ReferenceEquals(_selectedTaskListFieldFilterOperator, value) ||
                _selectedTaskListFieldFilterOperator?.Value == value.Value)
            {
                _selectedTaskListFieldFilterOperator = value;
                return;
            }

            _selectedTaskListFieldFilterOperator = value;
            ClearTaskListFieldFilterError();
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsTaskListFieldFilterValueVisible));
            OnPropertyChanged(nameof(CanAddTaskListFieldFilter));
        }
    }

    public string TaskListFieldFilterValueDraft
    {
        get => _taskListFieldFilterValueDraft;
        set
        {
            if (SetProperty(ref _taskListFieldFilterValueDraft, value ?? string.Empty))
            {
                ClearTaskListFieldFilterError();
            }
        }
    }

    public string TaskListFieldFilterError => _taskListFieldFilterError;

    public bool HasTaskListFieldFilterError => _taskListFieldFilterError.Length > 0;

    public bool IsTaskListFieldFilterValueVisible =>
        _selectedTaskListFieldFilterOperator is null ||
        !_selectedTaskListFieldFilterOperator.Value.StartsWith(':');

    public bool CanAddTaskListFieldFilter =>
        _taskListQuerySource is not null &&
        _selectedTaskListFieldFilterField is not null &&
        _selectedTaskListFieldFilterOperator is not null;

    public bool CanFilterTaskListByField =>
        _taskListQuerySource is not null && _taskListFieldFilterFieldOptions.Count > 0;

    public bool IsTaskListFieldFilterEditorOpen => _isTaskListFieldFilterEditorOpen;

    [RelayCommand]
    private void ToggleTaskListFieldFilterEditor()
    {
        if (!CanFilterTaskListByField)
        {
            return;
        }

        _isTaskListFieldFilterEditorOpen = !_isTaskListFieldFilterEditorOpen;
        OnPropertyChanged(nameof(IsTaskListFieldFilterEditorOpen));
    }

    private static readonly string[] TaskListQueryPropertyNames =
    [
        nameof(CanUseTaskListServerQuery), nameof(TaskListQueryLabel), nameof(TaskListQueryPlaceholder),
        nameof(TaskListQueryApplyLabel), nameof(TaskListQueryClearLabel), nameof(TaskListQueryText),
        nameof(HasTaskListQueryDraft), nameof(HasAppliedTaskListTaskQuery), nameof(HasTaskListQueryError),
        nameof(TaskListQueryError), nameof(HasTaskListQuerySort), nameof(CanChangeTaskListSort),
        nameof(TaskListSortLockedHint), nameof(CanApplyTaskListQuery), nameof(HasTaskListQueryClearable),
        nameof(IsTaskListServerQueryLoading), nameof(TaskListFieldFilters), nameof(HasTaskListFieldFilters),
        nameof(TaskListFieldFilterButtonLabel), nameof(TaskListFieldFilterTitle),
        nameof(TaskListFieldFilterFieldLabel), nameof(TaskListFieldFilterOperatorLabel),
        nameof(TaskListFieldFilterValueLabel), nameof(TaskListFieldFilterValuePlaceholder),
        nameof(TaskListFieldFilterAddLabel), nameof(TaskListFieldFilterRemoveLabel),
        nameof(TaskListFieldFilterNoFieldsText), nameof(TaskListFieldFilterPresenceHint),
        nameof(TaskListFieldFilterFieldOptions), nameof(SelectedTaskListFieldFilterField),
        nameof(TaskListFieldFilterOperatorOptions), nameof(SelectedTaskListFieldFilterOperator),
        nameof(TaskListFieldFilterValueDraft), nameof(TaskListFieldFilterError),
        nameof(HasTaskListFieldFilterError), nameof(IsTaskListFieldFilterValueVisible),
        nameof(CanAddTaskListFieldFilter), nameof(CanFilterTaskListByField),
        nameof(IsTaskListFieldFilterEditorOpen),
        nameof(CanLoadMoreTaskList),
    ];

    private void NotifyTaskListQueryChanged()
    {
        foreach (var propertyName in TaskListQueryPropertyNames)
        {
            OnPropertyChanged(propertyName);
        }
    }

    private void CancelTaskListServerQueryRequest()
    {
        var cts = _taskListServerQueryCts;
        _taskListServerQueryCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CancelTaskListQueryAnalysisRequest()
    {
        var cts = _taskListQueryAnalysisCts;
        _taskListQueryAnalysisCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void ResetTaskListQueryContext()
    {
        CancelTaskListServerQueryRequest();
        CancelTaskListQueryAnalysisRequest();
        CancelTaskListLoadMoreRequest();
        _isLoadingMoreTasks = false;
        _taskListLoadMoreError = string.Empty;
        _serverTaskListData = null;
        _taskListUnfilteredData = null;
        _taskListServerResultApplied = false;
        _appliedServerTaskListQuery = null;
        _appliedServerTaskListQueryKey = null;
        _isTaskListServerQueryLoading = false;
        _taskListQueryError = string.Empty;
    }

    private void ResetTaskListServerQueryResultState()
    {
        CancelTaskListServerQueryRequest();
        _serverTaskListData = null;
        _appliedServerTaskListQuery = null;
        _appliedServerTaskListQueryKey = null;
        _taskListServerResultApplied = false;
        _isTaskListServerQueryLoading = false;
    }

    private void RestoreTaskListQueryControls(TaskListState state)
    {
        CancelTaskListServerQueryRequest();
        CancelTaskListQueryAnalysisRequest();
        _serverTaskListData = null;
        _taskListUnfilteredData = null;
        _taskListServerResultApplied = false;
        _appliedServerTaskListQuery = null;
        _appliedServerTaskListQueryKey = null;
        _isTaskListServerQueryLoading = false;
        _taskListTaskQuery = state.TaskQuery ?? string.Empty;
        _appliedTaskListTaskQuery = _taskListTaskQuery.Trim();
        _taskListQueryHasSort = false;
        _taskListQueryError = string.Empty;
        _taskListQueryValid = true;
        _taskListQueryAnalysisRequired = _appliedTaskListTaskQuery.Length > 0;
        _taskListFieldFilters = (state.FieldFilters ?? [])
            .Where(expression => !string.IsNullOrWhiteSpace(expression))
            .Select(expression => expression.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        RebuildTaskListFieldFilterItems();
        _taskListFieldFilterFieldOptions = [];
        _selectedTaskListFieldFilterField = null;
        _taskListFieldFilterOperatorOptions = [];
        _selectedTaskListFieldFilterOperator = null;
        _taskListFieldFilterValueDraft = string.Empty;
        _taskListFieldFilterError = string.Empty;
    }

    private void RebuildTaskListFieldFilterItems()
    {
        _taskListFieldFilterItems = _taskListFieldFilters
            .Select(expression => new TaskListFieldFilterItem(expression, expression))
            .ToArray();
    }

    private void RebuildTaskListQueryControlOptions()
    {
        _taskListFieldFilterFieldOptions = _listVocabulary?.Fields
            .Select(definition => new TaskListFieldFilterFieldOption(definition.Id, definition.Name, definition.Type))
            .ToArray() ?? [];
        var selectedId = _selectedTaskListFieldFilterField?.Id;
        _selectedTaskListFieldFilterField = _taskListFieldFilterFieldOptions
            .FirstOrDefault(option => option.Id == selectedId)
            ?? _taskListFieldFilterFieldOptions.FirstOrDefault();
        RebuildTaskListFieldFilterOperatorOptions();
    }

    private void RebuildTaskListFieldFilterOperatorOptions()
    {
        var fieldOption = _selectedTaskListFieldFilterField;
        var options = new List<TaskListFieldFilterOperatorOption>();
        if (fieldOption is not null)
        {
            options.Add(new("=", "="));
            options.Add(new("!=", "!="));
            if (fieldOption.Type.Equals("int", StringComparison.OrdinalIgnoreCase) ||
                fieldOption.Type.Equals("float", StringComparison.OrdinalIgnoreCase) ||
                fieldOption.Type.Equals("date", StringComparison.OrdinalIgnoreCase))
            {
                options.Add(new(">", ">"));
                options.Add(new(">=", ">="));
                options.Add(new("<", "<"));
                options.Add(new("<=", "<="));
            }

            options.Add(new(":set", ":set"));
            options.Add(new(":unset", ":unset"));
            options.Add(new(":attached", ":attached"));
            options.Add(new(":detached", ":detached"));
        }

        var selectedValue = _selectedTaskListFieldFilterOperator?.Value;
        _taskListFieldFilterOperatorOptions = options;
        _selectedTaskListFieldFilterOperator = options
            .FirstOrDefault(option => option.Value == selectedValue)
            ?? options.FirstOrDefault();
    }

    private void ClearTaskListFieldFilterError()
    {
        if (_taskListFieldFilterError.Length == 0)
        {
            return;
        }

        _taskListFieldFilterError = string.Empty;
        OnPropertyChanged(nameof(TaskListFieldFilterError));
        OnPropertyChanged(nameof(HasTaskListFieldFilterError));
    }

    private void FailTaskListFieldFilter(string message)
    {
        _taskListFieldFilterError = message;
        OnPropertyChanged(nameof(TaskListFieldFilterError));
        OnPropertyChanged(nameof(HasTaskListFieldFilterError));
    }

    [RelayCommand]
    private void AddTaskListFieldFilter()
    {
        if (!CanAddTaskListFieldFilter ||
            _selectedTaskListFieldFilterField is not { } fieldOption ||
            _selectedTaskListFieldFilterOperator is not { } operatorOption)
        {
            return;
        }

        var value = _taskListFieldFilterValueDraft.Trim();
        if (!operatorOption.Value.StartsWith(':') && value.Length == 0)
        {
            FailTaskListFieldFilter(T(L10nKeys.TaskListFilterFieldValueRequired));
            return;
        }

        var expression = operatorOption.Value.StartsWith(':')
            ? fieldOption.Name + operatorOption.Value
            : fieldOption.Name + operatorOption.Value + value;
        if (!_taskListFieldFilters.Contains(expression, StringComparer.Ordinal))
        {
            _taskListFieldFilters = [.. _taskListFieldFilters, expression];
        }

        RebuildTaskListFieldFilterItems();
        ClearTaskListFieldFilterError();
        _taskListQueryError = string.Empty;
        NotifyTaskListChanged();
        ApplyTaskListControlChange();
    }

    [RelayCommand]
    private void RemoveTaskListFieldFilter(TaskListFieldFilterItem? item)
    {
        if (item is null)
        {
            return;
        }

        _taskListFieldFilters = _taskListFieldFilters
            .Where(expression => !string.Equals(expression, item.Expression, StringComparison.Ordinal))
            .ToArray();
        RebuildTaskListFieldFilterItems();
        _taskListQueryError = string.Empty;
        NotifyTaskListChanged();
        ApplyTaskListControlChange();
    }

    private string? BuildServerTaskListSort()
    {
        if (_taskListQueryHasSort)
        {
            return null;
        }

        var key = _taskListSortMode switch
        {
            TaskListSortMode.Title => "title",
            TaskListSortMode.Created => "created",
            TaskListSortMode.Updated => "updated",
            TaskListSortMode.Status => "status",
            TaskListSortMode.Type => "type",
            TaskListSortMode.Reference => "series",
            _ => null,
        };
        if (key is null)
        {
            return null;
        }

        return _taskListSortDescending ? "-" + key : key;
    }

    private TaskerTaskListQuery BuildCurrentServerTaskListQuery() => new(
        Search: _appliedTaskListSearchQuery.Length > 0 ? _appliedTaskListSearchQuery : null,
        StatusIds: _taskListStatusFilterId is Guid statusId ? [statusId] : null,
        TypeIds: _taskListTypeFilterId is Guid typeId ? [typeId] : null,
        FieldFilters: _taskListFieldFilters.Count > 0 ? _taskListFieldFilters.ToArray() : null,
        Sort: BuildServerTaskListSort(),
        Query: _appliedTaskListTaskQuery.Length > 0 && _taskListQueryValid ? _appliedTaskListTaskQuery : null);

    private static string ServerTaskListQueryKey(TaskerTaskListQuery query)
    {
        static string Join<T>(IReadOnlyList<T>? values) =>
            values is null || values.Count == 0 ? string.Empty : string.Join(",", values);
        return string.Join(
            "\u001f",
            query.Search ?? string.Empty,
            Join(query.StatusIds),
            Join(query.TypeIds),
            Join(query.SeriesIds),
            Join(query.FieldFilters),
            query.Sort ?? string.Empty,
            query.Query ?? string.Empty);
    }

    private static string FormatTaskQueryError(TaskerTaskQueryAnalysis? analysis)
    {
        if (analysis is null)
        {
            return "Query analysis is unavailable";
        }

        if (analysis.Errors.Count == 0)
        {
            return "Invalid query";
        }

        return string.Join(
            "; ",
            analysis.Errors.Select(error =>
                $"{error.Message} [{error.Start}–{error.End}]"));
    }

    [RelayCommand]
    private async Task ApplyTaskListQueryAsync()
    {
        if (!CanApplyTaskListQuery ||
            _taskListQuerySource is not { } source ||
            _snapshot?.WorkspaceKey is not { } workspaceKey ||
            _snapshot.SelectedProject?.Id is not Guid projectId)
        {
            return;
        }

        var text = _taskListTaskQuery.Trim();
        CancelTaskListQueryAnalysisRequest();
        var cts = new CancellationTokenSource();
        _taskListQueryAnalysisCts = cts;
        try
        {
            TaskerTaskQueryAnalysis? analysis;
            try
            {
                analysis = await source.AnalyzeTaskQueryAsync(
                    workspaceKey,
                    projectId,
                    text,
                    text.Length,
                    cts.Token);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                if (ReferenceEquals(_taskListQueryAnalysisCts, cts) &&
                    _snapshot?.WorkspaceKey == workspaceKey &&
                    _snapshot.SelectedProject?.Id == projectId)
                {
                    _taskListQueryError = string.Format(T(L10nKeys.TaskListQueryError), exception.Message);
                    NotifyTaskListQueryChanged();
                    SaveTaskListState();
                }

                return;
            }

            if (cts.IsCancellationRequested ||
                !ReferenceEquals(_taskListQueryAnalysisCts, cts) ||
                _snapshot?.WorkspaceKey != workspaceKey ||
                _snapshot.SelectedProject?.Id != projectId ||
                !string.Equals(_taskListTaskQuery.Trim(), text, StringComparison.Ordinal))
            {
                return;
            }

            if (analysis is null || !analysis.Valid)
            {
                _taskListQueryError = string.Format(
                    T(L10nKeys.TaskListQueryError),
                    FormatTaskQueryError(analysis));
                NotifyTaskListQueryChanged();
                SaveTaskListState();
                return;
            }

            if (!string.Equals(_taskListTaskQuery, text, StringComparison.Ordinal))
            {
                _taskListTaskQuery = text;
                OnPropertyChanged(nameof(TaskListQueryText));
            }

            _appliedTaskListTaskQuery = text;
            _taskListQueryHasSort = analysis.HasSort;
            _taskListQueryAnalysisRequired = false;
            _taskListQueryValid = true;
            _taskListQueryError = string.Empty;
            NotifyTaskListQueryChanged();
            SaveTaskListState();
            await RunServerTaskListQueryAsync(preserveLoadedPages: false);
        }
        finally
        {
            if (ReferenceEquals(_taskListQueryAnalysisCts, cts))
            {
                _taskListQueryAnalysisCts = null;
                cts.Dispose();
            }
        }
    }

    [RelayCommand]
    private async Task ClearTaskListQueryAsync()
    {
        CancelTaskListQueryAnalysisRequest();
        _taskListTaskQuery = string.Empty;
        _appliedTaskListTaskQuery = string.Empty;
        _taskListQueryError = string.Empty;
        _taskListQueryHasSort = false;
        _taskListQueryAnalysisRequired = false;
        _taskListQueryValid = true;
        OnPropertyChanged(nameof(TaskListQueryText));
        NotifyTaskListQueryChanged();
        SaveTaskListState();
        if (_taskListQuerySource is null)
        {
            return;
        }

        if (HasActiveServerTaskListCriteria)
        {
            await RunServerTaskListQueryAsync(preserveLoadedPages: false);
        }
        else
        {
            RestoreUnfilteredTaskListForServerQuery();
        }
    }

    private void RestoreUnfilteredTaskListForServerQuery()
    {
        CancelTaskListServerQueryRequest();
        CancelTaskListLoadMoreRequest();
        _serverTaskListData = null;
        _appliedServerTaskListQuery = null;
        _appliedServerTaskListQueryKey = null;
        _taskListServerResultApplied = false;
        _isTaskListServerQueryLoading = false;
        if (_taskListUnfilteredData is { } unfiltered && _snapshot is { } snapshot)
        {
            _snapshot = snapshot with { TaskList = unfiltered };
        }

        RebuildTaskListControlOptions();
        RebuildTaskListRows(force: true);
        NotifyTaskListChanged();
        OnPropertyChanged(nameof(IsTaskListVisible));
    }

    private void TriggerTaskListServerQuery()
    {
        _ = RunServerTaskListQuerySafeAsync();
    }

    private async Task RunServerTaskListQuerySafeAsync()
    {
        try
        {
            await RunServerTaskListQueryAsync(preserveLoadedPages: false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunServerTaskListQueryAfterSnapshotAsync(CancellationToken cancellationToken)
    {
        if (_taskListQuerySource is null || !HasActiveServerTaskListCriteria || !_taskListQueryValid)
        {
            return;
        }

        await RunServerTaskListQueryAsync(preserveLoadedPages: true, cancellationToken);
    }

    private async Task<bool> RunServerTaskListQueryAsync(
        bool preserveLoadedPages,
        CancellationToken cancellationToken = default)
    {
        if (_taskListQuerySource is not { } source ||
            _snapshot is not { } snapshot ||
            snapshot.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject?.Id is not Guid projectId ||
            !HasActiveServerTaskListCriteria ||
            !_taskListQueryValid)
        {
            return false;
        }

        CancelTaskListServerQueryRequest();
        CancelTaskListLoadMoreRequest();
        var cts = cancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : new CancellationTokenSource();
        _taskListServerQueryCts = cts;
        _isTaskListServerQueryLoading = true;
        NotifyTaskListQueryChanged();
        try
        {
            if (_taskListQueryAnalysisRequired && _appliedTaskListTaskQuery.Length > 0)
            {
                var analysis = await source.AnalyzeTaskQueryAsync(
                    workspaceKey,
                    projectId,
                    _appliedTaskListTaskQuery,
                    _appliedTaskListTaskQuery.Length,
                    cts.Token);
                if (!IsCurrentServerTaskListQuery(cts, workspaceKey, projectId))
                {
                    return false;
                }

                if (analysis is null || !analysis.Valid)
                {
                    _taskListQueryError = string.Format(
                        T(L10nKeys.TaskListQueryError),
                        FormatTaskQueryError(analysis));
                    _taskListQueryValid = false;
                    _taskListQueryAnalysisRequired = false;
                    _taskListQueryHasSort = false;
                    NotifyTaskListQueryChanged();
                    SaveTaskListState();
                    return false;
                }

                _taskListQueryHasSort = analysis.HasSort;
                _taskListQueryAnalysisRequired = false;
                _taskListQueryValid = true;
                _taskListQueryError = string.Empty;
            }

            var query = BuildCurrentServerTaskListQuery();
            var queryKey = ServerTaskListQueryKey(query);
            var requestedCount = preserveLoadedPages &&
                _taskListServerResultApplied &&
                string.Equals(_appliedServerTaskListQueryKey, queryKey, StringComparison.Ordinal)
                    ? Math.Max(100, _snapshot?.TaskList?.Tasks.Count ?? 0)
                    : 100;
            TaskerTaskListData? data;
            if (requestedCount > 100)
            {
                data = await source.QueryTaskListAsync(
                    workspaceKey,
                    projectId,
                    query,
                    Math.Min(200, requestedCount),
                    cts.Token);
                while (data is not null && data.Tasks.Count < requestedCount && data.HasMoreTasks)
                {
                    var remaining = requestedCount - data.Tasks.Count;
                    var page = await source.QueryTaskListPageAsync(
                        workspaceKey,
                        projectId,
                        query,
                        data.Tasks.Count,
                        Math.Clamp(remaining, 1, 200),
                        cts.Token);
                    if (page is null || page.Tasks.Count == 0)
                    {
                        break;
                    }

                    var known = data.Tasks.Select(task => task.Id).ToHashSet();
                    var merged = data.Tasks
                        .Concat(page.Tasks.Where(task => known.Add(task.Id)))
                        .ToArray();
                    data = data with
                    {
                        Tasks = merged,
                        TotalCount = Math.Max(data.TotalTasks, page.TotalCount),
                    };
                }
            }
            else
            {
                data = await source.QueryTaskListAsync(workspaceKey, projectId, query, 100, cts.Token);
            }

            if (!IsCurrentServerTaskListQuery(cts, workspaceKey, projectId))
            {
                return false;
            }

            if (data is null)
            {
                _taskListQueryError = string.Format(
                    T(L10nKeys.TaskListQueryError),
                    string.Format(T(L10nKeys.TaskListLoadFailed), string.Empty).TrimEnd(' ', ':'));
                NotifyTaskListQueryChanged();
                return false;
            }

            var current = _snapshot!;
            _taskListUnfilteredData ??= current.TaskList;
            _serverTaskListData = data;
            _appliedServerTaskListQuery = query;
            _appliedServerTaskListQueryKey = queryKey;
            _taskListServerResultApplied = true;
            if (string.Equals(
                    _taskListTaskQuery.Trim(),
                    _appliedTaskListTaskQuery,
                    StringComparison.Ordinal))
            {
                _taskListQueryError = string.Empty;
            }
            _snapshot = current with { TaskList = data };
            SyncTaskListEntities(data.Tasks);
            RebuildTaskListControlOptions();
            RebuildTaskListRows(force: true);
            NotifyTaskListChanged();
            OnPropertyChanged(nameof(IsTaskListVisible));
            return true;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return false;
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(_taskListServerQueryCts, cts))
            {
                _taskListQueryError = string.Format(T(L10nKeys.TaskListQueryError), exception.Message);
                NotifyTaskListQueryChanged();
            }

            return false;
        }
        finally
        {
            if (ReferenceEquals(_taskListServerQueryCts, cts))
            {
                _taskListServerQueryCts = null;
                cts.Dispose();
                _isTaskListServerQueryLoading = false;
                NotifyTaskListQueryChanged();
            }
        }
    }

    private bool IsCurrentServerTaskListQuery(
        CancellationTokenSource cts,
        string workspaceKey,
        Guid projectId) =>
        !cts.IsCancellationRequested &&
        ReferenceEquals(_taskListServerQueryCts, cts) &&
        _taskListProjectId == projectId &&
        string.Equals(_taskListWorkspaceKey, workspaceKey, StringComparison.Ordinal) &&
        _snapshot?.WorkspaceKey == workspaceKey &&
        _snapshot.SelectedProject?.Id == projectId;

    private async Task LoadMoreServerTaskListAsync()
    {
        if (!CanLoadMoreTaskList ||
            _taskListQuerySource is not { } source ||
            _appliedServerTaskListQuery is not { } query ||
            _appliedServerTaskListQueryKey is not { } queryKey ||
            _snapshot is not { } snapshot ||
            snapshot.WorkspaceKey is not { } workspaceKey ||
            snapshot.SelectedProject?.Id is not Guid projectId ||
            snapshot.TaskList is not { } current)
        {
            return;
        }

        CancelTaskListLoadMoreRequest();
        var cts = new CancellationTokenSource();
        _taskListLoadMoreCts = cts;
        _isLoadingMoreTasks = true;
        _taskListLoadMoreError = string.Empty;
        NotifyTaskListChanged();
        try
        {
            var page = await source.QueryTaskListPageAsync(
                workspaceKey,
                projectId,
                query,
                current.Tasks.Count,
                100,
                cts.Token);
            if (cts.IsCancellationRequested ||
                !ReferenceEquals(_taskListLoadMoreCts, cts) ||
                _taskListProjectId != projectId ||
                !string.Equals(_taskListWorkspaceKey, workspaceKey, StringComparison.Ordinal) ||
                !_taskListServerResultApplied ||
                !string.Equals(_appliedServerTaskListQueryKey, queryKey, StringComparison.Ordinal) ||
                _snapshot?.WorkspaceKey != workspaceKey ||
                _snapshot.SelectedProject?.Id != projectId ||
                _snapshot.TaskList is not { } latest)
            {
                return;
            }

            if (page is null)
            {
                return;
            }

            var known = latest.Tasks.Select(task => task.Id).ToHashSet();
            var merged = latest.Tasks
                .Concat(page.Tasks.Where(task => known.Add(task.Id)))
                .ToArray();
            var updated = latest with
            {
                Tasks = merged,
                TotalCount = Math.Max(latest.TotalTasks, page.TotalCount),
            };
            _serverTaskListData = updated;
            _snapshot = _snapshot with { TaskList = updated };
            SyncTaskListEntities(updated.Tasks);
            RebuildTaskListControlOptions();
            RebuildTaskListRows(force: true);
            NotifyTaskListChanged();
            OnPropertyChanged(nameof(IsTaskListVisible));
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(_taskListLoadMoreCts, cts))
            {
                _taskListLoadMoreError = string.Format(T(L10nKeys.TaskListLoadFailed), exception.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(_taskListLoadMoreCts, cts))
            {
                _taskListLoadMoreCts = null;
                _isLoadingMoreTasks = false;
                cts.Dispose();
                NotifyTaskListChanged();
            }
        }
    }

    private void CancelTaskListQueryRequests()
    {
        CancelTaskListServerQueryRequest();
        CancelTaskListQueryAnalysisRequest();
    }
}
