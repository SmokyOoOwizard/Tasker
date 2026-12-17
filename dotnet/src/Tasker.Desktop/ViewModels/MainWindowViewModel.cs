using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly DesktopSettingsStore _store;
    private readonly LocalizationService _localization;
    private readonly ITaskerWorkspaceSource? _workspaceSource;
    private readonly string? _systemCulture;
    private readonly TimeSpan _pollInterval;
    private readonly string? _fixedRequestedWorkspacePath;
    private string? _selectedWorkspacePath;
    private string? _workspaceName;
    private string? _dismissedWorkspacePath;
    private Guid? _preferredProjectId;
    private TaskerWorkspaceSnapshot? _snapshot;
    private TaskerTaskListData? _rowsSource;
    private Language? _rowsLanguage;
    private IReadOnlyList<TaskListRow> _taskListRows = [];
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;

    [ObservableProperty]
    private AppSection _selectedSection;

    [ObservableProperty]
    private AppTheme _selectedTheme;

    [ObservableProperty]
    private AppLanguage _selectedLanguage;

    [ObservableProperty]
    private bool _sidebarVisible;

    public MainWindowViewModel(
        DesktopSettings settings,
        DesktopSettingsStore store,
        string? workspaceName = null,
        string? systemCulture = null,
        ITaskerWorkspaceSource? workspaceSource = null,
        string? requestedWorkspacePath = null,
        TimeSpan? pollInterval = null)
    {
        _store = store;
        _workspaceName = workspaceName;
        _systemCulture = systemCulture;
        _workspaceSource = workspaceSource;
        _fixedRequestedWorkspacePath = string.IsNullOrWhiteSpace(requestedWorkspacePath)
            ? null
            : requestedWorkspacePath;
        _selectedWorkspacePath = settings.WorkspacePath;
        _preferredProjectId = settings.ProjectId;
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(2);
        _localization = new LocalizationService(settings.Language, systemCulture);
        _selectedSection = settings.Section;
        _selectedTheme = settings.Theme;
        _selectedLanguage = settings.Language;
        _sidebarVisible = settings.SidebarVisible;
    }

    public event EventHandler<AppTheme>? ThemeChanged;

    public Language CurrentLanguage => _localization.Language;

    public string LanguageLabel => _localization.LanguageCode;

    public bool HasWorkspace => _workspaceName is not null;

    public string WindowTitle => _workspaceName ?? AppName;

    public string WorkspaceTabTitle => _workspaceName ?? string.Empty;

    public string AppName => T(L10nKeys.AppName);

    public IReadOnlyList<TaskerProjectSummary> Projects => _snapshot?.Projects ?? [];

    public IReadOnlyList<TaskerBoardSummary> Boards => _snapshot?.SelectedProject?.Boards ?? [];

    public bool HasBoards => Boards.Count > 0;

    public bool HasProjects => Projects.Count > 0;

    public IReadOnlyList<TaskListRow> TaskListRows => _taskListRows;

    public bool IsTaskListVisible =>
        SelectedSection == AppSection.Tasks && _taskListRows.Count > 0;

    public string ProjectName => _snapshot?.SelectedProject?.Name ?? T(L10nKeys.ProjectNone);

    public string LogoLetter
    {
        get
        {
            var name = _snapshot?.SelectedProject?.Name;
            return string.IsNullOrWhiteSpace(name)
                ? T(L10nKeys.AppLogoLetter).ToUpperInvariant()
                : name[..1].ToUpperInvariant();
        }
    }

    public string TaskCountText =>
        _snapshot?.SelectedProject?.Stats.Tasks.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    public string SidebarProjectTooltip => T(L10nKeys.SidebarProject);

    public string SearchLabel => T(L10nKeys.SidebarSearch);

    public string SearchShortcut => T(L10nKeys.SidebarSearchShortcut);

    public string SectionTasks => T(L10nKeys.SectionTasks);

    public string SectionBoards => T(L10nKeys.SectionBoards);

    public string SectionSettings => T(L10nKeys.SectionSettings);

    public string SectionAdmin => T(L10nKeys.SectionAdmin);

    public string TaskListTitle => T(L10nKeys.TaskListTitle);

    public string SidebarProfile => T(L10nKeys.SidebarProfile);

    public string SidebarLanguageTooltip => T(L10nKeys.SidebarLanguage);

    public string ThemeMenuLabel => T(L10nKeys.AppSettingsTheme);

    public string SidebarShowLabel => T(L10nKeys.SidebarShow);

    public string WorkspaceOpenLabel => T(L10nKeys.WorkspaceOpen);

    public string TabCloseHelp => T(L10nKeys.WorkspaceCloseTab);

    public string DaemonTitle => T(L10nKeys.DaemonTitle);

    public TaskerDaemonState DaemonState => _snapshot?.State ?? TaskerDaemonState.Starting;

    public string DaemonStatusText => DaemonState switch
    {
        TaskerDaemonState.Running => T(L10nKeys.DaemonRunning),
        TaskerDaemonState.Starting => T(L10nKeys.DaemonStarting),
        _ => T(L10nKeys.DaemonStopped),
    };

    public bool IsDaemonRunning => DaemonState == TaskerDaemonState.Running;

    public bool IsDaemonStarting => DaemonState == TaskerDaemonState.Starting;

    public bool IsDaemonStopped => DaemonState is TaskerDaemonState.Stopped or TaskerDaemonState.Error;

    public string ContentMessage
    {
        get
        {
            if (_workspaceSource is null)
            {
                return T(L10nKeys.OverviewNoWorkspace);
            }

            var snapshot = _snapshot;
            if (snapshot is null)
            {
                return T(L10nKeys.LiveConnecting);
            }

            return snapshot.State switch
            {
                TaskerDaemonState.Starting => T(L10nKeys.LiveConnecting),
                TaskerDaemonState.Stopped => T(L10nKeys.DaemonStopped),
                TaskerDaemonState.Error => T(L10nKeys.OverviewLoadFailed),
                _ when snapshot.WorkspacePath is null => T(L10nKeys.OverviewNoWorkspace),
                _ when !string.Equals(snapshot.WorkspaceState, "open", StringComparison.OrdinalIgnoreCase) =>
                    string.Equals(snapshot.WorkspaceState, "opening", StringComparison.OrdinalIgnoreCase)
                        ? T(L10nKeys.WorkspaceOpening)
                        : T(L10nKeys.WorkspaceFailed),
                _ when snapshot.SelectedProject is null => T(L10nKeys.OverviewNoProjects),
                _ when SelectedSection == AppSection.Tasks && snapshot.TaskList is { Tasks.Count: 0 } =>
                    T(L10nKeys.TaskListEmptyProject),
                _ => string.Empty,
            };
        }
    }

    public bool HasContentMessage => ContentMessage.Length > 0;

    public string BreadcrumbSeparator => T(L10nKeys.BreadcrumbSeparator);

    public string LanguageSystemLabel => T(L10nKeys.LanguageSystem);

    public string LanguageRuLabel => T(L10nKeys.LanguageRu);

    public string LanguageEnLabel => T(L10nKeys.LanguageEn);

    public string ThemeSystemLabel => T(L10nKeys.ThemeSystem);

    public string ThemeLightLabel => T(L10nKeys.ThemeLight);

    public string ThemeDarkLabel => T(L10nKeys.ThemeDark);

    public bool IsTasksSelected => SelectedSection == AppSection.Tasks;

    public bool IsBoardsSelected => SelectedSection == AppSection.Boards;

    public bool IsSettingsSelected => SelectedSection == AppSection.Settings;

    public bool IsAdminSelected => SelectedSection == AppSection.Admin;

    public bool IsSidebarHidden => !SidebarVisible;

    public string SidebarToggleHelp => T(SidebarVisible ? L10nKeys.SidebarHide : L10nKeys.SidebarShow);

    public string CurrentBreadcrumbTitle => SelectedSection switch
    {
        AppSection.Tasks => TaskListTitle,
        AppSection.Boards => SectionBoards,
        AppSection.Settings => SectionSettings,
        AppSection.Admin => SectionAdmin,
        _ => AppName,
    };

    public bool IsThemeSystem => SelectedTheme == AppTheme.System;

    public bool IsThemeLight => SelectedTheme == AppTheme.Light;

    public bool IsThemeDark => SelectedTheme == AppTheme.Dark;

    public bool IsLanguageSystem => SelectedLanguage == AppLanguage.System;

    public bool IsLanguageRu => SelectedLanguage == AppLanguage.Ru;

    public bool IsLanguageEn => SelectedLanguage == AppLanguage.En;

    public void Start()
    {
        if (_workspaceSource is null || _pollTask is not null)
        {
            return;
        }

        _pollCts = new CancellationTokenSource();
        _pollTask = PollAsync(_pollCts.Token);
    }

    public async Task RefreshNowAsync(CancellationToken cancellationToken = default)
    {
        if (_workspaceSource is null)
        {
            return;
        }

        try
        {
            var snapshot = await _workspaceSource.RefreshAsync(
                _fixedRequestedWorkspacePath ?? _selectedWorkspacePath,
                _preferredProjectId,
                cancellationToken);
            ApplySnapshot(snapshot);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            ApplySnapshot(new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Error,
                null,
                null,
                _snapshot?.WorkspaceKey,
                _snapshot?.WorkspacePath,
                _snapshot?.WorkspaceState,
                _snapshot?.WorkspaceError,
                _snapshot?.Projects ?? [],
                null,
                exception.Message));
        }
    }

    public async ValueTask DisposeAsync()
    {
        var cts = _pollCts;
        var poll = _pollTask;
        _pollCts = null;
        _pollTask = null;
        if (cts is not null)
        {
            cts.Cancel();
        }

        if (poll is not null)
        {
            try
            {
                await poll;
            }
            catch (OperationCanceledException)
            {
            }
        }

        cts?.Dispose();
        if (_workspaceSource is IAsyncDisposable disposable)
        {
            await disposable.DisposeAsync();
        }
    }

    [RelayCommand]
    private void SelectSection(AppSection section)
    {
        SelectedSection = section;
    }

    [RelayCommand]
    private void SetTheme(AppTheme theme)
    {
        SelectedTheme = theme;
    }

    [RelayCommand]
    private void SetLanguage(AppLanguage language)
    {
        SelectedLanguage = language;
    }

    [RelayCommand]
    private void ToggleSidebar()
    {
        SidebarVisible = !SidebarVisible;
    }

    [RelayCommand]
    private void CloseWorkspaceTab()
    {
        _dismissedWorkspacePath = _selectedWorkspacePath;
        _workspaceName = null;
        OnPropertyChanged(nameof(HasWorkspace));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(WorkspaceTabTitle));
    }

    [RelayCommand]
    private async Task SelectProjectAsync(TaskerProjectSummary project)
    {
        if (_preferredProjectId == project.Id)
        {
            return;
        }

        _preferredProjectId = project.Id;
        SaveSettings();
        await RefreshNowAsync();
    }

    partial void OnSelectedSectionChanged(AppSection value)
    {
        SaveSettings();
        OnPropertyChanged(nameof(IsTasksSelected));
        OnPropertyChanged(nameof(IsBoardsSelected));
        OnPropertyChanged(nameof(IsSettingsSelected));
        OnPropertyChanged(nameof(IsAdminSelected));
        OnPropertyChanged(nameof(CurrentBreadcrumbTitle));
        OnPropertyChanged(nameof(IsTaskListVisible));
        OnPropertyChanged(nameof(ContentMessage));
        OnPropertyChanged(nameof(HasContentMessage));
    }

    partial void OnSelectedThemeChanged(AppTheme value)
    {
        SaveSettings();
        OnPropertyChanged(nameof(IsThemeSystem));
        OnPropertyChanged(nameof(IsThemeLight));
        OnPropertyChanged(nameof(IsThemeDark));
        ThemeChanged?.Invoke(this, value);
    }

    partial void OnSelectedLanguageChanged(AppLanguage value)
    {
        _localization.SetChoice(value, _systemCulture);
        SaveSettings();
        RefreshLocalization();
    }

    partial void OnSidebarVisibleChanged(bool value)
    {
        SaveSettings();
        OnPropertyChanged(nameof(IsSidebarHidden));
        OnPropertyChanged(nameof(SidebarToggleHelp));
    }

    private async Task PollAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RefreshNowAsync(cancellationToken);
            using var timer = new PeriodicTimer(_pollInterval);
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await RefreshNowAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void ApplySnapshot(TaskerWorkspaceSnapshot snapshot)
    {
        var previousWorkspacePath = _selectedWorkspacePath;
        var previousProjectId = _preferredProjectId;
        var previousWorkspaceName = _workspaceName;

        _snapshot = snapshot;
        var taskRowsChanged = RebuildTaskListRows();
        var settingsChanged = false;
        if (snapshot.WorkspacePath is not null && !PathEquals(snapshot.WorkspacePath, _selectedWorkspacePath))
        {
            _selectedWorkspacePath = snapshot.WorkspacePath;
            settingsChanged = true;
        }

        if (snapshot.SelectedProject is not null && _preferredProjectId != snapshot.SelectedProject.Id)
        {
            _preferredProjectId = snapshot.SelectedProject.Id;
            settingsChanged = true;
        }

        if (snapshot.WorkspacePath is not null &&
            !PathEquals(snapshot.WorkspacePath, _dismissedWorkspacePath))
        {
            _dismissedWorkspacePath = null;
            _workspaceName = WorkspaceNameFromPath(snapshot.WorkspacePath);
        }

        if (settingsChanged ||
            !PathEquals(previousWorkspacePath, _selectedWorkspacePath) ||
            previousProjectId != _preferredProjectId)
        {
            SaveSettings();
        }

        OnPropertyChanged(nameof(Projects));
        OnPropertyChanged(nameof(Boards));
        OnPropertyChanged(nameof(HasBoards));
        OnPropertyChanged(nameof(HasProjects));
        if (taskRowsChanged)
        {
            OnPropertyChanged(nameof(TaskListRows));
        }

        OnPropertyChanged(nameof(IsTaskListVisible));
        OnPropertyChanged(nameof(ProjectName));
        OnPropertyChanged(nameof(LogoLetter));
        OnPropertyChanged(nameof(TaskCountText));
        OnPropertyChanged(nameof(DaemonState));
        OnPropertyChanged(nameof(DaemonStatusText));
        OnPropertyChanged(nameof(IsDaemonRunning));
        OnPropertyChanged(nameof(IsDaemonStarting));
        OnPropertyChanged(nameof(IsDaemonStopped));
        OnPropertyChanged(nameof(ContentMessage));
        OnPropertyChanged(nameof(HasContentMessage));
        if (previousWorkspaceName != _workspaceName || !PathEquals(previousWorkspacePath, _selectedWorkspacePath))
        {
            OnPropertyChanged(nameof(HasWorkspace));
            OnPropertyChanged(nameof(WindowTitle));
            OnPropertyChanged(nameof(WorkspaceTabTitle));
        }
    }

    private static bool PathEquals(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second))
        {
            return string.IsNullOrWhiteSpace(first) && string.IsNullOrWhiteSpace(second);
        }

        try
        {
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            return string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)),
                comparison);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static string WorkspaceNameFromPath(string path)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        var name = Path.GetFileName(trimmed);
        if (string.Equals(name, ".tasker", StringComparison.OrdinalIgnoreCase))
        {
            name = Path.GetFileName(Path.GetDirectoryName(trimmed));
        }

        return string.IsNullOrWhiteSpace(name) ? trimmed : name;
    }

    private bool RebuildTaskListRows(bool force = false)
    {
        var data = _snapshot?.TaskList;
        var language = CurrentLanguage;
        if (!force && ReferenceEquals(data, _rowsSource) && _rowsLanguage == language)
        {
            return false;
        }

        _rowsSource = data;
        _rowsLanguage = language;
        var rows = BuildTaskListRows(data, language);
        if (rows.Count == _taskListRows.Count && rows.SequenceEqual(_taskListRows))
        {
            return false;
        }

        _taskListRows = rows;
        return true;
    }

    private static IReadOnlyList<TaskListRow> BuildTaskListRows(
        TaskerTaskListData? data,
        Language language)
    {
        if (data is null || data.Statuses.Count == 0)
        {
            return [];
        }

        var statusPlace = new Dictionary<Guid, int>();
        foreach (var statusSet in data.StatusSets)
        {
            for (var index = 0; index < statusSet.StatusIds.Count; index++)
            {
                var statusId = statusSet.StatusIds[index];
                if (!statusPlace.TryGetValue(statusId, out var current) || index < current)
                {
                    statusPlace[statusId] = index;
                }
            }
        }

        var orderedStatuses = data.Statuses
            .Select((status, index) => (Status: status, Index: index))
            .OrderBy(item => statusPlace.TryGetValue(item.Status.Id, out var place) ? place : int.MaxValue)
            .ThenBy(item => item.Index)
            .Select(item => item.Status)
            .ToArray();

        var prefixes = new Dictionary<Guid, string>();
        foreach (var series in data.Series)
        {
            prefixes[series.Id] = series.Prefix;
        }

        var rows = new List<TaskListRow>();
        for (var statusIndex = 0; statusIndex < orderedStatuses.Length; statusIndex++)
        {
            var status = orderedStatuses[statusIndex];
            var tasks = data.Tasks.Where(task => task.StatusId == status.Id).ToArray();
            if (tasks.Length == 0)
            {
                continue;
            }

            var glyph = ResolveStatusGlyph(status, statusIndex, orderedStatuses.Length);
            rows.Add(new TaskListRow(
                IsGroup: true,
                IsTask: false,
                Height: 34,
                DividerOpacity: 1,
                Title: status.Name,
                Reference: string.Empty,
                DateText: string.Empty,
                CountText: tasks.Length.ToString(CultureInfo.InvariantCulture),
                StatusColorHex: status.Color,
                Glyph: glyph,
                StatusId: status.Id));

            foreach (var task in tasks)
            {
                rows.Add(new TaskListRow(
                    IsGroup: false,
                    IsTask: true,
                    Height: 38,
                    DividerOpacity: 0.55,
                    Title: task.Title,
                    Reference: FormatReference(task, prefixes),
                    DateText: FormatShortDate(task.UpdatedAt, language),
                    CountText: string.Empty,
                    StatusColorHex: status.Color,
                    Glyph: glyph,
                    TaskId: task.Id,
                    StatusId: status.Id));
            }
        }

        return rows;
    }

    private static TaskStatusGlyph ResolveStatusGlyph(TaskerStatusSummary status, int index, int count)
    {
        if (!string.IsNullOrWhiteSpace(status.Icon) && IsNamedGlyph(status.Icon))
        {
            return TaskStatusGlyph.Named(status.Icon);
        }

        return TaskStatusGlyph.Positional(index, count);
    }

    private static bool IsNamedGlyph(string icon)
    {
        return icon is "dashed" or "empty" or "quarter" or "half" or "three" or "review"
            or "pause" or "blocked" or "done" or "cancel" or "flag" or "star";
    }

    private static string FormatReference(TaskerTaskSummary task, IReadOnlyDictionary<Guid, string> prefixes)
    {
        foreach (var number in task.SeriesNumbers)
        {
            if (prefixes.TryGetValue(number.SeriesId, out var prefix))
            {
                return $"{prefix}-{number.Number}";
            }
        }

        return "#" + task.Id.ToString("N")[..8];
    }

    private static string FormatShortDate(DateTimeOffset value, Language language)
    {
        var culture = CultureInfo.GetCultureInfo(language == Language.Ru ? "ru-RU" : "en-US");
        var local = value.ToLocalTime();
        return language == Language.Ru
            ? local.ToString("d MMM", culture)
            : local.ToString("MMM d", culture);
    }

    private string T(string key) => _localization.Get(key);

    private void SaveSettings()
    {
        _store.TrySave(new DesktopSettings
        {
            Theme = SelectedTheme,
            Language = SelectedLanguage,
            Section = SelectedSection,
            SidebarVisible = SidebarVisible,
            WorkspacePath = _selectedWorkspacePath,
            ProjectId = _preferredProjectId,
        });
    }

    private void RefreshLocalization()
    {
        var taskRowsChanged = RebuildTaskListRows(force: true);
        OnPropertyChanged(nameof(CurrentLanguage));
        OnPropertyChanged(nameof(LanguageLabel));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(AppName));
        OnPropertyChanged(nameof(ProjectName));
        OnPropertyChanged(nameof(LogoLetter));
        OnPropertyChanged(nameof(SidebarProjectTooltip));
        OnPropertyChanged(nameof(SearchLabel));
        OnPropertyChanged(nameof(SearchShortcut));
        OnPropertyChanged(nameof(SectionTasks));
        OnPropertyChanged(nameof(SectionBoards));
        OnPropertyChanged(nameof(SectionSettings));
        OnPropertyChanged(nameof(SectionAdmin));
        OnPropertyChanged(nameof(TaskListTitle));
        OnPropertyChanged(nameof(SidebarProfile));
        OnPropertyChanged(nameof(SidebarLanguageTooltip));
        OnPropertyChanged(nameof(ThemeMenuLabel));
        OnPropertyChanged(nameof(SidebarShowLabel));
        OnPropertyChanged(nameof(WorkspaceOpenLabel));
        OnPropertyChanged(nameof(TabCloseHelp));
        OnPropertyChanged(nameof(DaemonTitle));
        OnPropertyChanged(nameof(DaemonStatusText));
        OnPropertyChanged(nameof(ContentMessage));
        OnPropertyChanged(nameof(HasContentMessage));
        if (taskRowsChanged)
        {
            OnPropertyChanged(nameof(TaskListRows));
        }

        OnPropertyChanged(nameof(IsTaskListVisible));
        OnPropertyChanged(nameof(BreadcrumbSeparator));
        OnPropertyChanged(nameof(LanguageSystemLabel));
        OnPropertyChanged(nameof(LanguageRuLabel));
        OnPropertyChanged(nameof(LanguageEnLabel));
        OnPropertyChanged(nameof(ThemeSystemLabel));
        OnPropertyChanged(nameof(ThemeLightLabel));
        OnPropertyChanged(nameof(ThemeDarkLabel));
        OnPropertyChanged(nameof(SidebarToggleHelp));
        OnPropertyChanged(nameof(CurrentBreadcrumbTitle));
    }
}
