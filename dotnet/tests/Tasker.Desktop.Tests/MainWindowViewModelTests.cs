using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Tests;

public sealed partial class MainWindowViewModelTests : IDisposable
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

    [Fact]
    public async Task Task_list_rows_group_by_status_order_and_format_references_and_dates()
    {
        var store = NewStore();
        var projectId = Guid.NewGuid();
        var todo = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var review = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var empty = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var seriesId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var firstTask = Guid.NewGuid();
        var secondTask = Guid.NewGuid();
        var thirdTask = Guid.NewGuid();
        var firstUpdated = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        var taskList = new TaskerTaskListData(
            [
                new TaskerStatusSummary(empty, "Empty", "#808080", ""),
                new TaskerStatusSummary(review, "Review", "#E0A23B", "review"),
                new TaskerStatusSummary(todo, "Todo", "#2684FF", ""),
            ],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todo, review, empty])],
            [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
            [
                new TaskerTaskSummary(firstTask, "First task", todo, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 7)], firstUpdated),
                new TaskerTaskSummary(secondTask, "Second task", todo, Guid.NewGuid(), [], firstUpdated),
                new TaskerTaskSummary(thirdTask, "Under review", review, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 8)], firstUpdated),
            ]);
        var details = new TaskerProjectDetails(
            projectId,
            "Tasker",
            "v1",
            new TaskerProjectStats(3, 0, 3, 1, 1, 1, 6),
            []);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            details,
            null,
            taskList);
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot));
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            store,
            systemCulture: "en-US",
            workspaceSource: source);

        await vm.RefreshNowAsync();

        var groups = vm.TaskListRows.Where(row => row.IsGroup).ToArray();
        Assert.Equal(["Todo", "Review"], groups.Select(group => group.Title));
        Assert.Equal(["2", "1"], groups.Select(group => group.CountText));
        Assert.Equal(34, groups[0].Height);
        Assert.Equal("dashed", groups[0].Glyph.NamedIcon);
        Assert.Equal("review", groups[1].Glyph.NamedIcon);
        Assert.Equal(5, vm.TaskListRows.Count);
        Assert.DoesNotContain(vm.TaskListRows, row => row.IsGroup && row.Title == "Empty");
        Assert.True(vm.IsTaskListVisible);
        Assert.Equal(string.Empty, vm.ContentMessage);

        var firstRow = vm.TaskListRows.Single(row => row.TaskId == firstTask);
        Assert.Equal(38, firstRow.Height);
        Assert.Equal("TSK-7", firstRow.Reference);
        Assert.Equal("First task", firstRow.Title);
        Assert.Equal(0.55, firstRow.DividerOpacity);
        Assert.Equal(firstUpdated.ToLocalTime().ToString("MMM d", CultureInfo.GetCultureInfo("en-US")), firstRow.DateText);
        Assert.Equal("dashed", firstRow.Glyph.NamedIcon);
        var secondRow = vm.TaskListRows.Single(row => row.TaskId == secondTask);
        Assert.Equal("#" + secondTask.ToString("N")[..8], secondRow.Reference);
        var reviewRow = vm.TaskListRows.Single(row => row.TaskId == thirdTask);
        Assert.Equal("TSK-8", reviewRow.Reference);
        Assert.Equal("review", reviewRow.Glyph.NamedIcon);
        Assert.Equal("#E0A23B", reviewRow.StatusColorHex);

        vm.SetLanguageCommand.Execute(AppLanguage.Ru);
        var localizedRow = vm.TaskListRows.Single(row => row.TaskId == firstTask);
        Assert.Equal(firstUpdated.ToLocalTime().ToString("d MMM", CultureInfo.GetCultureInfo("ru-RU")), localizedRow.DateText);
        Assert.NotSame(firstRow, localizedRow);

        vm.SelectSectionCommand.Execute(AppSection.Boards);
        Assert.False(vm.IsTaskListVisible);
    }

    [Fact]
    public async Task Empty_task_list_shows_empty_project_message_only_on_tasks_section()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            [],
            []);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(
                projectId,
                "Tasker",
                "v1",
                new TaskerProjectStats(0, 0, 1, 1, 1, 0, 6),
                []),
            null,
            taskList);
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot));
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source);

        await vm.RefreshNowAsync();

        Assert.Empty(vm.TaskListRows);
        Assert.False(vm.IsTaskListVisible);
        Assert.True(vm.HasContentMessage);
        Assert.Equal("No tasks in this project yet", vm.ContentMessage);

        vm.SelectSectionCommand.Execute(AppSection.Boards);
        Assert.False(vm.HasContentMessage);
    }

    [Theory]
    [InlineData(0, 6, "dashed", true)]
    [InlineData(1, 6, null, false)]
    [InlineData(5, 6, "done", true)]
    [InlineData(0, 1, "dashed", true)]
    public void Positional_status_glyph_matches_macos_rules(
        int index,
        int count,
        string? named,
        bool isNamed)
    {
        var glyph = TaskStatusGlyph.Positional(index, count);

        Assert.Equal(isNamed, glyph.NamedIcon is not null);
        Assert.Equal(named, glyph.NamedIcon);
        if (!isNamed)
        {
            Assert.Equal((double)index / (count - 1), glyph.Fraction);
        }
    }

    [Fact]
    public async Task Opening_task_row_loads_read_only_card_and_back_returns_to_list()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var linkedTaskId = Guid.NewGuid();
        var parentStatusId = Guid.NewGuid();
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
            [new TaskerTaskSummary(taskId, "Open me", statusId, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 264)], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero))]);
        var details = new TaskerTaskDetails(
            taskId,
            projectId,
            "Avalonia: read-only карточка задачи",
            "Первая строка описания.\nВторая строка.",
            Guid.NewGuid(),
            statusId,
            [new TaskerSeriesNumber(seriesId, 264)],
            new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
            "v1",
            [
                new TaskerTaskFieldView(Guid.NewGuid(), "Priority", "enum", false, false, "catalog", ["high"], ["High"]),
                new TaskerTaskFieldView(Guid.NewGuid(), "Empty", "string", false, false, "type", [], []),
            ],
            [
                new TaskerTaskLinkView(
                    Guid.NewGuid(),
                    "Parent/Child",
                    "inward",
                    "is part of",
                    new TaskerLinkedTask(
                        linkedTaskId,
                        "Epic: native Tasker client",
                        parentStatusId,
                        [new TaskerSeriesNumber(seriesId, 261)])),
            ]);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(1, 0, 1, 1, 1, 1, 6), []),
            null,
            taskList);
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, id, _) => Task.FromResult<TaskerTaskDetails?>(id == taskId ? details : null),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source);
        await vm.RefreshNowAsync();
        var row = vm.TaskListRows.Single(item => item.IsTask);

        await vm.OpenTaskCommand.ExecuteAsync(row);

        Assert.Equal(1, source.TaskDetailCalls);
        Assert.Equal(taskId, source.TaskDetailIds.Single());
        Assert.True(vm.IsTaskCardOpen);
        Assert.True(vm.IsTaskCardVisible);
        Assert.True(vm.IsTaskCardReady);
        Assert.False(vm.IsTaskListVisible);
        Assert.False(vm.HasTaskCardMessage);
        Assert.Equal("Avalonia: read-only карточка задачи", vm.TaskCardTitle);
        Assert.Equal("Первая строка описания.\nВторая строка.", vm.TaskCardDescription);
        Assert.True(vm.HasTaskCardDescription);
        Assert.Equal("TSK-264", vm.TaskCardReference);
        Assert.Equal("Todo", vm.TaskCardStatusName);
        Assert.Equal("#2684FF", vm.TaskCardStatusColorHex);
        Assert.Equal("dashed", vm.TaskCardStatusGlyph!.NamedIcon);
        Assert.Equal(["TSK-264"], vm.TaskCardSeries);
        var field = Assert.Single(vm.TaskCardFields);
        Assert.Equal("Priority", field.Name);
        Assert.Equal("High", field.Value);
        var link = Assert.Single(vm.TaskCardLinks);
        Assert.Equal("is part of", link.Name);
        Assert.Equal("TSK-261", link.Reference);
        Assert.Equal("Epic: native Tasker client", link.Title);
        Assert.Contains("2026", vm.TaskCardCreatedText);
        Assert.Contains("2026", vm.TaskCardUpdatedText);
        Assert.Equal(string.Empty, vm.ContentMessage);
        Assert.False(vm.HasContentMessage);

        vm.SetLanguageCommand.Execute(AppLanguage.Ru);
        Assert.Equal("Назад", vm.TaskCardBackLabel);
        Assert.Equal("Статус", vm.TaskCardStatusTitle);

        vm.CloseTaskCommand.Execute(null);
        Assert.False(vm.IsTaskCardVisible);
        Assert.False(vm.IsTaskCardOpen);
        Assert.True(vm.IsTaskListVisible);
        Assert.Equal(string.Empty, vm.TaskCardTitle);

        await vm.OpenTaskCommand.ExecuteAsync(row);
        vm.SelectSectionCommand.Execute(AppSection.Boards);
        Assert.False(vm.IsTaskCardOpen);
        Assert.False(vm.IsTaskCardVisible);
        Assert.False(vm.IsTaskListVisible);
    }

    [Fact]
    public async Task Task_card_error_can_be_retried_locally()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var attempts = 0;
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            [],
            [new TaskerTaskSummary(taskId, "Open me", statusId, Guid.NewGuid(), [], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero))]);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(1, 0, 1, 1, 1, 0, 6), []),
            null,
            taskList);
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) =>
            {
                attempts++;
                if (attempts == 1)
                {
                    throw new TaskerApiException("boom");
                }

                return Task.FromResult<TaskerTaskDetails?>(SimpleTaskDetails(taskId, projectId, statusId, "Recovered task"));
            },
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source);
        await vm.RefreshNowAsync();

        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));

        Assert.True(vm.IsTaskCardVisible);
        Assert.False(vm.IsTaskCardReady);
        Assert.True(vm.HasTaskCardMessage);
        Assert.Contains("boom", vm.TaskCardMessage);
        Assert.Equal(1, source.TaskDetailCalls);

        await vm.RetryTaskCommand.ExecuteAsync(null);

        Assert.Equal(2, source.TaskDetailCalls);
        Assert.True(vm.IsTaskCardReady);
        Assert.False(vm.HasTaskCardMessage);
        Assert.Equal("Recovered task", vm.TaskCardTitle);
    }

    [Fact]
    public async Task Stale_task_details_do_not_replace_a_newer_opened_task()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRelease = new TaskCompletionSource<TaskerTaskDetails?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            [],
            [
                new TaskerTaskSummary(firstId, "First task", statusId, Guid.NewGuid(), [], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero)),
                new TaskerTaskSummary(secondId, "Second task", statusId, Guid.NewGuid(), [], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero)),
            ]);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(2, 0, 1, 1, 1, 0, 6), []),
            null,
            taskList);
        var detailsA = SimpleTaskDetails(firstId, projectId, statusId, "First details");
        var detailsB = SimpleTaskDetails(secondId, projectId, statusId, "Second details");
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = async (_, _, id, _) =>
            {
                if (id == firstId)
                {
                    firstStarted.TrySetResult();
                    return await firstRelease.Task;
                }

                return detailsB;
            },
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source);
        await vm.RefreshNowAsync();
        var rows = vm.TaskListRows.Where(item => item.IsTask).ToArray();

        var firstOpen = vm.OpenTaskCommand.ExecuteAsync(rows.Single(row => row.TaskId == firstId));
        await firstStarted.Task;
        await vm.OpenTaskCommand.ExecuteAsync(rows.Single(row => row.TaskId == secondId));
        Assert.Equal("Second details", vm.TaskCardTitle);

        firstRelease.SetResult(detailsA);
        await firstOpen;

        Assert.Equal("Second details", vm.TaskCardTitle);
        Assert.Equal("Second task", vm.TaskListRows.Single(row => row.TaskId == secondId).Title);
        Assert.True(vm.IsTaskCardReady);
    }

    [Fact]
    public async Task Changing_status_updates_card_and_sends_expected_version()
    {
        var projectId = Guid.NewGuid();
        var todo = Guid.NewGuid();
        var done = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var details = SimpleTaskDetails(taskId, projectId, todo, "Task");
        var taskList = new TaskerTaskListData(
            [
                new TaskerStatusSummary(todo, "Todo", "#2684FF", ""),
                new TaskerStatusSummary(done, "Done", "#36B37E", ""),
            ],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todo, done])],
            [],
            [new TaskerTaskSummary(taskId, "Task", todo, Guid.NewGuid(), [], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero))]);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(1, 0, 2, 1, 1, 0, 6), []),
            null,
            taskList);
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            OnUpdateStatus = (_, statusId, _) => details with { StatusId = statusId, Version = "v2" },
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));
        Assert.True(vm.CanChangeTaskStatus);
        var doneOption = vm.TaskStatusOptions.Single(option => option.Id == done);
        Assert.False(doneOption.IsCurrent);

        await vm.ChangeTaskStatusCommand.ExecuteAsync(doneOption);

        var update = Assert.Single(source.StatusUpdates);
        Assert.Equal(taskId, update.TaskId);
        Assert.Equal(done, update.StatusId);
        Assert.Equal("v1", update.Version);
        Assert.Equal("Done", vm.TaskCardStatusName);
        Assert.True(vm.TaskStatusOptions.Single(option => option.Id == done).IsCurrent);
        Assert.False(vm.IsTaskStatusUpdating);
        Assert.True(vm.CanChangeTaskStatus);
    }

    [Fact]
    public async Task Task_reference_navigation_uses_history_and_back_returns_to_the_list()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
            [
                new TaskerTaskSummary(firstId, "First task", statusId, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 266)], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero)),
                new TaskerTaskSummary(secondId, "Second task", statusId, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 267)], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero)),
            ]);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(2, 0, 1, 1, 1, 1, 6), []),
            null,
            taskList);
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, id, _) => Task.FromResult<TaskerTaskDetails?>(
                SimpleTaskDetails(id, projectId, statusId, id == firstId ? "First details" : "Second details")),
            OnResolveReference = (_, _, reference) => reference == "TSK-267"
                ? new TaskerTaskSummary(secondId, "Second task", statusId, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 267)], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero))
                : null,
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source);
        await vm.RefreshNowAsync();

        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.TaskId == firstId));
        Assert.Equal("First details", vm.TaskCardTitle);
        await vm.OpenTaskReferenceCommand.ExecuteAsync("TSK-267");

        Assert.Equal("Second details", vm.TaskCardTitle);
        Assert.Equal(projectId, Assert.Single(source.ReferenceResolutions).ProjectId);
        Assert.Equal("TSK-267", source.ReferenceResolutions[0].Reference);

        await vm.CloseTaskCommand.ExecuteAsync(null);
        Assert.Equal("First details", vm.TaskCardTitle);
        Assert.True(vm.IsTaskCardOpen);

        await vm.CloseTaskCommand.ExecuteAsync(null);
        Assert.False(vm.IsTaskCardOpen);
        Assert.True(vm.IsTaskListVisible);
    }

    [Fact]
    public async Task Opening_task_loads_comment_tree_and_closing_resets_comment_state()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var rootId = Guid.NewGuid();
        var replyId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var details = SimpleTaskDetails(taskId, projectId, statusId, "Task");
        var comments = new[]
        {
            Comment(taskId, rootId, body: "Root comment", author: "Alice", mine: true, version: "c1"),
            Comment(taskId, replyId, rootId, 1, "Agent reply", "Review Bot", "agent", version: "c2"),
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            TaskCommentsAsync = (_, _, _, _) => Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(comments),
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();

        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));

        Assert.Equal(1, source.CommentLoadCalls);
        Assert.True(vm.AreTaskCommentsLoaded);
        Assert.False(vm.AreTaskCommentsLoading);
        Assert.False(vm.HasTaskCommentsError);
        Assert.True(vm.HasTaskComments);
        Assert.False(vm.ShowTaskCommentsEmpty);
        Assert.Equal("COMMENTS", vm.TaskCommentsTitle);
        Assert.Equal("2", vm.TaskCommentsCountText);
        Assert.True(vm.HasTaskCommentsCount);
        var root = vm.TaskComments[0];
        Assert.Equal(rootId, root.Id);
        Assert.Equal("Root comment", root.Body);
        Assert.Equal("Alice", root.AuthorName);
        Assert.Equal("AL", root.AuthorInitials);
        Assert.True(root.IsMine);
        Assert.True(root.CanEdit);
        Assert.True(root.CanDelete);
        Assert.False(root.IsAgent);
        Assert.False(root.IsEdited);
        Assert.False(root.IsDeleted);
        Assert.Equal(0, root.IndentWidth);
        Assert.NotNull(root.ReplyCommand);
        Assert.NotNull(root.EditCommand);
        Assert.NotNull(root.DeleteCommand);
        var reply = vm.TaskComments[1];
        Assert.Equal(replyId, reply.Id);
        Assert.Equal("Agent reply", reply.Body);
        Assert.Equal("Review Bot", reply.AuthorName);
        Assert.True(reply.IsAgent);
        Assert.False(reply.IsMine);
        Assert.False(reply.CanEdit);
        Assert.False(reply.CanDelete);
        Assert.Equal(1, reply.Depth);
        Assert.Equal(22, reply.IndentWidth);
        Assert.NotNull(reply.ReplyCommand);
        Assert.NotNull(reply.EditCommand);
        Assert.NotNull(reply.OpenReferenceCommand);

        vm.NewCommentDraft = "unsent draft";
        Assert.True(vm.CanSubmitNewComment);
        vm.CloseTaskCommand.Execute(null);

        Assert.False(vm.HasTaskComments);
        Assert.Empty(vm.TaskComments);
        Assert.False(vm.AreTaskCommentsLoaded);
        Assert.False(vm.AreTaskCommentsLoading);
        Assert.False(vm.HasTaskCommentsError);
        Assert.False(vm.HasPendingCommentDelete);
        Assert.False(vm.HasCommentReplyTarget);
        Assert.False(vm.IsEditingComment);
        Assert.Equal(string.Empty, vm.NewCommentDraft);
        Assert.Equal(string.Empty, vm.CommentReplyDraft);
        Assert.Equal(string.Empty, vm.CommentEditDraft);
        Assert.False(vm.CanSubmitNewComment);
    }

    [Fact]
    public async Task New_comment_is_trimmed_posted_as_root_and_reloads_tree()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var details = SimpleTaskDetails(taskId, projectId, statusId, "Task");
        var comments = new List<TaskerTaskComment>();
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            TaskCommentsAsync = (_, _, _, _) =>
                Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(comments.ToArray()),
            OnAddComment = (_, _, id, body, parentId, _) =>
            {
                var added = Comment(id, Guid.NewGuid(), parentId, parentId is null ? 0 : 1, body, "Me", "human", true, "c2");
                comments.Add(added);
                return Task.FromResult(added);
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));

        Assert.True(vm.ShowTaskCommentsEmpty);
        Assert.False(vm.HasTaskComments);
        Assert.False(vm.HasTaskCommentsCount);

        vm.NewCommentDraft = "   ";
        Assert.False(vm.CanSubmitNewComment);
        await vm.SendNewCommentCommand.ExecuteAsync(null);
        Assert.Empty(source.CommentAdds);
        Assert.True(vm.HasTaskCardActionMessage);
        Assert.Contains("Comment text", vm.TaskCardActionMessage);

        vm.NewCommentDraft = "  Hello world  ";
        Assert.True(vm.CanSubmitNewComment);
        await vm.SendNewCommentCommand.ExecuteAsync(null);

        var add = Assert.Single(source.CommentAdds);
        Assert.Equal(taskId, add.TaskId);
        Assert.Equal("Hello world", add.Body);
        Assert.Null(add.ParentId);
        Assert.Equal(string.Empty, vm.NewCommentDraft);
        Assert.False(vm.CanSubmitNewComment);
        Assert.False(vm.HasTaskCardActionMessage);
        Assert.False(vm.IsCommentMutationInProgress);
        Assert.False(vm.AreTaskCommentsLoading);
        Assert.False(vm.HasTaskCommentsError);
        var comment = Assert.Single(vm.TaskComments);
        Assert.Equal("Hello world", comment.Body);
        Assert.Equal("Me", comment.AuthorName);
        Assert.True(comment.IsMine);
        Assert.False(vm.ShowTaskCommentsEmpty);
        Assert.Equal("1", vm.TaskCommentsCountText);
        Assert.Equal(2, source.CommentLoadCalls);
    }

    [Fact]
    public async Task Reply_targets_comment_posts_parent_id_and_clears_target_after_success()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var rootId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var details = SimpleTaskDetails(taskId, projectId, statusId, "Task");
        var comments = new List<TaskerTaskComment>
        {
            Comment(taskId, rootId, body: "Root", author: "Alice", mine: false, version: "c1"),
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            TaskCommentsAsync = (_, _, _, _) =>
                Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(comments.ToArray()),
            OnAddComment = (_, _, id, body, parentId, _) =>
            {
                var added = Comment(id, Guid.NewGuid(), parentId, 1, body, "Me", "human", true, "c2");
                comments.Add(added);
                return Task.FromResult(added);
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));

        vm.BeginCommentReplyCommand.Execute(vm.TaskComments.Single());

        Assert.True(vm.HasCommentReplyTarget);
        Assert.Equal("Reply to Alice", vm.CommentReplyHeading);
        Assert.False(vm.CanSubmitCommentReply);
        Assert.False(vm.CanSubmitNewComment);
        vm.CommentReplyDraft = "  Thanks!  ";
        Assert.True(vm.CanSubmitCommentReply);
        await vm.SendCommentReplyCommand.ExecuteAsync(null);

        var add = Assert.Single(source.CommentAdds);
        Assert.Equal(taskId, add.TaskId);
        Assert.Equal(rootId, add.ParentId);
        Assert.Equal("Thanks!", add.Body);
        Assert.False(vm.HasCommentReplyTarget);
        Assert.Equal(string.Empty, vm.CommentReplyDraft);
        Assert.Equal(2, vm.TaskComments.Count);
        var reply = vm.TaskComments[1];
        Assert.Equal(rootId, reply.ParentId);
        Assert.Equal(1, reply.Depth);
        Assert.Equal("Thanks!", reply.Body);
        Assert.True(reply.IsMine);
        Assert.Equal("2", vm.TaskCommentsCountText);
        Assert.False(vm.HasTaskCardActionMessage);
        Assert.False(vm.IsCommentMutationInProgress);
    }

    [Fact]
    public async Task Editing_own_comment_sends_body_and_version_and_ignores_foreign_comments()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var ownId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var details = SimpleTaskDetails(taskId, projectId, statusId, "Task");
        var comments = new List<TaskerTaskComment>
        {
            Comment(taskId, ownId, body: "Mine", author: "Alice", mine: true, version: "c1"),
            Comment(taskId, otherId, body: "Other", author: "Bob", mine: false, version: "c2"),
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            TaskCommentsAsync = (_, _, _, _) =>
                Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(comments.ToArray()),
            OnUpdateComment = (_, _, _, commentId, body, _, _) =>
            {
                var index = comments.FindIndex(item => item.Id == commentId);
                var updated = comments[index] with
                {
                    Body = body,
                    Version = "c3",
                    EditedAt = new DateTimeOffset(2026, 12, 17, 11, 0, 0, TimeSpan.Zero),
                };
                comments[index] = updated;
                return Task.FromResult(updated);
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));

        var other = vm.TaskComments.Single(item => item.Id == otherId);
        vm.BeginCommentEditCommand.Execute(other);
        Assert.False(vm.IsEditingComment);
        vm.RequestCommentDeleteCommand.Execute(other);
        Assert.False(vm.HasPendingCommentDelete);

        var own = vm.TaskComments.Single(item => item.Id == ownId);
        Assert.True(own.CanEdit);
        Assert.True(own.CanDelete);
        Assert.False(other.CanEdit);
        Assert.False(other.CanDelete);
        vm.BeginCommentEditCommand.Execute(own);

        Assert.True(vm.IsEditingComment);
        Assert.Equal("Mine", vm.CommentEditDraft);
        Assert.Equal("Alice", vm.CommentEditAuthor);
        Assert.True(vm.CanSubmitCommentEdit);
        vm.CommentEditDraft = "   ";
        Assert.False(vm.CanSubmitCommentEdit);
        await vm.SaveCommentEditCommand.ExecuteAsync(null);
        Assert.Empty(source.CommentUpdates);
        Assert.True(vm.HasTaskCardActionMessage);
        Assert.True(vm.IsEditingComment);

        vm.CommentEditDraft = "  Edited mine  ";
        Assert.True(vm.CanSubmitCommentEdit);
        await vm.SaveCommentEditCommand.ExecuteAsync(null);

        var update = Assert.Single(source.CommentUpdates);
        Assert.Equal((taskId, ownId, "Edited mine", "c1"), update);
        Assert.False(vm.IsEditingComment);
        Assert.Equal(string.Empty, vm.CommentEditDraft);
        Assert.False(vm.HasTaskCardActionMessage);
        var saved = vm.TaskComments.Single(item => item.Id == ownId);
        Assert.Equal("Edited mine", saved.Body);
        Assert.True(saved.IsEdited);
        Assert.False(vm.IsCommentMutationInProgress);
        Assert.False(vm.AreTaskCommentsLoading);
    }

    [Fact]
    public async Task Deleting_own_comment_requires_confirmation_and_reloads_tree()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var rootId = Guid.NewGuid();
        var replyId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var details = SimpleTaskDetails(taskId, projectId, statusId, "Task");
        var comments = new List<TaskerTaskComment>
        {
            Comment(taskId, rootId, body: "Root", author: "Alice", mine: true, version: "c1"),
            Comment(taskId, replyId, rootId, 1, "Reply", "Bob", "human", false, "c2"),
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            TaskCommentsAsync = (_, _, _, _) =>
                Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(comments.ToArray()),
            OnDeleteComment = (_, _, _, commentId, _, _) =>
            {
                comments.RemoveAll(item => item.Id == commentId);
                return Task.CompletedTask;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));

        vm.RequestCommentDeleteCommand.Execute(vm.TaskComments.Single(item => item.Id == rootId));

        Assert.True(vm.HasPendingCommentDelete);
        Assert.Equal("Delete the comment?", vm.CommentDeleteTitle);
        Assert.Equal("The replies stay, a mark appears in place of the comment.", vm.CommentDeleteMessage);
        Assert.Empty(source.CommentDeletes);
        vm.CancelCommentDeleteCommand.Execute(null);
        Assert.False(vm.HasPendingCommentDelete);

        vm.RequestCommentDeleteCommand.Execute(vm.TaskComments.Single(item => item.Id == rootId));
        await vm.ConfirmCommentDeleteCommand.ExecuteAsync(null);

        var delete = Assert.Single(source.CommentDeletes);
        Assert.Equal((taskId, rootId, "c1"), delete);
        Assert.False(vm.HasPendingCommentDelete);
        Assert.False(vm.IsCommentMutationInProgress);
        Assert.False(vm.HasTaskCardActionMessage);
        var remaining = Assert.Single(vm.TaskComments);
        Assert.Equal(replyId, remaining.Id);
        Assert.Equal("Reply", remaining.Body);
        Assert.Equal("1", vm.TaskCommentsCountText);
    }

    [Fact]
    public async Task Comment_conflict_keeps_draft_reports_message_and_retry_uses_fresh_version()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var commentId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var details = SimpleTaskDetails(taskId, projectId, statusId, "Task");
        var comments = new List<TaskerTaskComment>
        {
            Comment(taskId, commentId, body: "Original", author: "Me", mine: true, version: "c1"),
        };
        var attempts = 0;
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            TaskCommentsAsync = (_, _, _, _) =>
                Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(comments.ToArray()),
            OnUpdateComment = (_, _, _, id, body, version, _) =>
            {
                attempts++;
                if (attempts == 1)
                {
                    comments[0] = comments[0] with { Body = "Server body", Version = "c2" };
                    throw new TaskerApiException("Comment was changed by someone else", "entity.modified", 409);
                }

                var updated = comments[0] with
                {
                    Body = body,
                    Version = "c3",
                    EditedAt = new DateTimeOffset(2026, 12, 17, 11, 0, 0, TimeSpan.Zero),
                };
                comments[0] = updated;
                return Task.FromResult(updated);
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));
        vm.BeginCommentEditCommand.Execute(vm.TaskComments.Single());
        vm.CommentEditDraft = "My edit";
        var editedComment = vm.TaskComments.Single();
        Assert.True(editedComment.IsEditing);
        Assert.False(editedComment.ShowBody);
        Assert.False(editedComment.ShowActions);

        await vm.SaveCommentEditCommand.ExecuteAsync(null);

        Assert.Equal(1, attempts);
        Assert.True(vm.HasTaskCardActionMessage);
        Assert.Equal("Someone else already changed “Comment”. Reload and try again.", vm.TaskCardActionMessage);
        Assert.True(vm.IsEditingComment);
        Assert.Equal("My edit", vm.CommentEditDraft);
        Assert.Equal("Me", vm.CommentEditAuthor);
        Assert.False(vm.IsCommentMutationInProgress);
        Assert.False(vm.AreTaskCommentsLoading);
        var failedComment = vm.TaskComments.Single();
        Assert.Equal("Server body", failedComment.Body);
        Assert.True(failedComment.IsEditing);
        Assert.False(failedComment.ShowBody);
        Assert.False(failedComment.ShowActions);
        Assert.Single(vm.TaskComments);

        await vm.SaveCommentEditCommand.ExecuteAsync(null);

        Assert.Equal(2, attempts);
        Assert.Equal((taskId, commentId, "My edit", "c2"), source.CommentUpdates[1]);
        Assert.False(vm.IsEditingComment);
        Assert.Equal(string.Empty, vm.CommentEditDraft);
        Assert.False(vm.HasTaskCardActionMessage);
        var savedComment = vm.TaskComments.Single();
        Assert.Equal("My edit", savedComment.Body);
        Assert.False(savedComment.IsEditing);
        Assert.True(savedComment.ShowBody);
        Assert.True(savedComment.ShowActions);
    }

    [Fact]
    public async Task Inline_reply_composer_follows_target_and_keeps_independent_drafts()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var rootId = Guid.NewGuid();
        var childId = Guid.NewGuid();
        var secondRootId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var details = SimpleTaskDetails(taskId, projectId, statusId, "Task");
        var comments = new List<TaskerTaskComment>
        {
            Comment(taskId, rootId, body: "Root", author: "Alice", mine: false, version: "c1"),
            Comment(taskId, childId, rootId, 1, "Child", "Bob", "human", false, "c2"),
            Comment(taskId, secondRootId, body: "Second root", author: "Carol", mine: false, version: "c3"),
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            TaskCommentsAsync = (_, _, _, _) =>
                Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(comments.ToArray()),
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));

        Assert.Equal(3, vm.TaskComments.Count);
        Assert.DoesNotContain(vm.TaskComments, item => item.IsReplyComposer);
        var child = vm.TaskComments.Single(item => item.Id == childId);
        vm.BeginCommentReplyCommand.Execute(child);

        Assert.True(vm.HasCommentReplyTarget);
        Assert.False(vm.IsEditingComment);
        Assert.Equal(4, vm.TaskComments.Count);
        var composer = vm.TaskComments.Single(item => item.IsReplyComposer);
        Assert.False(composer.IsComment);
        Assert.Equal(childId, composer.ReplyTargetId);
        Assert.Equal(child.Depth + 1, composer.Depth);
        Assert.Equal(44, composer.IndentWidth);
        Assert.Equal(60, composer.RowIndentWidth);
        Assert.Equal("Reply to Bob", vm.CommentReplyHeading);
        Assert.Same(vm, composer.Host);
        var listed = vm.TaskComments.ToList();
        Assert.Equal(listed.FindIndex(item => item.Id == childId) + 1, listed.IndexOf(composer));

        vm.CommentReplyDraft = "draft for child";
        var secondRoot = vm.TaskComments.Single(item => item.Id == secondRootId);
        vm.BeginCommentReplyCommand.Execute(secondRoot);

        Assert.Equal(string.Empty, vm.CommentReplyDraft);
        Assert.Equal(4, vm.TaskComments.Count);
        composer = vm.TaskComments.Single(item => item.IsReplyComposer);
        Assert.Equal(secondRootId, composer.ReplyTargetId);
        Assert.Equal(38, composer.RowIndentWidth);
        Assert.Equal("Reply to Carol", vm.CommentReplyHeading);
        listed = vm.TaskComments.ToList();
        Assert.Equal(listed.IndexOf(listed.Single(item => item.Id == secondRootId)) + 1, listed.IndexOf(composer));
        vm.CommentReplyDraft = "draft for second root";

        vm.BeginCommentReplyCommand.Execute(vm.TaskComments.Single(item => item.Id == childId));

        Assert.Equal("draft for child", vm.CommentReplyDraft);
        Assert.Equal(childId, vm.TaskComments.Single(item => item.IsReplyComposer).ReplyTargetId);
        Assert.Equal(4, vm.TaskComments.Count);

        vm.CancelCommentReplyCommand.Execute(null);

        Assert.False(vm.HasCommentReplyTarget);
        Assert.Equal(string.Empty, vm.CommentReplyDraft);
        Assert.Equal(3, vm.TaskComments.Count);
        Assert.DoesNotContain(vm.TaskComments, item => item.IsReplyComposer);

        vm.BeginCommentReplyCommand.Execute(vm.TaskComments.Single(item => item.Id == childId));
        Assert.Equal("draft for child", vm.CommentReplyDraft);
    }

    [Fact]
    public async Task Inline_edit_replaces_only_target_comment_and_switches_between_targets()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var ownAId = Guid.NewGuid();
        var ownBId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var details = SimpleTaskDetails(taskId, projectId, statusId, "Task");
        var comments = new List<TaskerTaskComment>
        {
            Comment(taskId, ownAId, body: "Mine A", author: "Alice", mine: true, version: "c1"),
            Comment(taskId, ownBId, ownAId, 1, "Mine B", "Alice", "human", true, "c2"),
            Comment(taskId, otherId, body: "Other", author: "Bob", mine: false, version: "c3"),
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            TaskCommentsAsync = (_, _, _, _) =>
                Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(comments.ToArray()),
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));

        TaskCardCommentItem Own(Guid id) => vm.TaskComments.Single(item => item.Id == id && item.IsComment);

        vm.BeginCommentEditCommand.Execute(Own(ownAId));

        Assert.True(vm.IsEditingComment);
        Assert.Equal(3, vm.TaskComments.Count);
        Assert.True(Own(ownAId).IsEditing);
        Assert.False(Own(ownAId).ShowBody);
        Assert.False(Own(ownAId).ShowActions);
        Assert.Equal("Mine A", Own(ownAId).Body);
        Assert.False(Own(ownBId).IsEditing);
        Assert.True(Own(ownBId).ShowBody);
        Assert.True(Own(ownBId).ShowActions);
        Assert.Equal("Mine A", vm.CommentEditDraft);
        Assert.Equal("Alice", vm.CommentEditAuthor);
        vm.CommentEditDraft = "Draft A";

        vm.BeginCommentReplyCommand.Execute(Own(otherId));

        Assert.False(vm.IsEditingComment);
        Assert.True(vm.HasCommentReplyTarget);
        Assert.Equal(string.Empty, vm.CommentReplyDraft);
        Assert.DoesNotContain(vm.TaskComments, item => item.IsEditing);
        Assert.Contains(vm.TaskComments, item => item.IsReplyComposer && item.ReplyTargetId == otherId);
        Assert.True(Own(ownAId).ShowBody);
        Assert.Equal("Mine A", Own(ownAId).Body);
        vm.CommentReplyDraft = "Reply to Bob";

        vm.BeginCommentEditCommand.Execute(Own(ownBId));

        Assert.False(vm.HasCommentReplyTarget);
        Assert.Equal(string.Empty, vm.CommentReplyDraft);
        Assert.DoesNotContain(vm.TaskComments, item => item.IsReplyComposer);
        Assert.True(vm.IsEditingComment);
        Assert.Equal("Mine B", vm.CommentEditDraft);
        Assert.True(Own(ownBId).IsEditing);
        Assert.False(Own(ownAId).IsEditing);
        vm.CommentEditDraft = "Draft B";

        vm.BeginCommentEditCommand.Execute(Own(ownAId));

        Assert.Equal("Draft A", vm.CommentEditDraft);
        Assert.True(Own(ownAId).IsEditing);
        Assert.False(Own(ownBId).IsEditing);
        Assert.Equal("Mine A", Own(ownAId).Body);

        vm.CancelCommentEditCommand.Execute(null);

        Assert.False(vm.IsEditingComment);
        Assert.Equal(string.Empty, vm.CommentEditDraft);
        Assert.DoesNotContain(vm.TaskComments, item => item.IsEditing);
        Assert.True(Own(ownAId).ShowBody);
        Assert.True(Own(ownAId).ShowActions);
        Assert.Equal("Mine A", Own(ownAId).Body);

        vm.BeginCommentEditCommand.Execute(Own(ownBId));
        Assert.Equal("Draft B", vm.CommentEditDraft);
        Assert.True(Own(ownBId).IsEditing);

        vm.BeginCommentReplyCommand.Execute(Own(otherId));
        Assert.Equal("Reply to Bob", vm.CommentReplyDraft);
        Assert.False(vm.IsEditingComment);
        Assert.Equal(otherId, vm.TaskComments.Single(item => item.IsReplyComposer).ReplyTargetId);
    }

    [Fact]
    public async Task Inline_edit_cancel_restores_the_comment_and_save_replaces_body_in_place()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var commentId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var details = SimpleTaskDetails(taskId, projectId, statusId, "Task");
        var comments = new List<TaskerTaskComment>
        {
            Comment(taskId, commentId, body: "Original", author: "Alice", mine: true, version: "c1"),
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            TaskCommentsAsync = (_, _, _, _) =>
                Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(comments.ToArray()),
            OnUpdateComment = (_, _, _, id, body, _, _) =>
            {
                var index = comments.FindIndex(item => item.Id == id);
                var updated = comments[index] with
                {
                    Body = body,
                    Version = "c2",
                    EditedAt = new DateTimeOffset(2026, 12, 17, 11, 0, 0, TimeSpan.Zero),
                };
                comments[index] = updated;
                return Task.FromResult(updated);
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));
        TaskCardCommentItem Item() => vm.TaskComments.Single();
        Assert.True(Item().ShowBody);
        Assert.True(Item().ShowActions);

        vm.BeginCommentEditCommand.Execute(Item());
        vm.CommentEditDraft = "Canceled change";
        Assert.True(Item().IsEditing);
        vm.CancelCommentEditCommand.Execute(null);

        Assert.Empty(source.CommentUpdates);
        Assert.False(vm.IsEditingComment);
        Assert.Equal(string.Empty, vm.CommentEditDraft);
        Assert.False(Item().IsEditing);
        Assert.True(Item().ShowBody);
        Assert.True(Item().ShowActions);
        Assert.Equal("Original", Item().Body);

        vm.BeginCommentEditCommand.Execute(Item());
        vm.CommentEditDraft = "  Updated body  ";
        await vm.SaveCommentEditCommand.ExecuteAsync(null);

        var update = Assert.Single(source.CommentUpdates);
        Assert.Equal((taskId, commentId, "Updated body", "c1"), update);
        Assert.False(vm.IsEditingComment);
        Assert.Equal(string.Empty, vm.CommentEditDraft);
        Assert.Equal("Updated body", Item().Body);
        Assert.True(Item().IsEdited);
        Assert.False(Item().IsEditing);
        Assert.True(Item().ShowBody);
        Assert.True(Item().ShowActions);
        Assert.Single(vm.TaskComments);
        Assert.DoesNotContain(vm.TaskComments, item => item.IsReplyComposer);
    }

    [Fact]
    public async Task Deleting_reply_target_keeps_composer_until_confirmation_then_clears_it()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var rootId = Guid.NewGuid();
        var childId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var details = SimpleTaskDetails(taskId, projectId, statusId, "Task");
        var comments = new List<TaskerTaskComment>
        {
            Comment(taskId, rootId, body: "Root", author: "Alice", mine: true, version: "c1"),
            Comment(taskId, childId, rootId, 1, "Child", "Bob", "human", false, "c2"),
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            TaskCommentsAsync = (_, _, _, _) =>
                Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(comments.ToArray()),
            OnDeleteComment = (_, _, _, commentId, _, _) =>
            {
                comments.RemoveAll(item => item.Id == commentId);
                return Task.CompletedTask;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));
        vm.BeginCommentReplyCommand.Execute(vm.TaskComments.Single(item => item.Id == rootId));
        vm.CommentReplyDraft = "Draft reply";
        Assert.Contains(vm.TaskComments, item => item.IsReplyComposer && item.ReplyTargetId == rootId);
        Assert.Equal("Draft reply", vm.CommentReplyDraft);

        vm.RequestCommentDeleteCommand.Execute(vm.TaskComments.Single(item => item.Id == rootId));

        Assert.True(vm.HasPendingCommentDelete);
        Assert.True(vm.HasCommentReplyTarget);
        Assert.Contains(vm.TaskComments, item => item.IsReplyComposer);
        Assert.Equal("Draft reply", vm.CommentReplyDraft);

        vm.CancelCommentDeleteCommand.Execute(null);

        Assert.False(vm.HasPendingCommentDelete);
        Assert.True(vm.HasCommentReplyTarget);
        Assert.Contains(vm.TaskComments, item => item.IsReplyComposer);

        vm.RequestCommentDeleteCommand.Execute(vm.TaskComments.Single(item => item.Id == rootId));
        await vm.ConfirmCommentDeleteCommand.ExecuteAsync(null);

        Assert.Single(source.CommentDeletes);
        Assert.False(vm.HasPendingCommentDelete);
        Assert.False(vm.HasCommentReplyTarget);
        Assert.Equal(string.Empty, vm.CommentReplyDraft);
        Assert.Equal(string.Empty, vm.CommentEditDraft);
        Assert.False(vm.IsEditingComment);
        var remaining = Assert.Single(vm.TaskComments);
        Assert.Equal(childId, remaining.Id);
        Assert.False(remaining.IsReplyComposer);
        Assert.False(vm.IsCommentMutationInProgress);
    }

    [Fact]
    public async Task Comment_load_error_is_shown_and_can_be_retried()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var commentId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var details = SimpleTaskDetails(taskId, projectId, statusId, "Task");
        var calls = 0;
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            TaskCommentsAsync = (_, _, _, _) =>
            {
                calls++;
                if (calls == 1)
                {
                    throw new TaskerApiException("comments offline");
                }

                return Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(
                    [Comment(taskId, commentId, body: "Loaded after retry")]);
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(item => item.IsTask));

        Assert.True(vm.IsTaskCardReady);
        Assert.True(vm.HasTaskCommentsError);
        Assert.Contains("comments offline", vm.TaskCommentsError);
        Assert.False(vm.AreTaskCommentsLoading);
        Assert.False(vm.AreTaskCommentsLoaded);
        Assert.False(vm.HasTaskComments);
        Assert.False(vm.ShowTaskCommentsEmpty);

        await vm.RetryTaskCommentsCommand.ExecuteAsync(null);

        Assert.False(vm.HasTaskCommentsError);
        Assert.Equal(string.Empty, vm.TaskCommentsError);
        Assert.True(vm.AreTaskCommentsLoaded);
        Assert.False(vm.AreTaskCommentsLoading);
        var comment = Assert.Single(vm.TaskComments);
        Assert.Equal("Loaded after retry", comment.Body);
        Assert.Equal(2, source.CommentLoadCalls);
    }

    [Fact]
    public async Task Stale_comment_load_does_not_replace_comments_of_newer_task()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var firstCommentId = Guid.NewGuid();
        var secondCommentId = Guid.NewGuid();
        var snapshot = SnapshotFor(
            projectId,
            TaskSummary(firstId, statusId, "First task"),
            TaskSummary(secondId, statusId, "Second task"));
        var firstDetails = SimpleTaskDetails(firstId, projectId, statusId, "First details");
        var secondDetails = SimpleTaskDetails(secondId, projectId, statusId, "Second details");
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRelease = new TaskCompletionSource<IReadOnlyList<TaskerTaskComment>?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, id, _) => Task.FromResult<TaskerTaskDetails?>(
                id == firstId ? firstDetails : secondDetails),
            TaskCommentsAsync = (_, _, id, _) =>
            {
                if (id == firstId)
                {
                    firstStarted.TrySetResult();
                    return firstRelease.Task;
                }

                return Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(
                    [Comment(secondId, secondCommentId, body: "Second comment")]);
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        var rows = vm.TaskListRows.Where(item => item.IsTask).ToArray();

        var firstOpen = vm.OpenTaskCommand.ExecuteAsync(rows.Single(row => row.TaskId == firstId));
        await firstStarted.Task;
        Assert.True(vm.IsTaskCardReady);
        Assert.True(vm.AreTaskCommentsLoading);
        await vm.OpenTaskCommand.ExecuteAsync(rows.Single(row => row.TaskId == secondId));
        Assert.Equal("Second details", vm.TaskCardTitle);
        Assert.Equal("Second comment", vm.TaskComments.Single().Body);

        firstRelease.SetResult([Comment(firstId, firstCommentId, body: "First comment")]);
        await firstOpen;

        Assert.Equal("Second details", vm.TaskCardTitle);
        Assert.Equal(secondCommentId, vm.TaskComments.Single().Id);
        Assert.Equal("Second comment", vm.TaskComments.Single().Body);
        Assert.False(vm.AreTaskCommentsLoading);
        Assert.False(vm.HasTaskCommentsError);
        Assert.Equal("1", vm.TaskCommentsCountText);
    }

    [Fact]
    public async Task Field_editing_normalizes_text_number_bool_date_and_multiple_values()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var noteId = Guid.NewGuid();
        var countId = Guid.NewGuid();
        var ratioId = Guid.NewGuid();
        var flagId = Guid.NewGuid();
        var dueId = Guid.NewGuid();
        var tagsId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task") with
        {
            TypeId = typeId,
            Version = "v1",
            FieldViews =
            [
                new TaskerTaskFieldView(noteId, "Note", "string", false, false, "catalog", ["old"], ["old"]),
                new TaskerTaskFieldView(countId, "Count", "int", false, false, "type", ["3"], ["3"]),
                new TaskerTaskFieldView(ratioId, "Ratio", "float", false, false, "type", ["1.5"], ["1.5"]),
                new TaskerTaskFieldView(flagId, "Flag", "bool", false, false, "type", ["false"], ["false"]),
                new TaskerTaskFieldView(dueId, "Due", "date", false, false, "catalog", ["2026-12-20"], ["2026-12-20"]),
                new TaskerTaskFieldView(tagsId, "Tags", "string", true, false, "catalog", ["a", "b"], ["a", "b"]),
            ],
        };
        var versionCounter = 1;
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            OnUpdateFields = (id, changes, version) =>
            {
                var updates = changes.ToDictionary(change => change.FieldId, change => change.Values.ToArray());
                currentDetails = currentDetails with
                {
                    Version = "v" + (++versionCounter),
                    FieldViews = currentDetails.FieldViews
                        .Select(field => updates.TryGetValue(field.FieldId, out var values)
                            ? field with { Values = values, Texts = values.ToArray() }
                            : field)
                        .ToArray(),
                };
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));

        TaskCardFieldEditorItem Item(Guid id) => vm.TaskCardFieldEditors.Single(item => item.FieldId == id);

        Assert.True(vm.HasTaskCardFieldEditors);
        Assert.Equal(6, vm.TaskCardFieldEditors.Count);
        Assert.Equal("old", Item(noteId).Value);
        Assert.True(Item(noteId).CanEdit);
        Assert.NotNull(Item(noteId).EditCommand);
        Assert.Equal(2, source.VocabularyCalls);

        vm.BeginTaskFieldEditCommand.Execute(Item(noteId));
        Assert.True(vm.IsEditingTaskField);
        Assert.Equal("Note", vm.FieldEditHeading);
        Assert.Equal("String", vm.FieldEditTypeLabel);
        Assert.True(vm.FieldEditUsesTextInput);
        Assert.False(vm.FieldEditIsBool);
        Assert.True(vm.CanSaveTaskField);
        Assert.True(vm.CanClearTaskField);
        Assert.Equal("old", vm.FieldEditDraft);
        vm.FieldEditDraft = "  new value  ";
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);

        var first = Assert.Single(source.FieldUpdates);
        Assert.Equal(taskId, first.TaskId);
        Assert.Equal(noteId, Assert.Single(first.Changes).FieldId);
        Assert.Equal(["new value"], Assert.Single(first.Changes).Values);
        Assert.Equal("v1", first.Version);
        Assert.False(vm.IsEditingTaskField);
        Assert.False(vm.IsTaskFieldSaving);
        Assert.False(vm.HasTaskCardActionMessage);
        Assert.Equal("new value", Item(noteId).Value);

        vm.BeginTaskFieldEditCommand.Execute(Item(countId));
        Assert.Equal("Integer", vm.FieldEditTypeLabel);
        vm.FieldEditDraft = "abc";
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);
        Assert.Single(source.FieldUpdates);
        Assert.True(vm.IsEditingTaskField);
        Assert.True(vm.HasTaskFieldValidationMessage);
        Assert.Equal("Invalid value", vm.TaskFieldValidationMessage);
        vm.FieldEditDraft = " 42 ";
        Assert.False(vm.HasTaskFieldValidationMessage);
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);
        Assert.Equal(2, source.FieldUpdates.Count);
        Assert.Equal(["42"], source.FieldUpdates[1].Changes.Single().Values);
        Assert.Equal("v2", source.FieldUpdates[1].Version);
        Assert.Equal("42", Item(countId).Value);

        vm.BeginTaskFieldEditCommand.Execute(Item(ratioId));
        Assert.Equal("Decimal", vm.FieldEditTypeLabel);
        Assert.Equal("1.5", vm.FieldEditDraft);
        vm.FieldEditDraft = "2,5";
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);
        Assert.Equal(["2.5"], source.FieldUpdates[2].Changes.Single().Values);
        Assert.Equal("v3", source.FieldUpdates[2].Version);
        Assert.Equal("2.5", Item(ratioId).Value);

        vm.BeginTaskFieldEditCommand.Execute(Item(flagId));
        Assert.True(vm.FieldEditIsBool);
        Assert.False(vm.FieldEditUsesTextInput);
        Assert.Equal("Yes/no", vm.FieldEditTypeLabel);
        Assert.False(vm.FieldEditBoolDraft);
        Assert.Equal("No", vm.FieldEditBoolDisplay);
        vm.FieldEditBoolDraft = true;
        Assert.Equal("Yes", vm.FieldEditBoolDisplay);
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);
        Assert.Equal(["true"], source.FieldUpdates[3].Changes.Single().Values);
        Assert.Equal("v4", source.FieldUpdates[3].Version);
        Assert.Equal("Yes", Item(flagId).Value);

        vm.BeginTaskFieldEditCommand.Execute(Item(dueId));
        Assert.Equal("Date", vm.FieldEditTypeLabel);
        Assert.Equal("yyyy-MM-dd", vm.FieldEditPlaceholder);
        vm.FieldEditDraft = "2027-01-05";
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);
        Assert.Equal(["2027-01-05"], source.FieldUpdates[4].Changes.Single().Values);
        Assert.Equal("v5", source.FieldUpdates[4].Version);
        Assert.Equal("2027-01-05", Item(dueId).Value);

        vm.BeginTaskFieldEditCommand.Execute(Item(tagsId));
        Assert.True(vm.FieldEditAcceptsReturn);
        Assert.Equal("a\nb", vm.FieldEditDraft);
        vm.FieldEditDraft = " x \n\n y ";
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);
        Assert.Equal(["x", "y"], source.FieldUpdates[5].Changes.Single().Values);
        Assert.Equal("v6", source.FieldUpdates[5].Version);
        Assert.Equal("x, y", Item(tagsId).Value);
        Assert.False(vm.IsTaskFieldSaving);
    }

    [Fact]
    public async Task Field_editing_validates_required_and_clears_optional_field()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var requiredId = Guid.NewGuid();
        var noteId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task") with
        {
            TypeId = typeId,
            Version = "v1",
            FieldViews =
            [
                new TaskerTaskFieldView(requiredId, "Summary", "string", false, true, "type", ["keep"], ["keep"]),
                new TaskerTaskFieldView(noteId, "Note", "string", false, false, "catalog", ["old"], ["old"]),
            ],
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            OnUpdateFields = (id, changes, version) =>
            {
                var update = Assert.Single(changes);
                currentDetails = currentDetails with
                {
                    Version = "v2",
                    FieldViews = currentDetails.FieldViews
                        .Select(field => field.FieldId == update.FieldId
                            ? field with { Values = update.Values.ToArray(), Texts = update.Values.ToArray() }
                            : field)
                        .ToArray(),
                };
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));

        TaskCardFieldEditorItem Item(Guid id) => vm.TaskCardFieldEditors.Single(item => item.FieldId == id);

        Assert.Equal("Summary *", Item(requiredId).Label);
        vm.BeginTaskFieldEditCommand.Execute(Item(requiredId));
        Assert.True(vm.IsEditingTaskField);
        Assert.False(vm.CanClearTaskField);
        vm.FieldEditDraft = "   ";
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);
        Assert.Empty(source.FieldUpdates);
        Assert.True(vm.HasTaskFieldValidationMessage);
        Assert.Equal("Required", vm.TaskFieldValidationMessage);
        Assert.True(vm.IsEditingTaskField);
        vm.CancelTaskFieldEditCommand.Execute(null);
        Assert.False(vm.IsEditingTaskField);
        Assert.False(vm.HasTaskFieldValidationMessage);

        vm.BeginTaskFieldEditCommand.Execute(Item(noteId));
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);
        Assert.Empty(source.FieldUpdates);
        Assert.False(vm.IsEditingTaskField);

        vm.BeginTaskFieldEditCommand.Execute(Item(noteId));
        Assert.True(vm.CanClearTaskField);
        await vm.ClearTaskFieldCommand.ExecuteAsync(null);
        var update = Assert.Single(source.FieldUpdates);
        Assert.Equal(noteId, update.Changes.Single().FieldId);
        Assert.Empty(update.Changes.Single().Values);
        Assert.Equal("v1", update.Version);
        Assert.False(vm.IsEditingTaskField);
        Assert.Equal("not set", Item(noteId).Value);
        Assert.True(Item(noteId).IsEmpty);
        Assert.False(vm.HasTaskCardActionMessage);
    }

    [Fact]
    public async Task Enum_field_editor_uses_vocabulary_values_and_saves_ids_and_multiple_selection()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var enumId = Guid.NewGuid();
        var otherEnumId = Guid.NewGuid();
        var highId = Guid.NewGuid();
        var lowId = Guid.NewGuid();
        var singleFieldId = Guid.NewGuid();
        var multiFieldId = Guid.NewGuid();
        var unknownFieldId = Guid.NewGuid();
        var high = highId.ToString("D");
        var low = lowId.ToString("D");
        var vocabulary = new TaskerTaskVocabulary(
            [],
            [],
            [new TaskerFieldEnum(enumId, "Priority", [new TaskerFieldEnumValue(highId, "High"), new TaskerFieldEnumValue(lowId, "Low")])]);
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task") with
        {
            TypeId = typeId,
            Version = "v1",
            FieldViews =
            [
                new TaskerTaskFieldView(singleFieldId, "Priority", "enum", false, false, "catalog", [high], ["High"], enumId),
                new TaskerTaskFieldView(multiFieldId, "Labels", "enum", true, false, "catalog", [high], ["High"], enumId),
                new TaskerTaskFieldView(unknownFieldId, "Unknown", "enum", false, false, "catalog", ["x"], ["X"], otherEnumId),
            ],
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
            OnUpdateFields = (id, changes, version) =>
            {
                var update = Assert.Single(changes);
                var values = update.Values.ToArray();
                currentDetails = currentDetails with
                {
                    Version = "v" + (currentDetails.Version.TrimStart('v') == "1" ? "2" : "3"),
                    FieldViews = currentDetails.FieldViews
                        .Select(field => field.FieldId == update.FieldId
                            ? field with
                            {
                                Values = values,
                                Texts = values.Select(value => value == low ? "Low" : "High").ToArray(),
                            }
                            : field)
                        .ToArray(),
                };
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));

        TaskCardFieldEditorItem Item(Guid id) => vm.TaskCardFieldEditors.Single(item => item.FieldId == id);

        Assert.True(Item(singleFieldId).CanEdit);
        Assert.True(Item(multiFieldId).CanEdit);
        Assert.False(Item(unknownFieldId).CanEdit);
        Assert.Null(Item(unknownFieldId).EditCommand);
        Assert.Equal("X", Item(unknownFieldId).Value);

        vm.BeginTaskFieldEditCommand.Execute(Item(singleFieldId));
        Assert.True(vm.FieldEditIsSingleEnum);
        Assert.False(vm.FieldEditIsMultipleEnum);
        Assert.False(vm.FieldEditUsesTextInput);
        Assert.Equal("List", vm.FieldEditTypeLabel);
        Assert.Equal(3, vm.FieldEditEnumOptions.Count);
        Assert.Equal("Clear", vm.FieldEditEnumOptions[0].Name);
        Assert.Equal("High", vm.FieldEditSelectedEnumOption!.Name);
        vm.FieldEditSelectedEnumOption = vm.FieldEditEnumOptions.Single(option => option.Value == low);
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);

        var first = Assert.Single(source.FieldUpdates);
        Assert.Equal([low], first.Changes.Single().Values);
        Assert.Equal("v1", first.Version);
        Assert.Equal("Low", Item(singleFieldId).Value);
        Assert.False(vm.IsEditingTaskField);

        vm.BeginTaskFieldEditCommand.Execute(Item(multiFieldId));
        Assert.True(vm.FieldEditIsMultipleEnum);
        Assert.False(vm.FieldEditIsSingleEnum);
        Assert.Equal(2, vm.FieldEditEnumChoices.Count);
        Assert.True(vm.FieldEditEnumChoices.Single(choice => choice.Value == high).IsSelected);
        Assert.False(vm.FieldEditEnumChoices.Single(choice => choice.Value == low).IsSelected);
        vm.FieldEditEnumChoices.Single(choice => choice.Value == low).IsSelected = true;
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);

        Assert.Equal(2, source.FieldUpdates.Count);
        Assert.Equal([high, low], source.FieldUpdates[1].Changes.Single().Values);
        Assert.Equal("v2", source.FieldUpdates[1].Version);
        Assert.Equal("High, Low", Item(multiFieldId).Value);
    }

    [Fact]
    public async Task Field_edit_error_keeps_editor_and_conflict_reloads_card()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var noteId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task") with
        {
            TypeId = typeId,
            Version = "v1",
            FieldViews = [new TaskerTaskFieldView(noteId, "Note", "string", false, false, "catalog", ["old"], ["old"])],
        };
        var conflict = false;
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            OnUpdateFields = (id, changes, version) =>
            {
                if (conflict)
                {
                    currentDetails = currentDetails with { Version = "v2" };
                    throw new TaskerApiException("Task was changed by someone else", "entity.modified", 409);
                }

                throw new TaskerApiException("invalid value", "validation.invalid", 400);
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
        vm.BeginTaskFieldEditCommand.Execute(vm.TaskCardFieldEditors.Single());
        vm.FieldEditDraft = "bad";

        await vm.SaveTaskFieldCommand.ExecuteAsync(null);

        Assert.Single(source.FieldUpdates);
        Assert.True(vm.IsEditingTaskField);
        Assert.Equal("bad", vm.FieldEditDraft);
        Assert.False(vm.IsTaskFieldSaving);
        Assert.Contains("invalid value", vm.TaskCardActionMessage);
        Assert.Equal(1, source.TaskDetailCalls);

        conflict = true;
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);

        Assert.Equal(2, source.FieldUpdates.Count);
        Assert.Equal(2, source.TaskDetailCalls);
        Assert.False(vm.IsEditingTaskField);
        Assert.Equal(string.Empty, vm.FieldEditDraft);
        Assert.False(vm.IsTaskFieldSaving);
        Assert.True(vm.IsTaskCardReady);
        Assert.Equal("The task changed while you were editing", vm.TaskCardActionMessage);
    }

    [Fact]
    public async Task Catalog_field_can_be_added_and_extra_field_removed_with_confirmation()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var typeFieldId = Guid.NewGuid();
        var noteId = Guid.NewGuid();
        var tagsId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var vocabulary = new TaskerTaskVocabulary(
            [new TaskerTaskTypeSummary(typeId, "Task", Guid.NewGuid(), [typeFieldId])],
            [
                new TaskerFieldDefinition(typeFieldId, "Summary", "string", false, null),
                new TaskerFieldDefinition(noteId, "Note", "string", false, null),
                new TaskerFieldDefinition(tagsId, "Tags", "string", true, null),
            ],
            []);
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task") with
        {
            TypeId = typeId,
            Version = "v1",
            FieldViews =
            [
                new TaskerTaskFieldView(typeFieldId, "Summary", "string", false, true, "type", ["Keep"], ["Keep"]),
                new TaskerTaskFieldView(noteId, "Note", "string", false, false, "extra", ["old"], ["old"]),
            ],
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
            OnUpdateFieldChanges = (_, changes, _) =>
            {
                currentDetails = ApplyFieldChanges(currentDetails, changes, vocabulary);
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
        TaskCardFieldEditorItem Item(Guid id) =>
            vm.TaskCardFieldEditors.Single(item => item.FieldId == id);

        Assert.True(vm.CanManageTaskFields);
        Assert.True(vm.CanAddTaskField);
        var addable = Assert.Single(vm.AddableTaskFields);
        Assert.Equal(tagsId, addable.Id);
        Assert.Equal("Tags", addable.Name);
        Assert.False(Item(typeFieldId).CanRemove);
        Assert.False(Item(typeFieldId).CanEditDefinition);
        Assert.True(Item(noteId).CanRemove);
        Assert.False(Item(noteId).CanEditDefinition);
        Assert.False(Item(typeFieldId).CanEditDefinition);

        vm.RequestTaskFieldDeleteCommand.Execute(Item(typeFieldId));
        Assert.False(vm.HasPendingTaskFieldDelete);
        Assert.Empty(source.FieldChangesUpdates);

        await vm.AddTaskFieldCommand.ExecuteAsync(addable);

        var add = Assert.Single(source.FieldChangesUpdates);
        Assert.Equal([tagsId], add.Changes.AddFields!);
        Assert.Null(add.Changes.RemoveFields);
        Assert.Null(add.Changes.NewOwnFields);
        Assert.Equal("v1", add.Version);
        Assert.Equal("v2", currentDetails.Version);
        Assert.Empty(vm.AddableTaskFields);
        Assert.True(vm.CanAddTaskField);
        Assert.True(vm.CanManageTaskFields);
        var tags = Item(tagsId);
        Assert.Equal("Tags", tags.Name);
        Assert.Equal("extra", tags.Source);
        Assert.True(tags.CanRemove);
        Assert.Equal(string.Empty, vm.TaskCardActionMessage);
        Assert.False(vm.IsTaskFieldStructureSaving);

        vm.RequestTaskFieldDeleteCommand.Execute(Item(tagsId));
        Assert.True(vm.HasPendingTaskFieldDelete);
        Assert.Contains("Tags", vm.TaskFieldDeleteMessage);
        Assert.True(vm.CanConfirmTaskFieldDelete);
        vm.CancelTaskFieldDeleteCommand.Execute(null);
        Assert.False(vm.HasPendingTaskFieldDelete);
        Assert.Single(source.FieldChangesUpdates);
        Assert.NotNull(Item(tagsId));

        vm.RequestTaskFieldDeleteCommand.Execute(Item(tagsId));
        await vm.ConfirmTaskFieldDeleteCommand.ExecuteAsync(null);

        Assert.Equal(2, source.FieldChangesUpdates.Count);
        var remove = source.FieldChangesUpdates[1];
        Assert.Equal([tagsId], remove.Changes.RemoveFields!);
        Assert.Null(remove.Changes.AddFields);
        Assert.Equal("v2", remove.Version);
        Assert.False(vm.HasPendingTaskFieldDelete);
        Assert.DoesNotContain(vm.TaskCardFieldEditors, item => item.FieldId == tagsId);
        Assert.Contains(vm.TaskCardFieldEditors, item => item.FieldId == typeFieldId);
        Assert.Contains(vm.TaskCardFieldEditors, item => item.FieldId == noteId);
        Assert.Equal("v3", currentDetails.Version);
        Assert.Equal(string.Empty, vm.TaskCardActionMessage);
        Assert.False(vm.IsTaskFieldStructureSaving);
        Assert.Empty(source.FieldUpdates);
    }

    [Fact]
    public async Task Adding_and_removing_a_field_handles_api_errors_and_conflict_with_fresh_version()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var typeFieldId = Guid.NewGuid();
        var tagsId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var vocabulary = new TaskerTaskVocabulary(
            [new TaskerTaskTypeSummary(typeId, "Task", Guid.NewGuid(), [typeFieldId])],
            [
                new TaskerFieldDefinition(typeFieldId, "Summary", "string", false, null),
                new TaskerFieldDefinition(tagsId, "Tags", "string", true, null),
            ],
            []);
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task") with
        {
            TypeId = typeId,
            Version = "v1",
            FieldViews =
            [
                new TaskerTaskFieldView(typeFieldId, "Summary", "string", false, true, "type", ["Keep"], ["Keep"]),
            ],
        };
        var mode = "add-error";
        var versions = new List<string>();
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
            OnUpdateFieldChanges = (_, changes, version) =>
            {
                versions.Add(version);
                if (changes.AddFields is not null)
                {
                    if (mode == "add-error")
                    {
                        throw new TaskerApiException("add failed", "validation.invalid", 400);
                    }

                    if (mode == "add-conflict")
                    {
                        currentDetails = currentDetails with { Version = "v2" };
                        throw new TaskerApiException("Task changed", "entity.modified", 409);
                    }
                }

                if (changes.RemoveFields is not null)
                {
                    if (mode == "remove-error")
                    {
                        throw new TaskerApiException("remove failed", "validation.invalid", 400);
                    }

                    if (mode == "remove-conflict")
                    {
                        currentDetails = currentDetails with { Version = "v4" };
                        throw new TaskerApiException("Task changed", "entity.modified", 409);
                    }
                }

                currentDetails = ApplyFieldChanges(currentDetails, changes, vocabulary);
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
        TaskCardFieldEditorItem Item(Guid id) =>
            vm.TaskCardFieldEditors.Single(item => item.FieldId == id);

        await vm.AddTaskFieldCommand.ExecuteAsync(Assert.Single(vm.AddableTaskFields));

        Assert.Single(versions);
        Assert.Equal("v1", versions[0]);
        Assert.False(vm.IsTaskFieldStructureSaving);
        Assert.Contains("add failed", vm.TaskCardActionMessage);
        Assert.Single(vm.AddableTaskFields);
        Assert.DoesNotContain(vm.TaskCardFieldEditors, item => item.FieldId == tagsId);
        Assert.True(vm.CanAddTaskField);

        mode = "add-conflict";
        await vm.AddTaskFieldCommand.ExecuteAsync(Assert.Single(vm.AddableTaskFields));

        Assert.Equal(2, versions.Count);
        Assert.Equal("v1", versions[1]);
        Assert.Equal("v2", currentDetails.Version);
        Assert.Equal("The task changed while you were editing", vm.TaskCardActionMessage);
        Assert.Single(vm.AddableTaskFields);
        Assert.True(vm.CanAddTaskField);
        Assert.False(vm.IsTaskFieldStructureSaving);

        mode = "success";
        await vm.AddTaskFieldCommand.ExecuteAsync(Assert.Single(vm.AddableTaskFields));

        Assert.Equal(3, versions.Count);
        Assert.Equal("v2", versions[2]);
        Assert.Contains(vm.TaskCardFieldEditors, item => item.FieldId == tagsId);
        Assert.Empty(vm.AddableTaskFields);
        Assert.Equal("v3", currentDetails.Version);

        mode = "remove-error";
        vm.RequestTaskFieldDeleteCommand.Execute(Item(tagsId));
        await vm.ConfirmTaskFieldDeleteCommand.ExecuteAsync(null);

        Assert.Equal(4, versions.Count);
        Assert.Equal("v3", versions[3]);
        Assert.True(vm.HasPendingTaskFieldDelete);
        Assert.True(vm.CanConfirmTaskFieldDelete);
        Assert.Contains("remove failed", vm.TaskCardActionMessage);
        Assert.Contains(vm.TaskCardFieldEditors, item => item.FieldId == tagsId);
        Assert.False(vm.IsTaskFieldStructureSaving);

        mode = "remove-conflict";
        await vm.ConfirmTaskFieldDeleteCommand.ExecuteAsync(null);

        Assert.Equal(5, versions.Count);
        Assert.Equal("v3", versions[4]);
        Assert.Equal("v4", currentDetails.Version);
        Assert.True(vm.HasPendingTaskFieldDelete);
        Assert.Equal("The task changed while you were editing", vm.TaskCardActionMessage);
        Assert.Contains(vm.TaskCardFieldEditors, item => item.FieldId == tagsId);
        Assert.False(vm.IsTaskFieldStructureSaving);

        mode = "success";
        await vm.ConfirmTaskFieldDeleteCommand.ExecuteAsync(null);

        Assert.Equal(6, versions.Count);
        Assert.Equal("v4", versions[5]);
        Assert.False(vm.HasPendingTaskFieldDelete);
        Assert.DoesNotContain(vm.TaskCardFieldEditors, item => item.FieldId == tagsId);
        Assert.Equal("v5", currentDetails.Version);
        Assert.Equal(string.Empty, vm.TaskCardActionMessage);
        Assert.False(vm.IsTaskFieldStructureSaving);
    }

    [Fact]
    public async Task Custom_field_form_validates_name_type_value_and_keeps_draft_on_api_error()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var typeFieldId = Guid.NewGuid();
        var enumId = Guid.NewGuid();
        var highId = Guid.NewGuid();
        var lowId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var vocabulary = new TaskerTaskVocabulary(
            [new TaskerTaskTypeSummary(typeId, "Task", Guid.NewGuid(), [typeFieldId])],
            [new TaskerFieldDefinition(typeFieldId, "Summary", "string", false, null)],
            [new TaskerFieldEnum(enumId, "Priority", [new TaskerFieldEnumValue(highId, "High"), new TaskerFieldEnumValue(lowId, "Low")])]);
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task") with
        {
            TypeId = typeId,
            Version = "v1",
            FieldViews =
            [
                new TaskerTaskFieldView(typeFieldId, "Summary", "string", false, true, "type", ["Keep"], ["Keep"]),
            ],
        };
        var mode = "api-error";
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
            OnUpdateFieldChanges = (_, changes, _) =>
            {
                if (mode == "api-error")
                {
                    throw new TaskerApiException("definition rejected", "validation.invalid", 400);
                }

                currentDetails = ApplyFieldChanges(currentDetails, changes, vocabulary);
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));

        Assert.True(vm.CanCreateOwnField);
        vm.BeginCreateOwnFieldCommand.Execute(null);

        Assert.True(vm.IsEditingOwnField);
        Assert.False(vm.OwnFieldEditingExisting);
        Assert.Equal("Custom task field", vm.OwnFieldEditHeading);
        Assert.Equal(["string", "int", "float", "bool", "date", "enum"],
            vm.OwnFieldTypeOptions.Select(option => option.Value));
        Assert.Equal("string", vm.OwnFieldSelectedTypeOption!.Value);
        Assert.Equal("Integer", vm.OwnFieldTypeOptions.Single(option => option.Value == "int").Name);
        Assert.Equal("Priority", Assert.Single(vm.OwnFieldEnumOptions).Name);
        Assert.False(vm.OwnFieldMultipleDraft);
        Assert.False(vm.OwnFieldRequiredDraft);

        await vm.SaveOwnFieldCommand.ExecuteAsync(null);

        Assert.True(vm.IsEditingOwnField);
        Assert.True(vm.HasOwnFieldValidationMessage);
        Assert.Contains("Field name", vm.OwnFieldValidationMessage);
        Assert.Empty(source.FieldChangesUpdates);

        vm.OwnFieldNameDraft = "Bad name";
        await vm.SaveOwnFieldCommand.ExecuteAsync(null);

        Assert.Equal("Name: letters and digits only", vm.OwnFieldValidationMessage);
        Assert.Empty(source.FieldChangesUpdates);

        vm.OwnFieldNameDraft = "Estimate";
        vm.OwnFieldSelectedTypeOption = vm.OwnFieldTypeOptions.Single(option => option.Value == "int");
        Assert.True(vm.OwnFieldUsesValueText);
        Assert.False(vm.OwnFieldIsBool);
        vm.OwnFieldValueDraft = "abc";
        await vm.SaveOwnFieldCommand.ExecuteAsync(null);

        Assert.Equal("Invalid value", vm.OwnFieldValidationMessage);
        Assert.Empty(source.FieldChangesUpdates);

        vm.OwnFieldValueDraft = " 42 ";
        await vm.SaveOwnFieldCommand.ExecuteAsync(null);

        var failed = Assert.Single(source.FieldChangesUpdates);
        Assert.Equal("v1", failed.Version);
        var attemptedOwn = Assert.Single(failed.Changes.NewOwnFields!);
        Assert.Equal("Estimate", attemptedOwn.Name);
        Assert.Equal("int", attemptedOwn.Type);
        Assert.Equal(["42"], attemptedOwn.Values!);
        Assert.False(attemptedOwn.Required);
        Assert.False(attemptedOwn.Multiple);
        Assert.Null(attemptedOwn.EnumId);
        Assert.Contains("definition rejected", vm.TaskCardActionMessage);
        Assert.False(vm.IsOwnFieldSaving);
        Assert.True(vm.IsEditingOwnField);
        Assert.Equal("Estimate", vm.OwnFieldNameDraft);
        Assert.Equal("int", vm.OwnFieldSelectedTypeOption!.Value);
        Assert.Equal(" 42 ", vm.OwnFieldValueDraft);
        Assert.False(vm.HasOwnFieldValidationMessage);

        mode = "success";
        await vm.SaveOwnFieldCommand.ExecuteAsync(null);

        Assert.Equal(2, source.FieldChangesUpdates.Count);
        Assert.Equal("v1", source.FieldChangesUpdates[1].Version);
        Assert.Equal("v2", currentDetails.Version);
        Assert.False(vm.IsEditingOwnField);
        Assert.False(vm.IsOwnFieldSaving);
        Assert.Equal(string.Empty, vm.TaskCardActionMessage);
        var created = vm.TaskCardFieldEditors.Single(item => item.Name == "Estimate");
        Assert.Equal("42", created.Value);
        Assert.Equal("own", created.Source);
        Assert.True(created.CanEditDefinition);
        Assert.True(created.CanRemove);

        vm.BeginCreateOwnFieldCommand.Execute(null);
        vm.OwnFieldNameDraft = "Estimate";
        await vm.SaveOwnFieldCommand.ExecuteAsync(null);
        Assert.Equal("A field with this name already exists", vm.OwnFieldValidationMessage);
        Assert.Equal(2, source.FieldChangesUpdates.Count);
        Assert.True(vm.IsEditingOwnField);
        vm.CancelOwnFieldEditCommand.Execute(null);
        Assert.False(vm.IsEditingOwnField);
    }

    [Fact]
    public async Task Custom_enum_multiple_required_field_validates_selection_and_sends_enum_id()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var enumId = Guid.NewGuid();
        var highId = Guid.NewGuid();
        var lowId = Guid.NewGuid();
        var high = highId.ToString("D");
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var vocabulary = new TaskerTaskVocabulary(
            [new TaskerTaskTypeSummary(typeId, "Task", Guid.NewGuid(), [])],
            [],
            [new TaskerFieldEnum(enumId, "Priority", [new TaskerFieldEnumValue(highId, "High"), new TaskerFieldEnumValue(lowId, "Low")])]);
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task") with
        {
            TypeId = typeId,
            Version = "v1",
            FieldViews = [],
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
            OnUpdateFieldChanges = (_, changes, _) =>
            {
                currentDetails = ApplyFieldChanges(currentDetails, changes, vocabulary);
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
        vm.BeginCreateOwnFieldCommand.Execute(null);
        vm.OwnFieldNameDraft = "Risks";
        vm.OwnFieldSelectedTypeOption = vm.OwnFieldTypeOptions.Single(option => option.Value == "enum");

        Assert.True(vm.OwnFieldIsEnum);
        Assert.True(vm.OwnFieldIsSingleEnum);
        Assert.False(vm.OwnFieldIsMultipleEnum);
        Assert.Equal("Priority", Assert.Single(vm.OwnFieldEnumOptions).Name);
        Assert.Null(vm.OwnFieldSelectedEnumOption);
        vm.OwnFieldSelectedEnumOption = Assert.Single(vm.OwnFieldEnumOptions);
        Assert.NotNull(vm.OwnFieldSelectedEnumValueOption);
        Assert.Equal(string.Empty, vm.OwnFieldSelectedEnumValueOption!.Value);
        Assert.Equal(["", high, lowId.ToString("D")], vm.OwnFieldEnumValueOptions.Select(option => option.Value));

        vm.OwnFieldRequiredDraft = true;
        vm.OwnFieldMultipleDraft = true;

        Assert.True(vm.OwnFieldIsMultipleEnum);
        Assert.False(vm.OwnFieldIsSingleEnum);
        Assert.Equal(2, vm.OwnFieldEnumValueChoices.Count);
        Assert.All(vm.OwnFieldEnumValueChoices, choice => Assert.False(choice.IsSelected));
        await vm.SaveOwnFieldCommand.ExecuteAsync(null);

        Assert.True(vm.HasOwnFieldValidationMessage);
        Assert.Equal("Required", vm.OwnFieldValidationMessage);
        Assert.Empty(source.FieldChangesUpdates);

        vm.OwnFieldEnumValueChoices.Single(choice => choice.Value == high).IsSelected = true;
        await vm.SaveOwnFieldCommand.ExecuteAsync(null);

        var update = Assert.Single(source.FieldChangesUpdates);
        Assert.Equal("v1", update.Version);
        var own = Assert.Single(update.Changes.NewOwnFields!);
        Assert.Equal("Risks", own.Name);
        Assert.Equal("enum", own.Type);
        Assert.Equal(enumId, own.EnumId);
        Assert.True(own.Required);
        Assert.True(own.Multiple);
        Assert.Equal([high], own.Values!);
        Assert.False(vm.IsEditingOwnField);
        var created = vm.TaskCardFieldEditors.Single(item => item.Name == "Risks");
        Assert.Equal("High", created.Value);
        Assert.Equal("own", created.Source);

        vm.BeginCreateOwnFieldCommand.Execute(null);
        vm.OwnFieldNameDraft = "Mode";
        vm.OwnFieldSelectedTypeOption = vm.OwnFieldTypeOptions.Single(option => option.Value == "enum");
        await vm.SaveOwnFieldCommand.ExecuteAsync(null);
        Assert.True(vm.HasOwnFieldValidationMessage);
        Assert.Equal("Choose an enum (create one first if there are none)", vm.OwnFieldValidationMessage);
        Assert.Single(source.FieldChangesUpdates);
        vm.CancelOwnFieldEditCommand.Execute(null);
        Assert.False(vm.IsEditingOwnField);
    }

    [Fact]
    public async Task Own_field_edit_keeps_id_for_value_change_and_replaces_definition_with_new_field()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var ownId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task") with
        {
            Version = "v1",
            FieldViews =
            [
                new TaskerTaskFieldView(ownId, "Score", "int", false, false, "own", ["5"], ["5"]),
            ],
        };
        var vocabulary = TaskerTaskVocabulary.Empty;
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
            OnUpdateFieldChanges = (_, changes, _) =>
            {
                currentDetails = ApplyFieldChanges(currentDetails, changes, vocabulary);
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
        TaskCardFieldEditorItem Item(Guid id) =>
            vm.TaskCardFieldEditors.Single(item => item.FieldId == id);

        Assert.True(Item(ownId).CanEditDefinition);
        Assert.True(Item(ownId).CanRemove);
        vm.BeginEditOwnFieldCommand.Execute(Item(ownId));

        Assert.True(vm.IsEditingOwnField);
        Assert.True(vm.OwnFieldEditingExisting);
        Assert.Equal("Edit custom field", vm.OwnFieldEditHeading);
        Assert.True(vm.ShowOwnFieldReplaceHint);
        Assert.Equal("Score", vm.OwnFieldNameDraft);
        Assert.Equal("int", vm.OwnFieldSelectedTypeOption!.Value);
        Assert.Equal("5", vm.OwnFieldValueDraft);
        Assert.False(vm.OwnFieldMultipleDraft);
        Assert.False(vm.OwnFieldRequiredDraft);

        vm.OwnFieldValueDraft = "7";
        await vm.SaveOwnFieldCommand.ExecuteAsync(null);

        var valueUpdate = Assert.Single(source.FieldChangesUpdates);
        Assert.Equal("v1", valueUpdate.Version);
        Assert.Null(valueUpdate.Changes.AddFields);
        Assert.Null(valueUpdate.Changes.RemoveFields);
        Assert.Null(valueUpdate.Changes.NewOwnFields);
        var valueChange = Assert.Single(valueUpdate.Changes.Values!);
        Assert.Equal(ownId, valueChange.FieldId);
        Assert.Equal(["7"], valueChange.Values);
        Assert.Equal("v2", currentDetails.Version);
        Assert.False(vm.IsEditingOwnField);
        Assert.Equal(ownId, Item(ownId).FieldId);
        Assert.Equal("7", Item(ownId).Value);

        vm.BeginEditOwnFieldCommand.Execute(Item(ownId));
        vm.OwnFieldNameDraft = "Points";
        vm.OwnFieldSelectedTypeOption = vm.OwnFieldTypeOptions.Single(option => option.Value == "float");
        vm.OwnFieldMultipleDraft = true;
        vm.OwnFieldValueDraft = "1.5\n2.5";
        await vm.SaveOwnFieldCommand.ExecuteAsync(null);

        Assert.Equal(2, source.FieldChangesUpdates.Count);
        var replacement = source.FieldChangesUpdates[1];
        Assert.Equal("v2", replacement.Version);
        Assert.Equal([ownId], replacement.Changes.RemoveFields!);
        var newOwn = Assert.Single(replacement.Changes.NewOwnFields!);
        Assert.Equal("Points", newOwn.Name);
        Assert.Equal("float", newOwn.Type);
        Assert.True(newOwn.Multiple);
        Assert.False(newOwn.Required);
        Assert.Null(newOwn.EnumId);
        Assert.Equal(["1.5", "2.5"], newOwn.Values!);
        Assert.Equal("v3", currentDetails.Version);
        Assert.False(vm.IsEditingOwnField);
        Assert.DoesNotContain(vm.TaskCardFieldEditors, item => item.FieldId == ownId);
        var points = vm.TaskCardFieldEditors.Single(item => item.Name == "Points");
        Assert.NotEqual(ownId, points.FieldId);
        Assert.Equal("1.5, 2.5", points.Value);
        Assert.Equal("own", points.Source);
        Assert.True(points.CanEditDefinition);

        vm.RequestTaskFieldDeleteCommand.Execute(points);
        Assert.True(vm.HasPendingTaskFieldDelete);
        Assert.Contains("Points", vm.TaskFieldDeleteMessage);
        await vm.ConfirmTaskFieldDeleteCommand.ExecuteAsync(null);

        Assert.Equal(3, source.FieldChangesUpdates.Count);
        Assert.Equal([points.FieldId], source.FieldChangesUpdates[2].Changes.RemoveFields!);
        Assert.Equal("v3", source.FieldChangesUpdates[2].Version);
        Assert.False(vm.HasPendingTaskFieldDelete);
        Assert.Empty(vm.TaskCardFieldEditors);
        Assert.Equal("v4", currentDetails.Version);
        Assert.Equal(string.Empty, vm.TaskCardActionMessage);
        Assert.True(vm.ShowTaskFieldsEmpty);
    }

    [Fact]
    public async Task Own_field_edit_error_and_conflict_keep_draft_and_retry_uses_fresh_version()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var ownId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task") with
        {
            Version = "v1",
            FieldViews =
            [
                new TaskerTaskFieldView(ownId, "Score", "int", false, false, "own", ["5"], ["5"]),
            ],
        };
        var vocabulary = TaskerTaskVocabulary.Empty;
        var mode = "error";
        var versions = new List<string>();
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
            OnUpdateFieldChanges = (_, changes, version) =>
            {
                versions.Add(version);
                if (mode == "error")
                {
                    throw new TaskerApiException("bad definition", "validation.invalid", 400);
                }

                if (mode == "conflict")
                {
                    currentDetails = currentDetails with { Version = "v2" };
                    throw new TaskerApiException("Task changed", "entity.modified", 409);
                }

                currentDetails = ApplyFieldChanges(currentDetails, changes, vocabulary);
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
        vm.BeginEditOwnFieldCommand.Execute(vm.TaskCardFieldEditors.Single());
        vm.OwnFieldNameDraft = "Points";
        vm.OwnFieldValueDraft = "9";

        await vm.SaveOwnFieldCommand.ExecuteAsync(null);

        var failed = Assert.Single(source.FieldChangesUpdates);
        Assert.Equal("v1", failed.Version);
        Assert.Equal([ownId], failed.Changes.RemoveFields!);
        Assert.Equal("Points", Assert.Single(failed.Changes.NewOwnFields!).Name);
        Assert.Contains("bad definition", vm.TaskCardActionMessage);
        Assert.True(vm.IsEditingOwnField);
        Assert.False(vm.IsOwnFieldSaving);
        Assert.Equal("Points", vm.OwnFieldNameDraft);
        Assert.Equal("9", vm.OwnFieldValueDraft);
        Assert.Equal("int", vm.OwnFieldSelectedTypeOption!.Value);
        Assert.False(vm.HasOwnFieldValidationMessage);
        Assert.Equal(1, source.TaskDetailCalls);

        mode = "conflict";
        await vm.SaveOwnFieldCommand.ExecuteAsync(null);

        Assert.Equal(2, versions.Count);
        Assert.Equal("v1", versions[1]);
        Assert.Equal("v2", currentDetails.Version);
        Assert.Equal(2, source.TaskDetailCalls);
        Assert.Equal("The task changed while you were editing", vm.TaskCardActionMessage);
        Assert.True(vm.IsEditingOwnField);
        Assert.True(vm.OwnFieldEditingExisting);
        Assert.False(vm.IsOwnFieldSaving);
        Assert.Equal("Points", vm.OwnFieldNameDraft);
        Assert.Equal("9", vm.OwnFieldValueDraft);
        Assert.Equal(2, source.FieldChangesUpdates.Count);

        mode = "success";
        await vm.SaveOwnFieldCommand.ExecuteAsync(null);

        Assert.Equal(3, versions.Count);
        Assert.Equal("v2", versions[2]);
        Assert.Equal("v3", currentDetails.Version);
        Assert.False(vm.IsEditingOwnField);
        Assert.False(vm.IsOwnFieldSaving);
        Assert.Equal(string.Empty, vm.TaskCardActionMessage);
        var points = vm.TaskCardFieldEditors.Single(item => item.Name == "Points");
        Assert.Equal("9", points.Value);
        Assert.Equal("own", points.Source);
        Assert.Equal(3, source.FieldChangesUpdates.Count);
    }

    [Fact]
    public async Task Type_change_switches_directly_when_current_status_is_valid()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var doneId = Guid.NewGuid();
        var reviewId = Guid.NewGuid();
        var oldTypeId = Guid.NewGuid();
        var newTypeId = Guid.NewGuid();
        var setA = Guid.NewGuid();
        var setB = Guid.NewGuid();
        var snapshot = SnapshotWithStatuses(
            projectId,
            [new TaskerStatusSummary(todoId, "Todo", "#2684FF", ""), new TaskerStatusSummary(doneId, "Done", "#36B37E", ""), new TaskerStatusSummary(reviewId, "Review", "#E0A23B", "")],
            [new TaskerStatusSetSummary(setA, "Set A", [todoId, doneId]), new TaskerStatusSetSummary(setB, "Set B", [todoId, reviewId])],
            TaskSummary(taskId, todoId));
        var currentDetails = SimpleTaskDetails(taskId, projectId, todoId, "Task") with
        {
            TypeId = oldTypeId,
            Version = "v1",
        };
        var vocabulary = new TaskerTaskVocabulary(
            [
                new TaskerTaskTypeSummary(oldTypeId, "Task", setA, []),
                new TaskerTaskTypeSummary(newTypeId, "Feature", setB, []),
            ],
            [],
            []);
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
            OnUpdateType = (id, typeId, statusId, version) =>
            {
                currentDetails = currentDetails with
                {
                    TypeId = typeId,
                    StatusId = statusId ?? currentDetails.StatusId,
                    Version = "v2",
                };
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));

        Assert.Equal("Task", vm.TaskCardTypeName);
        Assert.Equal(2, vm.TaskTypeOptions.Count);
        Assert.True(vm.TaskTypeOptions.Single(option => option.Id == oldTypeId).IsCurrent);
        Assert.True(vm.CanChangeTaskType);
        Assert.Equal(["Todo", "Done"], vm.TaskStatusOptions.Select(option => option.Name));

        await vm.ChangeTaskTypeCommand.ExecuteAsync(vm.TaskTypeOptions.Single(option => option.Id == newTypeId));

        var update = Assert.Single(source.TypeUpdates);
        Assert.Equal((taskId, newTypeId, "v1"), (update.TaskId, update.TypeId, update.Version));
        Assert.Null(update.StatusId);
        Assert.False(vm.HasPendingTaskTypeChange);
        Assert.False(vm.IsTaskTypeUpdating);
        Assert.False(vm.HasTaskCardActionMessage);
        Assert.Equal("Feature", vm.TaskCardTypeName);
        Assert.True(vm.TaskTypeOptions.Single(option => option.Id == newTypeId).IsCurrent);
        Assert.Equal(["Todo", "Review"], vm.TaskStatusOptions.Select(option => option.Name));
        Assert.Equal(newTypeId, vm.TaskTypeOptions.Single(option => option.IsCurrent).Id);
    }

    [Fact]
    public async Task Type_change_requires_status_choice_when_current_status_is_not_in_new_set()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var reviewId = Guid.NewGuid();
        var oldTypeId = Guid.NewGuid();
        var newTypeId = Guid.NewGuid();
        var setA = Guid.NewGuid();
        var setB = Guid.NewGuid();
        var snapshot = SnapshotWithStatuses(
            projectId,
            [new TaskerStatusSummary(todoId, "Todo", "#2684FF", ""), new TaskerStatusSummary(reviewId, "Review", "#E0A23B", "review")],
            [new TaskerStatusSetSummary(setA, "Set A", [todoId]), new TaskerStatusSetSummary(setB, "Set B", [reviewId])],
            TaskSummary(taskId, todoId));
        var currentDetails = SimpleTaskDetails(taskId, projectId, todoId, "Task") with
        {
            TypeId = oldTypeId,
            Version = "v1",
        };
        var vocabulary = new TaskerTaskVocabulary(
            [
                new TaskerTaskTypeSummary(oldTypeId, "Task", setA, []),
                new TaskerTaskTypeSummary(newTypeId, "Feature", setB, []),
            ],
            [],
            []);
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
            OnUpdateType = (id, typeId, statusId, version) =>
            {
                currentDetails = currentDetails with
                {
                    TypeId = typeId,
                    StatusId = statusId ?? currentDetails.StatusId,
                    Version = "v2",
                };
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
        var newType = vm.TaskTypeOptions.Single(option => option.Id == newTypeId);

        await vm.ChangeTaskTypeCommand.ExecuteAsync(newType);

        Assert.Empty(source.TypeUpdates);
        Assert.True(vm.HasPendingTaskTypeChange);
        Assert.Equal("Type “Feature”: choose a status", vm.TaskTypeChangeTitle);
        Assert.Equal("The current status is not in this type's status set.", vm.TaskTypeChangeHint);
        var choice = Assert.Single(vm.TaskTypeStatusChoices);
        Assert.Equal(reviewId, choice.Id);
        Assert.Equal("Review", choice.Name);
        Assert.NotNull(choice.ChooseCommand);
        vm.CancelTaskTypeChangeCommand.Execute(null);
        Assert.False(vm.HasPendingTaskTypeChange);
        Assert.Empty(vm.TaskTypeStatusChoices);

        await vm.ChangeTaskTypeCommand.ExecuteAsync(newType);
        await vm.ChooseTaskTypeStatusCommand.ExecuteAsync(vm.TaskTypeStatusChoices.Single());

        var update = Assert.Single(source.TypeUpdates);
        Assert.Equal((taskId, newTypeId, reviewId, "v1"), (update.TaskId, update.TypeId, update.StatusId!.Value, update.Version));
        Assert.False(vm.HasPendingTaskTypeChange);
        Assert.Empty(vm.TaskTypeStatusChoices);
        Assert.Equal("Feature", vm.TaskCardTypeName);
        Assert.Equal("Review", vm.TaskCardStatusName);
        Assert.Equal([reviewId], vm.TaskStatusOptions.Select(option => option.Id));
        Assert.False(vm.CanChangeTaskStatus);
        Assert.False(vm.IsTaskTypeUpdating);
    }

    [Fact]
    public async Task Deleting_task_confirms_closes_card_and_refreshes_removed_task()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var snapshot = SnapshotFor(
            projectId,
            TaskSummary(firstId, statusId, "Task A"),
            TaskSummary(secondId, statusId, "Task B"));
        var details = SimpleTaskDetails(firstId, projectId, statusId, "Task A");
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, id, _) => Task.FromResult<TaskerTaskDetails?>(id == firstId ? details : null),
            OnDeleteTask = (id, version) =>
            {
                snapshot = SnapshotFor(projectId, TaskSummary(secondId, statusId, "Task B"));
                return Task.CompletedTask;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.TaskId == firstId));

        vm.RequestTaskDeleteCommand.Execute(null);
        Assert.True(vm.IsTaskDeleteConfirmVisible);
        Assert.StartsWith("Delete ", vm.TaskDeleteTitle);
        Assert.Contains("#" + firstId.ToString("N")[..8], vm.TaskDeleteTitle);
        Assert.Equal("Task “Task A” and its links will be deleted permanently.", vm.TaskDeleteMessage);
        Assert.Empty(source.TaskDeletes);
        Assert.True(vm.CanConfirmTaskDelete);
        vm.CancelTaskDeleteCommand.Execute(null);
        Assert.False(vm.IsTaskDeleteConfirmVisible);

        vm.RequestTaskDeleteCommand.Execute(null);
        await vm.ConfirmTaskDeleteCommand.ExecuteAsync(null);

        var delete = Assert.Single(source.TaskDeletes);
        Assert.Equal((firstId, "v1"), delete);
        Assert.False(vm.IsTaskCardOpen);
        Assert.False(vm.IsTaskCardVisible);
        Assert.False(vm.IsTaskDeleteConfirmVisible);
        Assert.False(vm.IsTaskDeleting);
        Assert.Equal(secondId, Assert.Single(vm.TaskListRows, row => row.IsTask).TaskId);
        Assert.True(vm.IsTaskListVisible);
        Assert.Equal("1", vm.TaskCountText);
        Assert.False(vm.HasTaskCardActionMessage);
        Assert.False(vm.HasToastMessage);
    }

    [Fact]
    public async Task Delete_task_error_and_conflict_keep_card_and_conflict_reloads_it()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Task A"));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task A");
        var conflict = false;
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            OnDeleteTask = (id, version) =>
            {
                if (conflict)
                {
                    currentDetails = currentDetails with { Version = "v2" };
                    throw new TaskerApiException("Task was changed by someone else", "entity.modified", 409);
                }

                throw new TaskerApiException("cannot delete", "validation.invalid", 400);
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
        vm.RequestTaskDeleteCommand.Execute(null);

        await vm.ConfirmTaskDeleteCommand.ExecuteAsync(null);

        Assert.Single(source.TaskDeletes);
        Assert.True(vm.IsTaskCardOpen);
        Assert.True(vm.IsTaskCardReady);
        Assert.False(vm.IsTaskDeleting);
        Assert.Contains("cannot delete", vm.TaskCardActionMessage);
        Assert.True(vm.IsTaskDeleteConfirmVisible);
        Assert.False(vm.HasToastMessage);

        conflict = true;
        await vm.ConfirmTaskDeleteCommand.ExecuteAsync(null);

        Assert.Equal(2, source.TaskDeletes.Count);
        Assert.Equal(2, source.TaskDetailCalls);
        Assert.True(vm.IsTaskCardOpen);
        Assert.True(vm.IsTaskCardReady);
        Assert.False(vm.IsTaskDeleting);
        Assert.False(vm.IsTaskDeleteConfirmVisible);
        Assert.Equal("The task changed while you were editing", vm.TaskCardActionMessage);
        Assert.False(vm.HasToastMessage);
    }

    [Fact]
    public async Task Delete_task_not_found_closes_card_and_refreshes_list()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Gone task"));
        var details = SimpleTaskDetails(taskId, projectId, statusId, "Gone task");
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(details),
            OnDeleteTask = (id, version) =>
            {
                snapshot = SnapshotFor(projectId);
                throw new TaskerApiException("Task not found", "entity.notFound", 404);
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
        var reference = vm.TaskCardReference;
        Assert.False(vm.HasToastMessage);
        vm.RequestTaskDeleteCommand.Execute(null);

        await vm.ConfirmTaskDeleteCommand.ExecuteAsync(null);

        Assert.Single(source.TaskDeletes);
        Assert.False(vm.IsTaskCardOpen);
        Assert.False(vm.IsTaskCardVisible);
        Assert.Empty(vm.TaskListRows);
        Assert.False(vm.IsTaskDeleting);
        Assert.False(vm.IsTaskDeleteConfirmVisible);
        Assert.Equal($"Task {reference} was deleted", vm.ToastMessage);
        Assert.True(vm.HasToastMessage);
        Assert.True(vm.IsToastSuccess);
        Assert.False(vm.IsToastFailure);

        vm.DismissToastCommand.Execute(null);
        Assert.False(vm.HasToastMessage);
        Assert.Equal(string.Empty, vm.ToastMessage);
    }

    [Fact]
    public async Task Task_list_group_collapse_hides_children_and_survives_refresh()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var reviewId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var thirdId = Guid.NewGuid();
        var fourthId = Guid.NewGuid();
        TaskerTaskSummary Row(Guid id, Guid statusId, string title, int number) =>
            TaskSummary(id, statusId, title) with { SeriesNumbers = [new TaskerSeriesNumber(seriesId, number)] };

        var baseSnapshot = SnapshotWithStatuses(
            projectId,
            [new TaskerStatusSummary(todoId, "Todo", "#2684FF", ""), new TaskerStatusSummary(reviewId, "Review", "#E0A23B", "review")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todoId, reviewId])],
            Row(firstId, todoId, "First", 1),
            Row(secondId, todoId, "Second", 2),
            Row(thirdId, reviewId, "Third", 3));
        var snapshot = baseSnapshot with
        {
            TaskList = baseSnapshot.TaskList! with { Series = [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")] },
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot));
        var vm = CreateTaskViewModel(source);

        await vm.RefreshNowAsync();

        Assert.Equal(5, vm.TaskListRows.Count);
        var todoGroup = vm.TaskListRows.Single(row => row.IsGroup && row.Title == "Todo");
        Assert.True(todoGroup.IsExpanded);
        Assert.False(todoGroup.IsCollapsed);
        Assert.NotNull(todoGroup.GroupKey);
        Assert.Equal("2", todoGroup.CountText);
        Assert.Equal("Found 3", vm.TaskListFoundText);
        Assert.Equal(2, vm.TaskListRows.Count(row => row.IsGroup));

        vm.ToggleTaskGroupCommand.Execute(todoGroup);

        Assert.Equal(3, vm.TaskListRows.Count);
        var collapsed = vm.TaskListRows.Single(row => row.IsGroup && row.Title == "Todo");
        Assert.False(collapsed.IsExpanded);
        Assert.True(collapsed.IsCollapsed);
        Assert.Equal("2", collapsed.CountText);
        Assert.Equal(todoGroup.GroupKey, collapsed.GroupKey);
        Assert.DoesNotContain(vm.TaskListRows, row => row.TaskId is Guid id && (id == firstId || id == secondId));
        Assert.Contains(vm.TaskListRows, row => row.TaskId == thirdId);
        Assert.Equal("Found 3", vm.TaskListFoundText);
        Assert.True(vm.IsTaskListVisible);

        snapshot = snapshot with
        {
            TaskList = snapshot.TaskList! with
            {
                Tasks = [.. snapshot.TaskList.Tasks, Row(fourthId, todoId, "Fourth", 4)],
            },
        };
        await vm.RefreshNowAsync();

        var refreshed = vm.TaskListRows.Single(row => row.IsGroup && row.Title == "Todo");
        Assert.False(refreshed.IsExpanded);
        Assert.Equal("3", refreshed.CountText);
        Assert.Equal(todoGroup.GroupKey, refreshed.GroupKey);
        Assert.Equal("Found 4", vm.TaskListFoundText);
        Assert.DoesNotContain(vm.TaskListRows, row => row.IsTask && row.StatusId == todoId);
        Assert.Equal(3, vm.TaskListRows.Count);

        vm.ToggleTaskGroupCommand.Execute(refreshed);

        Assert.Equal(3, vm.TaskListRows.Count(row => row.IsTask && row.StatusId == todoId));
        Assert.Equal(6, vm.TaskListRows.Count);
        Assert.True(vm.TaskListRows.Single(row => row.IsGroup && row.Title == "Todo").IsExpanded);

        var reviewGroup = vm.TaskListRows.Single(row => row.IsGroup && row.Title == "Review");
        vm.ToggleTaskGroupCommand.Execute(reviewGroup);
        Assert.False(vm.TaskListRows.Single(row => row.IsGroup && row.Title == "Review").IsExpanded);
        Assert.DoesNotContain(vm.TaskListRows, row => row.TaskId == thirdId);
        Assert.Equal("Found 4", vm.TaskListFoundText);
        Assert.Equal(5, vm.TaskListRows.Count);
    }

    [Fact]
    public async Task Task_list_can_group_by_series_and_date_or_show_flat()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var seriesA = Guid.NewGuid();
        var seriesB = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var thirdId = Guid.NewGuid();
        var fourthId = Guid.NewGuid();
        var day17 = new DateTimeOffset(new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Local));
        var day16 = new DateTimeOffset(new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Local));
        TaskerTaskSummary Row(Guid id, string title, IReadOnlyList<TaskerSeriesNumber> series, DateTimeOffset updated) =>
            TaskSummary(id, statusId, title) with { TypeId = typeId, SeriesNumbers = series, UpdatedAt = updated };

        var baseSnapshot = SnapshotWithStatuses(
            projectId,
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            Row(firstId, "First", [new TaskerSeriesNumber(seriesA, 1)], day17),
            Row(secondId, "Second", [new TaskerSeriesNumber(seriesA, 2)], day17),
            Row(thirdId, "Third", [new TaskerSeriesNumber(seriesB, 1)], day16),
            Row(fourthId, "Fourth", [], day16));
        var snapshot = baseSnapshot with
        {
            TaskList = baseSnapshot.TaskList! with
            {
                Series =
                [
                    new TaskerSeriesSummary(seriesA, "Alpha series", "AAA"),
                    new TaskerSeriesSummary(seriesB, "Beta series", "BBB"),
                ],
            },
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot));
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();

        Assert.Equal(4, vm.TaskListGroupOptions.Count);
        Assert.True(vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.Status).IsCurrent);
        Assert.Equal(5, vm.TaskListRows.Count);

        vm.SetTaskListGroupingCommand.Execute(vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.Series));
        var seriesGroups = vm.TaskListRows.Where(row => row.IsGroup).ToArray();
        Assert.Equal(["AAA", "BBB", "No series"], seriesGroups.Select(group => group.Title));
        Assert.Equal(["2", "1", "1"], seriesGroups.Select(group => group.CountText));
        Assert.Equal(4, vm.TaskListRows.Count(row => row.IsTask));
        Assert.Contains("By series", vm.TaskListGroupLabel);

        vm.ToggleTaskGroupCommand.Execute(seriesGroups[0]);
        Assert.Equal(3, vm.TaskListRows.Count(row => row.IsGroup));
        Assert.Equal(2, vm.TaskListRows.Count(row => row.IsTask));
        Assert.Equal("2", vm.TaskListRows.Single(row => row.IsGroup && row.Title == "AAA").CountText);
        Assert.DoesNotContain(vm.TaskListRows, row => row.TaskId == firstId || row.TaskId == secondId);
        vm.ToggleTaskGroupCommand.Execute(vm.TaskListRows.Single(row => row.IsGroup && row.Title == "AAA"));
        Assert.Equal(4, vm.TaskListRows.Count(row => row.IsTask));

        vm.SetTaskListGroupingCommand.Execute(vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.Date));
        var dateGroups = vm.TaskListRows.Where(row => row.IsGroup).ToArray();
        Assert.Equal(2, dateGroups.Length);
        Assert.Equal(["2", "2"], dateGroups.Select(group => group.CountText));
        Assert.All(dateGroups, group => Assert.Contains("2026", group.Title));
        Assert.Equal(4, vm.TaskListRows.Count(row => row.IsTask));

        vm.ToggleTaskGroupCommand.Execute(dateGroups[0]);
        Assert.Equal(2, vm.TaskListRows.Count(row => row.IsGroup));
        Assert.DoesNotContain(vm.TaskListRows, row => row.TaskId == firstId || row.TaskId == secondId);
        Assert.Equal(2, vm.TaskListRows.Count(row => row.IsTask));
        Assert.Equal("Found 4", vm.TaskListFoundText);

        vm.SetTaskListGroupingCommand.Execute(vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
        Assert.Equal(4, vm.TaskListRows.Count);
        Assert.All(vm.TaskListRows, row => Assert.True(row.IsTask));
        Assert.DoesNotContain(vm.TaskListRows, row => row.IsGroup);
        Assert.Contains("No groups", vm.TaskListGroupLabel);
        vm.ToggleTaskGroupCommand.Execute(vm.TaskListRows[0]);
        Assert.Equal(4, vm.TaskListRows.Count);
    }

    [Fact]
    public async Task Task_list_series_grouping_lists_multi_series_tasks_in_every_series()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var seriesA = Guid.NewGuid();
        var seriesB = Guid.NewGuid();
        var seriesC = Guid.NewGuid();
        var unknownSeries = Guid.NewGuid();
        var onlyA = Guid.NewGuid();
        var onlyB = Guid.NewGuid();
        var both = Guid.NewGuid();
        var none = Guid.NewGuid();
        var unknown = Guid.NewGuid();
        var duplicated = Guid.NewGuid();
        TaskerTaskSummary Row(Guid id, string title, params TaskerSeriesNumber[] numbers) =>
            TaskSummary(id, statusId, title) with { SeriesNumbers = numbers };

        var baseSnapshot = SnapshotWithStatuses(
            projectId,
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            Row(onlyA, "Only A", new TaskerSeriesNumber(seriesA, 1)),
            Row(onlyB, "Only B", new TaskerSeriesNumber(seriesB, 1)),
            Row(both, "Both series", new TaskerSeriesNumber(seriesA, 2), new TaskerSeriesNumber(seriesB, 2)),
            Row(none, "No series"),
            Row(unknown, "Unknown series", new TaskerSeriesNumber(unknownSeries, 1)),
            Row(duplicated, "Duplicate entry", new TaskerSeriesNumber(seriesA, 3), new TaskerSeriesNumber(seriesA, 4)));
        var snapshot = baseSnapshot with
        {
            TaskList = baseSnapshot.TaskList! with
            {
                Series =
                [
                    new TaskerSeriesSummary(seriesA, "Alpha", "AAA"),
                    new TaskerSeriesSummary(seriesB, "Beta", "BBB"),
                    new TaskerSeriesSummary(seriesC, "Gamma", "CCC"),
                ],
            },
        };
        var vm = CreateTaskViewModel(new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot)));
        await vm.RefreshNowAsync();

        vm.SetTaskListGroupingCommand.Execute(
            vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.Series));

        string[] GroupTaskTitles(string title)
        {
            var rows = vm.TaskListRows.ToList();
            var start = rows.FindIndex(row => row.IsGroup && row.Title == title);
            Assert.True(start >= 0, $"group {title} is missing");
            var result = new List<string>();
            for (var index = start + 1; index < rows.Count && !rows[index].IsGroup; index++)
            {
                result.Add(rows[index].Title);
            }

            return result.ToArray();
        }

        var groups = vm.TaskListRows.Where(row => row.IsGroup).ToArray();
        Assert.Equal(["AAA", "BBB", "No series"], groups.Select(group => group.Title));
        Assert.Equal(["3", "2", "2"], groups.Select(group => group.CountText));
        Assert.Equal(["Only A", "Both series", "Duplicate entry"], GroupTaskTitles("AAA"));
        Assert.Equal(["Only B", "Both series"], GroupTaskTitles("BBB"));
        Assert.Equal(["No series", "Unknown series"], GroupTaskTitles("No series"));
        // The membership rows repeat a multi-series task, the matched counter stays distinct.
        Assert.Equal(7, vm.TaskListRows.Count(row => row.IsTask));
        Assert.Equal("Found 6", vm.TaskListFoundText);

        vm.ToggleTaskGroupCommand.Execute(groups[0]);
        Assert.Equal(["3", "2", "2"], vm.TaskListRows.Where(row => row.IsGroup).Select(group => group.CountText));
        Assert.DoesNotContain(vm.TaskListRows, row => row.Title == "Only A");
        Assert.DoesNotContain(vm.TaskListRows, row => row.Title == "Duplicate entry");
        Assert.Equal(4, vm.TaskListRows.Count(row => row.IsTask));
        Assert.Contains(vm.TaskListRows, row => row.IsTask && row.Title == "Both series");
        Assert.Equal("Found 6", vm.TaskListFoundText);
    }

    [Fact]
    public async Task Task_list_groups_and_sorts_by_created_at_with_updated_at_fallback()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var alphaId = Guid.NewGuid();
        var bravoId = Guid.NewGuid();
        var charlieId = Guid.NewGuid();
        var deltaId = Guid.NewGuid();
        DateTimeOffset Local(int day, int hour) =>
            new(new DateTime(2026, 12, day, hour, 0, 0, DateTimeKind.Local));
        var dec17 = Local(17, 12);
        var dec16 = Local(16, 12);
        var dec15 = Local(15, 12);
        TaskerTaskSummary Row(Guid id, string title, DateTimeOffset? created, DateTimeOffset updated) =>
            TaskSummary(id, statusId, title) with { CreatedAt = created, UpdatedAt = updated };

        var snapshot = SnapshotWithStatuses(
            projectId,
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            Row(alphaId, "Alpha", Local(15, 10), dec17),
            Row(bravoId, "Bravo", dec16, Local(16, 9)),
            Row(charlieId, "Charlie", Local(15, 18), Local(16, 20)),
            Row(deltaId, "Delta", null, dec17));
        var vm = CreateTaskViewModel(new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot)));
        await vm.RefreshNowAsync();

        string[] Titles() => vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title).ToArray();
        TaskListSortOption Option(TaskListSortMode mode) =>
            vm.TaskListSortOptions.Single(option => option.Mode == mode);
        TaskListGroupOption Group(TaskListGroupMode mode) =>
            vm.TaskListGroupOptions.Single(option => option.Mode == mode);

        // Default order is the server order (no CreatedAt sort yet).
        Assert.Equal(["Alpha", "Bravo", "Charlie", "Delta"], Titles());
        vm.SetTaskListSortCommand.Execute(Option(TaskListSortMode.Created));
        Assert.Equal("Sort: Created ↑", vm.TaskListSortLabel);
        Assert.Equal(["Alpha", "Charlie", "Bravo", "Delta"], Titles());
        vm.SetTaskListSortCommand.Execute(Option(TaskListSortMode.Created));
        Assert.Equal("Sort: Created ↓", vm.TaskListSortLabel);
        Assert.Equal(["Delta", "Bravo", "Charlie", "Alpha"], Titles());

        vm.SetTaskListSortCommand.Execute(Option(TaskListSortMode.Default));
        vm.SetTaskListGroupingCommand.Execute(Group(TaskListGroupMode.Date));
        var dateGroups = vm.TaskListRows.Where(row => row.IsGroup).ToArray();
        // CreatedAt governs the groups (Dec 17: Delta fallback, Dec 16: Bravo, Dec 15: Alpha+Charlie).
        Assert.Equal(3, dateGroups.Length);
        Assert.Equal(["1", "1", "2"], dateGroups.Select(group => group.CountText));
        Assert.Contains("17", dateGroups[0].Title);
        Assert.Contains("16", dateGroups[1].Title);
        Assert.Contains("15", dateGroups[2].Title);
        var rows = vm.TaskListRows.ToList();
        Assert.Equal("Delta", rows[rows.IndexOf(dateGroups[0]) + 1].Title);
        Assert.Equal("Bravo", rows[rows.IndexOf(dateGroups[1]) + 1].Title);
        Assert.Equal(["Alpha", "Charlie"], rows.Skip(rows.IndexOf(dateGroups[2]) + 1).Select(row => row.Title));
        Assert.Equal("Found 4", vm.TaskListFoundText);
    }

    [Fact]
    public async Task Task_list_search_filters_title_description_and_reference_and_shows_empty_result()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var thirdId = Guid.NewGuid();
        TaskerTaskSummary Row(Guid id, string title, string? description, int number) =>
            TaskSummary(id, statusId, title) with
            {
                Description = description,
                SeriesNumbers = [new TaskerSeriesNumber(seriesId, number)],
            };

        var baseSnapshot = SnapshotWithStatuses(
            projectId,
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            Row(firstId, "Alpha task", "needle in description", 7),
            Row(secondId, "Beta task", "plain text", 8),
            Row(thirdId, "Gamma needle title", null, 9));
        var snapshot = baseSnapshot with
        {
            TaskList = baseSnapshot.TaskList! with { Series = [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")] },
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, id, _) => Task.FromResult<TaskerTaskDetails?>(
                id == secondId ? SimpleTaskDetails(secondId, projectId, statusId, "Beta task") : null),
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();

        Assert.Equal(4, vm.TaskListRows.Count);
        Assert.False(vm.HasTaskListSearchText);
        Assert.False(vm.HasActiveTaskListControls);
        Assert.False(vm.HasActiveTaskListFilters);

        vm.TaskListSearchQuery = "needle";

        Assert.True(vm.HasTaskListSearchText);
        Assert.True(vm.HasActiveTaskListControls);
        Assert.Equal("Found 2", vm.TaskListFoundText);
        Assert.Equal([firstId, thirdId], vm.TaskListRows.Where(row => row.IsTask).Select(row => row.TaskId!.Value));
        Assert.Equal(3, vm.TaskListRows.Count);

        vm.TaskListSearchQuery = "TSK-8";
        Assert.Equal("Found 1", vm.TaskListFoundText);
        Assert.Equal(secondId, Assert.Single(vm.TaskListRows, row => row.IsTask).TaskId);

        vm.TaskListSearchQuery = "BETA";
        Assert.Equal("Found 1", vm.TaskListFoundText);
        Assert.Equal(secondId, Assert.Single(vm.TaskListRows, row => row.IsTask).TaskId);

        vm.TaskListSearchQuery = "  needle  ";
        Assert.Equal("Found 2", vm.TaskListFoundText);

        vm.TaskListSearchQuery = "zzz-nope";
        Assert.Empty(vm.TaskListRows);
        Assert.Equal("Found 0", vm.TaskListFoundText);
        Assert.True(vm.IsTaskListVisible);
        Assert.True(vm.ShowTaskListEmptyResult);
        Assert.Equal("No tasks match this query", vm.TaskListEmptyResultText);
        Assert.Equal(string.Empty, vm.ContentMessage);
        Assert.False(vm.HasContentMessage);

        vm.ClearTaskSearchCommand.Execute(null);
        Assert.Equal(string.Empty, vm.TaskListSearchQuery);
        Assert.False(vm.HasTaskListSearchText);
        Assert.False(vm.HasActiveTaskListControls);
        Assert.False(vm.ShowTaskListEmptyResult);
        Assert.Equal(4, vm.TaskListRows.Count);
        Assert.Equal("Found 3", vm.TaskListFoundText);

        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.TaskId == secondId));
        vm.TaskListSearchQuery = "zebra-nothing";
        Assert.Empty(vm.TaskListRows);
        Assert.True(vm.IsTaskCardOpen);
        Assert.Equal("Beta task", vm.TaskCardTitle);
        vm.CloseTaskCommand.Execute(null);
        Assert.False(vm.IsTaskCardOpen);
        vm.ClearTaskSearchCommand.Execute(null);
        Assert.Equal(4, vm.TaskListRows.Count);
    }

    [Fact]
    public async Task Task_list_search_is_debounced_and_keeps_open_task()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var tasks = new[]
        {
            TaskSummary(firstId, statusId, "Alpha task") with { SeriesNumbers = [new TaskerSeriesNumber(seriesId, 1)] },
            TaskSummary(secondId, statusId, "Beta task") with { SeriesNumbers = [new TaskerSeriesNumber(seriesId, 2)] },
        };
        var baseSnapshot = SnapshotWithStatuses(
            projectId,
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            tasks);
        var snapshot = baseSnapshot with
        {
            TaskList = baseSnapshot.TaskList! with { Series = [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")] },
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, id, _) => Task.FromResult<TaskerTaskDetails?>(
                id == secondId ? SimpleTaskDetails(secondId, projectId, statusId, "Beta task") : null),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            taskSearchDebounce: TimeSpan.FromMilliseconds(80));
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.TaskId == secondId));

        vm.TaskListSearchQuery = "Alpha";
        vm.TaskListSearchQuery = "Beta";
        Assert.Equal(3, vm.TaskListRows.Count);

        await Task.Delay(300);

        Assert.Equal("Found 1", vm.TaskListFoundText);
        Assert.Equal(secondId, Assert.Single(vm.TaskListRows, row => row.IsTask).TaskId);
        Assert.Equal(2, vm.TaskListRows.Count);
        Assert.True(vm.IsTaskCardOpen);
        Assert.Equal("Beta task", vm.TaskCardTitle);

        vm.TaskListSearchQuery = "Gamma";
        vm.ApplyTaskListSearchNowCommand.Execute(null);
        Assert.Empty(vm.TaskListRows);
        Assert.Equal("Beta task", vm.TaskCardTitle);
        vm.CloseTaskCommand.Execute(null);
        Assert.False(vm.IsTaskCardOpen);
        Assert.True(vm.ShowTaskListEmptyResult);

        vm.ClearTaskSearchCommand.Execute(null);
        Assert.Equal(3, vm.TaskListRows.Count);
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Task_list_sort_cycles_title_date_reference_and_direction()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var thirdId = Guid.NewGuid();
        var day15 = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
        var day16 = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var day17 = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
        TaskerTaskSummary Row(Guid id, string title, int number, DateTimeOffset updated, DateTimeOffset created) =>
            TaskSummary(id, statusId, title) with
            {
                SeriesNumbers = [new TaskerSeriesNumber(seriesId, number)],
                UpdatedAt = updated,
                CreatedAt = created,
            };

        var baseSnapshot = SnapshotWithStatuses(
            projectId,
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            Row(firstId, "Zeta", 2, day15, day17),
            Row(secondId, "Alpha", 10, day17, day15),
            Row(thirdId, "Beta", 7, day16, day16));
        var snapshot = baseSnapshot with
        {
            TaskList = baseSnapshot.TaskList! with { Series = [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")] },
        };
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot));
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();

        string[] Titles() => vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title).ToArray();
        TaskListSortOption Option(TaskListSortMode mode) =>
            vm.TaskListSortOptions.Single(option => option.Mode == mode);

        Assert.Equal(["Zeta", "Alpha", "Beta"], Titles());
        Assert.Equal("Sort: Default", vm.TaskListSortLabel);
        Assert.Equal(7, vm.TaskListSortOptions.Count);
        Assert.True(Option(TaskListSortMode.Default).IsCurrent);

        vm.SetTaskListSortCommand.Execute(Option(TaskListSortMode.Title));
        Assert.Equal(["Alpha", "Beta", "Zeta"], Titles());
        Assert.Equal("Sort: Title ↑", vm.TaskListSortLabel);
        Assert.True(Option(TaskListSortMode.Title).IsCurrent);
        Assert.False(Option(TaskListSortMode.Default).IsCurrent);

        vm.SetTaskListSortCommand.Execute(Option(TaskListSortMode.Title));
        Assert.Equal(["Zeta", "Beta", "Alpha"], Titles());
        Assert.Equal("Sort: Title ↓", vm.TaskListSortLabel);

        vm.SetTaskListSortCommand.Execute(Option(TaskListSortMode.Updated));
        Assert.Equal(["Zeta", "Beta", "Alpha"], Titles());
        Assert.Equal("Sort: Updated ↑", vm.TaskListSortLabel);

        vm.SetTaskListSortCommand.Execute(Option(TaskListSortMode.Created));
        Assert.Equal(["Alpha", "Beta", "Zeta"], Titles());
        Assert.Equal("Sort: Created ↑", vm.TaskListSortLabel);

        vm.SetTaskListSortCommand.Execute(Option(TaskListSortMode.Reference));
        Assert.Equal(["Zeta", "Beta", "Alpha"], Titles());
        Assert.Equal("Sort: Key ↑", vm.TaskListSortLabel);
        Assert.Equal("TSK-2", vm.TaskListRows.First(row => row.IsTask).Reference);

        vm.SetTaskListSortCommand.Execute(Option(TaskListSortMode.Reference));
        Assert.Equal(["Alpha", "Beta", "Zeta"], Titles());
        Assert.Equal("TSK-10", vm.TaskListRows.First(row => row.IsTask).Reference);

        vm.SetTaskListSortCommand.Execute(Option(TaskListSortMode.Status));
        Assert.Equal(["Alpha", "Beta", "Zeta"], Titles());

        vm.SetTaskListSortCommand.Execute(Option(TaskListSortMode.Default));
        Assert.Equal(["Zeta", "Alpha", "Beta"], Titles());
        Assert.Equal("Sort: Default", vm.TaskListSortLabel);
        Assert.True(Option(TaskListSortMode.Default).IsCurrent);
    }

    [Fact]
    public async Task Task_list_filters_by_type_and_status_and_rows_show_field_chips()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var reviewId = Guid.NewGuid();
        var bugTypeId = Guid.NewGuid();
        var featureTypeId = Guid.NewGuid();
        var statusSetId = Guid.NewGuid();
        var enumId = Guid.NewGuid();
        var highId = Guid.NewGuid();
        var lowId = Guid.NewGuid();
        var priorityId = Guid.NewGuid();
        var flagId = Guid.NewGuid();
        var estimateId = Guid.NewGuid();
        var noteId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var thirdId = Guid.NewGuid();
        var high = highId.ToString("D");
        var low = lowId.ToString("D");
        var vocabulary = new TaskerTaskVocabulary(
            [
                new TaskerTaskTypeSummary(bugTypeId, "Bug", statusSetId, []),
                new TaskerTaskTypeSummary(featureTypeId, "Feature", statusSetId, []),
            ],
            [
                new TaskerFieldDefinition(priorityId, "Priority", "enum", false, enumId),
                new TaskerFieldDefinition(flagId, "Flag", "bool", false, null),
                new TaskerFieldDefinition(estimateId, "Estimate", "int", false, null),
                new TaskerFieldDefinition(noteId, "Note", "string", false, null),
            ],
            [new TaskerFieldEnum(enumId, "Priority", [new TaskerFieldEnumValue(highId, "High"), new TaskerFieldEnumValue(lowId, "Low")])]);
        var first = TaskSummary(firstId, todoId, "First bug") with
        {
            TypeId = bugTypeId,
            Fields =
            [
                new TaskerTaskFieldSummary(priorityId, [high]),
                new TaskerTaskFieldSummary(flagId, ["true"]),
                new TaskerTaskFieldSummary(estimateId, ["3"]),
            ],
        };
        var second = TaskSummary(secondId, reviewId, "Second feature") with
        {
            TypeId = featureTypeId,
            Fields = [new TaskerTaskFieldSummary(priorityId, [low])],
        };
        var third = TaskSummary(thirdId, todoId, "Third feature") with { TypeId = featureTypeId };
        var snapshot = SnapshotWithStatuses(
            projectId,
            [new TaskerStatusSummary(todoId, "Todo", "#2684FF", ""), new TaskerStatusSummary(reviewId, "Review", "#E0A23B", "review")],
            [new TaskerStatusSetSummary(statusSetId, "Default", [todoId, reviewId])],
            first,
            second,
            third);
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();

        Assert.Equal(["All statuses", "Todo", "Review"], vm.TaskListStatusFilterOptions.Select(option => option.Name));
        Assert.Equal(["All types", "Bug", "Feature"], vm.TaskListTypeFilterOptions.Select(option => option.Name));
        Assert.True(vm.TaskListStatusFilterOptions[0].IsCurrent);
        Assert.True(vm.TaskListTypeFilterOptions[0].IsCurrent);

        var firstRow = vm.TaskListRows.Single(row => row.TaskId == firstId);
        Assert.True(firstRow.HasChips);
        Assert.Equal(56, firstRow.Height);
        Assert.Equal(["High", "Flag", "Estimate 3"], firstRow.ChipItems.Select(chip => chip.Text));
        var secondRow = vm.TaskListRows.Single(row => row.TaskId == secondId);
        Assert.True(secondRow.HasChips);
        Assert.Equal(["Low"], secondRow.ChipItems.Select(chip => chip.Text));
        var thirdRow = vm.TaskListRows.Single(row => row.TaskId == thirdId);
        Assert.False(thirdRow.HasChips);
        Assert.Equal(38, thirdRow.Height);

        vm.SetTaskListTypeFilterCommand.Execute(
            vm.TaskListTypeFilterOptions.Single(option => option.Id == featureTypeId));
        Assert.True(vm.HasActiveTaskListFilters);
        Assert.True(vm.HasActiveTaskListControls);
        Assert.Equal("Type: Feature", vm.TaskListTypeFilterLabel);
        Assert.Equal("Status", vm.TaskListStatusFilterLabel);
        Assert.Equal(["Second feature", "Third feature"], vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title).OrderBy(title => title));
        Assert.Equal("Found 2", vm.TaskListFoundText);
        Assert.Equal(4, vm.TaskListRows.Count);

        vm.SetTaskListStatusFilterCommand.Execute(
            vm.TaskListStatusFilterOptions.Single(option => option.Id == todoId));
        Assert.Equal("Status: Todo", vm.TaskListStatusFilterLabel);
        Assert.Equal(thirdId, Assert.Single(vm.TaskListRows, row => row.IsTask).TaskId);
        Assert.Equal("Found 1", vm.TaskListFoundText);

        vm.SetTaskListStatusFilterCommand.Execute(
            vm.TaskListStatusFilterOptions.Single(option => option.Id == reviewId));
        vm.SetTaskListTypeFilterCommand.Execute(
            vm.TaskListTypeFilterOptions.Single(option => option.Id == bugTypeId));
        Assert.Empty(vm.TaskListRows);
        Assert.True(vm.IsTaskListVisible);
        Assert.True(vm.ShowTaskListEmptyResult);
        Assert.Equal(string.Empty, vm.ContentMessage);
        Assert.False(vm.HasContentMessage);
        Assert.Equal("Found 0", vm.TaskListFoundText);

        vm.ClearTaskListFiltersCommand.Execute(null);
        Assert.False(vm.HasActiveTaskListFilters);
        Assert.False(vm.HasActiveTaskListControls);
        Assert.Equal("Status", vm.TaskListStatusFilterLabel);
        Assert.Equal("Type", vm.TaskListTypeFilterLabel);
        Assert.False(vm.ShowTaskListEmptyResult);
        Assert.Equal(5, vm.TaskListRows.Count);
        Assert.Equal("Found 3", vm.TaskListFoundText);

        vm.TaskListSearchQuery = "High";
        Assert.Equal(firstId, Assert.Single(vm.TaskListRows, row => row.IsTask).TaskId);
        vm.ClearTaskSearchCommand.Execute(null);
        Assert.Equal(5, vm.TaskListRows.Count);
    }

    [Fact]
    public async Task Task_list_controls_reset_when_project_changes()
    {
        var projectA = Guid.NewGuid();
        var projectB = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var taskA = Guid.NewGuid();
        var taskB = Guid.NewGuid();
        var snapshotA = SnapshotWithStatuses(
            projectA,
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            TaskSummary(taskA, statusId, "Alpha task") with { TypeId = typeId });
        snapshotA = snapshotA with
        {
            Projects =
            [
                new TaskerProjectSummary(projectA, "Project A", "v1"),
                new TaskerProjectSummary(projectB, "Project B", "v1"),
            ],
        };
        var snapshotB = SnapshotWithStatuses(
            projectB,
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            TaskSummary(taskB, statusId, "Beta task") with { TypeId = typeId }) with
        {
            Projects =
            [
                new TaskerProjectSummary(projectA, "Project A", "v1"),
                new TaskerProjectSummary(projectB, "Project B", "v1"),
            ],
        };
        var vocabulary = new TaskerTaskVocabulary(
            [new TaskerTaskTypeSummary(typeId, "Bug", Guid.NewGuid(), [])],
            [],
            []);
        var source = new DelegateWorkspaceSource((_, preferredProjectId) =>
            Task.FromResult(preferredProjectId == projectB ? snapshotB : snapshotA))
        {
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks, ProjectId = projectA },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            taskSearchDebounce: TimeSpan.Zero);
        await vm.RefreshNowAsync();

        vm.TaskListSearchQuery = "Alpha";
        vm.SetTaskListStatusFilterCommand.Execute(vm.TaskListStatusFilterOptions.Single(option => option.Name == "Todo"));
        vm.SetTaskListTypeFilterCommand.Execute(vm.TaskListTypeFilterOptions.Single(option => option.Name == "Bug"));
        vm.SetTaskListSortCommand.Execute(vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
        vm.SetTaskListGroupingCommand.Execute(vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
        Assert.True(vm.HasActiveTaskListControls);
        Assert.Single(vm.TaskListRows);

        await vm.SelectProjectCommand.ExecuteAsync(vm.Projects.Single(project => project.Id == projectB));

        Assert.Equal(string.Empty, vm.TaskListSearchQuery);
        Assert.False(vm.HasTaskListSearchText);
        Assert.False(vm.HasActiveTaskListControls);
        Assert.False(vm.HasActiveTaskListFilters);
        Assert.Equal("Status", vm.TaskListStatusFilterLabel);
        Assert.Equal("Type", vm.TaskListTypeFilterLabel);
        Assert.Equal("Sort: Default", vm.TaskListSortLabel);
        Assert.Contains("By status", vm.TaskListGroupLabel);
        Assert.Equal(2, vm.TaskListRows.Count);
        var group = vm.TaskListRows.Single(row => row.IsGroup);
        Assert.True(group.IsExpanded);
        Assert.Equal(taskB, Assert.Single(vm.TaskListRows, row => row.IsTask).TaskId);
    }

    [Fact]
    public async Task Task_list_controls_are_persisted_per_project_and_restored_on_restart()
    {
        var projectA = Guid.NewGuid();
        var projectB = Guid.NewGuid();
        var todoA = Guid.NewGuid();
        var reviewA = Guid.NewGuid();
        var todoB = Guid.NewGuid();
        var typeA = Guid.NewGuid();
        var typeB = Guid.NewGuid();
        var a1 = Guid.NewGuid();
        var a2 = Guid.NewGuid();
        var a3 = Guid.NewGuid();
        var b1 = Guid.NewGuid();
        var b2 = Guid.NewGuid();
        var projects = new[]
        {
            new TaskerProjectSummary(projectA, "Project A", "v1"),
            new TaskerProjectSummary(projectB, "Project B", "v1"),
        };
        var snapshotA = SnapshotWithStatuses(
            projectA,
            [new TaskerStatusSummary(todoA, "Todo", "#2684FF", ""), new TaskerStatusSummary(reviewA, "Review", "#E0A23B", "review")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todoA, reviewA])],
            TaskSummary(a1, todoA, "Alpha first") with { TypeId = typeA },
            TaskSummary(a2, reviewA, "Alpha second") with { TypeId = typeB },
            TaskSummary(a3, todoA, "Beta third") with { TypeId = typeA }) with { Projects = projects };
        var snapshotB = SnapshotWithStatuses(
            projectB,
            [new TaskerStatusSummary(todoB, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todoB])],
            TaskSummary(b1, todoB, "Bravo one") with { TypeId = typeA },
            TaskSummary(b2, todoB, "Bravo two") with { TypeId = typeB }) with { Projects = projects };
        var vocabulary = new TaskerTaskVocabulary(
            [
                new TaskerTaskTypeSummary(typeA, "Bug", Guid.NewGuid(), []),
                new TaskerTaskTypeSummary(typeB, "Feature", Guid.NewGuid(), []),
            ],
            [],
            []);
        var source = new DelegateWorkspaceSource((_, preferredProjectId) =>
            Task.FromResult(preferredProjectId == projectB ? snapshotB : snapshotA))
        {
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
        };
        var store = NewStore();
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks, ProjectId = projectA },
            store,
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            taskSearchDebounce: TimeSpan.Zero);
        await vm.RefreshNowAsync();

        var todoGroup = vm.TaskListRows.Single(row => row.IsGroup && row.Title == "Todo");
        Assert.Equal("2", todoGroup.CountText);
        vm.ToggleTaskGroupCommand.Execute(todoGroup);
        vm.TaskListSearchQuery = "Alpha";
        vm.SetTaskListSortCommand.Execute(vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
        vm.SetTaskListSortCommand.Execute(vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
        vm.SetTaskListStatusFilterCommand.Execute(vm.TaskListStatusFilterOptions.Single(option => option.Id == todoA));
        vm.SetTaskListTypeFilterCommand.Execute(vm.TaskListTypeFilterOptions.Single(option => option.Id == typeA));

        Assert.Equal("Alpha", vm.TaskListSearchQuery);
        Assert.True(vm.HasTaskListSearchText);
        Assert.Equal("Sort: Title ↓", vm.TaskListSortLabel);
        Assert.Equal("Status: Todo", vm.TaskListStatusFilterLabel);
        Assert.Equal("Type: Bug", vm.TaskListTypeFilterLabel);
        var onlyRow = Assert.Single(vm.TaskListRows);
        Assert.True(onlyRow.IsGroup);
        Assert.False(onlyRow.IsExpanded);
        Assert.Equal("1", onlyRow.CountText);
        Assert.Equal("Found 1", vm.TaskListFoundText);

        var saved = store.Load();
        Assert.NotNull(saved.TaskListStates);
        var stateA = saved.TaskListStates![projectA.ToString("D")];
        Assert.Equal("Alpha", stateA.SearchQuery);
        Assert.Equal(TaskListSortMode.Title, stateA.SortMode);
        Assert.True(stateA.SortDescending);
        Assert.Equal(TaskListGroupMode.Status, stateA.GroupMode);
        Assert.Equal(todoA, stateA.StatusFilterId);
        Assert.Equal(typeA, stateA.TypeFilterId);
        Assert.Contains("status:" + todoA.ToString("N"), stateA.CollapsedGroups);
        Assert.False(saved.TaskListStates.ContainsKey(projectB.ToString("D")));

        // Restart from the stored settings: the project's controls and collapsed group return.
        var restarted = new MainWindowViewModel(
            store.Load(),
            store,
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            taskSearchDebounce: TimeSpan.Zero);
        await restarted.RefreshNowAsync();

        Assert.Equal("Alpha", restarted.TaskListSearchQuery);
        Assert.True(restarted.HasTaskListSearchText);
        Assert.Equal("Sort: Title ↓", restarted.TaskListSortLabel);
        Assert.Equal("Status: Todo", restarted.TaskListStatusFilterLabel);
        Assert.Equal("Type: Bug", restarted.TaskListTypeFilterLabel);
        Assert.Contains("By status", restarted.TaskListGroupLabel);
        var restoredRow = Assert.Single(restarted.TaskListRows);
        Assert.True(restoredRow.IsGroup);
        Assert.False(restoredRow.IsExpanded);
        Assert.Equal("1", restoredRow.CountText);
        Assert.Equal("Found 1", restarted.TaskListFoundText);

        // Another project has its own defaults and its own saved state.
        await restarted.SelectProjectCommand.ExecuteAsync(restarted.Projects.Single(project => project.Id == projectB));
        Assert.Equal(string.Empty, restarted.TaskListSearchQuery);
        Assert.Equal("Sort: Default", restarted.TaskListSortLabel);
        Assert.Equal("Status", restarted.TaskListStatusFilterLabel);
        Assert.Equal("Type", restarted.TaskListTypeFilterLabel);
        Assert.Contains("By status", restarted.TaskListGroupLabel);
        var projectBGroup = restarted.TaskListRows.Single(row => row.IsGroup);
        Assert.True(projectBGroup.IsExpanded);
        Assert.Equal("2", projectBGroup.CountText);

        restarted.SetTaskListGroupingCommand.Execute(
            restarted.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.Date));
        restarted.SetTaskListSortCommand.Execute(
            restarted.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
        restarted.ToggleTaskGroupCommand.Execute(restarted.TaskListRows.Single(row => row.IsGroup));

        await restarted.SelectProjectCommand.ExecuteAsync(restarted.Projects.Single(project => project.Id == projectA));
        Assert.Equal("Alpha", restarted.TaskListSearchQuery);
        Assert.Equal("Sort: Title ↓", restarted.TaskListSortLabel);
        Assert.Equal("Status: Todo", restarted.TaskListStatusFilterLabel);
        Assert.Equal("Type: Bug", restarted.TaskListTypeFilterLabel);
        var returnedA = Assert.Single(restarted.TaskListRows);
        Assert.True(returnedA.IsGroup);
        Assert.False(returnedA.IsExpanded);
        Assert.Equal("1", returnedA.CountText);

        await restarted.SelectProjectCommand.ExecuteAsync(restarted.Projects.Single(project => project.Id == projectB));
        Assert.Contains("By date", restarted.TaskListGroupLabel);
        Assert.Equal("Sort: Title ↑", restarted.TaskListSortLabel);
        Assert.Equal(string.Empty, restarted.TaskListSearchQuery);
        var returnedB = restarted.TaskListRows.Single(row => row.IsGroup);
        Assert.False(returnedB.IsExpanded);
        Assert.Equal("2", returnedB.CountText);
        Assert.Equal("Found 2", restarted.TaskListFoundText);

        var savedAfterSwitch = store.Load().TaskListStates!;
        Assert.Equal(TaskListGroupMode.Date, savedAfterSwitch[projectB.ToString("D")].GroupMode);
        Assert.Equal(TaskListSortMode.Title, savedAfterSwitch[projectB.ToString("D")].SortMode);
        Assert.Equal("Alpha", savedAfterSwitch[projectA.ToString("D")].SearchQuery);
        await vm.DisposeAsync();
        await restarted.DisposeAsync();
    }

    [Fact]
    public async Task Live_change_events_are_debounced_into_one_refresh_and_filtered_by_project()
    {
        var projectId = Guid.NewGuid();
        var otherProjectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Task"));
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(60));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            Assert.Equal(1, refreshCalls);
            Assert.False(vm.IsLiveConnected);

            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            Assert.Equal(1, refreshCalls);

            var first = new TaskerWorkspaceChange("task", projectId, taskId, new TaskerChangeAuthor("local", "Alice"));
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(first));
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(new TaskerWorkspaceChange("comment", projectId, Guid.NewGuid(), null)));
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(new TaskerWorkspaceChange("unknown", null, null, null)));
            await WaitUntilAsync(() => refreshCalls >= 2);
            await Task.Delay(220);
            Assert.Equal(2, refreshCalls);

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(new TaskerWorkspaceChange("lock", projectId, taskId, null)));
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(new TaskerWorkspaceChange("task", otherProjectId, Guid.NewGuid(), null)));
            await Task.Delay(220);
            Assert.Equal(2, refreshCalls);

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(new TaskerWorkspaceChange("project", null, projectId, null)));
            await WaitUntilAsync(() => refreshCalls >= 3);
            Assert.Equal(3, refreshCalls);

            channel.Writer.TryWrite(TaskerLiveEvent.Connected(reconnected: true));
            await WaitUntilAsync(() => refreshCalls >= 4);
            Assert.Equal(4, refreshCalls);

            channel.Writer.TryWrite(TaskerLiveEvent.Disconnected());
            await WaitUntilAsync(() => !vm.IsLiveConnected);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_refresh_preserves_local_task_drafts_shows_notice_and_reloads_after_keeping_draft()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Task"));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Original title");
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(50));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
            Assert.True(vm.IsTaskCardOpen);
            Assert.Equal("Original title", vm.TaskCardTitle);
            Assert.Equal(1, source.TaskDetailCalls);

            vm.NewCommentDraft = "unsaved local draft";
            currentDetails = currentDetails with { Title = "Updated while drafting", Version = "v2" };
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, taskId, null)));
            await WaitUntilAsync(() => vm.HasTaskCardExternalChangeNotice);

            Assert.True(vm.IsTaskCardOpen);
            Assert.Equal("Original title", vm.TaskCardTitle);
            Assert.Equal("unsaved local draft", vm.NewCommentDraft);
            Assert.Equal(2, source.TaskDetailCalls);
            Assert.True(vm.HasPendingExternalTaskCardChange);
            Assert.Contains("Load latest", vm.TaskCardExternalChangeReloadLabel);
            Assert.Contains("Keep draft", vm.TaskCardExternalChangeKeepLabel);

            vm.KeepTaskCardDraftFromExternalChangeCommand.Execute(null);
            Assert.False(vm.HasTaskCardExternalChangeNotice);
            Assert.True(vm.HasPendingExternalTaskCardChange);
            Assert.Equal("unsaved local draft", vm.NewCommentDraft);
            Assert.Equal("Original title", vm.TaskCardTitle);

            vm.NewCommentDraft = string.Empty;
            await WaitUntilAsync(() => vm.TaskCardTitle == "Updated while drafting");
            Assert.False(vm.HasTaskCardExternalChangeNotice);
            Assert.False(vm.HasPendingExternalTaskCardChange);
            Assert.True(vm.IsTaskCardOpen);
            Assert.True(source.TaskDetailCalls >= 3);

            currentDetails = currentDetails with { Title = "Updated from live", Version = "v3" };
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, taskId, null)));
            await WaitUntilAsync(() => vm.TaskCardTitle == "Updated from live");
            Assert.True(vm.IsTaskCardOpen);
            Assert.False(vm.HasPendingExternalTaskCardChange);
            Assert.False(vm.HasTaskCardExternalChangeNotice);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_refresh_notice_load_latest_discards_local_draft_only_after_choice()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Task"));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Original title");
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
            Assert.Equal("Original title", vm.TaskCardTitle);
            vm.NewCommentDraft = "local draft must survive until explicit reload";
            currentDetails = currentDetails with { Title = "Remote title", Version = "v2" };
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, taskId, null)));
            await WaitUntilAsync(() => vm.HasTaskCardExternalChangeNotice);
            Assert.Equal("Original title", vm.TaskCardTitle);
            Assert.Equal("local draft must survive until explicit reload", vm.NewCommentDraft);

            await vm.ReloadTaskCardFromExternalChangeCommand.ExecuteAsync(null);

            Assert.True(vm.IsTaskCardOpen);
            Assert.Equal("Remote title", vm.TaskCardTitle);
            Assert.Equal(string.Empty, vm.NewCommentDraft);
            Assert.False(vm.HasPendingExternalTaskCardChange);
            Assert.False(vm.HasTaskCardExternalChangeNotice);
            Assert.True(source.TaskDetailCalls >= 3);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_refresh_notice_keeps_title_edit_and_reloads_after_cancel_clears_draft()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Task"));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Original title");
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
            vm.BeginEditTaskCommand.Execute(null);
            vm.TaskTitleDraft = "My local title";
            currentDetails = currentDetails with { Title = "Remote title", Version = "v2" };
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, taskId, null)));
            await WaitUntilAsync(() => vm.HasTaskCardExternalChangeNotice);

            Assert.True(vm.IsEditingTaskCard);
            Assert.Equal("My local title", vm.TaskTitleDraft);
            Assert.Equal("Original title", vm.TaskCardTitle);

            vm.CancelEditTaskCommand.Execute(null);
            await WaitUntilAsync(() => vm.TaskCardTitle == "Remote title");
            Assert.False(vm.IsEditingTaskCard);
            Assert.False(vm.HasPendingExternalTaskCardChange);
            Assert.False(vm.HasTaskCardExternalChangeNotice);
            Assert.True(vm.IsTaskCardOpen);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_refresh_notice_detects_new_comments_while_comment_draft_is_kept()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var firstCommentId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Task"));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Original title");
        var timestamp = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        var comments = new List<TaskerTaskComment>
        {
            new(
                firstCommentId,
                taskId,
                null,
                0,
                new TaskerCommentAuthor(Guid.NewGuid(), "Bob", "human"),
                "Existing comment",
                timestamp,
                null,
                false,
                false,
                "c1"),
        };
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            TaskCommentsAsync = (_, _, _, _) => Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(comments.ToArray()),
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
            await WaitUntilAsync(() => vm.AreTaskCommentsLoaded);
            Assert.Single(vm.TaskComments);
            vm.NewCommentDraft = "draft reply";
            comments.Add(new TaskerTaskComment(
                Guid.NewGuid(),
                taskId,
                null,
                0,
                new TaskerCommentAuthor(Guid.NewGuid(), "Alice", "human"),
                "New remote comment",
                timestamp,
                null,
                false,
                false,
                "c2"));
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("comment", projectId, comments[1].Id, null)));
            await WaitUntilAsync(() => vm.HasTaskCardExternalChangeNotice);
            Assert.Equal("draft reply", vm.NewCommentDraft);
            Assert.Single(vm.TaskComments);
            Assert.True(vm.HasPendingExternalTaskCardChange);
            Assert.Equal("Original title", vm.TaskCardTitle);

            vm.NewCommentDraft = string.Empty;
            await WaitUntilAsync(() => vm.TaskComments.Count == 2);
            Assert.False(vm.HasPendingExternalTaskCardChange);
            Assert.False(vm.HasTaskCardExternalChangeNotice);
            Assert.Contains(vm.TaskComments, comment => comment.Body == "New remote comment");
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Polling_remains_the_fallback_when_live_stream_fails()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Task"));
        var refreshCalls = 0;
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            Interlocked.Increment(ref refreshCalls);
            return Task.FromResult(snapshot);
        })
        {
            LiveEvents = (_, _) => throw new IOException("live unavailable"),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromMilliseconds(30),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        vm.Start();
        await WaitUntilAsync(() => Volatile.Read(ref refreshCalls) >= 3);
        Assert.False(vm.IsLiveConnected);

        await vm.DisposeAsync();
        var afterDispose = Volatile.Read(ref refreshCalls);
        await Task.Delay(150);
        Assert.Equal(afterDispose, Volatile.Read(ref refreshCalls));
    }

    [Fact]
    public async Task Live_connection_pauses_polling_and_disconnect_resumes_it()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Task"));
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            Interlocked.Increment(ref refreshCalls);
            return Task.FromResult(snapshot);
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromMilliseconds(25),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            vm.Start();
            await WaitUntilAsync(() => source.WatchCalls == 1 && Volatile.Read(ref refreshCalls) >= 1);
            Assert.False(vm.IsLiveConnected);
            Assert.True(vm.IsLiveFallback);
            Assert.False(vm.IsLiveOffline);
            Assert.Equal("connecting…", vm.LiveStatusText);

            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            Assert.Equal("live", vm.LiveStatusText);
            Assert.False(vm.IsLiveFallback);
            Assert.False(vm.IsLiveOffline);
            var connectedCalls = Volatile.Read(ref refreshCalls);
            await Task.Delay(180);
            Assert.Equal(connectedCalls, Volatile.Read(ref refreshCalls));

            // Live events keep updating the list while the periodic polling is parked.
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("project", projectId, projectId, null)));
            await WaitUntilAsync(() => Volatile.Read(ref refreshCalls) >= connectedCalls + 1);
            var afterLiveEvent = Volatile.Read(ref refreshCalls);
            await Task.Delay(120);
            Assert.Equal(afterLiveEvent, Volatile.Read(ref refreshCalls));

            // A dropped stream switches the indicator to the polling fallback and resumes polling.
            channel.Writer.TryWrite(TaskerLiveEvent.Disconnected());
            await WaitUntilAsync(() => !vm.IsLiveConnected);
            Assert.True(vm.IsLiveFallback);
            Assert.Equal("reconnecting…", vm.LiveStatusText);
            var afterDisconnect = Volatile.Read(ref refreshCalls);
            await WaitUntilAsync(() => Volatile.Read(ref refreshCalls) >= afterDisconnect + 2);

            // Reconnecting parks the periodic polling again.
            channel.Writer.TryWrite(TaskerLiveEvent.Connected(reconnected: true));
            await WaitUntilAsync(() => vm.IsLiveConnected);
            await WaitUntilAsync(() => Volatile.Read(ref refreshCalls) >= afterDisconnect + 3);
            await Task.Delay(80);
            var afterReconnect = Volatile.Read(ref refreshCalls);
            await Task.Delay(180);
            Assert.Equal(afterReconnect, Volatile.Read(ref refreshCalls));
            Assert.Equal("live", vm.LiveStatusText);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }

        var afterDispose = Volatile.Read(ref refreshCalls);
        await Task.Delay(120);
        Assert.Equal(afterDispose, Volatile.Read(ref refreshCalls));
        Assert.False(vm.IsLiveConnected);
    }

    [Fact]
    public async Task Live_stream_end_returns_to_polling_and_resubscribes()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Task"));
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            Interlocked.Increment(ref refreshCalls);
            return Task.FromResult(snapshot);
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromMilliseconds(25),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            vm.Start();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);

            channel.Writer.TryComplete();
            await WaitUntilAsync(() => !vm.IsLiveConnected);
            Assert.True(vm.IsLiveFallback);
            Assert.False(vm.IsLiveOffline);
            Assert.Contains(vm.LiveStatusText, new[] { "connecting…", "reconnecting…" });
            var callsAtStreamEnd = Volatile.Read(ref refreshCalls);
            await WaitUntilAsync(() => Volatile.Read(ref refreshCalls) >= callsAtStreamEnd + 2);
            await WaitUntilAsync(() => source.WatchCalls >= 2);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_status_text_covers_connecting_live_reconnecting_and_offline()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var current = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Task"));
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(current))
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            Assert.False(vm.IsLiveConnected);
            Assert.True(vm.IsLiveFallback);
            Assert.False(vm.IsLiveOffline);
            Assert.Equal("connecting…", vm.LiveStatusText);
            Assert.Equal("Connecting the live stream; fallback polling covers the gap", vm.LiveStatusTooltip);

            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            Assert.Equal("connecting…", vm.LiveStatusText);

            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            Assert.Equal("live", vm.LiveStatusText);
            Assert.Equal("Live SSE updates are active; background polling is paused", vm.LiveStatusTooltip);

            channel.Writer.TryWrite(TaskerLiveEvent.Disconnected());
            await WaitUntilAsync(() => !vm.IsLiveConnected);
            Assert.True(vm.IsLiveFallback);
            Assert.Equal("reconnecting…", vm.LiveStatusText);
            Assert.Equal("Live stream unavailable — fallback polling refreshes every 2 seconds", vm.LiveStatusTooltip);

            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            Assert.Equal("live", vm.LiveStatusText);

            // A stopped daemon is offline and never claims to be live.
            current = current with { State = TaskerDaemonState.Stopped };
            await vm.RefreshNowAsync();
            Assert.False(vm.IsLiveConnected);
            Assert.True(vm.IsLiveOffline);
            Assert.False(vm.IsLiveFallback);
            Assert.Equal("no connection to the daemon", vm.LiveStatusText);
            Assert.Equal("No connection to the daemon — updates are unavailable", vm.LiveStatusTooltip);

            // The daemon is back: the indicator reconnects and follows the language.
            current = current with { State = TaskerDaemonState.Running };
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 2);
            Assert.False(vm.IsLiveOffline);
            Assert.True(vm.IsLiveFallback);
            Assert.Equal("connecting…", vm.LiveStatusText);

            vm.SetLanguageCommand.Execute(AppLanguage.Ru);
            Assert.Equal("подключение…", vm.LiveStatusText);
            Assert.Equal("Устанавливается live-соединение; на это время работает резервный опрос", vm.LiveStatusTooltip);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_indicator_reports_polling_when_no_live_source_is_available()
    {
        var projectId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(Guid.NewGuid(), Guid.NewGuid(), "Task"));
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: new PollingOnlyWorkspaceSource(snapshot),
            pollInterval: TimeSpan.FromHours(1));
        try
        {
            await vm.RefreshNowAsync();
            Assert.False(vm.IsLiveConnected);
            Assert.True(vm.IsLiveFallback);
            Assert.False(vm.IsLiveOffline);
            Assert.Equal("polling", vm.LiveStatusText);
            Assert.Equal("Live stream unavailable — polling refreshes every 2 seconds", vm.LiveStatusTooltip);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_field_change_reloads_list_vocabulary_but_task_change_does_not()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var statusSetId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(Guid.NewGuid(), statusId, "Task"));
        var firstVocabulary = new TaskerTaskVocabulary(
            [new TaskerTaskTypeSummary(typeId, "Bug", statusSetId, [])], [], []);
        var secondVocabulary = new TaskerTaskVocabulary(
            [new TaskerTaskTypeSummary(typeId, "Issue", statusSetId, [])], [], []);
        var vocabularyCalls = 0;
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(
                Interlocked.Increment(ref vocabularyCalls) == 1 ? firstVocabulary : secondVocabulary),
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(40));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.VocabularyCalls >= 1);
            await WaitUntilAsync(() => vm.TaskListTypeFilterOptions.Any(option => option.Name == "Bug"));
            var initialCalls = Volatile.Read(ref vocabularyCalls);
            var initialRefreshes = refreshCalls;

            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("field", projectId, null, null)));
            await WaitUntilAsync(() => Volatile.Read(ref vocabularyCalls) > initialCalls);
            await WaitUntilAsync(() => vm.TaskListTypeFilterOptions.Any(option => option.Name == "Issue"));
            Assert.DoesNotContain(vm.TaskListTypeFilterOptions, option => option.Name == "Bug");
            // The vocabulary is re-read pointwise: no snapshot refresh and no list page reloads.
            Assert.Equal(initialRefreshes, refreshCalls);
            var afterField = Volatile.Read(ref vocabularyCalls);
            var afterFieldRefreshes = refreshCalls;

            var detailCallsAfterField = source.TaskDetailCalls;
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, Guid.NewGuid(), null)));
            // The unknown task id is resolved pointwise: one GetTaskAsync, no snapshot refresh.
            await WaitUntilAsync(() => source.TaskDetailCalls > detailCallsAfterField);
            await Task.Delay(140);
            Assert.Equal(afterFieldRefreshes, refreshCalls);
            Assert.Equal(afterField, Volatile.Read(ref vocabularyCalls));
            Assert.Contains(vm.TaskListTypeFilterOptions, option => option.Name == "Issue");
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Load_more_tasks_appends_pages_and_preserves_list_controls()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var thirdId = Guid.NewGuid();
        var fourthId = Guid.NewGuid();
        var fifthId = Guid.NewGuid();
        var first = TaskSummary(firstId, statusId, "Task B");
        var second = TaskSummary(secondId, statusId, "Task A");
        var third = TaskSummary(thirdId, statusId, "Task D");
        var fourth = TaskSummary(fourthId, statusId, "Task C");
        var fifth = TaskSummary(fifthId, statusId, "Task E");
        var allTasks = new[] { first, second, third, fourth, fifth };
        var baseSnapshot = SnapshotFor(projectId, first, second);
        var snapshot = baseSnapshot with
        {
            TaskList = baseSnapshot.TaskList! with { TotalCount = 5 },
        };
        var pageIndex = 0;
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            OnLoadMoreTasks = (_, _, _) =>
            {
                pageIndex++;
                var count = pageIndex == 1 ? 4 : 5;
                var merged = snapshot.TaskList! with
                {
                    Tasks = allTasks.Take(count).ToArray(),
                    TotalCount = 5,
                };
                return Task.FromResult<TaskerTaskListData?>(merged);
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();

        Assert.Equal(2, vm.TaskListLoadedCount);
        Assert.Equal(5, vm.TaskListTotalCount);
        Assert.True(vm.HasMoreTaskListTasks);
        Assert.True(vm.CanLoadMoreTaskList);
        Assert.True(vm.ShowTaskListPagination);
        Assert.Equal("Loaded 2 of 5", vm.TaskListPaginationText);
        Assert.Equal("Load more", vm.TaskListLoadMoreLabel);

        vm.TaskListSearchQuery = "Task";
        vm.SetTaskListGroupingCommand.Execute(
            vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
        vm.SetTaskListSortCommand.Execute(vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
        vm.SetTaskListStatusFilterCommand.Execute(vm.TaskListStatusFilterOptions.Single(option => option.Id == statusId));
        Assert.Equal(["Task A", "Task B"], vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));

        await vm.LoadMoreTasksCommand.ExecuteAsync(null);

        Assert.Equal(1, source.LoadMoreCalls);
        Assert.Equal(4, vm.TaskListLoadedCount);
        Assert.Equal(5, vm.TaskListTotalCount);
        Assert.True(vm.HasMoreTaskListTasks);
        Assert.True(vm.CanLoadMoreTaskList);
        Assert.Equal("Loaded 4 of 5", vm.TaskListPaginationText);
        Assert.Equal(["Task A", "Task B", "Task C", "Task D"], vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));
        Assert.Equal("Task", vm.TaskListSearchQuery);
        Assert.Equal("Sort: Title ↑", vm.TaskListSortLabel);
        Assert.Contains("No groups", vm.TaskListGroupLabel);
        Assert.Equal("Status: Todo", vm.TaskListStatusFilterLabel);
        Assert.False(vm.IsLoadingMoreTasks);
        Assert.False(vm.HasTaskListLoadMoreError);

        await vm.LoadMoreTasksCommand.ExecuteAsync(null);

        Assert.Equal(2, source.LoadMoreCalls);
        Assert.Equal(5, vm.TaskListLoadedCount);
        Assert.Equal(5, vm.TaskListTotalCount);
        Assert.False(vm.HasMoreTaskListTasks);
        Assert.False(vm.CanLoadMoreTaskList);
        Assert.Equal("Loaded 5 of 5", vm.TaskListPaginationText);
        Assert.Equal(["Task A", "Task B", "Task C", "Task D", "Task E"], vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));
        Assert.Equal("Sort: Title ↑", vm.TaskListSortLabel);
        Assert.Equal("Status: Todo", vm.TaskListStatusFilterLabel);

        await vm.LoadMoreTasksCommand.ExecuteAsync(null);
        Assert.Equal(2, source.LoadMoreCalls);
    }

    [Fact]
    public async Task Load_more_error_keeps_loaded_rows_and_can_retry()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var first = TaskSummary(firstId, statusId, "First");
        var second = TaskSummary(secondId, statusId, "Second");
        var baseSnapshot = SnapshotFor(projectId, first);
        var snapshot = baseSnapshot with { TaskList = baseSnapshot.TaskList! with { TotalCount = 2 } };
        var fail = true;
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            OnLoadMoreTasks = (_, _, _) =>
            {
                if (fail)
                {
                    throw new TaskerApiException("offline while loading more");
                }

                return Task.FromResult<TaskerTaskListData?>(
                    snapshot.TaskList! with { Tasks = [first, second], TotalCount = 2 });
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();

        await vm.LoadMoreTasksCommand.ExecuteAsync(null);

        Assert.Equal(1, source.LoadMoreCalls);
        Assert.True(vm.HasTaskListLoadMoreError);
        Assert.Contains("offline while loading more", vm.TaskListLoadMoreError);
        Assert.False(vm.IsLoadingMoreTasks);
        Assert.True(vm.CanLoadMoreTaskList);
        Assert.Equal(1, vm.TaskListLoadedCount);
        Assert.Equal(2, vm.TaskListTotalCount);
        Assert.Equal(2, vm.TaskListRows.Count);

        fail = false;
        await vm.LoadMoreTasksCommand.ExecuteAsync(null);

        Assert.Equal(2, source.LoadMoreCalls);
        Assert.False(vm.HasTaskListLoadMoreError);
        Assert.Equal(string.Empty, vm.TaskListLoadMoreError);
        Assert.Equal(2, vm.TaskListLoadedCount);
        Assert.False(vm.HasMoreTaskListTasks);
        Assert.Equal("Loaded 2 of 2", vm.TaskListPaginationText);
        Assert.Equal(3, vm.TaskListRows.Count);
    }

    [Fact]
    public async Task Live_refresh_keeps_loaded_pages_and_search_matches_beyond_the_first_page()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var statusSetId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        var allTasks = Enumerable.Range(0, 300)
            .Select(index => new TaskerTaskSummary(Guid.NewGuid(), $"Alpha {index:D3}", statusId, typeId, [], updated))
            .ToArray();
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(statusSetId, "Default", [statusId])],
            [],
            allTasks.Take(100).ToArray(),
            TotalCount: 300);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(300, 0, 300, 0, 0, 0, 0), []),
            null,
            taskList);
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var pageState = 100;
        var refreshCalls = 0;
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            // The daemon cache was invalidated: a refresh returns only the first page again.
            pageState = 100;
            return Task.FromResult(snapshot with
            {
                TaskList = taskList with { Tasks = allTasks.Take(pageState).ToArray() },
            });
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
            OnLoadMoreTasks = (_, _, _) =>
            {
                pageState = Math.Min(300, pageState + 100);
                return Task.FromResult<TaskerTaskListData?>(
                    taskList with { Tasks = allTasks.Take(pageState).ToArray() });
            },
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            taskSearchDebounce: TimeSpan.Zero,
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            Assert.Equal(100, vm.TaskListLoadedCount);
            Assert.Equal("Loaded 100 of 300", vm.TaskListPaginationText);

            await vm.LoadMoreTasksCommand.ExecuteAsync(null);
            await vm.LoadMoreTasksCommand.ExecuteAsync(null);
            Assert.Equal(300, vm.TaskListLoadedCount);
            Assert.False(vm.HasMoreTaskListTasks);
            Assert.Equal(2, source.LoadMoreCalls);

            // A local search only matches pages that are loaded: Task 299 lives on the third page.
            vm.TaskListSearchQuery = "Alpha 299";
            Assert.Equal("Found 1", vm.TaskListFoundText);
            Assert.Equal("Alpha 299", Assert.Single(vm.TaskListRows, row => row.IsTask).Title);
            vm.SetTaskListSortCommand.Execute(
                vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));

            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            allTasks[299] = allTasks[299] with { Title = "Alpha 299 LIVE" };
            // A project event is not point-patchable and takes the snapshot-refresh fallback.
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("project", projectId, projectId, null)));
            await WaitUntilAsync(() =>
                refreshCalls >= 2 &&
                vm.TaskListRows.Any(row => row.IsTask && row.Title == "Alpha 299 LIVE"));

            // Two more page requests re-read the already loaded pages (200 and 300 of 300).
            Assert.Equal(2, refreshCalls);
            Assert.Equal(4, source.LoadMoreCalls);
            Assert.Equal(300, vm.TaskListLoadedCount);
            Assert.Equal(300, vm.TaskListTotalCount);
            Assert.Equal("Loaded 300 of 300", vm.TaskListPaginationText);
            Assert.Equal("Found 1", vm.TaskListFoundText);
            Assert.Equal("Alpha 299 LIVE", Assert.Single(vm.TaskListRows, row => row.IsTask).Title);
            Assert.Equal("Alpha 299", vm.TaskListSearchQuery);
            Assert.Equal("Sort: Title ↑", vm.TaskListSortLabel);
            Assert.Contains("No groups", vm.TaskListGroupLabel);
            Assert.False(vm.HasMoreTaskListTasks);

            vm.ClearTaskSearchCommand.Execute(null);
            Assert.Equal(300, vm.TaskListLoadedCount);
            Assert.Equal(300, vm.TaskListRows.Count(row => row.IsTask));
            Assert.Equal("Alpha 299 LIVE", vm.TaskListRows.Single(row => row.TaskId == allTasks[299].Id).Title);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_task_change_patches_only_the_changed_task_without_reloading_pages()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var statusSetId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        var allTasks = Enumerable.Range(0, 300)
            .Select(index => new TaskerTaskSummary(Guid.NewGuid(), $"Alpha {index:D3}", statusId, typeId, [], updated))
            .ToArray();
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(statusSetId, "Default", [statusId])],
            [],
            allTasks.Take(100).ToArray(),
            TotalCount: 300);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(300, 0, 300, 0, 0, 0, 0), []),
            null,
            taskList);
        TaskerTaskDetails DetailsFor(Guid id)
        {
            var task = allTasks.First(item => item.Id == id);
            return new TaskerTaskDetails(
                task.Id,
                projectId,
                task.Title,
                "Description",
                task.TypeId,
                task.StatusId,
                task.SeriesNumbers,
                task.CreatedAt ?? updated,
                task.UpdatedAt,
                "v2",
                [],
                []);
        }

        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var pageState = 100;
        var refreshCalls = 0;
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            pageState = 100;
            return Task.FromResult(snapshot with
            {
                TaskList = taskList with { Tasks = allTasks.Take(pageState).ToArray() },
            });
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
            OnLoadMoreTasks = (_, _, _) =>
            {
                pageState = Math.Min(300, pageState + 100);
                return Task.FromResult<TaskerTaskListData?>(
                    taskList with { Tasks = allTasks.Take(pageState).ToArray() });
            },
            TaskDetails = (_, _, id, _) => Task.FromResult<TaskerTaskDetails?>(DetailsFor(id)),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            taskSearchDebounce: TimeSpan.Zero,
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            await vm.LoadMoreTasksCommand.ExecuteAsync(null);
            await vm.LoadMoreTasksCommand.ExecuteAsync(null);
            Assert.Equal(300, vm.TaskListLoadedCount);
            Assert.Equal(2, source.LoadMoreCalls);
            Assert.Equal(0, source.TaskDetailCalls);

            vm.TaskListSearchQuery = "Alpha 299";
            vm.SetTaskListSortCommand.Execute(
                vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            Assert.Equal("Found 1", vm.TaskListFoundText);

            allTasks[299] = allTasks[299] with { Title = "Alpha 299 LIVE", UpdatedAt = updated.AddMinutes(5) };
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, allTasks[299].Id, null)));
            await WaitUntilAsync(() =>
                vm.TaskListRows.Any(row => row.IsTask && row.Title == "Alpha 299 LIVE"));

            // One GetTaskAsync for the changed task: no snapshot refresh (1) and no page reloads (2).
            Assert.Equal(1, refreshCalls);
            Assert.Equal(2, source.LoadMoreCalls);
            Assert.Equal(1, source.TaskDetailCalls);
            Assert.Equal(300, vm.TaskListLoadedCount);
            Assert.Equal(300, vm.TaskListTotalCount);
            Assert.Equal("Loaded 300 of 300", vm.TaskListPaginationText);
            Assert.Equal("Found 1", vm.TaskListFoundText);
            Assert.Equal("Alpha 299", vm.TaskListSearchQuery);
            Assert.Equal("Sort: Title ↑", vm.TaskListSortLabel);
            Assert.Contains("No groups", vm.TaskListGroupLabel);
            Assert.Equal("Alpha 299 LIVE", Assert.Single(vm.TaskListRows, row => row.IsTask).Title);

            vm.ClearTaskSearchCommand.Execute(null);
            Assert.Equal(300, vm.TaskListRows.Count(row => row.IsTask));
            Assert.Equal("Alpha 299 LIVE", vm.TaskListRows.Single(row => row.TaskId == allTasks[299].Id).Title);
            var titles = vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title).ToArray();
            Assert.Equal(titles.OrderBy(title => title, StringComparer.OrdinalIgnoreCase).ToArray(), titles);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(2, source.LoadMoreCalls);
            Assert.Equal(1, source.TaskDetailCalls);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_task_delete_and_unknown_id_patch_the_cache_without_a_snapshot_refresh()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var ids = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        var serverTasks = ids
            .Select((id, index) => TaskSummary(id, statusId, $"Task {index}"))
            .ToList();
        var detailsById = serverTasks.ToDictionary(
            task => task.Id,
            task => new TaskerTaskDetails(
                task.Id, projectId, task.Title, "Description", task.TypeId, task.StatusId, task.SeriesNumbers,
                new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero),
                task.UpdatedAt,
                "v1",
                [],
                []));
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(SnapshotFor(projectId, serverTasks.ToArray()));
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
            TaskDetails = (_, _, id, _) =>
                Task.FromResult(detailsById.TryGetValue(id, out var details) ? details : null),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            Assert.Equal(5, vm.TaskListLoadedCount);
            Assert.Equal("5", vm.TaskCountText);
            Assert.Equal("Found 5", vm.TaskListFoundText);

            // Deleted loaded task: GetTaskAsync returns null → removed locally, counters shrink.
            var deletedId = ids[2];
            detailsById.Remove(deletedId);
            serverTasks.RemoveAll(task => task.Id == deletedId);
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, deletedId, null)));
            await WaitUntilAsync(() => vm.TaskListRows.All(row => row.TaskId != deletedId));

            Assert.Equal(1, refreshCalls);
            Assert.Equal(1, source.TaskDetailCalls);
            Assert.Equal(4, vm.TaskListLoadedCount);
            Assert.Equal(4, vm.TaskListTotalCount);
            Assert.Equal("4", vm.TaskCountText);
            Assert.Equal("Found 4", vm.TaskListFoundText);
            Assert.Equal(
                [ids[0], ids[1], ids[3], ids[4]],
                vm.TaskListRows.Where(row => row.IsTask).Select(row => row.TaskId!.Value));
            Assert.False(vm.HasMoreTaskListTasks);

            // An id that is neither loaded nor resolvable is a no-op: no snapshot refresh, no corruption.
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, Guid.NewGuid(), null)));
            await WaitUntilAsync(() => source.TaskDetailCalls == 2);
            await Task.Delay(80);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(4, vm.TaskListLoadedCount);
            Assert.Equal(4, vm.TaskListTotalCount);
            Assert.Equal(4, vm.TaskListRows.Count(row => row.IsTask));
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_new_task_is_appended_locally_and_detail_error_marks_stale_and_retries()
    {
        var projectId = Guid.NewGuid();
        var otherProjectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var serverTasks = Enumerable.Range(0, 5)
            .Select(index => TaskSummary(Guid.NewGuid(), statusId, $"Task {index}"))
            .ToList();
        var refreshCalls = 0;
        var detailThrow = false;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(SnapshotFor(projectId, serverTasks.ToArray()));
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
            TaskDetails = (_, _, id, _) =>
            {
                if (detailThrow)
                {
                    throw new IOException("detail request failed");
                }

                var task = serverTasks.FirstOrDefault(item => item.Id == id);
                return Task.FromResult<TaskerTaskDetails?>(
                    task is null
                        ? null
                        : new TaskerTaskDetails(
                            task.Id, projectId, task.Title, "Description", task.TypeId, task.StatusId,
                            task.SeriesNumbers,
                            new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero),
                            task.UpdatedAt, "v1", [], []));
            },
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);

            // All pages are loaded, so an unknown id is a new task: append it locally from the
            // details, bump the counters — no snapshot refresh and no page reloads.
            var created = TaskSummary(Guid.NewGuid(), statusId, "Created by CLI");
            serverTasks.Add(created);
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, created.Id, null)));
            await WaitUntilAsync(() => vm.TaskListRows.Any(row => row.Title == "Created by CLI"));
            Assert.Equal(1, refreshCalls);
            Assert.Equal(1, source.TaskDetailCalls);
            Assert.Equal(6, vm.TaskListLoadedCount);
            Assert.Equal(6, vm.TaskListTotalCount);
            Assert.Equal("Found 6", vm.TaskListFoundText);

            // A failed detail lookup no longer falls back to a snapshot refresh: the loaded rows
            // stay, the list is marked stale and the same batch is retried a bounded number of
            // times (initial request + 2 retries); the snapshot refresh is not called.
            detailThrow = true;
            var detailCallsBeforeError = source.TaskDetailCalls;
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, serverTasks[0].Id, null)));
            await WaitUntilAsync(() => vm.HasStaleTaskList);
            await WaitUntilAsync(() => source.TaskDetailCalls >= detailCallsBeforeError + 3);
            await Task.Delay(100);
            Assert.Equal(detailCallsBeforeError + 3, source.TaskDetailCalls);
            Assert.True(vm.HasStaleTaskList);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(6, vm.TaskListLoadedCount);
            Assert.Equal(6, vm.TaskListTotalCount);
            detailThrow = false;

            // The next live event retries the queued batch together with the new change; after
            // the successful patch the stale marker is cleared and still no snapshot refresh ran.
            serverTasks[1] = serverTasks[1] with { Title = "Retried after error" };
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, serverTasks[1].Id, null)));
            await WaitUntilAsync(() => !vm.HasStaleTaskList);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(6, vm.TaskListLoadedCount);
            Assert.Equal(6, vm.TaskListTotalCount);
            Assert.Contains(vm.TaskListRows, row => row.Title == "Retried after error");

            // A task event without a project is resolved against the current project (one
            // GetTaskAsync) and patched in place — no snapshot refresh.
            serverTasks[2] = serverTasks[2] with { Title = "Updated without project" };
            var detailCallsBeforeNoProject = source.TaskDetailCalls;
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", null, serverTasks[2].Id, null)));
            await WaitUntilAsync(() => vm.TaskListRows.Any(row => row.Title == "Updated without project"));
            Assert.Equal(1, refreshCalls);
            Assert.Equal(detailCallsBeforeNoProject + 1, source.TaskDetailCalls);
            Assert.Equal(6, vm.TaskListLoadedCount);
            Assert.Equal(6, vm.TaskListTotalCount);

            // An event for another project is filtered out before any request.
            var detailCalls = source.TaskDetailCalls;
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", otherProjectId, serverTasks[0].Id, null)));
            await Task.Delay(100);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(detailCalls, source.TaskDetailCalls);
            Assert.Equal("Created by CLI", vm.TaskListRows.Single(row => row.TaskId == created.Id).Title);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_task_patch_updates_the_list_and_keeps_the_card_draft_and_notice()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Original title"));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Original title");
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
            Assert.Equal(1, source.TaskDetailCalls);

            vm.NewCommentDraft = "unsaved local draft";
            currentDetails = currentDetails with { Title = "Updated while drafting", Version = "v2" };
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, taskId, null)));
            await WaitUntilAsync(() => vm.HasTaskCardExternalChangeNotice);

            // List row is patched from the same pointwise GetTaskAsync the card probe reuses.
            Assert.Equal("Updated while drafting", vm.TaskListRows.Single(row => row.IsTask).Title);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(2, source.TaskDetailCalls);
            Assert.True(vm.HasPendingExternalTaskCardChange);
            Assert.Equal("unsaved local draft", vm.NewCommentDraft);
            Assert.Equal("Original title", vm.TaskCardTitle);

            vm.KeepTaskCardDraftFromExternalChangeCommand.Execute(null);
            vm.NewCommentDraft = string.Empty;
            await WaitUntilAsync(() => vm.TaskCardTitle == "Updated while drafting");
            Assert.False(vm.HasTaskCardExternalChangeNotice);
            Assert.False(vm.HasPendingExternalTaskCardChange);
            Assert.Equal(1, refreshCalls);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_comment_event_skips_snapshot_refresh_and_reloads_only_the_open_card()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var statusSetId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        var allTasks = Enumerable.Range(0, 300)
            .Select(index => new TaskerTaskSummary(Guid.NewGuid(), $"Alpha {index:D3}", statusId, typeId, [], updated))
            .ToArray();
        allTasks[299] = allTasks[299] with { Id = taskId };
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(statusSetId, "Default", [statusId])],
            [],
            allTasks.Take(100).ToArray(),
            TotalCount: 300);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(300, 0, 300, 0, 0, 0, 0), []),
            null,
            taskList);
        var comments = new List<TaskerTaskComment>
        {
            new(Guid.NewGuid(), taskId, null, 0, new TaskerCommentAuthor(Guid.NewGuid(), "Bob", "human"),
                "Existing comment", updated, null, false, false, "c1"),
        };
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var pageState = 100;
        var refreshCalls = 0;
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            pageState = 100;
            return Task.FromResult(snapshot with
            {
                TaskList = taskList with { Tasks = allTasks.Take(pageState).ToArray() },
            });
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
            OnLoadMoreTasks = (_, _, _) =>
            {
                pageState = Math.Min(300, pageState + 100);
                return Task.FromResult<TaskerTaskListData?>(
                    taskList with { Tasks = allTasks.Take(pageState).ToArray() });
            },
            TaskDetails = (_, _, id, _) =>
            {
                var task = allTasks.FirstOrDefault(item => item.Id == id);
                return Task.FromResult<TaskerTaskDetails?>(
                    task is null
                        ? null
                        : new TaskerTaskDetails(
                            task.Id, projectId, task.Title, "Description", task.TypeId, task.StatusId,
                            task.SeriesNumbers, updated, task.UpdatedAt, "v1", [], []));
            },
            TaskCommentsAsync = (_, _, _, _) =>
                Task.FromResult<IReadOnlyList<TaskerTaskComment>?>(comments.ToArray()),
            TaskVocabularyAsync = (_, _, _) =>
                Task.FromResult<TaskerTaskVocabulary?>(new TaskerTaskVocabulary(
                    [new TaskerTaskTypeSummary(typeId, "Bug", statusSetId, [])], [], [])),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            taskSearchDebounce: TimeSpan.Zero,
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            await vm.LoadMoreTasksCommand.ExecuteAsync(null);
            await vm.LoadMoreTasksCommand.ExecuteAsync(null);
            Assert.Equal(300, vm.TaskListLoadedCount);
            Assert.Equal(2, source.LoadMoreCalls);
            vm.TaskListSearchQuery = "Alpha 299";
            vm.SetTaskListSortCommand.Execute(
                vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            Assert.Equal("Found 1", vm.TaskListFoundText);

            // A comment event without an open card changes nothing on screen: zero requests.
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("comment", projectId, Guid.NewGuid(), null)));
            await Task.Delay(180);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(2, source.LoadMoreCalls);
            Assert.Equal(0, source.TaskDetailCalls);
            Assert.Equal(0, source.CommentLoadCalls);
            Assert.Equal("Found 1", vm.TaskListFoundText);

            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
            await WaitUntilAsync(() => vm.AreTaskCommentsLoaded && vm.IsTaskCardReady);
            Assert.Single(vm.TaskComments);
            Assert.Equal(1, source.CommentLoadCalls);
            var detailsAfterOpen = source.TaskDetailCalls;

            comments.Add(new TaskerTaskComment(
                Guid.NewGuid(), taskId, null, 0, new TaskerCommentAuthor(Guid.NewGuid(), "Alice", "human"),
                "New remote comment", updated.AddMinutes(1), null, false, false, "c2"));
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("comment", projectId, comments[1].Id, null)));
            await WaitUntilAsync(() =>
                vm.TaskComments.Count == 2 &&
                vm.TaskComments.Any(comment => comment.Body == "New remote comment"));

            Assert.Equal(1, refreshCalls);
            Assert.Equal(2, source.LoadMoreCalls);
            Assert.Equal(2, source.CommentLoadCalls);
            Assert.True(source.TaskDetailCalls > detailsAfterOpen);
            Assert.Equal(300, vm.TaskListLoadedCount);
            Assert.Equal("Found 1", vm.TaskListFoundText);
            Assert.Equal("Alpha 299", vm.TaskListSearchQuery);
            Assert.Equal("Alpha 299", Assert.Single(vm.TaskListRows, row => row.IsTask).Title);
            Assert.Equal("Sort: Title ↑", vm.TaskListSortLabel);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_tasktype_event_refreshes_vocabulary_without_snapshot_refresh_or_page_reloads()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        var allTasks = Enumerable.Range(0, 300)
            .Select(index => new TaskerTaskSummary(Guid.NewGuid(), $"Alpha {index:D3}", statusId, typeId, [], updated))
            .ToArray();
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            [],
            allTasks.Take(100).ToArray(),
            TotalCount: 300);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(300, 0, 300, 0, 0, 0, 0), []),
            null,
            taskList);
        var vocabularyCalls = 0;
        var pageState = 100;
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            pageState = 100;
            return Task.FromResult(snapshot with
            {
                TaskList = taskList with { Tasks = allTasks.Take(pageState).ToArray() },
            });
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
            OnLoadMoreTasks = (_, _, _) =>
            {
                pageState = Math.Min(300, pageState + 100);
                return Task.FromResult<TaskerTaskListData?>(
                    taskList with { Tasks = allTasks.Take(pageState).ToArray() });
            },
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(
                Interlocked.Increment(ref vocabularyCalls) == 1
                    ? new TaskerTaskVocabulary([new TaskerTaskTypeSummary(typeId, "Bug", Guid.NewGuid(), [])], [], [])
                    : new TaskerTaskVocabulary([new TaskerTaskTypeSummary(typeId, "Issue", Guid.NewGuid(), [])], [], [])),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            taskSearchDebounce: TimeSpan.Zero,
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            await WaitUntilAsync(() => vm.TaskListTypeFilterOptions.Any(option => option.Name == "Bug"));
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            await vm.LoadMoreTasksCommand.ExecuteAsync(null);
            await vm.LoadMoreTasksCommand.ExecuteAsync(null);
            vm.TaskListSearchQuery = "Alpha 299";
            vm.SetTaskListSortCommand.Execute(
                vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            Assert.Equal(300, vm.TaskListLoadedCount);
            Assert.Equal(2, source.LoadMoreCalls);

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("taskType", projectId, typeId, null)));
            await WaitUntilAsync(() => vm.TaskListTypeFilterOptions.Any(option => option.Name == "Issue"));

            Assert.DoesNotContain(vm.TaskListTypeFilterOptions, option => option.Name == "Bug");
            Assert.Equal(1, refreshCalls);
            Assert.Equal(2, source.LoadMoreCalls);
            Assert.Equal(2, source.VocabularyCalls);
            Assert.Equal(300, vm.TaskListLoadedCount);
            Assert.Equal(300, vm.TaskListTotalCount);
            Assert.Equal("Found 1", vm.TaskListFoundText);
            Assert.Equal("Alpha 299", vm.TaskListSearchQuery);
            Assert.Equal("Alpha 299", Assert.Single(vm.TaskListRows, row => row.IsTask).Title);
            Assert.Equal("Sort: Title ↑", vm.TaskListSortLabel);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_status_and_series_events_refresh_only_list_metadata_without_page_reloads()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var statusSetId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var created = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        var tasks = Enumerable.Range(0, 5)
            .Select(index => new TaskerTaskSummary(
                Guid.NewGuid(),
                $"Task {index}",
                statusId,
                Guid.NewGuid(),
                [new TaskerSeriesNumber(seriesId, index + 1)],
                created.AddMinutes(index),
                CreatedAt: created.AddMinutes(index)))
            .ToArray();
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(statusSetId, "Default", [statusId])],
            [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
            tasks);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(5, 0, 1, 1, 1, 0, 6), []),
            null,
            taskList);
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var workspace = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var metadataCalls = 0;
        var querySource = new TaskListQueryTestSource
        {
            Vocabulary = new TaskerTaskVocabulary([], [], []),
            OnFirstPage = (_, _, _, _, _) =>
            {
                metadataCalls++;
                var status = new TaskerStatusSummary(statusId, "Done", "#36B37E", "");
                var series = metadataCalls >= 2
                    ? new TaskerSeriesSummary(seriesId, "Tasks", "FIX")
                    : new TaskerSeriesSummary(seriesId, "Tasks", "TSK");
                return Task.FromResult<TaskerTaskListData?>(new TaskerTaskListData(
                    [status],
                    [new TaskerStatusSetSummary(statusSetId, "Default", [statusId])],
                    [series],
                    tasks.Take(1).ToArray(),
                    tasks.Length));
            },
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: workspace,
            taskDetailSource: querySource,
            pollInterval: TimeSpan.FromHours(1),
            taskSearchDebounce: TimeSpan.Zero,
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => workspace.WatchCalls == 1);
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            Assert.Equal(
                ["All statuses", "Todo"],
                vm.TaskListStatusFilterOptions.Select(option => option.Name));
            var taskId = tasks[0].Id;
            Assert.Equal("TSK-1", vm.TaskListRows.Single(row => row.TaskId == taskId).Reference);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("status", projectId, statusId, null)));
            await WaitUntilAsync(() => vm.TaskListStatusFilterOptions.Any(option => option.Name == "Done"));

            Assert.Equal(1, metadataCalls);
            Assert.Equal(1, querySource.FirstPageRequests[^1].Limit);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(5, vm.TaskListLoadedCount);
            Assert.Equal("Found 5", vm.TaskListFoundText);
            Assert.Equal("#36B37E", vm.TaskListRows.Single(row => row.TaskId == taskId).StatusColorHex);
            Assert.Equal("TSK-1", vm.TaskListRows.Single(row => row.TaskId == taskId).Reference);

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("series", projectId, seriesId, null)));
            await WaitUntilAsync(() => vm.TaskListRows.Any(row => row.TaskId == taskId && row.Reference == "FIX-1"));

            Assert.Equal(2, metadataCalls);
            Assert.All(querySource.FirstPageRequests, request => Assert.Equal(1, request.Limit));
            Assert.Equal(1, refreshCalls);
            Assert.Equal(5, vm.TaskListRows.Count(row => row.IsTask));
            Assert.Equal("Found 5", vm.TaskListFoundText);
            Assert.Equal("#36B37E", vm.TaskListRows.Single(row => row.TaskId == taskId).StatusColorHex);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_task_outside_a_partially_loaded_window_uses_one_count_probe()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var created = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        var allTasks = Enumerable.Range(0, 300)
            .Select(index => new TaskerTaskSummary(
                Guid.NewGuid(),
                $"Task {index:D3}",
                statusId,
                typeId,
                [],
                created.AddMinutes(index),
                CreatedAt: created.AddMinutes(index)))
            .ToArray();
        TaskerTaskDetails DetailsFor(TaskerTaskSummary task) => new(
            task.Id,
            projectId,
            task.Title,
            "Description",
            task.TypeId,
            task.StatusId,
            task.SeriesNumbers,
            task.CreatedAt ?? created,
            task.UpdatedAt,
            "v1",
            [],
            []);
        var detailsById = allTasks.ToDictionary(task => task.Id, DetailsFor);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(300, 0, 300, 0, 0, 0, 0), []),
            null,
            new TaskerTaskListData(
                [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
                [],
                allTasks.Take(100).ToArray(),
                TotalCount: 300));
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var refreshCalls = 0;
        var workspace = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var serverTotal = 300;
        var probeCalls = 0;
        var querySource = new TaskListQueryTestSource
        {
            Vocabulary = new TaskerTaskVocabulary([], [], []),
            OnFirstPage = (_, _, _, limit, _) =>
            {
                probeCalls++;
                return Task.FromResult<TaskerTaskListData?>(new TaskerTaskListData(
                    [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                    snapshot.TaskList!.StatusSets,
                    [],
                    allTasks.Take(Math.Min(limit, 1)).ToArray(),
                    serverTotal));
            },
            OnGetTask = (_, _, id, _) =>
                Task.FromResult(detailsById.TryGetValue(id, out var details) ? details : null),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: workspace,
            taskDetailSource: querySource,
            pollInterval: TimeSpan.FromHours(1),
            taskSearchDebounce: TimeSpan.Zero,
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => workspace.WatchCalls == 1);
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            Assert.Equal(100, vm.TaskListLoadedCount);
            Assert.Equal(300, vm.TaskListTotalCount);
            Assert.Equal("Loaded 100 of 300", vm.TaskListPaginationText);
            Assert.Equal(0, probeCalls);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);

            // A new task arrives while only the first 100 of 300 are loaded: it belongs to the
            // unloaded tail, so the loaded prefix is untouched; one limit-1 probe supplies the
            // authoritative total (301) — no snapshot refresh, no page reloads.
            var newTask = new TaskerTaskSummary(
                Guid.NewGuid(),
                "Created while paging",
                statusId,
                typeId,
                [],
                created.AddHours(1),
                CreatedAt: created.AddHours(1));
            detailsById[newTask.Id] = DetailsFor(newTask);
            serverTotal = 301;
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, newTask.Id, null)));
            await WaitUntilAsync(() => vm.TaskListTotalCount == 301);

            Assert.Equal(1, refreshCalls);
            Assert.Equal(1, probeCalls);
            Assert.Equal(1, querySource.FirstPageRequests[^1].Limit);
            Assert.Equal(100, vm.TaskListLoadedCount);
            Assert.Equal("Loaded 100 of 301", vm.TaskListPaginationText);
            Assert.DoesNotContain(vm.TaskListRows, row => row.TaskId == newTask.Id);

            // A task from a later page is edited: still not loaded, still no insertion.
            var outside = allTasks[150];
            detailsById[outside.Id] = DetailsFor(outside with { Title = "Edited outside window", UpdatedAt = created.AddHours(2) });
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, outside.Id, null)));
            await WaitUntilAsync(() => probeCalls == 2);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(100, vm.TaskListLoadedCount);
            Assert.Equal(301, vm.TaskListTotalCount);
            Assert.DoesNotContain(vm.TaskListRows, row => row.TaskId == outside.Id);

            // A task from a later page is deleted: total drops to 300; the loaded prefix stays.
            var deletedOutside = allTasks[250];
            detailsById.Remove(deletedOutside.Id);
            serverTotal = 300;
            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, deletedOutside.Id, null)));
            await WaitUntilAsync(() => vm.TaskListTotalCount == 300);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(3, probeCalls);
            Assert.Equal(100, vm.TaskListLoadedCount);
            Assert.Equal("Loaded 100 of 300", vm.TaskListPaginationText);
            Assert.Equal(100, vm.TaskListRows.Count(row => row.IsTask));
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_project_event_refreshes_project_metadata_without_the_task_list()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var boardId = Guid.NewGuid();
        var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        var allTasks = Enumerable.Range(0, 300)
            .Select(index => new TaskerTaskSummary(Guid.NewGuid(), $"Alpha {index:D3}", statusId, typeId, [], updated))
            .ToArray();
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            [],
            allTasks.Take(100).ToArray(),
            TotalCount: 300);
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(
                projectId, "Tasker", "v1", new TaskerProjectStats(300, 1, 1, 1, 1, 0, 0),
                [new TaskerBoardSummary(boardId, "Old board")]),
            null,
            taskList);
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var pageState = 100;
        var refreshCalls = 0;
        var metadataCalls = 0;
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            pageState = 100;
            return Task.FromResult(snapshot with
            {
                TaskList = taskList with { Tasks = allTasks.Take(pageState).ToArray() },
            });
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
            OnLoadMoreTasks = (_, _, _) =>
            {
                pageState = Math.Min(300, pageState + 100);
                return Task.FromResult<TaskerTaskListData?>(
                    taskList with { Tasks = allTasks.Take(pageState).ToArray() });
            },
            ProjectMetadata = (_, _, _) =>
            {
                metadataCalls++;
                var details = new TaskerProjectDetails(
                    projectId, "Renamed project", "v2", new TaskerProjectStats(300, 1, 1, 1, 1, 0, 0),
                    [new TaskerBoardSummary(boardId, "Renamed board")]);
                return Task.FromResult<TaskerProjectMetadata?>(
                    new TaskerProjectMetadata([new TaskerProjectSummary(projectId, "Renamed project", "v2")], details));
            },
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            taskSearchDebounce: TimeSpan.Zero,
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            await vm.LoadMoreTasksCommand.ExecuteAsync(null);
            await vm.LoadMoreTasksCommand.ExecuteAsync(null);
            vm.TaskListSearchQuery = "Alpha 299";
            vm.SetTaskListSortCommand.Execute(
                vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            Assert.Equal(300, vm.TaskListLoadedCount);

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("project", projectId, projectId, null)));
            await WaitUntilAsync(() => vm.ProjectName == "Renamed project");

            // Project/board metadata only: two pointwise requests, the task list and its pages
            // were not reloaded; loaded count, search, sort and grouping are kept.
            Assert.Equal(1, refreshCalls);
            Assert.Equal(2, source.LoadMoreCalls);
            Assert.Equal(1, metadataCalls);
            Assert.Equal(1, source.ProjectMetadataCalls);
            Assert.Equal(0, source.TaskDetailCalls);
            Assert.Equal(300, vm.TaskListLoadedCount);
            Assert.Equal("Found 1", vm.TaskListFoundText);
            Assert.Equal("Alpha 299", Assert.Single(vm.TaskListRows, row => row.IsTask).Title);
            Assert.Equal("Sort: Title ↑", vm.TaskListSortLabel);
            Assert.Equal("Renamed board", Assert.Single(vm.Boards).Name);
            Assert.Equal("Renamed project", Assert.Single(vm.Projects).Name);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_user_event_is_list_neutral()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Task"));
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("user", null, Guid.NewGuid(), null)));
            await Task.Delay(160);

            // A user file does not change the task list: zero requests, rows stay intact.
            Assert.Equal(1, refreshCalls);
            Assert.Equal(0, source.TaskDetailCalls);
            Assert.Equal(0, source.ProjectMetadataCalls);
            Assert.Equal(1, vm.TaskListLoadedCount);
            Assert.Equal("Task", Assert.Single(vm.TaskListRows, row => row.IsTask).Title);
            Assert.False(vm.HasStaleTaskList);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_task_event_without_id_reloads_only_the_loaded_window_in_200_chunks()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var created = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        var allTasks = Enumerable.Range(0, 300)
            .Select(index => new TaskerTaskSummary(
                Guid.NewGuid(), $"Task {index:D3}", statusId, typeId, [], created.AddMinutes(index),
                CreatedAt: created.AddMinutes(index)))
            .ToArray();
        var freshTasks = allTasks
            .Select((task, index) => index == 0 ? task with { Title = "Task 000 LIVE" } : task)
            .ToArray();
        var statuses = new[] { new TaskerStatusSummary(statusId, "Todo", "#2684FF", "") };
        var statusSets = new[] { new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId]) };
        var snapshot = new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(300, 0, 1, 1, 1, 0, 0), []),
            null,
            new TaskerTaskListData(statuses, statusSets, [], allTasks.Take(250).ToArray(), TotalCount: 300));
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var refreshCalls = 0;
        var workspace = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var querySource = new TaskListQueryTestSource
        {
            Vocabulary = new TaskerTaskVocabulary([], [], []),
            OnFirstPage = (_, _, _, limit, _) => Task.FromResult<TaskerTaskListData?>(new TaskerTaskListData(
                statuses, statusSets, [], freshTasks.Take(Math.Min(200, limit)).ToArray(), 300)),
            OnPage = (_, _, _, offset, limit, _) => Task.FromResult<TaskerTaskListPage?>(
                new TaskerTaskListPage(freshTasks.Skip(offset).Take(limit).ToArray(), 300, offset, limit)),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: workspace,
            taskDetailSource: querySource,
            pollInterval: TimeSpan.FromHours(1),
            taskSearchDebounce: TimeSpan.Zero,
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => workspace.WatchCalls == 1);
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            Assert.Equal(250, vm.TaskListLoadedCount);
            Assert.Equal(300, vm.TaskListTotalCount);
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, null, null)));
            await WaitUntilAsync(() =>
                querySource.FirstPageRequests.Count == 1 &&
                vm.TaskListRows.Any(row => row.Title == "Task 000 LIVE"));

            // 250 loaded tasks: one first-page request (limit 200) + one page request (offset
            // 200, limit 50) reload the whole window — no snapshot refresh, no 100-row pages.
            Assert.Equal(1, refreshCalls);
            Assert.Single(querySource.FirstPageRequests);
            Assert.Equal(200, querySource.FirstPageRequests[0].Limit);
            var pageRequest = Assert.Single(querySource.PageRequests);
            Assert.Equal(200, pageRequest.Offset);
            Assert.Equal(50, pageRequest.Limit);
            Assert.Empty(querySource.TaskDetailIds);
            Assert.Equal(250, vm.TaskListLoadedCount);
            Assert.Equal(300, vm.TaskListTotalCount);
            Assert.Equal(250, vm.TaskListRows.Count(row => row.IsTask));
            Assert.Equal("Task 000 LIVE", vm.TaskListRows.Single(row => row.TaskId == allTasks[0].Id).Title);
            Assert.False(vm.HasStaleTaskList);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("enum")]
    [InlineData("linkType")]
    [InlineData("field")]
    public async Task Live_enum_linktype_field_events_refresh_only_the_vocabulary(string entity)
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(Guid.NewGuid(), statusId, "Task"));
        var vocabularyCalls = 0;
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var source = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(
                Interlocked.Increment(ref vocabularyCalls) == 1
                    ? new TaskerTaskVocabulary([new TaskerTaskTypeSummary(typeId, "Bug", Guid.NewGuid(), [])], [], [])
                    : new TaskerTaskVocabulary([new TaskerTaskTypeSummary(typeId, "Issue", Guid.NewGuid(), [])], [], [])),
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            await WaitUntilAsync(() => vm.TaskListTypeFilterOptions.Any(option => option.Name == "Bug"));
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange(entity, projectId, null, null)));
            await WaitUntilAsync(() => vm.TaskListTypeFilterOptions.Any(option => option.Name == "Issue"));

            Assert.DoesNotContain(vm.TaskListTypeFilterOptions, option => option.Name == "Bug");
            Assert.Equal(1, refreshCalls);
            Assert.Equal(2, source.VocabularyCalls);
            Assert.Equal(0, source.ProjectMetadataCalls);
            Assert.Equal(1, vm.TaskListLoadedCount);
            Assert.Equal("Task", Assert.Single(vm.TaskListRows, row => row.IsTask).Title);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Live_statusSet_event_refreshes_only_list_metadata_without_page_reloads()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var statusSetId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId, "Task"));
        var refreshCalls = 0;
        var channel = Channel.CreateUnbounded<TaskerLiveEvent>();
        var workspace = new DelegateWorkspaceSource((_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(snapshot);
        })
        {
            LiveEvents = (_, cancellationToken) => ReadLiveEventsAsync(channel.Reader, cancellationToken),
        };
        var metadataCalls = 0;
        var querySource = new TaskListQueryTestSource
        {
            Vocabulary = new TaskerTaskVocabulary([], [], []),
            OnFirstPage = (_, _, _, _, _) =>
            {
                metadataCalls++;
                return Task.FromResult<TaskerTaskListData?>(new TaskerTaskListData(
                    [new TaskerStatusSummary(statusId, "Done", "#36B37E", "done")],
                    [new TaskerStatusSetSummary(statusSetId, "Updated set", [statusId])],
                    [],
                    [TaskSummary(taskId, statusId, "Task")],
                    1));
            },
        };
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: workspace,
            taskDetailSource: querySource,
            pollInterval: TimeSpan.FromHours(1),
            taskSearchDebounce: TimeSpan.Zero,
            liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => workspace.WatchCalls == 1);
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            Assert.Contains(vm.TaskListStatusFilterOptions, option => option.Name == "Todo");
            channel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);

            channel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("statusSet", projectId, statusSetId, null)));
            await WaitUntilAsync(() => vm.TaskListStatusFilterOptions.Any(option => option.Name == "Done"));

            Assert.Equal(1, metadataCalls);
            Assert.Equal(1, querySource.FirstPageRequests[^1].Limit);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(0, workspace.LoadMoreCalls);
            Assert.Equal(1, vm.TaskListLoadedCount);
            Assert.Equal("#36B37E", vm.TaskListRows.Single(row => row.TaskId == taskId).StatusColorHex);
        }
        finally
        {
            channel.Writer.TryComplete();
            await vm.DisposeAsync();
        }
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

    private static async IAsyncEnumerable<TaskerLiveEvent> ReadLiveEventsAsync(
        ChannelReader<TaskerLiveEvent> reader,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var liveEvent in reader.ReadAllAsync(cancellationToken))
        {
            yield return liveEvent;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMilliseconds = 3000)
    {
        var started = Environment.TickCount64;
        while (!condition())
        {
            if (Environment.TickCount64 - started > timeoutMilliseconds)
            {
                throw new TimeoutException("Condition was not met in time");
            }

            await Task.Delay(10);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static TaskerTaskDetails SimpleTaskDetails(
        Guid taskId,
        Guid projectId,
        Guid statusId,
        string title)
    {
        return new TaskerTaskDetails(
            taskId,
            projectId,
            title,
            "Description",
            Guid.NewGuid(),
            statusId,
            [],
            new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
            "v1",
            [],
            []);
    }

    [Fact]
    public async Task Task_list_multi_key_sort_cycles_field_values_pills_and_persists()
    {
        var projectId = Guid.NewGuid();
        var todoStatus = Guid.NewGuid();
        var doneStatus = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var estimateId = Guid.NewGuid();
        var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        TaskerTaskSummary Row(Guid id, string title, string? estimate, Guid statusId) => new(
            id,
            title,
            statusId,
            typeId,
            [],
            updated,
            Fields: estimate is null ? null : [new TaskerTaskFieldSummary(estimateId, [estimate])],
            CreatedAt: updated);
        var alpha = Row(Guid.NewGuid(), "Alpha", "3", todoStatus);
        var bravo = Row(Guid.NewGuid(), "Bravo", "10", todoStatus);
        var charlie = Row(Guid.NewGuid(), "Charlie", "2", doneStatus);
        var delta = Row(Guid.NewGuid(), "Delta", null, todoStatus);
        var echo = Row(Guid.NewGuid(), "Echo", "3", doneStatus);
        var snapshot = SnapshotWithStatuses(
            projectId,
            [
                new TaskerStatusSummary(todoStatus, "Todo", "#2684FF", ""),
                new TaskerStatusSummary(doneStatus, "Done", "#36B37E", ""),
            ],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todoStatus, doneStatus])],
            alpha,
            bravo,
            charlie,
            delta,
            echo);
        var vocabulary = new TaskerTaskVocabulary(
            [new TaskerTaskTypeSummary(typeId, "Task", snapshot.TaskList!.StatusSets[0].Id, [])],
            [new TaskerFieldDefinition(estimateId, "Estimate", "int", false, null)],
            []);
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
        };
        var store = NewStore();
        MainWindowViewModel Create(DesktopSettings settings) => new(
            settings,
            store,
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            taskSearchDebounce: TimeSpan.Zero);
        var vm = Create(new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks });
        await vm.RefreshNowAsync();
        vm.SetTaskListGroupingCommand.Execute(
            vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
        string[] Titles() => vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title).ToArray();
        var initial = Titles();

        Assert.Equal(
            ["status", "type", "title", "created", "updated", "series", "Estimate"],
            vm.TaskListSortFieldOptions.Select(option => option.Key));

        vm.ToggleTaskListSortKeyCommand.Execute("Estimate");
        Assert.Equal(["Charlie", "Alpha", "Echo", "Bravo", "Delta"], Titles());
        Assert.Equal(["↑ Estimate"], vm.TaskListSortPills.Select(pill => pill.Label));
        Assert.Equal("Sort: Estimate ↑", vm.TaskListSortLabel);
        Assert.Equal("↑ Estimate", vm.TaskListActiveSortLabel);
        Assert.True(vm.HasActiveTaskListSort);
        Assert.True(vm.ShowTaskListSortPill);
        var activeEstimate = vm.TaskListSortFieldOptions.Single(option => option.Key == "Estimate");
        Assert.True(activeEstimate.IsActive);
        Assert.False(activeEstimate.Descending);
        Assert.False(activeEstimate.IsRankVisible);
        Assert.Equal("↑", activeEstimate.Arrow);

        vm.ToggleTaskListSortKeyCommand.Execute("title");
        Assert.Equal(["Charlie", "Alpha", "Echo", "Bravo", "Delta"], Titles());
        Assert.Equal(["↑ Estimate", "↑ Title"], vm.TaskListSortPills.Select(pill => pill.Label));
        Assert.Equal("1", vm.TaskListSortFieldOptions.Single(option => option.Key == "Estimate").RankText);
        Assert.Equal("2", vm.TaskListSortFieldOptions.Single(option => option.Key == "title").RankText);

        vm.ToggleTaskListSortKeyCommand.Execute("title");
        Assert.Equal(["Charlie", "Echo", "Alpha", "Bravo", "Delta"], Titles());
        Assert.Equal(["↑ Estimate", "↓ Title"], vm.TaskListSortPills.Select(pill => pill.Label));

        vm.ToggleTaskListSortKeyCommand.Execute("Estimate");
        Assert.Equal(["Bravo", "Echo", "Alpha", "Charlie", "Delta"], Titles());
        Assert.Equal(["↓ Estimate", "↓ Title"], vm.TaskListSortPills.Select(pill => pill.Label));
        var titleOption = vm.TaskListSortFieldOptions.Single(option => option.Key == "title");
        Assert.True(titleOption.IsActive);
        Assert.True(titleOption.Descending);
        Assert.Equal("↓", titleOption.Arrow);
        Assert.Equal("2", titleOption.RankText);

        var saved = store.Load().TaskListStates![projectId.ToString("D")];
        Assert.Equal(
            [new TaskListSortKey("Estimate", true), new TaskListSortKey("title", true)],
            saved.SortKeys);
        Assert.True(saved.SortDescending);

        var restarted = Create(store.Load());
        await restarted.RefreshNowAsync();
        Assert.Equal(["↓ Estimate", "↓ Title"], restarted.TaskListSortPills.Select(pill => pill.Label));
        Assert.Equal(
            ["Bravo", "Echo", "Alpha", "Charlie", "Delta"],
            restarted.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));

        // A third click on a key removes it (↑ → ↓ → removed), like macOS TaskSort.cycled.
        vm.ToggleTaskListSortKeyCommand.Execute("Estimate");
        Assert.Equal(["↓ Title"], vm.TaskListSortPills.Select(pill => pill.Label));
        Assert.Equal(["Echo", "Delta", "Charlie", "Bravo", "Alpha"], Titles());
        vm.ToggleTaskListSortKeyDirectionCommand.Execute("title");
        Assert.Equal(["↑ Title"], vm.TaskListSortPills.Select(pill => pill.Label));
        Assert.Equal(["Alpha", "Bravo", "Charlie", "Delta", "Echo"], Titles());
        vm.RemoveTaskListSortKeyCommand.Execute("title");
        Assert.Equal(initial, Titles());
        Assert.Empty(vm.TaskListSortPills);
        Assert.False(vm.HasActiveTaskListSort);
        Assert.Equal("Sort: Default", vm.TaskListSortLabel);
    }

    [Fact]
    public async Task Task_list_sort_migrates_legacy_single_key_state_to_sort_keys()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(Guid.NewGuid(), statusId, "Task"));
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot));
        var store = NewStore();
        var legacy = new TaskListState
        {
            GroupMode = TaskListGroupMode.None,
            SortMode = TaskListSortMode.Title,
            SortDescending = true,
        };
        Assert.True(store.TrySave(new DesktopSettings
        {
            TaskListStates = new Dictionary<string, TaskListState>
            {
                [projectId.ToString("D")] = legacy,
            },
        }));
        var vm = new MainWindowViewModel(
            store.Load(),
            store,
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            taskSearchDebounce: TimeSpan.Zero);
        await vm.RefreshNowAsync();

        Assert.Empty(legacy.SortKeys);
        Assert.Equal(["↓ Title"], vm.TaskListSortPills.Select(pill => pill.Label));
        Assert.Equal("Sort: Title ↓", vm.TaskListSortLabel);
        Assert.True(vm.HasActiveTaskListSort);

        vm.ToggleTaskListSortKeyDirectionCommand.Execute("Title");
        var saved = store.Load().TaskListStates![projectId.ToString("D")];
        Assert.Equal([new TaskListSortKey("title", false)], saved.SortKeys);
        Assert.Equal(TaskListSortMode.Title, saved.SortMode);
        Assert.False(saved.SortDescending);
        Assert.Equal(["↑ Title"], vm.TaskListSortPills.Select(pill => pill.Label));
    }

    private MainWindowViewModel CreateTaskViewModel(DelegateWorkspaceSource source)
    {
        return new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            taskSearchDebounce: TimeSpan.Zero);
    }

    private static TaskerTaskSummary TaskSummary(Guid taskId, Guid statusId, string title = "Task")
    {
        return new TaskerTaskSummary(
            taskId,
            title,
            statusId,
            Guid.NewGuid(),
            [],
            new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero));
    }

    private static TaskerWorkspaceSnapshot SnapshotFor(Guid projectId, params TaskerTaskSummary[] tasks)
    {
        var statusId = tasks.Length > 0 ? tasks[0].StatusId : Guid.NewGuid();
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
            [],
            tasks);
        return new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(
                projectId,
                "Tasker",
                "v1",
                new TaskerProjectStats(tasks.Length, 0, 1, 1, 1, 0, 6),
                []),
            null,
            taskList);
    }

    private static TaskerWorkspaceSnapshot SnapshotWithStatuses(
        Guid projectId,
        IReadOnlyList<TaskerStatusSummary> statuses,
        IReadOnlyList<TaskerStatusSetSummary> statusSets,
        params TaskerTaskSummary[] tasks)
    {
        var taskList = new TaskerTaskListData(statuses, statusSets, [], tasks);
        return new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            "0.1.0",
            "e3d50752",
            "TaskerNew",
            @"D:\work\TaskerNew",
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            new TaskerProjectDetails(
                projectId,
                "Tasker",
                "v1",
                new TaskerProjectStats(tasks.Length, 0, statuses.Count, statusSets.Count, 1, 0, 6),
                []),
            null,
            taskList);
    }

    private static TaskerTaskDetails ApplyFieldChanges(
        TaskerTaskDetails details,
        TaskerTaskFieldChanges changes,
        TaskerTaskVocabulary vocabulary)
    {
        var views = details.FieldViews.ToList();
        string[] Texts(string type, Guid? enumId, IReadOnlyList<string> values)
        {
            if (type == "enum" &&
                enumId is Guid id &&
                vocabulary.Enums.FirstOrDefault(item => item.Id == id) is { } enumeration)
            {
                return values.Select(value =>
                    enumeration.Values.FirstOrDefault(entry => entry.Id.ToString("D") == value)?.Name ?? value).ToArray();
            }

            return values.ToArray();
        }

        if (changes.Values is not null)
        {
            foreach (var change in changes.Values)
            {
                var index = views.FindIndex(field => field.FieldId == change.FieldId);
                if (index < 0)
                {
                    continue;
                }

                var field = views[index];
                views[index] = field with
                {
                    Values = change.Values.ToArray(),
                    Texts = Texts(field.Type, field.EnumId, change.Values),
                };
            }
        }

        if (changes.AddFields is not null)
        {
            foreach (var id in changes.AddFields)
            {
                if (views.Any(field => field.FieldId == id))
                {
                    continue;
                }

                var definition = vocabulary.Fields.FirstOrDefault(field => field.Id == id);
                if (definition is not null)
                {
                    views.Add(new TaskerTaskFieldView(
                        id,
                        definition.Name,
                        definition.Type,
                        definition.Multiple,
                        false,
                        "extra",
                        [],
                        [],
                        definition.EnumId));
                }
            }
        }

        if (changes.RemoveFields is not null)
        {
            views.RemoveAll(field => changes.RemoveFields.Contains(field.FieldId));
        }

        if (changes.NewOwnFields is not null)
        {
            foreach (var own in changes.NewOwnFields)
            {
                var values = own.Values?.ToArray() ?? [];
                views.Add(new TaskerTaskFieldView(
                    Guid.NewGuid(),
                    own.Name,
                    own.Type,
                    own.Multiple,
                    own.Required,
                    "own",
                    values,
                    Texts(own.Type, own.EnumId, values),
                    own.EnumId));
            }
        }

        var version = int.TryParse(details.Version.TrimStart('v'), out var parsed) ? parsed + 1 : 1;
        return details with
        {
            Version = "v" + version,
            FieldViews = views.ToArray(),
        };
    }

    private static TaskerTaskComment Comment(
        Guid taskId,
        Guid id,
        Guid? parentId = null,
        int depth = 0,
        string body = "Comment",
        string author = "Alice",
        string kind = "human",
        bool mine = false,
        string version = "c1",
        DateTimeOffset? createdAt = null,
        DateTimeOffset? editedAt = null,
        bool deleted = false)
    {
        return new TaskerTaskComment(
            id,
            taskId,
            parentId,
            depth,
            deleted ? null : new TaskerCommentAuthor(Guid.NewGuid(), author, kind),
            deleted ? string.Empty : body,
            createdAt ?? new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero),
            deleted ? null : editedAt,
            deleted,
            mine && !deleted,
            version);
    }

    private sealed class PollingOnlyWorkspaceSource : ITaskerWorkspaceSource
    {
        private readonly TaskerWorkspaceSnapshot _snapshot;

        public PollingOnlyWorkspaceSource(TaskerWorkspaceSnapshot snapshot)
        {
            _snapshot = snapshot;
        }

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_snapshot);
        }
    }

    private sealed class DelegateWorkspaceSource :
        ITaskerWorkspaceSource,
        ITaskerTaskDetailSource,
        ITaskerLiveSource,
        ITaskerTaskListPager,
        ITaskerProjectMetadataSource,
        IAsyncDisposable
    {
        private readonly Func<string?, Guid?, Task<TaskerWorkspaceSnapshot>> _refresh;

        public DelegateWorkspaceSource(Func<string?, Guid?, Task<TaskerWorkspaceSnapshot>> refresh)
        {
            _refresh = refresh;
        }

        public List<(string? WorkspacePath, Guid? PreferredProjectId)> Calls { get; } = [];

        public Func<string, Guid, Guid, CancellationToken, Task<TaskerTaskDetails?>>? TaskDetails { get; set; }

        public Func<Guid, Guid, string, TaskerTaskDetails>? OnUpdateStatus { get; set; }

        public Func<Guid, string, string, string, TaskerTaskDetails>? OnUpdateContent { get; set; }

        public Func<string, Guid, string, TaskerTaskSummary?>? OnResolveReference { get; set; }

        public Func<string, Guid, Guid, CancellationToken, Task<IReadOnlyList<TaskerTaskComment>?>>? TaskCommentsAsync { get; set; }

        public Func<string, Guid, Guid, string, Guid?, CancellationToken, Task<TaskerTaskComment>>? OnAddComment { get; set; }

        public Func<string, Guid, Guid, Guid, string, string, CancellationToken, Task<TaskerTaskComment>>? OnUpdateComment { get; set; }

        public Func<string, Guid, Guid, Guid, string, CancellationToken, Task>? OnDeleteComment { get; set; }

        public Func<string, Guid, CancellationToken, Task<TaskerTaskVocabulary?>>? TaskVocabularyAsync { get; set; }

        public Func<Guid, IReadOnlyList<TaskerTaskFieldChange>, string, TaskerTaskDetails>? OnUpdateFields { get; set; }

        public Func<Guid, TaskerTaskFieldChanges, string, TaskerTaskDetails>? OnUpdateFieldChanges { get; set; }

        public Func<Guid, Guid, Guid?, string, TaskerTaskDetails>? OnUpdateType { get; set; }

        public Func<Guid, string, Task>? OnDeleteTask { get; set; }

        public Func<string, Guid, TaskerCreateTaskRequest, CancellationToken, Task<TaskerTaskDetails>>? OnCreateTask { get; set; }

        public Func<string, CancellationToken, IAsyncEnumerable<TaskerLiveEvent>>? LiveEvents { get; set; }

        public Func<string, Guid, CancellationToken, Task<TaskerProjectMetadata?>>? ProjectMetadata { get; set; }

        public int ProjectMetadataCalls { get; private set; }

        public Task<TaskerProjectMetadata?> GetProjectMetadataAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            ProjectMetadataCalls++;
            return ProjectMetadata?.Invoke(workspaceKey, projectId, cancellationToken) ??
                Task.FromResult<TaskerProjectMetadata?>(null);
        }

        public Func<string, Guid, CancellationToken, Task<TaskerTaskListData?>>? OnLoadMoreTasks { get; set; }

        public int WatchCalls { get; private set; }

        public int LoadMoreCalls { get; private set; }

        public List<TaskerCreateTaskRequest> CreateTaskRequests { get; } = [];

        public int CreateTaskCalls { get; private set; }

        public List<(Guid TaskId, Guid StatusId, string Version)> StatusUpdates { get; } = [];

        public List<(Guid TaskId, string Title, string Description, string Version)> ContentUpdates { get; } = [];

        public List<(Guid ProjectId, string Reference)> ReferenceResolutions { get; } = [];

        public List<(Guid TaskId, string Body, Guid? ParentId)> CommentAdds { get; } = [];

        public List<(Guid TaskId, Guid CommentId, string Body, string Version)> CommentUpdates { get; } = [];

        public List<(Guid TaskId, Guid CommentId, string Version)> CommentDeletes { get; } = [];

        public List<(Guid TaskId, IReadOnlyList<TaskerTaskFieldChange> Changes, string Version)> FieldUpdates { get; } = [];

        public List<(Guid TaskId, TaskerTaskFieldChanges Changes, string Version)> FieldChangesUpdates { get; } = [];

        public List<(Guid TaskId, Guid TypeId, Guid? StatusId, string Version)> TypeUpdates { get; } = [];

        public List<(Guid TaskId, string Version)> TaskDeletes { get; } = [];

        public int CommentLoadCalls { get; private set; }

        public int VocabularyCalls { get; private set; }

        public List<Guid> TaskDetailIds { get; } = [];

        public int TaskDetailCalls { get; private set; }

        public bool Disposed { get; private set; }

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((preferredWorkspacePath, preferredProjectId));
            return _refresh(preferredWorkspacePath, preferredProjectId);
        }

        public Task<TaskerTaskDetails?> GetTaskAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            CancellationToken cancellationToken = default)
        {
            TaskDetailCalls++;
            TaskDetailIds.Add(taskId);
            return TaskDetails?.Invoke(workspaceKey, projectId, taskId, cancellationToken) ??
                Task.FromResult<TaskerTaskDetails?>(null);
        }

        public Task<TaskerTaskDetails> CreateTaskAsync(
            string workspaceKey,
            Guid projectId,
            TaskerCreateTaskRequest request,
            CancellationToken cancellationToken = default)
        {
            CreateTaskCalls++;
            CreateTaskRequests.Add(request);
            var handler = OnCreateTask ?? throw new TaskerApiException("No create task handler");
            return handler(workspaceKey, projectId, request, cancellationToken);
        }

        public Task<TaskerTaskDetails> UpdateTaskStatusAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid statusId,
            string version,
            CancellationToken cancellationToken = default)
        {
            StatusUpdates.Add((taskId, statusId, version));
            var handler = OnUpdateStatus ?? throw new TaskerApiException("No update handler");
            return Task.FromResult(handler(taskId, statusId, version));
        }

        public Task<TaskerTaskDetails> UpdateTaskContentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            string title,
            string description,
            string version,
            CancellationToken cancellationToken = default)
        {
            ContentUpdates.Add((taskId, title, description, version));
            var handler = OnUpdateContent ?? throw new TaskerApiException("No content update handler");
            return Task.FromResult(handler(taskId, title, description, version));
        }

        public Task<TaskerTaskSummary?> ResolveTaskReferenceAsync(
            string workspaceKey,
            Guid projectId,
            string reference,
            CancellationToken cancellationToken = default)
        {
            ReferenceResolutions.Add((projectId, reference));
            return Task.FromResult(OnResolveReference?.Invoke(workspaceKey, projectId, reference));
        }

        public Task<IReadOnlyList<TaskerTaskComment>?> GetTaskCommentsAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            CancellationToken cancellationToken = default)
        {
            CommentLoadCalls++;
            if (TaskCommentsAsync is not null)
            {
                return TaskCommentsAsync(workspaceKey, projectId, taskId, cancellationToken);
            }

            return Task.FromResult<IReadOnlyList<TaskerTaskComment>?>([]);
        }

        public Task<TaskerTaskComment> AddTaskCommentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            string body,
            Guid? parentId = null,
            CancellationToken cancellationToken = default)
        {
            CommentAdds.Add((taskId, body, parentId));
            var handler = OnAddComment ?? throw new TaskerApiException("No add comment handler");
            return handler(workspaceKey, projectId, taskId, body, parentId, cancellationToken);
        }

        public Task<TaskerTaskComment> UpdateTaskCommentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid commentId,
            string body,
            string version,
            CancellationToken cancellationToken = default)
        {
            CommentUpdates.Add((taskId, commentId, body, version));
            var handler = OnUpdateComment ?? throw new TaskerApiException("No update comment handler");
            return handler(workspaceKey, projectId, taskId, commentId, body, version, cancellationToken);
        }

        public Task DeleteTaskCommentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid commentId,
            string version,
            CancellationToken cancellationToken = default)
        {
            CommentDeletes.Add((taskId, commentId, version));
            var handler = OnDeleteComment ?? throw new TaskerApiException("No delete comment handler");
            return handler(workspaceKey, projectId, taskId, commentId, version, cancellationToken);
        }

        public Task<TaskerTaskVocabulary?> GetTaskVocabularyAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            VocabularyCalls++;
            return TaskVocabularyAsync?.Invoke(workspaceKey, projectId, cancellationToken) ??
                Task.FromResult<TaskerTaskVocabulary?>(null);
        }

        public Task<TaskerTaskDetails> UpdateTaskFieldsAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            IReadOnlyList<TaskerTaskFieldChange> changes,
            string version,
            CancellationToken cancellationToken = default)
        {
            FieldUpdates.Add((taskId, changes, version));
            var handler = OnUpdateFields ?? throw new TaskerApiException("No field update handler");
            return Task.FromResult(handler(taskId, changes, version));
        }

        public Task<TaskerTaskDetails> UpdateTaskFieldChangesAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            TaskerTaskFieldChanges changes,
            string version,
            CancellationToken cancellationToken = default)
        {
            FieldChangesUpdates.Add((taskId, changes, version));
            var handler = OnUpdateFieldChanges ?? throw new TaskerApiException("No field changes handler");
            return Task.FromResult(handler(taskId, changes, version));
        }

        public Task<TaskerTaskDetails> UpdateTaskTypeAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid typeId,
            Guid? statusId,
            string version,
            CancellationToken cancellationToken = default)
        {
            TypeUpdates.Add((taskId, typeId, statusId, version));
            var handler = OnUpdateType ?? throw new TaskerApiException("No type update handler");
            return Task.FromResult(handler(taskId, typeId, statusId, version));
        }

        public Task DeleteTaskAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            string version,
            CancellationToken cancellationToken = default)
        {
            TaskDeletes.Add((taskId, version));
            var handler = OnDeleteTask ?? throw new TaskerApiException("No task delete handler");
            return handler(taskId, version);
        }

        public IAsyncEnumerable<TaskerLiveEvent> WatchAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            WatchCalls++;
            return LiveEvents?.Invoke(workspaceKey, cancellationToken) ?? EmptyLiveEvents();
        }

        public Task<TaskerTaskListData?> LoadMoreTasksAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            LoadMoreCalls++;
            return OnLoadMoreTasks?.Invoke(workspaceKey, projectId, cancellationToken) ??
                Task.FromResult<TaskerTaskListData?>(null);
        }

        private static async IAsyncEnumerable<TaskerLiveEvent> EmptyLiveEvents()
        {
            await Task.CompletedTask;
            yield break;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
