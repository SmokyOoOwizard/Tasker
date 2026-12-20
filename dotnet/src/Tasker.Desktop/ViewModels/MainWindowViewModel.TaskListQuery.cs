using System.Globalization;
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
    private CancellationTokenSource? _taskListQueryDebounceCts;
    private int _taskListQueryLiveGeneration;
    private int _taskListQueryCursor;
    private TimeSpan _taskListQueryDebounce;
    private IReadOnlyList<TaskListQuerySuggestionItem> _taskListQuerySuggestions = [];
    private int? _selectedTaskListQuerySuggestionIndex;
    private bool _isTaskListQuerySuggestionOpen;
    private IReadOnlyList<TaskerTaskQueryError> _taskListQueryErrors = [];
    private IReadOnlyList<TaskListFieldFilterValueOption> _taskListFieldFilterValueOptions = [];
    private TaskListFieldFilterValueOption? _selectedTaskListFieldFilterValueOption;
    private DateTimeOffset? _taskListFieldFilterDateValue;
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
            var text = value ?? string.Empty;
            if (string.Equals(_taskListTaskQuery, text, StringComparison.Ordinal))
            {
                return;
            }

            _taskListTaskQuery = text;
            _taskListQueryCursor = text.Length;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TaskListQueryCursor));
            OnPropertyChanged(nameof(HasTaskListQueryDraft));
            OnPropertyChanged(nameof(CanApplyTaskListQuery));
            OnPropertyChanged(nameof(HasTaskListQueryClearable));
            ResetTaskListQuerySuggestionsForEdit();
            ScheduleTaskListQueryAnalysis();
        }
    }

    public int TaskListQueryCursor => _taskListQueryCursor;

    public void SetTaskListQueryCursor(int cursor)
    {
        var clamped = Math.Clamp(cursor, 0, _taskListTaskQuery.Length);
        if (clamped == _taskListQueryCursor)
        {
            return;
        }

        _taskListQueryCursor = clamped;
        OnPropertyChanged(nameof(TaskListQueryCursor));
        ResetTaskListQuerySuggestionsForEdit();
        ScheduleTaskListQueryAnalysis();
    }

    public IReadOnlyList<TaskListQuerySuggestionItem> TaskListQuerySuggestions => _taskListQuerySuggestions;

    public bool IsTaskListQuerySuggestionOpen =>
        _isTaskListQuerySuggestionOpen && _taskListQuerySuggestions.Count > 0;

    public int? SelectedTaskListQuerySuggestionIndex => _selectedTaskListQuerySuggestionIndex;

    public string TaskListQueryHintText => T(L10nKeys.QueryHint);

    public IReadOnlyList<TaskerTaskQueryError> TaskListQueryErrors => _taskListQueryErrors;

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

    public string TaskListFieldFilterValuePlaceholder =>
        _selectedTaskListFieldFilterField?.Type.Equals("date", StringComparison.OrdinalIgnoreCase) == true
            ? "yyyy-MM-dd"
            : T(L10nKeys.TaskListFilterFieldValuePlaceholder);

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
                _selectedTaskListFieldFilterField?.Key == value.Key)
            {
                _selectedTaskListFieldFilterField = value;
                return;
            }

            _selectedTaskListFieldFilterField = value;
            RebuildTaskListFieldFilterOperatorOptions();
            RebuildTaskListFieldFilterValueOptions();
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
            OnPropertyChanged(nameof(IsTaskListFieldFilterChoiceVisible));
            OnPropertyChanged(nameof(IsTaskListFieldFilterDateVisible));
            OnPropertyChanged(nameof(IsTaskListFieldFilterTextValueVisible));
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

    public IReadOnlyList<TaskListFieldFilterValueOption> TaskListFieldFilterValueOptions =>
        _taskListFieldFilterValueOptions;

    public TaskListFieldFilterValueOption? SelectedTaskListFieldFilterValueOption
    {
        get => _selectedTaskListFieldFilterValueOption;
        set
        {
            if (value is null)
            {
                return;
            }

            if (ReferenceEquals(_selectedTaskListFieldFilterValueOption, value) ||
                _selectedTaskListFieldFilterValueOption?.Value == value.Value)
            {
                _selectedTaskListFieldFilterValueOption = value;
                return;
            }

            _selectedTaskListFieldFilterValueOption = value;
            ClearTaskListFieldFilterError();
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanAddTaskListFieldFilter));
        }
    }

    public DateTimeOffset? TaskListFieldFilterDateValue
    {
        get => _taskListFieldFilterDateValue;
        set
        {
            if (_taskListFieldFilterDateValue == value)
            {
                return;
            }

            _taskListFieldFilterDateValue = value;
            ClearTaskListFieldFilterError();
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanAddTaskListFieldFilter));
        }
    }

    public string TaskListFieldFilterError => _taskListFieldFilterError;

    public bool HasTaskListFieldFilterError => _taskListFieldFilterError.Length > 0;

    public bool IsTaskListFieldFilterValueVisible =>
        _selectedTaskListFieldFilterOperator is null ||
        !_selectedTaskListFieldFilterOperator.Value.StartsWith(':');

    public bool IsTaskListFieldFilterChoiceField =>
        _selectedTaskListFieldFilterField is { } fieldOption &&
        (fieldOption.Type.Equals("enum", StringComparison.OrdinalIgnoreCase) ||
         fieldOption.Type.Equals("bool", StringComparison.OrdinalIgnoreCase));

    public bool IsTaskListFieldFilterChoiceVisible =>
        IsTaskListFieldFilterValueVisible && IsTaskListFieldFilterChoiceField;

    public bool IsTaskListFieldFilterDateField =>
        _selectedTaskListFieldFilterField?.Type.Equals("date", StringComparison.OrdinalIgnoreCase) == true;

    public bool IsTaskListFieldFilterDateVisible =>
        IsTaskListFieldFilterValueVisible && IsTaskListFieldFilterDateField;

    public bool IsTaskListFieldFilterTextValueVisible =>
        IsTaskListFieldFilterValueVisible &&
        !IsTaskListFieldFilterChoiceField &&
        !IsTaskListFieldFilterDateField;

    public bool CanAddTaskListFieldFilter =>
        _taskListQuerySource is not null &&
        _selectedTaskListFieldFilterField is not null &&
        _selectedTaskListFieldFilterOperator is not null &&
        (!IsTaskListFieldFilterValueVisible ||
         !IsTaskListFieldFilterChoiceField ||
         _selectedTaskListFieldFilterValueOption is not null) &&
        (!IsTaskListFieldFilterValueVisible ||
         !IsTaskListFieldFilterDateField ||
         _taskListFieldFilterDateValue is not null);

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
        nameof(TaskListQueryCursor), nameof(TaskListQuerySuggestions), nameof(IsTaskListQuerySuggestionOpen),
        nameof(SelectedTaskListQuerySuggestionIndex), nameof(TaskListQueryHintText), nameof(TaskListQueryErrors),
        nameof(TaskListFieldFilterValueOptions), nameof(SelectedTaskListFieldFilterValueOption),
        nameof(IsTaskListFieldFilterChoiceField), nameof(IsTaskListFieldFilterChoiceVisible),
        nameof(IsTaskListFieldFilterDateField), nameof(IsTaskListFieldFilterDateVisible),
        nameof(TaskListFieldFilterDateValue),
        nameof(IsTaskListFieldFilterTextValueVisible),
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

    private void CancelTaskListQueryDebounce()
    {
        _taskListQueryLiveGeneration++;
        var cts = _taskListQueryDebounceCts;
        _taskListQueryDebounceCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void ResetTaskListQuerySuggestionsForEdit()
    {
        _taskListQuerySuggestions = [];
        _selectedTaskListQuerySuggestionIndex = null;
        _isTaskListQuerySuggestionOpen = false;
        OnPropertyChanged(nameof(TaskListQuerySuggestions));
        OnPropertyChanged(nameof(IsTaskListQuerySuggestionOpen));
        OnPropertyChanged(nameof(SelectedTaskListQuerySuggestionIndex));
    }

    private void ScheduleTaskListQueryAnalysis()
    {
        CancelTaskListQueryDebounce();
        if (_taskListQuerySource is null || _taskListTaskQuery.Length == 0)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _taskListQueryDebounceCts = cts;
        var generation = _taskListQueryLiveGeneration;
        _ = DebounceTaskListQueryAnalysisAsync(
            _taskListTaskQuery,
            _taskListQueryCursor,
            generation,
            _taskListQueryDebounce,
            cts);
    }

    private async Task DebounceTaskListQueryAnalysisAsync(
        string text,
        int cursor,
        int generation,
        TimeSpan delay,
        CancellationTokenSource cts)
    {
        try
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cts.Token);
            }

            if (cts.IsCancellationRequested ||
                generation != _taskListQueryLiveGeneration ||
                !ReferenceEquals(_taskListQueryDebounceCts, cts))
            {
                return;
            }

            if (_taskListQuerySource is not { } source ||
                _snapshot?.WorkspaceKey is not { } workspaceKey ||
                _snapshot.SelectedProject?.Id is not Guid projectId)
            {
                return;
            }

            TaskerTaskQueryAnalysis? analysis;
            try
            {
                analysis = await source.AnalyzeTaskQueryAsync(
                    workspaceKey,
                    projectId,
                    text,
                    cursor,
                    cts.Token);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                if (ReferenceEquals(_taskListQueryDebounceCts, cts) &&
                    generation == _taskListQueryLiveGeneration &&
                    _snapshot?.WorkspaceKey == workspaceKey &&
                    _snapshot.SelectedProject?.Id == projectId &&
                    string.Equals(_taskListTaskQuery, text, StringComparison.Ordinal) &&
                    _taskListQueryCursor == cursor)
                {
                    ResetTaskListQuerySuggestionsForEdit();
                }

                return;
            }

            if (cts.IsCancellationRequested ||
                !ReferenceEquals(_taskListQueryDebounceCts, cts) ||
                generation != _taskListQueryLiveGeneration ||
                _snapshot?.WorkspaceKey != workspaceKey ||
                _snapshot.SelectedProject?.Id != projectId ||
                !string.Equals(_taskListTaskQuery, text, StringComparison.Ordinal) ||
                _taskListQueryCursor != cursor)
            {
                return;
            }

            ApplyTaskListQueryLiveAnalysis(analysis);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_taskListQueryDebounceCts, cts))
            {
                _taskListQueryDebounceCts = null;
                cts.Dispose();
            }
        }
    }

    private void ApplyTaskListQueryLiveAnalysis(TaskerTaskQueryAnalysis? analysis)
    {
        if (analysis is null)
        {
            ResetTaskListQuerySuggestionsForEdit();
            return;
        }

        _taskListQueryErrors = analysis.Errors;
        _taskListQuerySuggestions = analysis.Suggestions.Select(MapTaskListQuerySuggestion).ToArray();
        _selectedTaskListQuerySuggestionIndex = null;
        _isTaskListQuerySuggestionOpen = _taskListQuerySuggestions.Count > 0;
        if (analysis.Valid)
        {
            _taskListQueryError = string.Empty;
        }
        else
        {
            _taskListQueryError = string.Format(
                T(L10nKeys.TaskListQueryError),
                FormatTaskQueryError(analysis));
        }

        NotifyTaskListQueryChanged();
    }

    private TaskListQuerySuggestionItem MapTaskListQuerySuggestion(TaskerTaskQuerySuggestion suggestion) =>
        new(
            suggestion.Kind,
            suggestion.Label,
            suggestion.Insert,
            suggestion.Start,
            suggestion.End,
            suggestion.Caret,
            string.IsNullOrWhiteSpace(suggestion.Detail)
                ? TaskListQueryKindLabel(suggestion.Kind)
                : suggestion.Detail);

    private string TaskListQueryKindLabel(string kind) => kind switch
    {
        "property" => T(L10nKeys.QueryKindProperty),
        "field" => T(L10nKeys.QueryKindField),
        "link" => T(L10nKeys.QueryKindLink),
        "function" => T(L10nKeys.QueryKindFunction),
        "operator" => T(L10nKeys.QueryKindOperator),
        "value" => T(L10nKeys.QueryKindValue),
        "keyword" => T(L10nKeys.QueryKindKeyword),
        _ => kind,
    };

    public void MoveTaskListQuerySuggestion(int delta)
    {
        if (_taskListQuerySuggestions.Count == 0)
        {
            return;
        }

        if (!_isTaskListQuerySuggestionOpen)
        {
            _isTaskListQuerySuggestionOpen = true;
            _selectedTaskListQuerySuggestionIndex = delta > 0 ? 0 : _taskListQuerySuggestions.Count - 1;
        }
        else if (_selectedTaskListQuerySuggestionIndex is not { } selected)
        {
            _selectedTaskListQuerySuggestionIndex = delta > 0 ? 0 : _taskListQuerySuggestions.Count - 1;
        }
        else
        {
            _selectedTaskListQuerySuggestionIndex =
                (selected + delta + _taskListQuerySuggestions.Count) % _taskListQuerySuggestions.Count;
        }

        OnPropertyChanged(nameof(IsTaskListQuerySuggestionOpen));
        OnPropertyChanged(nameof(SelectedTaskListQuerySuggestionIndex));
    }

    public void CloseTaskListQuerySuggestions()
    {
        if (!_isTaskListQuerySuggestionOpen && _selectedTaskListQuerySuggestionIndex is null)
        {
            return;
        }

        _isTaskListQuerySuggestionOpen = false;
        _selectedTaskListQuerySuggestionIndex = null;
        OnPropertyChanged(nameof(IsTaskListQuerySuggestionOpen));
        OnPropertyChanged(nameof(SelectedTaskListQuerySuggestionIndex));
    }

    public bool AcceptTaskListQuerySuggestion(int? index = null)
    {
        if (!IsTaskListQuerySuggestionOpen)
        {
            return false;
        }

        var selected = index ?? _selectedTaskListQuerySuggestionIndex ?? 0;
        if (selected < 0 || selected >= _taskListQuerySuggestions.Count)
        {
            return false;
        }

        var suggestion = _taskListQuerySuggestions[selected];
        var text = _taskListTaskQuery;
        var start = Math.Clamp(suggestion.Start, 0, text.Length);
        var end = Math.Clamp(suggestion.End, start, text.Length);
        var updated = string.Concat(text.AsSpan(0, start), suggestion.Insert, text.AsSpan(end));
        var cursor = Math.Clamp(start + suggestion.Caret, 0, updated.Length);
        CancelTaskListQueryDebounce();
        _taskListTaskQuery = updated;
        _taskListQueryCursor = cursor;
        _taskListQuerySuggestions = [];
        _selectedTaskListQuerySuggestionIndex = null;
        _isTaskListQuerySuggestionOpen = false;
        OnPropertyChanged(nameof(TaskListQueryText));
        OnPropertyChanged(nameof(TaskListQueryCursor));
        OnPropertyChanged(nameof(HasTaskListQueryDraft));
        OnPropertyChanged(nameof(CanApplyTaskListQuery));
        OnPropertyChanged(nameof(HasTaskListQueryClearable));
        NotifyTaskListQueryChanged();
        ScheduleTaskListQueryAnalysis();
        return true;
    }

    private void SetTaskListQueryError(
        string message,
        IReadOnlyList<TaskerTaskQueryError>? details = null)
    {
        _taskListQueryError = message;
        _taskListQueryErrors = details ?? [];
        OnPropertyChanged(nameof(HasTaskListQueryError));
        OnPropertyChanged(nameof(TaskListQueryError));
        OnPropertyChanged(nameof(TaskListQueryErrors));
    }

    private void ResetTaskListQueryContext()
    {
        CancelTaskListServerQueryRequest();
        CancelTaskListQueryAnalysisRequest();
        CancelTaskListQueryDebounce();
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
        _taskListQueryErrors = [];
        _taskListQuerySuggestions = [];
        _selectedTaskListQuerySuggestionIndex = null;
        _isTaskListQuerySuggestionOpen = false;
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
        CancelTaskListQueryDebounce();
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
        _taskListQueryErrors = [];
        _taskListQuerySuggestions = [];
        _selectedTaskListQuerySuggestionIndex = null;
        _isTaskListQuerySuggestionOpen = false;
        _taskListQueryCursor = _taskListTaskQuery.Length;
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
        _taskListFieldFilterValueOptions = [];
        _selectedTaskListFieldFilterValueOption = null;
        _taskListFieldFilterDateValue = null;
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
        var catalog = _listVocabulary?.Fields
            .Select(definition => new TaskListFieldFilterFieldOption(
                definition.Id,
                definition.Name,
                definition.Type,
                definition.EnumId))
            .ToArray() ?? [];
        var catalogNames = catalog
            .Select(option => option.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ownMark = T(L10nKeys.TaskListFilterOwnFieldMark);
        var own = _listVocabulary?.AllOwnFields
            .Where(definition => !catalogNames.Contains(definition.Name))
            .Select(definition => new TaskListFieldFilterFieldOption(
                Guid.Empty,
                definition.Name,
                definition.Type,
                definition.EnumId,
                true,
                $"{definition.Name} · {ownMark}"))
            .ToArray() ?? [];
        _taskListFieldFilterFieldOptions = [.. catalog, .. own];
        var selectedKey = _selectedTaskListFieldFilterField?.Key;
        _selectedTaskListFieldFilterField = _taskListFieldFilterFieldOptions
            .FirstOrDefault(option => option.Key == selectedKey)
            ?? _taskListFieldFilterFieldOptions.FirstOrDefault();
        RebuildTaskListFieldFilterOperatorOptions();
        RebuildTaskListFieldFilterValueOptions();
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

    private void RebuildTaskListFieldFilterValueOptions()
    {
        var options = new List<TaskListFieldFilterValueOption>();
        var fieldOption = _selectedTaskListFieldFilterField;
        if (fieldOption is not null && fieldOption.Type.Equals("enum", StringComparison.OrdinalIgnoreCase))
        {
            var enumeration = fieldOption.EnumId is Guid enumId
                ? _listVocabulary?.Enums.FirstOrDefault(item => item.Id == enumId)
                : null;
            if (enumeration is not null)
            {
                options.AddRange(enumeration.Values.Select(value =>
                    new TaskListFieldFilterValueOption(value.Name, value.Name)));
            }
        }
        else if (fieldOption is not null && fieldOption.Type.Equals("bool", StringComparison.OrdinalIgnoreCase))
        {
            options.Add(new("true", "true"));
            options.Add(new("false", "false"));
        }

        var selectedValue = _selectedTaskListFieldFilterValueOption?.Value;
        _taskListFieldFilterValueOptions = options;
        _selectedTaskListFieldFilterValueOption = options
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

        var value = IsTaskListFieldFilterChoiceField
            ? _selectedTaskListFieldFilterValueOption?.Value ?? string.Empty
            : IsTaskListFieldFilterDateField
                ? _taskListFieldFilterDateValue?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty
                : _taskListFieldFilterValueDraft.Trim();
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
        SetTaskListQueryError(string.Empty);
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
        SetTaskListQueryError(string.Empty);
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
        CancelTaskListQueryDebounce();
        ResetTaskListQuerySuggestionsForEdit();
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
                    SetTaskListQueryError(
                        string.Format(T(L10nKeys.TaskListQueryError), exception.Message));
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
                SetTaskListQueryError(
                    string.Format(
                        T(L10nKeys.TaskListQueryError),
                        FormatTaskQueryError(analysis)),
                    analysis?.Errors);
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
            SetTaskListQueryError(string.Empty);
            ResetTaskListQuerySuggestionsForEdit();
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
        CancelTaskListQueryDebounce();
        _taskListTaskQuery = string.Empty;
        _appliedTaskListTaskQuery = string.Empty;
        SetTaskListQueryError(string.Empty);
        _taskListQueryCursor = 0;
        ResetTaskListQuerySuggestionsForEdit();
        _taskListQueryHasSort = false;
        _taskListQueryAnalysisRequired = false;
        _taskListQueryValid = true;
        OnPropertyChanged(nameof(TaskListQueryText));
        OnPropertyChanged(nameof(TaskListQueryCursor));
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
                    SetTaskListQueryError(
                        string.Format(
                            T(L10nKeys.TaskListQueryError),
                            FormatTaskQueryError(analysis)),
                        analysis?.Errors);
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
                SetTaskListQueryError(string.Empty);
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
                SetTaskListQueryError(
                    string.Format(
                        T(L10nKeys.TaskListQueryError),
                        string.Format(T(L10nKeys.TaskListLoadFailed), string.Empty).TrimEnd(' ', ':')));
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
                SetTaskListQueryError(string.Empty);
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
                SetTaskListQueryError(
                    string.Format(T(L10nKeys.TaskListQueryError), exception.Message));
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
        CancelTaskListQueryDebounce();
    }
}
