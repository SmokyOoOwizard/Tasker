using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Controls;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.ViewModels;

/// <summary>
/// Command palette (Ctrl/Cmd+K): port of the macOS palette model — command entries for
/// navigation/sections/projects/boards/theme/language/workspace plus full-text task search
/// (server <c>project.taskSearch</c> when available, otherwise the loaded task rows).
/// </summary>
public partial class MainWindowViewModel
{
    private const int PaletteTaskLimit = 30;

    private bool _isPaletteOpen;
    private string _paletteQuery = string.Empty;
    private IReadOnlyList<PaletteEntry> _paletteEntries = [];
    private string _paletteHeader = string.Empty;
    private int _paletteSelectedIndex = -1;
    private bool _paletteSearching;
    private bool _paletteSearchFailed;
    private IReadOnlyList<PaletteTaskHit> _paletteTaskHits = [];
    private CancellationTokenSource? _paletteSearchCts;
    private int _paletteSearchGeneration;

    private sealed record PaletteTaskHit(
        Guid Id,
        string Title,
        string Reference,
        string? Detail,
        string? Snippet,
        double Score);

    public bool IsPaletteOpen => _isPaletteOpen;

    public string PaletteQuery
    {
        get => _paletteQuery;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _paletteQuery, text))
            {
                OnPaletteQueryChanged();
            }
        }
    }

    public IReadOnlyList<PaletteEntry> PaletteEntries => _paletteEntries;

    public string PaletteHeader => _paletteHeader;

    public int PaletteSelectedIndex => _paletteSelectedIndex;

    public bool HasPaletteEntries => _paletteEntries.Count > 0;

    public bool IsPaletteEmpty => _isPaletteOpen && _paletteEntries.Count == 0;

    public bool IsPaletteSearching => _paletteSearching;

    public bool IsPaletteSearchFailed => _paletteSearchFailed;

    public string PaletteTitleText => T(L10nKeys.PaletteTitle);

    public string PalettePlaceholder => T(L10nKeys.PalettePlaceholder);

    public string PaletteEmptyText => T(L10nKeys.PaletteEmpty);

    public string PaletteHint => _paletteSearching
        ? T(L10nKeys.PaletteSearching)
        : _paletteSearchFailed
            ? T(L10nKeys.PaletteSearchFailed)
            : T(L10nKeys.PaletteHint);

    public string PaletteOpenHelp => T(L10nKeys.PaletteOpenHelp);

    [RelayCommand]
    private void OpenPalette()
    {
        CancelPaletteSearch();
        _paletteQuery = string.Empty;
        _paletteTaskHits = [];
        _paletteSearching = false;
        _paletteSearchFailed = false;
        _isPaletteOpen = true;
        OnPropertyChanged(nameof(PaletteQuery));
        OnPropertyChanged(nameof(IsPaletteOpen));
        OnPropertyChanged(nameof(IsPaletteEmpty));
        OnPropertyChanged(nameof(IsPaletteSearching));
        OnPropertyChanged(nameof(IsPaletteSearchFailed));
        OnPropertyChanged(nameof(PaletteHint));
        RebuildPaletteEntries(resetSelection: true);
    }

    [RelayCommand]
    private void ClosePalette()
    {
        if (!_isPaletteOpen)
        {
            return;
        }

        CancelPaletteSearch();
        _isPaletteOpen = false;
        _paletteSearching = false;
        _paletteSearchFailed = false;
        OnPropertyChanged(nameof(IsPaletteOpen));
        OnPropertyChanged(nameof(IsPaletteEmpty));
        OnPropertyChanged(nameof(IsPaletteSearching));
        OnPropertyChanged(nameof(IsPaletteSearchFailed));
        OnPropertyChanged(nameof(PaletteHint));
    }

    [RelayCommand]
    private void TogglePalette()
    {
        if (_isPaletteOpen)
        {
            ClosePalette();
        }
        else
        {
            OpenPalette();
        }
    }

    /// <summary>Moves the keyboard cursor by <paramref name="delta"/>, skipping disabled rows.</summary>
    [RelayCommand]
    private void MovePaletteSelection(int delta)
    {
        if (!_isPaletteOpen || _paletteEntries.Count == 0 || delta == 0)
        {
            return;
        }

        var step = Math.Sign(delta);
        var index = _paletteSelectedIndex;
        if (index < 0 || index >= _paletteEntries.Count)
        {
            index = step > 0 ? -1 : _paletteEntries.Count;
        }

        var next = index + step;
        while (next >= 0 && next < _paletteEntries.Count && !_paletteEntries[next].IsEnabled)
        {
            next += step;
        }

        if (next < 0 || next >= _paletteEntries.Count)
        {
            return;
        }

        ApplyPaletteSelection(next);
    }

    [RelayCommand]
    private void RunSelectedPaletteEntry()
    {
        if (!_isPaletteOpen || _paletteSelectedIndex < 0 || _paletteSelectedIndex >= _paletteEntries.Count)
        {
            return;
        }

        RunPaletteEntry(_paletteEntries[_paletteSelectedIndex]);
    }

    [RelayCommand]
    private void RunPaletteEntry(PaletteEntry? entry)
    {
        if (!_isPaletteOpen || entry is null || !entry.IsEnabled)
        {
            return;
        }

        ClosePalette();
        entry.Run?.Invoke();
    }

    private void OnPaletteQueryChanged()
    {
        CancelPaletteSearch();
        _paletteSearchFailed = false;
        _paletteTaskHits = [];
        var text = _paletteQuery.Trim();
        if (text.Length == 0)
        {
            RebuildPaletteEntries(resetSelection: true);
            SetPaletteSearching(false);
            return;
        }

        var workspaceKey = _snapshot?.WorkspaceKey;
        var projectId = _snapshot?.SelectedProject?.Id;
        if (_taskSearchSource is not null && workspaceKey is not null && projectId is Guid project)
        {
            _paletteTaskHits = SearchLoadedTasks(text);
            _paletteSearchFailed = false;
            var generation = ++_paletteSearchGeneration;
            var cts = new CancellationTokenSource();
            _paletteSearchCts = cts;
            SetPaletteSearching(true);
            RebuildPaletteEntries(resetSelection: true);
            _ = SearchPaletteTasksAfterDebounceAsync(
                _taskSearchSource,
                workspaceKey,
                project,
                text,
                generation,
                cts);
            return;
        }

        _paletteTaskHits = SearchLoadedTasks(text);
        RebuildPaletteEntries(resetSelection: true);
        SetPaletteSearching(false);
    }

    private async Task SearchPaletteTasksAfterDebounceAsync(
        ITaskerTaskSearchSource source,
        string workspaceKey,
        Guid projectId,
        string text,
        int generation,
        CancellationTokenSource cts)
    {
        try
        {
            if (_taskSearchDebounce > TimeSpan.Zero)
            {
                await Task.Delay(_taskSearchDebounce, cts.Token);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }

        if (cts.IsCancellationRequested || generation != _paletteSearchGeneration || !_isPaletteOpen)
        {
            return;
        }

        await SearchPaletteTasksAsync(source, workspaceKey, projectId, text, generation, cts);
    }

    private async Task SearchPaletteTasksAsync(
        ITaskerTaskSearchSource source,
        string workspaceKey,
        Guid projectId,
        string text,
        int generation,
        CancellationTokenSource cts)
    {
        IReadOnlyList<TaskerTaskSearchHit>? hits = null;
        var failed = false;
        try
        {
            hits = await source.SearchTasksAsync(workspaceKey, projectId, text, PaletteTaskLimit, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            failed = true;
        }

        if (cts.IsCancellationRequested || generation != _paletteSearchGeneration || !_isPaletteOpen)
        {
            return;
        }

        if (ReferenceEquals(_paletteSearchCts, cts))
        {
            _paletteSearchCts = null;
        }

        cts.Dispose();
        if (hits is not null)
        {
            _paletteTaskHits = hits
                .Select(MapPaletteHit)
                .Where(hit => hit is not null)
                .Select(hit => hit!)
                .ToArray();
            _paletteSearchFailed = false;
        }
        else
        {
            // null means the client has no task search; keep the local rows. An exception is a
            // real failure: keep the local rows too, but show the failure in the hint line.
            _paletteSearchFailed = failed;
        }

        // Publish the finished result before clearing the searching flag: a waiter that
        // sees IsPaletteSearching == false must also see the rebuilt PaletteEntries.
        RebuildPaletteEntries(preserveSelection: true);
        _paletteSearching = false;
        OnPropertyChanged(nameof(IsPaletteSearching));
        OnPropertyChanged(nameof(IsPaletteSearchFailed));
        OnPropertyChanged(nameof(PaletteHint));
    }

    private PaletteTaskHit? MapPaletteHit(TaskerTaskSearchHit hit)
    {
        if (hit.Task is null)
        {
            return null;
        }

        return new PaletteTaskHit(
            hit.Task.Id,
            hit.Task.Title,
            PaletteReference(hit.Task),
            PaletteStatusName(hit.Task.StatusId),
            hit.SnippetText,
            hit.Score);
    }

    private IReadOnlyList<PaletteTaskHit> SearchLoadedTasks(string text)
    {
        if (_taskListRows.Count == 0)
        {
            return [];
        }

        var descriptions = new Dictionary<Guid, string?>();
        if (_rowsSource is not null)
        {
            foreach (var task in _rowsSource.Tasks)
            {
                descriptions[task.Id] = task.Description;
            }
        }

        var scored = new List<(PaletteTaskHit Hit, int Order)>();
        var order = 0;
        foreach (var row in _taskListRows)
        {
            order++;
            if (!row.IsTask || row.TaskId is not Guid id)
            {
                continue;
            }

            descriptions.TryGetValue(id, out var description);
            var haystack = row.Title + " " + row.Reference + " " + (description ?? string.Empty);
            var score = PaletteMatcher.Score(text, haystack);
            if (score <= 0)
            {
                continue;
            }

            scored.Add((new PaletteTaskHit(id, row.Title, row.Reference, null, null, score), order));
        }

        return scored
            .OrderByDescending(item => item.Hit.Score)
            .ThenBy(item => item.Order)
            .Take(PaletteTaskLimit)
            .Select(item => item.Hit)
            .ToArray();
    }

    private void SetPaletteSearching(bool searching)
    {
        if (_paletteSearching == searching)
        {
            return;
        }

        _paletteSearching = searching;
        OnPropertyChanged(nameof(IsPaletteSearching));
        OnPropertyChanged(nameof(PaletteHint));
    }

    private void RebuildPaletteEntries(bool resetSelection = false, bool preserveSelection = false)
    {
        var anchorId = preserveSelection && !resetSelection &&
                       _paletteSelectedIndex >= 0 && _paletteSelectedIndex < _paletteEntries.Count
            ? _paletteEntries[_paletteSelectedIndex].Id
            : null;

        var commands = BuildPaletteCommands();
        var text = _paletteQuery.Trim();
        List<PaletteEntry> entries;
        string header;
        if (text.Length == 0)
        {
            entries = [.. commands];
            header = T(L10nKeys.PaletteCommands);
        }
        else
        {
            var matched = PaletteMatcher.Rank(commands, text).ToList();
            var taskEntries = _paletteTaskHits.Select(CreatePaletteTaskEntry).ToList();
            entries = [.. taskEntries, .. matched];
            header = entries.Count == 0
                ? string.Empty
                : taskEntries.Count > 0 && matched.Count > 0
                ? T(L10nKeys.PaletteCommandsAndTasks)
                : taskEntries.Count > 0
                    ? T(L10nKeys.PaletteTasks)
                    : T(L10nKeys.PaletteCommands);
        }

        _paletteEntries = entries;
        _paletteHeader = header;
        OnPropertyChanged(nameof(PaletteEntries));
        OnPropertyChanged(nameof(PaletteHeader));
        OnPropertyChanged(nameof(HasPaletteEntries));
        OnPropertyChanged(nameof(IsPaletteEmpty));

        int index;
        if (resetSelection)
        {
            index = -1;
        }
        else if (anchorId is not null)
        {
            index = entries.FindIndex(entry => entry.Id == anchorId);
        }
        else
        {
            index = Math.Min(_paletteSelectedIndex, entries.Count - 1);
        }

        if (index < 0 || index >= entries.Count || !entries[index].IsEnabled)
        {
            index = entries.FindIndex(entry => entry.IsEnabled);
        }

        if (index < 0)
        {
            index = entries.Count > 0 ? 0 : -1;
        }

        ApplyPaletteSelection(index);
    }

    private void ApplyPaletteSelection(int index)
    {
        _paletteSelectedIndex = index;
        for (var i = 0; i < _paletteEntries.Count; i++)
        {
            _paletteEntries[i].IsSelected = i == index;
        }

        OnPropertyChanged(nameof(PaletteSelectedIndex));
    }

    private void CancelPaletteSearch()
    {
        _paletteSearchGeneration++;
        var cts = _paletteSearchCts;
        _paletteSearchCts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private IReadOnlyList<PaletteEntry> BuildPaletteCommands()
    {
        var entries = new List<PaletteEntry>();
        if (CanOpenCreateTask)
        {
            entries.Add(new PaletteEntry
            {
                Id = "create-task",
                Title = CreateTaskActionLabel,
                Detail = T(L10nKeys.PaletteKindAction),
                Icon = MockupIconKind.Plus,
                Keywords = "create new task",
                Shortcut = "Ctrl+N",
                Run = () => OpenCreateTaskCommand.Execute(null),
            });
        }

        entries.Add(GoToSectionEntry(AppSection.Tasks, SectionTasks, MockupIconKind.List, "tasks"));
        entries.Add(GoToSectionEntry(AppSection.Boards, SectionBoards, MockupIconKind.Board, "boards"));
        entries.Add(GoToSectionEntry(AppSection.Settings, SectionSettings, MockupIconKind.Gear, "settings"));
        entries.Add(GoToSectionEntry(AppSection.Admin, SectionAdmin, MockupIconKind.Shield, "admin panel"));
        entries.Add(new PaletteEntry
        {
            Id = "open-folder",
            Title = WorkspaceOpenLabel,
            Detail = T(L10nKeys.PaletteKindWorkspace),
            Icon = MockupIconKind.Folder,
            Keywords = "open folder workspace",
            Run = () => OpenFolderCommand.Execute(null),
        });
        entries.Add(new PaletteEntry
        {
            Id = "app-settings",
            Title = T(L10nKeys.PaletteAppSettings),
            Detail = T(L10nKeys.PaletteKindSettings),
            Icon = MockupIconKind.Gear,
            Keywords = "settings application autostart notifications tray",
            Run = () => OpenAppSettingsCommand.Execute(null),
        });
        if (IsTaskListVisible)
        {
            entries.Add(new PaletteEntry
            {
                Id = "task-list-filters",
                Title = T(L10nKeys.TaskListFilter),
                Detail = T(L10nKeys.PaletteKindView),
                Icon = MockupIconKind.Search,
                Keywords = "filter filters status type field",
                Run = () => ToggleTaskListFiltersPopoverCommand.Execute(null),
            });
        }

        var targetTheme = SelectedTheme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark;
        entries.Add(new PaletteEntry
        {
            Id = "theme-switch",
            Title = string.Format(
                T(L10nKeys.PaletteThemeSwitch),
                T(targetTheme == AppTheme.Dark ? L10nKeys.PaletteThemeDark : L10nKeys.PaletteThemeLight)),
            Detail = T(L10nKeys.PaletteKindView),
            Icon = MockupIconKind.Pen,
            Keywords = "theme dark light appearance",
            Run = () => SetThemeCommand.Execute(targetTheme),
        });
        if (SelectedTheme != AppTheme.System)
        {
            entries.Add(new PaletteEntry
            {
                Id = "theme-system",
                Title = T(L10nKeys.PaletteThemeSystem),
                Detail = T(L10nKeys.PaletteKindView),
                Icon = MockupIconKind.Gear,
                Keywords = "theme system appearance",
                Run = () => SetThemeCommand.Execute(AppTheme.System),
            });
        }

        foreach (var option in new[] { AppLanguage.System, AppLanguage.Ru, AppLanguage.En })
        {
            if (option == SelectedLanguage)
            {
                continue;
            }

            entries.Add(new PaletteEntry
            {
                Id = "language:" + option,
                Title = string.Format(T(L10nKeys.PaletteLanguage), PaletteLanguageLabel(option)),
                Detail = T(L10nKeys.PaletteKindView),
                Icon = MockupIconKind.Account,
                Keywords = "language locale interface",
                Run = () => SetLanguageCommand.Execute(option),
            });
        }

        var currentProjectId = _snapshot?.SelectedProject?.Id;
        foreach (var project in Projects)
        {
            if (project.Id == currentProjectId)
            {
                continue;
            }

            entries.Add(new PaletteEntry
            {
                Id = "project:" + project.Id,
                Title = string.Format(T(L10nKeys.PaletteProject), project.Name),
                Detail = T(L10nKeys.PaletteKindProject),
                Icon = MockupIconKind.Folder,
                Keywords = "project switch",
                Run = () => SelectProjectCommand.Execute(project),
            });
        }

        foreach (var board in _snapshot?.SelectedProject?.Boards ?? [])
        {
            entries.Add(new PaletteEntry
            {
                Id = "board-open:" + board.Id,
                Title = string.Format(T(L10nKeys.PaletteBoardOpen), board.Name),
                Detail = T(L10nKeys.PaletteKindBoard),
                Icon = MockupIconKind.Board,
                Keywords = "board open kanban",
                Run = () => SelectBoardCommand.Execute(board.Id),
            });
        }

        return entries;
    }

    private PaletteEntry GoToSectionEntry(AppSection section, string title, MockupIconKind icon, string keywords)
    {
        return new PaletteEntry
        {
            Id = "go:" + section,
            Title = string.Format(T(L10nKeys.PaletteGoTo), title),
            Detail = T(section == AppSection.Settings ? L10nKeys.PaletteKindSettings : L10nKeys.PaletteKindGo),
            Icon = icon,
            Keywords = keywords + " " + section.ToString().ToLowerInvariant(),
            Run = () => SelectSectionCommand.Execute(section),
        };
    }

    private string PaletteLanguageLabel(AppLanguage language)
    {
        return language switch
        {
            AppLanguage.Ru => LanguageRuLabel,
            AppLanguage.En => LanguageEnLabel,
            _ => LanguageSystemLabel,
        };
    }

    private PaletteEntry CreatePaletteTaskEntry(PaletteTaskHit hit)
    {
        return new PaletteEntry
        {
            Id = "task:" + hit.Id,
            Title = hit.Title,
            Reference = hit.Reference,
            Detail = hit.Detail,
            Icon = MockupIconKind.Check,
            Keywords = "task",
            Snippet = hit.Snippet,
            Run = () => _ = OpenTaskFromPaletteAsync(hit.Id),
        };
    }

    private async Task OpenTaskFromPaletteAsync(Guid taskId)
    {
        if (taskId == Guid.Empty)
        {
            return;
        }

        SelectedSection = AppSection.Tasks;
        _taskCardOriginSection = AppSection.Tasks;
        _taskHistory.Clear();
        await LoadTaskCardAsync(taskId);
    }

    private string PaletteReference(TaskerTaskSummary task)
    {
        var series = _snapshot?.TaskList?.Series;
        foreach (var number in task.SeriesNumbers)
        {
            var prefix = series?.FirstOrDefault(candidate => candidate.Id == number.SeriesId)?.Prefix;
            if (!string.IsNullOrEmpty(prefix))
            {
                return prefix + "-" + number.Number;
            }
        }

        return "#" + task.Id.ToString("N")[..8];
    }

    private string? PaletteStatusName(Guid statusId)
    {
        return _snapshot?.TaskList?.Statuses.FirstOrDefault(status => status.Id == statusId)?.Name;
    }
}
