using System.Globalization;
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

        await vm.SaveCommentEditCommand.ExecuteAsync(null);

        Assert.Equal(1, attempts);
        Assert.True(vm.HasTaskCardActionMessage);
        Assert.Equal("Someone else already changed “Comment”. Reload and try again.", vm.TaskCardActionMessage);
        Assert.True(vm.IsEditingComment);
        Assert.Equal("My edit", vm.CommentEditDraft);
        Assert.Equal("Me", vm.CommentEditAuthor);
        Assert.False(vm.IsCommentMutationInProgress);
        Assert.False(vm.AreTaskCommentsLoading);
        Assert.Equal("Server body", vm.TaskComments.Single().Body);
        Assert.Single(vm.TaskComments);

        await vm.SaveCommentEditCommand.ExecuteAsync(null);

        Assert.Equal(2, attempts);
        Assert.Equal((taskId, commentId, "My edit", "c2"), source.CommentUpdates[1]);
        Assert.False(vm.IsEditingComment);
        Assert.Equal(string.Empty, vm.CommentEditDraft);
        Assert.False(vm.HasTaskCardActionMessage);
        Assert.Equal("My edit", vm.TaskComments.Single().Body);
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

    private MainWindowViewModel CreateTaskViewModel(DelegateWorkspaceSource source)
    {
        return new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source);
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

    private sealed class DelegateWorkspaceSource : ITaskerWorkspaceSource, ITaskerTaskDetailSource, IAsyncDisposable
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

        public List<(Guid TaskId, Guid StatusId, string Version)> StatusUpdates { get; } = [];

        public List<(Guid TaskId, string Title, string Description, string Version)> ContentUpdates { get; } = [];

        public List<(Guid ProjectId, string Reference)> ReferenceResolutions { get; } = [];

        public List<(Guid TaskId, string Body, Guid? ParentId)> CommentAdds { get; } = [];

        public List<(Guid TaskId, Guid CommentId, string Body, string Version)> CommentUpdates { get; } = [];

        public List<(Guid TaskId, Guid CommentId, string Version)> CommentDeletes { get; } = [];

        public int CommentLoadCalls { get; private set; }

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

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
