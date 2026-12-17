using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Tests;

public sealed class MainWindowViewModelTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-desktop-vm-tests-" + Guid.NewGuid().ToString("N"));

    private DesktopSettingsStore NewStore() => new(Path.Combine(_directory, "desktop.json"));

    [Fact]
    public void Section_navigation_updates_selection_and_persists()
    {
        var store = NewStore();
        var vm = new MainWindowViewModel(new DesktopSettings(), store, systemCulture: "en-US");

        Assert.True(vm.IsTasksSelected);
        Assert.Equal("All tasks", vm.CurrentBreadcrumbTitle);

        vm.SelectSectionCommand.Execute(AppSection.Boards);

        Assert.True(vm.IsBoardsSelected);
        Assert.False(vm.IsTasksSelected);
        Assert.Equal("Boards", vm.CurrentBreadcrumbTitle);
        Assert.Equal(AppSection.Boards, store.Load().Section);
    }

    [Fact]
    public void Theme_change_raises_event_and_persists()
    {
        var store = NewStore();
        var vm = new MainWindowViewModel(new DesktopSettings(), store, systemCulture: "en-US");
        AppTheme? observed = null;
        vm.ThemeChanged += (_, theme) => observed = theme;

        vm.SetThemeCommand.Execute(AppTheme.Light);

        Assert.Equal(AppTheme.Light, observed);
        Assert.True(vm.IsThemeLight);
        Assert.False(vm.IsThemeSystem);
        Assert.Equal(AppTheme.Light, store.Load().Theme);
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, ThemeManager.ToVariant(vm.SelectedTheme));
    }

    [Fact]
    public void Language_change_recomputes_localized_properties()
    {
        var store = NewStore();
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.Ru },
            store,
            workspaceName: "TaskerNew");
        var changed = new List<string?>();
        vm.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        vm.SetLanguageCommand.Execute(AppLanguage.En);

        Assert.Equal(Language.En, vm.CurrentLanguage);
        Assert.Equal("EN", vm.LanguageLabel);
        Assert.Equal("Tasks", vm.SectionTasks);
        Assert.Equal("All tasks", vm.CurrentBreadcrumbTitle);
        Assert.Equal("No projects", vm.ProjectName);
        Assert.Equal("No open workspace", vm.ContentMessage);
        Assert.Equal("Open folder…", vm.WorkspaceOpenLabel);
        Assert.Contains(nameof(vm.SectionTasks), changed);
        Assert.Contains(nameof(vm.ContentMessage), changed);
        Assert.Equal(AppLanguage.En, store.Load().Language);

        vm.SetLanguageCommand.Execute(AppLanguage.Ru);
        Assert.Equal("Задачи", vm.SectionTasks);
        Assert.Equal("Все задачи", vm.CurrentBreadcrumbTitle);
    }

    [Fact]
    public void Sidebar_toggle_is_persisted()
    {
        var store = NewStore();
        var vm = new MainWindowViewModel(new DesktopSettings(), store, systemCulture: "en-US");

        Assert.False(vm.IsSidebarHidden);
        vm.ToggleSidebarCommand.Execute(null);

        Assert.True(vm.IsSidebarHidden);
        Assert.False(vm.SidebarVisible);
        Assert.Equal("Show sidebar", vm.SidebarToggleHelp);
        Assert.False(store.Load().SidebarVisible);
    }

    [Fact]
    public void Workspace_tab_can_be_closed_and_window_title_falls_back_to_app_name()
    {
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            NewStore(),
            workspaceName: "TaskerNew");

        Assert.True(vm.HasWorkspace);
        Assert.Equal("TaskerNew", vm.WindowTitle);
        Assert.Equal("TaskerNew", vm.WorkspaceTabTitle);

        vm.CloseWorkspaceTabCommand.Execute(null);

        Assert.False(vm.HasWorkspace);
        Assert.Equal("Tasker", vm.WindowTitle);
        Assert.Equal(string.Empty, vm.WorkspaceTabTitle);
    }

    [Fact]
    public async Task Snapshot_populates_sidebar_and_persists_workspace_and_project()
    {
        var store = NewStore();
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var board = new TaskerBoardSummary(Guid.NewGuid(), "Roadmap");
        var project = new TaskerProjectDetails(
            projectId,
            "Tasker",
            "v1",
            new TaskerProjectStats(263, 1, 6, 1, 3, 1, 6),
            [board]);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            project,
            null);
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot));
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            store,
            systemCulture: "en-US",
            workspaceSource: source);

        await vm.RefreshNowAsync();

        Assert.Equal("Tasker", vm.ProjectName);
        Assert.Equal("T", vm.LogoLetter);
        Assert.Equal("263", vm.TaskCountText);
        Assert.Equal("Roadmap", Assert.Single(vm.Boards).Name);
        Assert.True(vm.HasBoards);
        Assert.True(vm.HasProjects);
        Assert.Equal("running", vm.DaemonStatusText);
        Assert.True(vm.IsDaemonRunning);
        Assert.False(vm.IsDaemonStopped);
        Assert.Equal(string.Empty, vm.ContentMessage);
        Assert.False(vm.HasContentMessage);
        Assert.True(vm.HasWorkspace);
        Assert.Equal("TaskerNew", vm.WindowTitle);
        Assert.Equal("TaskerNew", vm.WorkspaceTabTitle);
        var saved = store.Load();
        Assert.Equal(@"D:\work\TaskerNew", saved.WorkspacePath);
        Assert.Equal(projectId, saved.ProjectId);
    }

    [Fact]
    public async Task Stopped_daemon_shows_error_state_and_message()
    {
        var store = NewStore();
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(TaskerWorkspaceSnapshot.Stopped("offline")));
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            store,
            systemCulture: "en-US",
            workspaceSource: source);

        await vm.RefreshNowAsync();

        Assert.Equal(TaskerDaemonState.Stopped, vm.DaemonState);
        Assert.Equal("not running", vm.DaemonStatusText);
        Assert.True(vm.IsDaemonStopped);
        Assert.Equal("not running", vm.ContentMessage);
        Assert.True(vm.HasContentMessage);
        Assert.Equal("No projects", vm.ProjectName);
        Assert.Equal(string.Empty, vm.TaskCountText);
    }

    [Fact]
    public async Task Project_selection_refreshes_stats_and_persists_project_id()
    {
        var store = NewStore();
        var first = new TaskerProjectSummary(Guid.NewGuid(), "Tasker", "v1");
        var second = new TaskerProjectSummary(Guid.NewGuid(), "Demo", "v2");
        var source = new DelegateWorkspaceSource((_, preferredId) =>
        {
            var selected = preferredId == second.Id ? second : first;
            var details = new TaskerProjectDetails(
                selected.Id,
                selected.Name,
                selected.Version,
                new TaskerProjectStats(selected.Id == first.Id ? 263 : 7, 0, 6, 1, 3, 1, 6),
                []);
            return Task.FromResult(new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "e3d50752",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [first, second],
                details,
                null));
        });
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En },
            store,
            systemCulture: "en-US",
            workspaceSource: source);
        await vm.RefreshNowAsync();
        Assert.Equal("Tasker", vm.ProjectName);
        Assert.Equal("263", vm.TaskCountText);

        await vm.SelectProjectCommand.ExecuteAsync(second);

        Assert.Equal(second.Id, source.Calls.Last().PreferredProjectId);
        Assert.Equal("Demo", vm.ProjectName);
        Assert.Equal("D", vm.LogoLetter);
        Assert.Equal("7", vm.TaskCountText);
        Assert.Equal(second.Id, store.Load().ProjectId);
    }

    [Fact]
    public async Task Polling_refreshes_and_stops_on_dispose()
    {
        var calls = 0;
        var reachedTwo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            if (Interlocked.Increment(ref calls) >= 2)
            {
                reachedTwo.TrySetResult();
            }

            return Task.FromResult(TaskerWorkspaceSnapshot.Stopped());
        });
        var vm = new MainWindowViewModel(
            new DesktopSettings(),
            NewStore(),
            workspaceSource: source,
            pollInterval: TimeSpan.FromMilliseconds(20));

        vm.Start();
        var completed = await Task.WhenAny(reachedTwo.Task, Task.Delay(2000));
        Assert.Same(reachedTwo.Task, completed);
        await vm.DisposeAsync();
        var afterDispose = Volatile.Read(ref calls);
        await Task.Delay(100);

        Assert.Equal(afterDispose, Volatile.Read(ref calls));
        Assert.True(source.Disposed);
    }

    [Theory]
    [InlineData(new[] { "--workspace", @"C:\work\TaskerNew\.tasker" }, "TaskerNew", false)]
    [InlineData(new[] { "--smoke-test" }, null, true)]
    [InlineData(new[] { "--workspace=C:\\work\\Demo", "--smoke-test" }, "Demo", true)]
    public void Launch_options_parse(string[] args, string? expectedName, bool smoke)
    {
        var options = DesktopLaunchOptions.Parse(args);

        Assert.Equal(expectedName, options.WorkspaceName);
        Assert.Equal(smoke, options.SmokeTest);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private sealed class DelegateWorkspaceSource : ITaskerWorkspaceSource, IAsyncDisposable
    {
        private readonly Func<string?, Guid?, Task<TaskerWorkspaceSnapshot>> _refresh;

        public DelegateWorkspaceSource(Func<string?, Guid?, Task<TaskerWorkspaceSnapshot>> refresh)
        {
            _refresh = refresh;
        }

        public List<(string? WorkspacePath, Guid? PreferredProjectId)> Calls { get; } = [];

        public bool Disposed { get; private set; }

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((preferredWorkspacePath, preferredProjectId));
            return _refresh(preferredWorkspacePath, preferredProjectId);
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
