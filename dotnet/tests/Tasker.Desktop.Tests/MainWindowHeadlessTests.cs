using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using System.Windows.Input;
using Tasker.Desktop.Controls;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop.Tests;

public sealed partial class MainWindowHeadlessTests
{
    private static string? TextOf(TextBlock text)
    {
        if (text.Text is not null)
        {
            return text.Text;
        }

        return text.Inlines is null
            ? null
            : string.Concat(text.Inlines.OfType<Run>().Select(run => run.Text));
    }

    [AvaloniaFact]
    public void Main_window_renders_macOS_shell_tokens_and_follows_view_model()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.Ru },
                store,
                workspaceName: "TaskerNew",
                systemCulture: "ru-RU");
            ThemeManager.Apply(vm.SelectedTheme);

            var window = new MainWindow { DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(960, window.Width);
            Assert.Equal(640, window.Height);
            Assert.Equal(640, window.MinWidth);
            Assert.Equal(420, window.MinHeight);

            var tabBar = window.FindControl<Border>("TabBarHost")!;
            var sidebar = window.FindControl<Border>("SidebarHost")!;
            var topBar = window.FindControl<Border>("TopBarHost")!;
            var workspaceTab = window.FindControl<Border>("WorkspaceTab")!;
            var contentMessage = window.FindControl<TextBlock>("ContentMessage")!;

            Assert.Equal(34, tabBar.Height);
            Assert.Equal(232, sidebar.Width);
            Assert.Equal(44, topBar.Height);
            Assert.True(workspaceTab.IsVisible);
            Assert.Equal("Нет открытой рабочей области", contentMessage.Text);
            Assert.Equal(Color.Parse("#0C0D10"), Assert.IsType<SolidColorBrush>(sidebar.Background).Color);
            Assert.Equal(Color.Parse("#0F1013"), Assert.IsType<SolidColorBrush>(window.Background).Color);

            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Tasker", texts);
            Assert.Contains("Задачи", texts);
            Assert.Contains("Все задачи", texts);
            Assert.Contains("Доски", texts);
            Assert.Contains("Настройки", texts);
            Assert.Contains("Админ-панель", texts);
            Assert.Contains("Нет проектов", texts);
            Assert.Contains("RU", texts);

            var tasksButton = window.FindControl<Button>("TasksButton")!;
            var boardsButton = window.FindControl<Button>("BoardsButton")!;
            var breadcrumb = window.FindControl<TextBlock>("BreadcrumbSection")!;
            Assert.Contains("selected", tasksButton.Classes);
            Assert.DoesNotContain("selected", boardsButton.Classes);
            Assert.Equal("Все задачи", breadcrumb.Text);

            vm.SelectSectionCommand.Execute(AppSection.Boards);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Доски", breadcrumb.Text);
            Assert.DoesNotContain("selected", tasksButton.Classes);
            Assert.Contains("selected", boardsButton.Classes);

            vm.SetThemeCommand.Execute(AppTheme.Light);
            ThemeManager.Apply(vm.SelectedTheme);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(Color.Parse("#F3F0EA"), Assert.IsType<SolidColorBrush>(sidebar.Background).Color);
            Assert.Equal(Color.Parse("#FAF8F4"), Assert.IsType<SolidColorBrush>(window.Background).Color);

            vm.SetLanguageCommand.Execute(AppLanguage.En);
            Dispatcher.UIThread.RunJobs();
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Tasks", texts);
            Assert.Contains("Boards", texts);
            Assert.Contains("No open workspace", texts);
            Assert.Equal("Boards", breadcrumb.Text);
            Assert.Equal("EN", window.FindControl<Button>("LanguageThemeButton")!.GetVisualDescendants().OfType<TextBlock>().First().Text);

            vm.ToggleSidebarCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(sidebar.IsVisible);
            Assert.True(window.FindControl<Button>("SidebarToggleButton")!.IsVisible);

            vm.CloseWorkspaceTabCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(workspaceTab.IsVisible);
            Assert.Equal("Tasker", window.Title);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Sidebar_shows_real_project_task_count_and_boards_from_source()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-live-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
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
                    new TaskerProjectStats(263, 2, 6, 1, 3, 1, 6),
                    [
                        new TaskerBoardSummary(Guid.NewGuid(), "Roadmap"),
                        new TaskerBoardSummary(Guid.NewGuid(), "Sprint"),
                    ]),
                null);
            var source = new FixedWorkspaceSource(snapshot);
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1));
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Tasker", texts);
            Assert.Contains("263", texts);
            Assert.Contains("Roadmap", texts);
            Assert.Contains("Sprint", texts);
            Assert.DoesNotContain("No projects", texts);
            Assert.DoesNotContain("No open workspace", texts);
            Assert.Equal("TaskerNew", window.Title);
            Assert.Contains("running", window.FindControl<Grid>("DaemonStatusRow")!.Classes);
            Assert.True(window.FindControl<ItemsControl>("BoardItems")!.IsVisible);
            Assert.Equal("263", window.FindControl<TextBlock>("TaskCountText")!.Text);
            Assert.Equal(projectId, store.Load().ProjectId);
            var projectMenu = Assert.IsType<MenuFlyout>(
                window.FindControl<Button>("ProjectSwitcherButton")!.Flyout);
            var projectItem = Assert.IsType<MenuItem>(Assert.Single(projectMenu.Items));
            Assert.Equal("Tasker", projectItem.Header);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_list_renders_status_groups_and_task_rows()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-task-list-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var todo = Guid.NewGuid();
            var review = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var taskList = new TaskerTaskListData(
                [
                    new TaskerStatusSummary(todo, "Todo", "#2684FF", ""),
                    new TaskerStatusSummary(review, "Review", "#E0A23B", "review"),
                ],
                [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todo, review])],
                [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                [
                    new TaskerTaskSummary(Guid.NewGuid(), "First task", todo, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 7)], new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero)),
                    new TaskerTaskSummary(Guid.NewGuid(), "Under review", review, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 8)], new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero)),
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
                new TaskerProjectDetails(
                    projectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(2, 0, 2, 1, 1, 1, 6),
                    []),
                null,
                taskList);
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: new FixedWorkspaceSource(snapshot),
                pollInterval: TimeSpan.FromHours(1));
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            var list = window.FindControl<ListBox>("TaskListBox")!;
            Assert.True(list.IsVisible);
            Assert.Equal(4, vm.TaskListRows.Count);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Todo", texts);
            Assert.Contains("Review", texts);
            Assert.Contains("TSK-7", texts);
            Assert.Contains("First task", texts);
            Assert.Contains("Under review", texts);
            var glyphs = window.GetVisualDescendants().OfType<StatusGlyphIcon>().ToArray();
            Assert.Contains(glyphs, glyph => glyph.Glyph?.NamedIcon == "dashed");
            Assert.Contains(glyphs, glyph => glyph.Glyph?.NamedIcon == "review");
            Assert.DoesNotContain("No tasks in this project yet", texts);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Selecting_task_row_opens_card_and_back_restores_the_list()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-task-card-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var todo = Guid.NewGuid();
            var done = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var taskList = new TaskerTaskListData(
                [
                    new TaskerStatusSummary(todo, "Todo", "#2684FF", ""),
                    new TaskerStatusSummary(done, "Done", "#36B37E", ""),
                ],
                [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todo, done])],
                [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                [new TaskerTaskSummary(taskId, "Card task", todo, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 265)], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero))]);
            var details = new TaskerTaskDetails(
                taskId,
                projectId,
                "Card task title",
                "First description line.\nSecond description line.",
                Guid.NewGuid(),
                todo,
                [new TaskerSeriesNumber(seriesId, 265)],
                new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
                "v1",
                [new TaskerTaskFieldView(Guid.NewGuid(), "Priority", "enum", false, false, "catalog", ["high"], ["High"])],
                [
                    new TaskerTaskLinkView(
                        Guid.NewGuid(),
                        "Parent/Child",
                        "inward",
                        "is part of",
                        new TaskerLinkedTask(Guid.NewGuid(), "Epic title", Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 261)])),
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
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(1, 0, 2, 1, 1, 1, 6), []),
                null,
                taskList);
            var source = new FixedWorkspaceSource(snapshot, details);
            source.OnUpdateStatus = (_, statusId, _) => details with { StatusId = statusId, Version = "v2" };
            source.OnUpdateContent = (_, title, description, _) =>
                details with { Title = title, Description = description, Version = "v3" };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            var list = window.FindControl<ListBox>("TaskListBox")!;
            Assert.True(list.IsVisible);
            list.SelectedItem = vm.TaskListRows.Single(row => row.IsTask);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.IsTaskCardReady);
            Assert.False(list.IsVisible);
            Assert.Null(list.SelectedItem);
            var titleBox = window.FindControl<TextBox>("TaskTitleEditBox")!;
            Assert.Equal("Card task title", titleBox.Text);
            Assert.Equal("TSK-265", window.FindControl<TextBlock>("TaskCardReferenceText")!.Text);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("First description line.\nSecond description line.", texts);
            Assert.Contains("Priority", texts);
            Assert.Contains("High", texts);
            Assert.Contains("Epic title", texts);
            Assert.Contains("TSK-261", texts);
            Assert.Contains("Todo", texts);
            Assert.Contains(window.GetVisualDescendants().OfType<StatusGlyphIcon>(), icon => icon.Glyph?.NamedIcon == "dashed");
            var statusMenu = Assert.IsType<MenuFlyout>(
                window.FindControl<Button>("TaskCardStatusButton")!.Flyout);
            Assert.Equal(2, statusMenu.Items.Count);
            var doneOption = vm.TaskStatusOptions.Single(option => option.Id == done);
            Assert.False(doneOption.IsCurrent);

            await vm.ChangeTaskStatusCommand.ExecuteAsync(doneOption);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Done", vm.TaskCardStatusName);
            Assert.True(vm.TaskStatusOptions.Single(option => option.Id == done).IsCurrent);
            Assert.Contains("Done", window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf));

            vm.TaskTitleDraft = "Edited card title";
            await vm.CommitTaskTitleCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsEditingTaskCard);
            Assert.Equal("Edited card title", titleBox.Text);

            vm.BeginEditTaskCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsEditingTaskCard);
            Assert.True(window.FindControl<TextBox>("TaskDescriptionEditBox")!.IsVisible);
            vm.TaskDescriptionDraft = "Edited description";
            await vm.CommitTaskDescriptionCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsEditingTaskCard);
            Assert.Contains("Edited description", window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf));

            vm.CloseTaskCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(list.IsVisible);
            Assert.False(vm.IsTaskCardVisible);

            list.SelectedItem = vm.TaskListRows.Single(row => row.IsTask);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsTaskCardReady);
            Assert.False(list.IsVisible);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_card_comment_section_renders_tree_and_sending_updates_it()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-comments-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var todo = Guid.NewGuid();
            var done = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var rootId = Guid.NewGuid();
            var replyId = Guid.NewGuid();
            var taskList = new TaskerTaskListData(
                [
                    new TaskerStatusSummary(todo, "Todo", "#2684FF", ""),
                    new TaskerStatusSummary(done, "Done", "#36B37E", ""),
                ],
                [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todo, done])],
                [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                [new TaskerTaskSummary(taskId, "Card task", todo, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 272)], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero))]);
            var details = new TaskerTaskDetails(
                taskId,
                projectId,
                "Card task with comments",
                "Description",
                Guid.NewGuid(),
                todo,
                [new TaskerSeriesNumber(seriesId, 272)],
                new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
                "v1",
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
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(1, 0, 2, 1, 1, 1, 6), []),
                null,
                taskList);
            var source = new FixedWorkspaceSource(snapshot, details);
            // Simulate the real request latency: layout passes happen between the mutation
            // response, the optimistic rebuild and the refreshed comment tree.
            source.CommentFetchDelay = TimeSpan.FromMilliseconds(30);
            source.Comments.Add(new TaskerTaskComment(
                rootId,
                taskId,
                null,
                0,
                new TaskerCommentAuthor(Guid.NewGuid(), "Alice", "human"),
                "First comment body",
                new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 10, 5, 0, TimeSpan.Zero),
                false,
                true,
                "c1"));
            source.Comments.Add(new TaskerTaskComment(
                replyId,
                taskId,
                rootId,
                1,
                new TaskerCommentAuthor(Guid.NewGuid(), "Review Bot", "agent"),
                "Agent **reply**",
                new DateTimeOffset(2026, 12, 17, 10, 10, 0, TimeSpan.Zero),
                null,
                false,
                false,
                "c2"));
            source.OnAddComment = (_, _, id, body, parentId) =>
            {
                var added = new TaskerTaskComment(
                    Guid.NewGuid(),
                    id,
                    parentId,
                    parentId is null ? 0 : 1,
                    new TaskerCommentAuthor(Guid.NewGuid(), "Me", "human"),
                    body,
                    new DateTimeOffset(2026, 12, 17, 11, 0, 0, TimeSpan.Zero),
                    null,
                    false,
                    true,
                    "c3");
                source.Comments.Add(added);
                return Task.FromResult(added);
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.IsTaskCardReady);
            Assert.True(vm.AreTaskCommentsLoaded);
            var section = window.FindControl<StackPanel>("TaskCommentsSection")!;
            Assert.True(section.IsVisible);
            var list = window.FindControl<ItemsControl>("TaskCommentsList")!;
            Assert.True(list.IsVisible);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("COMMENTS", texts);
            Assert.Contains("Alice", texts);
            Assert.Contains("Review Bot", texts);
            Assert.Contains("First comment body", texts);
            Assert.Contains("Agent reply", texts);
            Assert.Contains("agent", texts);
            Assert.Contains("you", texts);
            Assert.Contains("· edited", texts);
            Assert.Contains("2", texts);
            Assert.Contains("Reply", texts);
            Assert.Contains("Edit", texts);
            Assert.Contains("Delete", texts);
            Assert.False(window.FindControl<TextBlock>("TaskCommentsEmptyText")!.IsVisible);
            Assert.False(window.FindControl<TextBlock>("TaskCommentsLoadingText")!.IsVisible);
            var newComment = window.FindControl<TextBox>("NewCommentTextBox")!;
            var send = window.FindControl<Button>("SendNewCommentButton")!;
            Assert.True(newComment.IsVisible);
            Assert.False(send.IsEnabled);

            vm.NewCommentDraft = "New from the UI";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("New from the UI", newComment.Text);
            Assert.True(send.IsEnabled);

            await vm.SendNewCommentCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(3, vm.TaskComments.Count);
            Assert.Equal("New from the UI", vm.TaskComments[^1].Body);
            Assert.Equal(string.Empty, vm.NewCommentDraft);
            Assert.Equal(string.Empty, newComment.Text);
            Assert.False(vm.AreTaskCommentsLoading);
            Assert.False(vm.HasTaskCommentsError);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("New from the UI", texts);
            Assert.Contains("3", texts);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_comments_show_inline_reply_and_edit_composers_inside_the_tree()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-inline-comments-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var todo = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var rootId = Guid.NewGuid();
            var agentReplyId = Guid.NewGuid();
            var ownReplyId = Guid.NewGuid();
            var taskList = new TaskerTaskListData(
                [new TaskerStatusSummary(todo, "Todo", "#2684FF", "")],
                [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todo])],
                [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                [new TaskerTaskSummary(taskId, "Inline comments", todo, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 281)], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero))]);
            var details = new TaskerTaskDetails(
                taskId,
                projectId,
                "Inline comments",
                "Description",
                Guid.NewGuid(),
                todo,
                [new TaskerSeriesNumber(seriesId, 281)],
                new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
                "v1",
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
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(1, 0, 3, 2, 1, 1, 6), []),
                null,
                taskList);
            var source = new FixedWorkspaceSource(snapshot, details);
            source.Comments.Add(new TaskerTaskComment(
                rootId,
                taskId,
                null,
                0,
                new TaskerCommentAuthor(Guid.NewGuid(), "Alice", "human"),
                "Root body",
                new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero),
                null,
                false,
                true,
                "c1"));
            source.Comments.Add(new TaskerTaskComment(
                agentReplyId,
                taskId,
                rootId,
                1,
                new TaskerCommentAuthor(Guid.NewGuid(), "Review Bot", "agent"),
                "Agent reply body",
                new DateTimeOffset(2026, 12, 17, 10, 5, 0, TimeSpan.Zero),
                null,
                false,
                false,
                "c2"));
            source.Comments.Add(new TaskerTaskComment(
                ownReplyId,
                taskId,
                rootId,
                1,
                new TaskerCommentAuthor(Guid.NewGuid(), "Me", "human"),
                "My editable reply",
                new DateTimeOffset(2026, 12, 17, 10, 10, 0, TimeSpan.Zero),
                null,
                false,
                true,
                "c3"));
            source.OnAddComment = (_, _, id, body, parentId) =>
            {
                var depth = parentId is Guid parent
                    ? source.Comments.FirstOrDefault(comment => comment.Id == parent)?.Depth + 1 ?? 1
                    : 0;
                var added = new TaskerTaskComment(
                    Guid.NewGuid(),
                    id,
                    parentId,
                    depth,
                    new TaskerCommentAuthor(Guid.NewGuid(), "Me", "human"),
                    body,
                    new DateTimeOffset(2026, 12, 17, 11, 0, 0, TimeSpan.Zero),
                    null,
                    false,
                    true,
                    "c4");
                source.Comments.Add(added);
                return Task.FromResult(added);
            };
            source.OnUpdateComment = (_, _, _, commentId, body, version) =>
            {
                var index = source.Comments.FindIndex(comment => comment.Id == commentId);
                var updated = source.Comments[index] with
                {
                    Body = body,
                    Version = "c5",
                    EditedAt = new DateTimeOffset(2026, 12, 17, 11, 30, 0, TimeSpan.Zero),
                };
                source.Comments[index] = updated;
                source.CommentUpdates.Add((commentId, body, version));
                return Task.FromResult(updated);
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
            Dispatcher.UIThread.RunJobs();

            var list = window.FindControl<ItemsControl>("TaskCommentsList")!;

            async Task WaitForAsync(Func<bool> condition)
            {
                var started = Environment.TickCount64;
                while (!condition())
                {
                    if (Environment.TickCount64 - started > 3000)
                    {
                        throw new TimeoutException("Condition was not met in time");
                    }

                    await Task.Delay(10);
                    Dispatcher.UIThread.RunJobs();
                }
            }

            TextBox VisibleEditor(string tag)
            {
                return list.GetVisualDescendants()
                    .OfType<TextBox>()
                    .Single(box => box.IsEffectivelyVisible && Equals(box.Tag, tag));
            }

            Button VisibleButton(ICommand command)
            {
                return list.GetVisualDescendants()
                    .OfType<Button>()
                    .Single(button => button.IsEffectivelyVisible && ReferenceEquals(button.Command, command));
            }

            Assert.True(list.IsVisible);
            Assert.Equal(3, vm.TaskComments.Count);
            Assert.DoesNotContain(list.GetVisualDescendants().OfType<TextBox>(),
                box => Equals(box.Tag, "comment-reply") && box.IsEffectivelyVisible);
            Assert.DoesNotContain(list.GetVisualDescendants().OfType<TextBox>(),
                box => Equals(box.Tag, "comment-edit") && box.IsEffectivelyVisible);

            var replyButton = list.GetVisualDescendants().OfType<Button>().Single(button =>
                button.IsEffectivelyVisible &&
                button.DataContext is TaskCardCommentItem { Id: var id } &&
                id == ownReplyId &&
                ReferenceEquals(button.Command, vm.BeginCommentReplyCommand));
            Assert.Equal(ownReplyId, Assert.IsType<TaskCardCommentItem>(replyButton.CommandParameter).Id);
            replyButton.Command!.Execute(replyButton.CommandParameter);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.HasCommentReplyTarget);
            var composerRow = Assert.Single(vm.TaskComments, row => row.IsReplyComposer);
            Assert.Equal(ownReplyId, composerRow.ReplyTargetId);
            Assert.Equal(2, composerRow.Depth);
            Assert.Equal(
                vm.TaskComments.ToList().FindIndex(row => row.Id == ownReplyId) + 1,
                vm.TaskComments.ToList().IndexOf(composerRow));
            var replyBox = VisibleEditor("comment-reply");
            Assert.Same(composerRow, replyBox.DataContext);
            Assert.True(replyBox.IsVisible);
            Assert.Equal("Your reply", replyBox.PlaceholderText);
            Assert.True(replyBox.IsFocused);
            var replyCancelButton = VisibleButton(vm.CancelCommentReplyCommand);
            var replySendButton = VisibleButton(vm.SendCommentReplyCommand);
            Assert.False(replySendButton.IsEnabled);
            Assert.True(replyCancelButton.IsEnabled);

            vm.CommentReplyDraft = "  Thanks from inline!  ";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("  Thanks from inline!  ", replyBox.Text);
            Assert.True(replySendButton.IsEnabled);
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await WaitForAsync(() => !vm.HasCommentReplyTarget && source.Comments.Count == 4);
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.HasCommentReplyTarget);
            Assert.Equal(string.Empty, vm.CommentReplyDraft);
            Assert.DoesNotContain(vm.TaskComments, row => row.IsReplyComposer);
            Assert.Equal("Thanks from inline!", source.Comments[^1].Body);
            Assert.DoesNotContain(list.GetVisualDescendants().OfType<TextBox>(),
                box => Equals(box.Tag, "comment-reply") && box.IsEffectivelyVisible);
            var texts = list.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Thanks from inline!", texts);

            var editButton = list.GetVisualDescendants().OfType<Button>().Single(button =>
                button.IsEffectivelyVisible &&
                button.DataContext is TaskCardCommentItem { Id: var id } &&
                id == ownReplyId &&
                ReferenceEquals(button.Command, vm.BeginCommentEditCommand));
            Assert.Equal(ownReplyId, Assert.IsType<TaskCardCommentItem>(editButton.CommandParameter).Id);
            editButton.Command!.Execute(editButton.CommandParameter);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.IsEditingComment);
            var editRow = vm.TaskComments.Single(row => row.Id == ownReplyId);
            Assert.True(editRow.IsEditing);
            Assert.False(editRow.ShowBody);
            Assert.False(editRow.ShowActions);
            var editBox = VisibleEditor("comment-edit");
            Assert.Same(editRow, editBox.DataContext);
            Assert.Equal("My editable reply", editBox.Text);
            Assert.True(editBox.IsFocused);
            var editedBodyView = list.GetVisualDescendants().OfType<MarkdownView>()
                .Single(view => view.DataContext is TaskCardCommentItem { Id: var id } && id == ownReplyId);
            Assert.False(editedBodyView.IsEffectivelyVisible);
            Assert.DoesNotContain(list.GetVisualDescendants().OfType<Button>(), button =>
                button.IsEffectivelyVisible &&
                button.DataContext is TaskCardCommentItem { Id: var id } &&
                id == ownReplyId &&
                ReferenceEquals(button.Command, vm.BeginCommentEditCommand));
            var editCancelButton = VisibleButton(vm.CancelCommentEditCommand);
            var editSaveButton = VisibleButton(vm.SaveCommentEditCommand);
            Assert.True(editCancelButton.IsEnabled);
            Assert.True(editSaveButton.IsEnabled);

            vm.CommentEditDraft = "Canceled inline change";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Canceled inline change", editBox.Text);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.IsEditingComment);
            Assert.Equal(string.Empty, vm.CommentEditDraft);
            Assert.DoesNotContain(list.GetVisualDescendants().OfType<TextBox>(),
                box => Equals(box.Tag, "comment-edit") && box.IsEffectivelyVisible);
            editedBodyView = list.GetVisualDescendants().OfType<MarkdownView>()
                .Single(view => view.DataContext is TaskCardCommentItem { Id: var id } && id == ownReplyId);
            Assert.True(editedBodyView.IsEffectivelyVisible);
            Assert.Equal("My editable reply", vm.TaskComments.Single(row => row.Id == ownReplyId).Body);
            Assert.Empty(source.CommentUpdates);

            editButton = list.GetVisualDescendants().OfType<Button>().Single(button =>
                button.IsEffectivelyVisible &&
                button.DataContext is TaskCardCommentItem { Id: var id } &&
                id == ownReplyId &&
                ReferenceEquals(button.Command, vm.BeginCommentEditCommand));
            editButton.Command!.Execute(editButton.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            editBox = VisibleEditor("comment-edit");
            editSaveButton = VisibleButton(vm.SaveCommentEditCommand);
            vm.CommentEditDraft = "  Edited inline!  ";
            Dispatcher.UIThread.RunJobs();
            Assert.True(editSaveButton.IsEnabled);
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await WaitForAsync(() => !vm.IsEditingComment);
            Dispatcher.UIThread.RunJobs();

            var update = Assert.Single(source.CommentUpdates);
            Assert.Equal((ownReplyId, "Edited inline!", "c3"), update);
            Assert.False(vm.IsEditingComment);
            Assert.Equal(string.Empty, vm.CommentEditDraft);
            Assert.DoesNotContain(list.GetVisualDescendants().OfType<TextBox>(),
                box => Equals(box.Tag, "comment-edit") && box.IsEffectivelyVisible);
            var savedRow = vm.TaskComments.Single(row => row.Id == ownReplyId);
            Assert.Equal("Edited inline!", savedRow.Body);
            Assert.True(savedRow.IsEdited);
            Assert.False(savedRow.IsEditing);
            Assert.True(savedRow.ShowBody);
            Assert.True(savedRow.ShowActions);
            texts = list.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Edited inline!", texts);
            Assert.DoesNotContain("My editable reply", texts);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_comments_keep_card_scroll_position_through_inline_reply_and_edit()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-comment-scroll-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var todo = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var otherTaskId = Guid.NewGuid();
            var rootLastId = Guid.NewGuid();
            var ownTargetId = Guid.NewGuid();
            var childId = Guid.NewGuid();
            var newReplyId = Guid.Empty;
            var longBody = string.Join(
                " ",
                Enumerable.Repeat("Long comment body that wraps across several lines in the card.", 4));
            var taskList = new TaskerTaskListData(
                [new TaskerStatusSummary(todo, "Todo", "#2684FF", "")],
                [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todo])],
                [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                [
                    new TaskerTaskSummary(taskId, "Scrollable comments", todo, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 304)], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero)),
                    new TaskerTaskSummary(otherTaskId, "Other task", todo, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 305)], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero)),
                ]);
            var details = new TaskerTaskDetails(
                taskId,
                projectId,
                "Scrollable comments",
                "Description",
                Guid.NewGuid(),
                todo,
                [new TaskerSeriesNumber(seriesId, 304)],
                new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
                "v1",
                [],
                []);
            var otherDetails = details with { Id = otherTaskId, Title = "Other task" };
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "e3d50752",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(2, 0, 4, 2, 1, 1, 6), []),
                null,
                taskList);
            var source = new FixedWorkspaceSource(snapshot, details)
            {
                DetailsById = new Dictionary<Guid, TaskerTaskDetails>
                {
                    [taskId] = details,
                    [otherTaskId] = otherDetails,
                },
            };
            var created = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
            var alice = new TaskerCommentAuthor(Guid.NewGuid(), "Alice", "human");
            for (var index = 0; index < 12; index++)
            {
                source.Comments.Add(new TaskerTaskComment(
                    Guid.NewGuid(), taskId, null, 0, alice, $"Root {index}: {longBody}", created, null, false, false, "c0"));
            }

            source.Comments.Add(new TaskerTaskComment(
                rootLastId, taskId, null, 0, alice, $"Root last: {longBody}", created, null, false, false, "c1"));
            source.Comments.Add(new TaskerTaskComment(
                ownTargetId, taskId, rootLastId, 1, new TaskerCommentAuthor(Guid.NewGuid(), "Me", "human"),
                $"My editable nested reply: {longBody}", created, null, false, true, "c2"));
            source.Comments.Add(new TaskerTaskComment(
                childId, taskId, ownTargetId, 2, new TaskerCommentAuthor(Guid.NewGuid(), "Review Bot", "agent"),
                $"Nested bot reply: {longBody}", created, null, false, false, "c3"));
            for (var index = 0; index < 3; index++)
            {
                source.Comments.Add(new TaskerTaskComment(
                    Guid.NewGuid(), taskId, null, 0, alice, $"Trailing root {index}: {longBody}", created, null, false, false, "c4"));
            }

            source.OnAddComment = (_, _, _, body, parentId) =>
            {
                var parent = parentId is Guid parentGuid
                    ? source.Comments.FirstOrDefault(comment => comment.Id == parentGuid)
                    : null;
                var added = new TaskerTaskComment(
                    Guid.NewGuid(),
                    taskId,
                    parentId,
                    parent is null ? 0 : parent.Depth + 1,
                    new TaskerCommentAuthor(Guid.NewGuid(), "Me", "human"),
                    body,
                    new DateTimeOffset(2026, 12, 17, 11, 0, 0, TimeSpan.Zero),
                    null,
                    false,
                    true,
                    "c5");
                // Keep the flattened tree threaded: the fresh reply follows its parent directly.
                var insertAt = parent is null
                    ? source.Comments.Count
                    : source.Comments.FindIndex(comment => comment.Id == parent.Id) + 1;
                source.Comments.Insert(insertAt, added);
                newReplyId = added.Id;
                return Task.FromResult(added);
            };
            source.OnUpdateComment = (_, _, _, commentId, body, version) =>
            {
                var index = source.Comments.FindIndex(comment => comment.Id == commentId);
                var updated = source.Comments[index] with
                {
                    Body = body,
                    Version = "c6",
                    EditedAt = new DateTimeOffset(2026, 12, 17, 11, 30, 0, TimeSpan.Zero),
                };
                source.Comments[index] = updated;
                source.CommentUpdates.Add((commentId, body, version));
                return Task.FromResult(updated);
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.TaskId == taskId));
            Dispatcher.UIThread.RunJobs();

            var viewer = window.FindControl<ScrollViewer>("TaskCardScrollViewer")!;
            var list = window.FindControl<ItemsControl>("TaskCommentsList")!;

            void Settle()
            {
                for (var pass = 0; pass < 3; pass++)
                {
                    Dispatcher.UIThread.RunJobs();
                }
            }

            Control Container(Guid commentId)
            {
                return list.GetRealizedContainers().Single(container =>
                    container.DataContext is TaskCardCommentItem { IsReplyComposer: false } item &&
                    item.Id == commentId);
            }

            double TopOf(Guid commentId)
            {
                return Container(commentId).TranslatePoint(default, viewer)!.Value.Y;
            }

            Button ActionButton(ICommand command, Guid commentId)
            {
                return list.GetVisualDescendants().OfType<Button>().Single(button =>
                    button.IsEffectivelyVisible &&
                    ReferenceEquals(button.Command, command) &&
                    button.CommandParameter is TaskCardCommentItem item &&
                    item.Id == commentId);
            }

            TextBox VisibleEditor(string tag)
            {
                return list.GetVisualDescendants().OfType<TextBox>()
                    .Single(box => box.IsEffectivelyVisible && Equals(box.Tag, tag));
            }

            void AssertEditorVisible(Control editor, string step)
            {
                var top = editor.TranslatePoint(default, viewer)!.Value.Y;
                Assert.True(top >= -1, $"{step}: editor top {top} is above the viewport");
                Assert.True(
                    top + editor.Bounds.Height <= viewer.Viewport.Height + 1,
                    $"{step}: editor bottom {top + editor.Bounds.Height} exceeds viewport {viewer.Viewport.Height}");
            }

            void AssertAnchored(Guid commentId, double expectedTop, string step)
            {
                Assert.True(viewer.Offset.Y > 100, $"{step}: offset jumped to {viewer.Offset.Y}");
                var top = TopOf(commentId);
                Assert.True(
                    Math.Abs(top - expectedTop) <= 4,
                    $"{step}: anchored comment moved from {expectedTop} to {top} (offset {viewer.Offset.Y})");
            }

            Settle();
            Assert.True(
                viewer.Extent.Height > viewer.Viewport.Height + 300,
                $"the card must be scrollable: extent {viewer.Extent.Height}, viewport {viewer.Viewport.Height}");
            Assert.Equal(0, viewer.Offset.Y);

            // Put the own nested comment near the top of the viewport so the reply and edit
            // composers below it have room to appear without scrolling.
            var scrollTo = TopOf(ownTargetId) + viewer.Offset.Y - 110;
            var scrollMaximum = viewer.Extent.Height - viewer.Viewport.Height;
            viewer.Offset = new Vector(0, Math.Clamp(scrollTo, 0, scrollMaximum));
            Settle();
            var scrolledOffset = viewer.Offset.Y;
            var scrolledTop = TopOf(ownTargetId);
            Assert.True(scrolledOffset > 300, $"expected a deep scroll position, got {scrolledOffset}");
            Assert.InRange(scrolledTop, 108, 112);

            // Reply: opening the composer keeps the target where it was and focuses a visible editor.
            var replyButton = ActionButton(vm.BeginCommentReplyCommand, ownTargetId);
            replyButton.Command!.Execute(replyButton.CommandParameter);
            Settle();
            Assert.True(vm.HasCommentReplyTarget);
            Assert.Equal(ownTargetId, vm.TaskComments.Single(row => row.IsReplyComposer).ReplyTargetId);
            var replyBox = VisibleEditor("comment-reply");
            Assert.True(replyBox.IsFocused);
            // Focus may bring the freshly opened composer into view, but only slightly: the tree
            // stays where it was instead of jumping back to the top of the card.
            AssertEditorVisible(replyBox, "begin reply");
            var replyOffset = viewer.Offset.Y;
            var replyTop = TopOf(ownTargetId);
            Assert.InRange(replyOffset, scrolledOffset - 200, scrolledOffset + 1);
            Assert.InRange(replyTop, 1, viewer.Viewport.Height - 1);

            vm.CommentReplyDraft = "Draft to cancel";
            Dispatcher.UIThread.RunJobs();

            // Cancel with Esc must not jump either.
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Settle();
            Assert.False(vm.HasCommentReplyTarget);
            Assert.DoesNotContain(list.GetVisualDescendants().OfType<TextBox>(),
                box => box.IsEffectivelyVisible && Equals(box.Tag, "comment-reply"));
            AssertAnchored(ownTargetId, replyTop, "cancel reply");
            Assert.True(Math.Abs(viewer.Offset.Y - replyOffset) <= 2);

            // Send the reply with Ctrl+Enter.
            replyButton = ActionButton(vm.BeginCommentReplyCommand, ownTargetId);
            replyButton.Command!.Execute(replyButton.CommandParameter);
            Settle();
            replyBox = VisibleEditor("comment-reply");
            Assert.True(replyBox.IsFocused);
            var beforeReplyTop = TopOf(ownTargetId);
            vm.CommentReplyDraft = "Reply from the scrolled tree";
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await WaitUntilAsync(() =>
                !vm.HasCommentReplyTarget &&
                !vm.AreTaskCommentsLoading &&
                vm.TaskComments.Any(row => row.Id == newReplyId));
            Settle();

            var addedReply = vm.TaskComments.Single(row => row.Id == newReplyId);
            Assert.Equal(ownTargetId, addedReply.ParentId);
            Assert.Equal("Reply from the scrolled tree", addedReply.Body);
            Assert.Equal(
                vm.TaskComments.ToList().IndexOf(vm.TaskComments.Single(row => row.Id == ownTargetId)) + 1,
                vm.TaskComments.ToList().IndexOf(addedReply));
            AssertAnchored(ownTargetId, beforeReplyTop, "send reply");
            var addedContainer = Container(newReplyId);
            var addedTop = addedContainer.TranslatePoint(default, viewer)!.Value.Y;
            Assert.True(addedTop >= -1, $"new reply top {addedTop} is above the viewport");
            Assert.True(
                addedTop + addedContainer.Bounds.Height <= viewer.Viewport.Height + 1,
                $"new reply bottom {addedTop + addedContainer.Bounds.Height} exceeds viewport {viewer.Viewport.Height}");

            // Edit: opening the inline editor replaces the body but keeps the comment in place.
            var beforeEditTop = TopOf(ownTargetId);
            var editButton = ActionButton(vm.BeginCommentEditCommand, ownTargetId);
            editButton.Command!.Execute(editButton.CommandParameter);
            Settle();
            Assert.True(vm.IsEditingComment);
            var editBox = VisibleEditor("comment-edit");
            Assert.True(editBox.IsFocused);
            Assert.Same(vm.TaskComments.Single(row => row.Id == ownTargetId), editBox.DataContext);
            AssertAnchored(ownTargetId, beforeEditTop, "begin edit");
            AssertEditorVisible(editBox, "begin edit");

            vm.CommentEditDraft = "Draft to cancel the edit";
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Settle();
            Assert.False(vm.IsEditingComment);
            Assert.Empty(source.CommentUpdates);
            Assert.StartsWith("My editable nested reply:", vm.TaskComments.Single(row => row.Id == ownTargetId).Body);
            AssertAnchored(ownTargetId, beforeEditTop, "cancel edit");

            // Save a shorter body: the anchor stays in the same place even though the row shrinks.
            editButton = ActionButton(vm.BeginCommentEditCommand, ownTargetId);
            editButton.Command!.Execute(editButton.CommandParameter);
            Settle();
            editBox = VisibleEditor("comment-edit");
            Assert.True(editBox.IsFocused);
            vm.CommentEditDraft = "Edited inline after scrolling far down";
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await WaitUntilAsync(() =>
                !vm.IsEditingComment &&
                !vm.AreTaskCommentsLoading &&
                source.CommentUpdates.Count == 1);
            Settle();

            var update = Assert.Single(source.CommentUpdates);
            Assert.Equal((ownTargetId, "Edited inline after scrolling far down", "c2"), update);
            Assert.Equal("Edited inline after scrolling far down", vm.TaskComments.Single(row => row.Id == ownTargetId).Body);
            AssertAnchored(ownTargetId, beforeEditTop, "save edit");
            Assert.True(viewer.Offset.Y > 300, $"save edit: offset collapsed to {viewer.Offset.Y}");
            Assert.Contains(
                list.GetVisualDescendants().OfType<TextBlock>().Select(TextOf),
                text => text is not null && text.Contains("Edited inline after scrolling far down", StringComparison.Ordinal));

            // Switching the reply target from one nested comment to its child moves the composer
            // but keeps the newly targeted comment under the cursor.
            replyButton = ActionButton(vm.BeginCommentReplyCommand, ownTargetId);
            replyButton.Command!.Execute(replyButton.CommandParameter);
            Settle();
            Assert.Equal(ownTargetId, vm.TaskComments.Single(row => row.IsReplyComposer).ReplyTargetId);
            var childTop = TopOf(childId);
            var otherReplyButton = ActionButton(vm.BeginCommentReplyCommand, childId);
            otherReplyButton.Command!.Execute(otherReplyButton.CommandParameter);
            Settle();
            Assert.Equal(childId, vm.TaskComments.Single(row => row.IsReplyComposer).ReplyTargetId);
            // Focusing the composer under the child pulls it into view, but the tree is not
            // thrown back to the top: the child and its editor stay on screen.
            var switchedReplyBox = VisibleEditor("comment-reply");
            Assert.True(switchedReplyBox.IsFocused);
            AssertEditorVisible(switchedReplyBox, "switch reply target");
            Assert.True(viewer.Offset.Y > 100, $"switch reply target: offset collapsed to {viewer.Offset.Y}");
            var switchedTop = TopOf(childId);
            Assert.InRange(switchedTop, 1, viewer.Viewport.Height - 1);
            Assert.InRange(childTop - switchedTop, -1, 260);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Settle();
            Assert.False(vm.HasCommentReplyTarget);
            AssertAnchored(childId, switchedTop, "cancel switched reply");

            // Opening a different task still starts its card at the top.
            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.TaskId == otherTaskId));
            Settle();
            Assert.True(vm.IsTaskCardReady);
            Assert.Equal(otherTaskId, vm.TaskCardTaskId);
            Assert.Equal(0, viewer.Offset.Y);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_comments_keep_scroll_at_the_bottom_of_one_long_comment_after_inline_reply_and_edit()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-long-comment-scroll-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var todo = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var rootId = Guid.NewGuid();
            var newReplyId = Guid.Empty;
            string MakeLongBody(string prefix)
            {
                return string.Join(
                    "\n\n",
                    Enumerable.Range(0, 18).Select(index =>
                        $"{prefix} {index + 1}: " +
                        string.Join(" ", Enumerable.Repeat("the quick brown fox jumps over the lazy dog", 3))));
            }

            var longBody = MakeLongBody("Paragraph");
            var editedLongBody = MakeLongBody("Edited paragraph");
            var shortBody = "Short edited body.";
            var taskList = new TaskerTaskListData(
                [new TaskerStatusSummary(todo, "Todo", "#2684FF", "")],
                [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todo])],
                [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                [new TaskerTaskSummary(taskId, "One long comment", todo, Guid.NewGuid(), [new TaskerSeriesNumber(seriesId, 304)], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero))]);
            var details = new TaskerTaskDetails(
                taskId,
                projectId,
                "One long comment",
                "Description",
                Guid.NewGuid(),
                todo,
                [new TaskerSeriesNumber(seriesId, 304)],
                new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
                "v1",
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
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(1, 0, 2, 1, 1, 1, 6), []),
                null,
                taskList);
            var source = new FixedWorkspaceSource(snapshot, details);
            source.Comments.Add(new TaskerTaskComment(
                rootId,
                taskId,
                null,
                0,
                new TaskerCommentAuthor(Guid.NewGuid(), "Me", "human"),
                longBody,
                new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero),
                null,
                false,
                true,
                "c1"));
            source.OnAddComment = async (_, _, _, body, parentId) =>
            {
                await Task.Delay(25);
                var added = new TaskerTaskComment(
                    Guid.NewGuid(),
                    taskId,
                    parentId,
                    parentId is null ? 0 : 1,
                    new TaskerCommentAuthor(Guid.NewGuid(), "Me", "human"),
                    body,
                    new DateTimeOffset(2026, 12, 17, 11, 0, 0, TimeSpan.Zero),
                    null,
                    false,
                    true,
                    "c2");
                var insertAt = parentId is Guid parent
                    ? source.Comments.FindIndex(comment => comment.Id == parent) + 1
                    : source.Comments.Count;
                source.Comments.Insert(insertAt, added);
                newReplyId = added.Id;
                return added;
            };
            source.OnUpdateComment = async (_, _, _, commentId, body, version) =>
            {
                await Task.Delay(25);
                var index = source.Comments.FindIndex(comment => comment.Id == commentId);
                var updated = source.Comments[index] with
                {
                    Body = body,
                    Version = "c" + (source.CommentUpdates.Count + 3),
                    EditedAt = new DateTimeOffset(2026, 12, 17, 11, 30, 0, TimeSpan.Zero),
                };
                source.Comments[index] = updated;
                source.CommentUpdates.Add((commentId, body, version));
                return updated;
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source,
                liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
            Dispatcher.UIThread.RunJobs();

            var viewer = window.FindControl<ScrollViewer>("TaskCardScrollViewer")!;
            var list = window.FindControl<ItemsControl>("TaskCommentsList")!;
            var newCommentBox = window.FindControl<TextBox>("NewCommentTextBox")!;

            void Settle()
            {
                for (var pass = 0; pass < 3; pass++)
                {
                    Dispatcher.UIThread.RunJobs();
                }
            }

            Control Container(Guid commentId)
            {
                return list.GetRealizedContainers().Single(container =>
                    container.DataContext is TaskCardCommentItem { IsReplyComposer: false } item &&
                    item.Id == commentId);
            }

            double TopOf(Guid commentId)
            {
                return Container(commentId).TranslatePoint(default, viewer)!.Value.Y;
            }

            Button ActionButton(ICommand command, Guid commentId)
            {
                return list.GetVisualDescendants().OfType<Button>().Single(button =>
                    button.IsEffectivelyVisible &&
                    ReferenceEquals(button.Command, command) &&
                    button.CommandParameter is TaskCardCommentItem item &&
                    item.Id == commentId);
            }

            TextBox VisibleEditor(string tag)
            {
                return list.GetVisualDescendants().OfType<TextBox>()
                    .Single(box => box.IsEffectivelyVisible && Equals(box.Tag, tag));
            }

            void AssertInViewport(Control control, string step)
            {
                var top = control.TranslatePoint(default, viewer)!.Value.Y;
                Assert.True(top >= -1, $"{step}: control top {top} is above the viewport (offset {viewer.Offset.Y})");
                Assert.True(
                    top + control.Bounds.Height <= viewer.Viewport.Height + 1,
                    $"{step}: control bottom {top + control.Bounds.Height} exceeds viewport {viewer.Viewport.Height} (offset {viewer.Offset.Y})");
            }

            void AssertStillDeepInTheLongComment(string step)
            {
                var top = TopOf(rootId);
                var height = Container(rootId).Bounds.Height;
                Assert.True(viewer.Offset.Y > 300, $"{step}: offset collapsed to {viewer.Offset.Y}");
                Assert.True(
                    top < -100,
                    $"{step}: viewport jumped to the top of the long comment (comment top {top}, height {height}, offset {viewer.Offset.Y})");
                Assert.True(
                    top + height > 0,
                    $"{step}: the long comment left the viewport (comment top {top}, height {height}, offset {viewer.Offset.Y})");
            }

            async Task SimulateLiveCommentChangeAsync()
            {
                // The live stream announces the comment change; the view model then refreshes
                // the list and reloads the clean task card in place.
                var detailCalls = source.TaskDetailCalls;
                source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                    new TaskerWorkspaceChange("comment", projectId, rootId, null)));
                await WaitUntilAsync(() =>
                    source.TaskDetailCalls > detailCalls &&
                    vm.IsTaskCardReady &&
                    !vm.AreTaskCommentsLoading);
                Settle();
            }

            Settle();
            Assert.True(
                viewer.Extent.Height > viewer.Viewport.Height + 400,
                $"the card must be scrollable: extent {viewer.Extent.Height}, viewport {viewer.Viewport.Height}");

            // Scroll to the very bottom of the single long comment: its tail and the
            // "write a comment" composer are on screen.
            viewer.Offset = new Vector(0, viewer.Extent.Height - viewer.Viewport.Height);
            Settle();
            var bottomOffset = viewer.Offset.Y;
            Assert.True(bottomOffset > 400, $"expected a deep scroll position, got {bottomOffset}");
            Assert.True(
                newCommentBox.TranslatePoint(default, viewer)!.Value.Y < viewer.Viewport.Height,
                "the new-comment composer must be visible at the bottom");
            Assert.True(TopOf(rootId) < -200, $"the long comment must start above the viewport, got {TopOf(rootId)}");

            // Inline reply from the bottom of the long comment.
            var replyButton = ActionButton(vm.BeginCommentReplyCommand, rootId);
            replyButton.Command!.Execute(replyButton.CommandParameter);
            Settle();
            Assert.True(vm.HasCommentReplyTarget);
            var replyBox = VisibleEditor("comment-reply");
            Assert.True(replyBox.IsFocused);
            AssertInViewport(replyBox, "begin reply on a long comment");
            Assert.True(viewer.Offset.Y > 300, $"begin reply: offset collapsed to {viewer.Offset.Y}");

            vm.CommentReplyDraft = "Reply from the bottom of the long comment";
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await WaitUntilAsync(() =>
                !vm.HasCommentReplyTarget &&
                !vm.AreTaskCommentsLoading &&
                vm.TaskComments.Any(row => row.Id == newReplyId));
            Settle();

            var addedReply = vm.TaskComments.Single(row => row.Id == newReplyId);
            Assert.Equal(rootId, addedReply.ParentId);
            Assert.Equal("Reply from the bottom of the long comment", addedReply.Body);
            Assert.Equal(2, vm.TaskComments.Count(row => !row.IsReplyComposer));
            AssertStillDeepInTheLongComment("send reply on a long comment");
            AssertInViewport(Container(newReplyId), "new reply on a long comment");
            var offsetBeforeLiveReload = viewer.Offset.Y;
            var rootTopBeforeLiveReload = TopOf(rootId);
            await SimulateLiveCommentChangeAsync();
            AssertStillDeepInTheLongComment("live reload after send reply");
            AssertInViewport(Container(newReplyId), "new reply after live reload");
            Assert.True(
                Math.Abs(viewer.Offset.Y - offsetBeforeLiveReload) <= 8,
                $"live reload after send reply: offset moved from {offsetBeforeLiveReload} to {viewer.Offset.Y}");
            Assert.True(
                Math.Abs(TopOf(rootId) - rootTopBeforeLiveReload) <= 8,
                $"live reload after send reply: comment top moved from {rootTopBeforeLiveReload} to {TopOf(rootId)}");

            // Edit the long comment: the inline editor replaces the huge body.
            var editButton = ActionButton(vm.BeginCommentEditCommand, rootId);
            editButton.Command!.Execute(editButton.CommandParameter);
            Settle();
            Assert.True(vm.IsEditingComment);
            var editBox = VisibleEditor("comment-edit");
            Assert.True(editBox.IsFocused);
            AssertInViewport(editBox, "begin edit of a long comment");
            Assert.True(viewer.Offset.Y > 100, $"begin edit: offset collapsed to {viewer.Offset.Y}");

            // Save a short body: the row shrinks, the viewport clamps and stays near the edited body.
            vm.CommentEditDraft = shortBody;
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await WaitUntilAsync(() =>
                !vm.IsEditingComment &&
                !vm.AreTaskCommentsLoading &&
                source.CommentUpdates.Count == 1);
            Settle();

            Assert.Equal((rootId, shortBody, "c1"), Assert.Single(source.CommentUpdates));
            Assert.Equal(shortBody, vm.TaskComments.Single(row => row.Id == rootId).Body);
            Assert.Contains(
                list.GetVisualDescendants().OfType<TextBlock>().Select(TextOf),
                text => text is not null && text.Contains(shortBody, StringComparison.Ordinal));
            AssertInViewport(Container(rootId), "saved short body");
            AssertInViewport(Container(newReplyId), "reply after saving the short body");
            // With a short body the whole card may fit into the viewport: the old offset is
            // clamped to the maximum scroll distance, never silently kept out of range.
            Assert.True(
                viewer.Extent.Height <= viewer.Viewport.Height + 0.01 || viewer.Offset.Y > 100,
                $"save short body: viewport jumped to the card top (offset {viewer.Offset.Y}; extent {viewer.Extent.Height}; viewport {viewer.Viewport.Height}; rootTop {TopOf(rootId)}; rootHeight {Container(rootId).Bounds.Height}; replyTop {TopOf(newReplyId)}; replyHeight {Container(newReplyId).Bounds.Height})");
            Assert.True(
                viewer.Offset.Y <= viewer.Extent.Height - viewer.Viewport.Height + 0.01,
                "save short body: offset must be clamped to the new extent");
            await SimulateLiveCommentChangeAsync();
            AssertInViewport(Container(rootId), "saved short body after live reload");
            AssertInViewport(Container(newReplyId), "reply after live reload of the short body");

            // Grow the comment back to a long body. The card fits the viewport (offset 0),
            // so saving keeps the edited body where the editor was.
            editButton = ActionButton(vm.BeginCommentEditCommand, rootId);
            editButton.Command!.Execute(editButton.CommandParameter);
            Settle();
            editBox = VisibleEditor("comment-edit");
            Assert.True(editBox.IsFocused);
            AssertInViewport(editBox, "begin second edit of a long comment");
            var offsetBeforeLongSave = viewer.Offset.Y;
            var rootTopBeforeLongSave = TopOf(rootId);
            vm.CommentEditDraft = editedLongBody;
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await WaitUntilAsync(() =>
                !vm.IsEditingComment &&
                !vm.AreTaskCommentsLoading &&
                source.CommentUpdates.Count == 2);
            Settle();

            Assert.Equal(editedLongBody, vm.TaskComments.Single(row => row.Id == rootId).Body);
            Assert.True(
                Math.Abs(viewer.Offset.Y - offsetBeforeLongSave) <= 4,
                $"save long body: offset moved from {offsetBeforeLongSave} to {viewer.Offset.Y}");
            Assert.True(
                Math.Abs(TopOf(rootId) - rootTopBeforeLongSave) <= 4,
                $"save long body: comment top moved from {rootTopBeforeLongSave} to {TopOf(rootId)}");
            var firstEditedParagraph = list.GetVisualDescendants().OfType<TextBlock>().First(text =>
                TextOf(text) is { } value && value.Contains("Edited paragraph 1:", StringComparison.Ordinal));
            var firstParagraphTop = firstEditedParagraph.TranslatePoint(default, viewer)!.Value.Y;
            Assert.True(
                firstParagraphTop >= -1 && firstParagraphTop < viewer.Viewport.Height,
                $"save long body: the edited body is not visible at the top of the viewport (top {firstParagraphTop}, offset {viewer.Offset.Y})");
            await SimulateLiveCommentChangeAsync();
            Assert.Equal(editedLongBody, vm.TaskComments.Single(row => row.Id == rootId).Body);
            Assert.True(
                Math.Abs(viewer.Offset.Y - offsetBeforeLongSave) <= 8,
                $"live reload after save long body: offset moved from {offsetBeforeLongSave} to {viewer.Offset.Y}");
            Assert.True(
                Math.Abs(TopOf(rootId) - rootTopBeforeLongSave) <= 8,
                $"live reload after save long body: comment top moved from {rootTopBeforeLongSave} to {TopOf(rootId)}");

            // Scroll the freshly long comment to its bottom again, edit it and save another
            // long body: the viewport must stay around the edited body, not its very top.
            Assert.True(
                viewer.Extent.Height > viewer.Viewport.Height + 400,
                $"the grown comment must be scrollable again: extent {viewer.Extent.Height}, viewport {viewer.Viewport.Height}");
            viewer.Offset = new Vector(0, viewer.Extent.Height - viewer.Viewport.Height);
            Settle();
            Assert.True(viewer.Offset.Y > 400, $"expected a deep scroll position again, got {viewer.Offset.Y}");
            editButton = ActionButton(vm.BeginCommentEditCommand, rootId);
            editButton.Command!.Execute(editButton.CommandParameter);
            Settle();
            editBox = VisibleEditor("comment-edit");
            Assert.True(editBox.IsFocused);
            AssertInViewport(editBox, "begin deep edit of a long comment");
            var offsetBeforeDeepLongSave = viewer.Offset.Y;
            var rootTopBeforeDeepLongSave = TopOf(rootId);
            var secondEditedLongBody = MakeLongBody("Second edited paragraph");
            vm.CommentEditDraft = secondEditedLongBody;
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await WaitUntilAsync(() =>
                !vm.IsEditingComment &&
                !vm.AreTaskCommentsLoading &&
                source.CommentUpdates.Count == 3);
            Settle();

            Assert.Equal(secondEditedLongBody, vm.TaskComments.Single(row => row.Id == rootId).Body);
            Assert.True(
                Math.Abs(viewer.Offset.Y - offsetBeforeDeepLongSave) <= 4,
                $"save long body from a deep edit: offset moved from {offsetBeforeDeepLongSave} to {viewer.Offset.Y}");
            Assert.True(
                Math.Abs(TopOf(rootId) - rootTopBeforeDeepLongSave) <= 4,
                $"save long body from a deep edit: comment top moved from {rootTopBeforeDeepLongSave} to {TopOf(rootId)}");
            var firstSecondParagraph = list.GetVisualDescendants().OfType<TextBlock>().First(text =>
                TextOf(text) is { } value && value.Contains("Second edited paragraph 1:", StringComparison.Ordinal));
            var firstSecondParagraphTop = firstSecondParagraph.TranslatePoint(default, viewer)!.Value.Y;
            Assert.True(
                firstSecondParagraphTop >= -1 && firstSecondParagraphTop < viewer.Viewport.Height,
                $"save long body from a deep edit: the edited body is not visible (top {firstSecondParagraphTop}, offset {viewer.Offset.Y})");

            // Cancel the edit of the long body: no jump either.
            editButton = ActionButton(vm.BeginCommentEditCommand, rootId);
            editButton.Command!.Execute(editButton.CommandParameter);
            Settle();
            var offsetBeforeCancel = viewer.Offset.Y;
            var rootTopBeforeCancel = TopOf(rootId);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Settle();
            Assert.False(vm.IsEditingComment);
            Assert.Equal(secondEditedLongBody, vm.TaskComments.Single(row => row.Id == rootId).Body);
            Assert.True(
                Math.Abs(viewer.Offset.Y - offsetBeforeCancel) <= 4,
                $"cancel long edit: offset moved from {offsetBeforeCancel} to {viewer.Offset.Y}");
            Assert.True(
                Math.Abs(TopOf(rootId) - rootTopBeforeCancel) <= 4,
                $"cancel long edit: comment top moved from {rootTopBeforeCancel} to {TopOf(rootId)}");
            Assert.True(
                viewer.Offset.Y > 0 || viewer.Extent.Height <= viewer.Viewport.Height + 0.01,
                $"cancel long edit: offset collapsed to {viewer.Offset.Y}");

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_card_side_panel_shows_field_type_and_delete_controls()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-properties-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var todoId = Guid.NewGuid();
            var doneId = Guid.NewGuid();
            var setA = Guid.NewGuid();
            var setB = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var oldTypeId = Guid.NewGuid();
            var newTypeId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var remainingTaskId = Guid.NewGuid();
            var noteId = Guid.NewGuid();
            var priorityId = Guid.NewGuid();
            var flagId = Guid.NewGuid();
            var enumId = Guid.NewGuid();
            var highId = Guid.NewGuid();
            var lowId = Guid.NewGuid();
            var statuses = new[]
            {
                new TaskerStatusSummary(todoId, "Todo", "#2684FF", ""),
                new TaskerStatusSummary(doneId, "Done", "#36B37E", ""),
            };
            var statusSets = new[]
            {
                new TaskerStatusSetSummary(setA, "Set A", [todoId, doneId]),
                new TaskerStatusSetSummary(setB, "Set B", [todoId, doneId]),
            };
            var series = new[] { new TaskerSeriesSummary(seriesId, "Tasks", "TSK") };
            var taskList = new TaskerTaskListData(
                statuses,
                statusSets,
                series,
                [
                    new TaskerTaskSummary(taskId, "Editable task", todoId, oldTypeId, [new TaskerSeriesNumber(seriesId, 271)], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero)),
                    new TaskerTaskSummary(remainingTaskId, "Remaining task", todoId, oldTypeId, [new TaskerSeriesNumber(seriesId, 272)], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero)),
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
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(2, 0, 2, 2, 2, 1, 6), []),
                null,
                taskList);
            var details = new TaskerTaskDetails(
                taskId,
                projectId,
                "Editable task",
                "Description",
                oldTypeId,
                todoId,
                [new TaskerSeriesNumber(seriesId, 271)],
                new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
                "v1",
                [
                    new TaskerTaskFieldView(noteId, "Note", "string", false, false, "catalog", ["old"], ["old"]),
                    new TaskerTaskFieldView(priorityId, "Priority", "enum", false, false, "catalog", [highId.ToString("D")], ["High"], enumId),
                    new TaskerTaskFieldView(flagId, "Flag", "bool", false, false, "type", ["false"], ["false"]),
                ],
                []);
            var vocabulary = new TaskerTaskVocabulary(
                [
                    new TaskerTaskTypeSummary(oldTypeId, "Task", setA, []),
                    new TaskerTaskTypeSummary(newTypeId, "Feature", setB, []),
                ],
                [],
                [new TaskerFieldEnum(enumId, "Priority", [new TaskerFieldEnumValue(highId, "High"), new TaskerFieldEnumValue(lowId, "Low")])]);
            FixedWorkspaceSource? source = null;
            source = new FixedWorkspaceSource(snapshot, details)
            {
                Vocabulary = vocabulary,
                OnUpdateFields = (id, changes, version) =>
                {
                    var update = Assert.Single(changes);
                    var values = update.Values.ToArray();
                    var texts = update.FieldId == priorityId
                        ? values.Select(value => value == lowId.ToString("D") ? "Low" : "High").ToArray()
                        : values.ToArray();
                    source!.Details = source.Details! with
                    {
                        Version = "v2",
                        FieldViews = source.Details.FieldViews
                            .Select(field => field.FieldId == update.FieldId
                                ? field with { Values = values, Texts = texts }
                                : field)
                            .ToArray(),
                    };
                    return source.Details;
                },
                OnUpdateType = (id, typeId, statusId, version) =>
                {
                    source!.Details = source.Details! with
                    {
                        TypeId = typeId,
                        StatusId = statusId ?? source.Details.StatusId,
                        Version = "v3",
                    };
                    return source.Details;
                },
                OnDeleteTask = (id, version) =>
                {
                    source!.Snapshot = snapshot with
                    {
                        TaskList = taskList with
                        {
                            Tasks = [taskList.Tasks.Single(task => task.Id == remainingTaskId)],
                        },
                    };
                    return Task.CompletedTask;
                },
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.TaskId == taskId));
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.IsTaskCardReady);
            var typeButton = window.FindControl<Button>("TaskCardTypeButton")!;
            Assert.True(typeButton.IsEnabled);
            Assert.Equal("Task", vm.TaskCardTypeName);
            var typeMenu = Assert.IsType<MenuFlyout>(typeButton.Flyout);
            Assert.Equal(2, typeMenu.Items.Count);
            var typeItems = typeMenu.Items.OfType<MenuItem>().ToArray();
            Assert.Equal(["Task", "Feature"], typeItems.Select(item => item.Header));
            Assert.NotNull(typeItems[1].Command);
            Assert.IsType<TaskTypeOption>(typeItems[1].CommandParameter);

            var fieldsSection = window.FindControl<StackPanel>("TaskCardFieldsEditorSection")!;
            Assert.True(fieldsSection.IsVisible);
            var fieldsList = window.FindControl<ItemsControl>("TaskCardFieldEditorsList")!;
            Assert.True(fieldsList.IsVisible);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Note", texts);
            Assert.Contains("old", texts);
            Assert.Contains("Priority", texts);
            Assert.Contains("High", texts);
            Assert.Contains("Flag", texts);
            Assert.Contains("No", texts);

            var noteItem = vm.TaskCardFieldEditors.Single(item => item.FieldId == noteId);
            vm.BeginTaskFieldEditCommand.Execute(noteItem);
            Dispatcher.UIThread.RunJobs();
            var editorPanel = window.FindControl<Border>("TaskFieldEditorPanel")!;
            var editBox = window.FindControl<TextBox>("TaskFieldEditTextBox")!;
            var saveButton = window.FindControl<Button>("SaveTaskFieldButton")!;
            var clearButton = window.FindControl<Button>("ClearTaskFieldButton")!;
            Assert.True(editorPanel.IsVisible);
            Assert.True(editBox.IsVisible);
            Assert.Equal("old", editBox.Text);
            Assert.True(saveButton.IsEnabled);
            Assert.True(clearButton.IsEnabled);
            vm.FieldEditDraft = "updated";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("updated", editBox.Text);
            await vm.SaveTaskFieldCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(editorPanel.IsVisible);
            Assert.Equal("updated", vm.TaskCardFieldEditors.Single(item => item.FieldId == noteId).Value);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("updated", texts);

            vm.BeginTaskFieldEditCommand.Execute(vm.TaskCardFieldEditors.Single(item => item.FieldId == priorityId));
            Dispatcher.UIThread.RunJobs();
            var enumBox = window.FindControl<ComboBox>("TaskFieldEditEnumComboBox")!;
            Assert.True(enumBox.IsVisible);
            Assert.False(editBox.IsVisible);
            var selectedEnum = Assert.IsType<TaskFieldEditEnumOption>(enumBox.SelectedItem);
            Assert.Equal("High", selectedEnum.Name);
            vm.FieldEditSelectedEnumOption = vm.FieldEditEnumOptions.Single(option => option.Name == "Low");
            Dispatcher.UIThread.RunJobs();
            await vm.SaveTaskFieldCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Low", vm.TaskCardFieldEditors.Single(item => item.FieldId == priorityId).Value);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Low", texts);

            vm.BeginTaskFieldEditCommand.Execute(vm.TaskCardFieldEditors.Single(item => item.FieldId == flagId));
            Dispatcher.UIThread.RunJobs();
            var boolCheck = window.FindControl<ToggleSwitch>("TaskFieldEditBoolCheckBox")!;
            Assert.True(boolCheck.IsVisible);
            Assert.False(enumBox.IsVisible);
            vm.FieldEditBoolDraft = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(true, boolCheck.IsChecked);
            await vm.SaveTaskFieldCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Yes", vm.TaskCardFieldEditors.Single(item => item.FieldId == flagId).Value);

            await vm.ChangeTaskTypeCommand.ExecuteAsync(vm.TaskTypeOptions.Single(option => option.Id == newTypeId));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Feature", vm.TaskCardTypeName);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Feature", texts);
            Assert.False(window.FindControl<Border>("TaskTypeStatusChoicePanel")!.IsVisible);

            vm.RequestTaskDeleteCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var confirmPanel = window.FindControl<Border>("TaskDeleteConfirmPanel")!;
            Assert.True(confirmPanel.IsVisible);
            var confirmButton = window.FindControl<Button>("ConfirmTaskDeleteButton")!;
            Assert.True(confirmButton.IsEnabled);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Delete TSK-271?", texts);
            vm.CancelTaskDeleteCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(confirmPanel.IsVisible);

            vm.RequestTaskDeleteCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(confirmPanel.IsVisible);
            await vm.ConfirmTaskDeleteCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsTaskCardOpen);
            Assert.False(vm.IsTaskCardVisible);
            Assert.Equal(remainingTaskId, Assert.Single(vm.TaskListRows, row => row.IsTask).TaskId);
            Assert.True(window.FindControl<ListBox>("TaskListBox")!.IsVisible);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Delete_task_404_closes_card_and_shows_deleted_toast()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-delete-404-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var statusSetId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var taskList = new TaskerTaskListData(
                [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                [new TaskerStatusSetSummary(statusSetId, "Default", [statusId])],
                [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                [
                    new TaskerTaskSummary(
                        taskId,
                        "Vanished",
                        statusId,
                        typeId,
                        [new TaskerSeriesNumber(seriesId, 17)],
                        new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero)),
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
                new TaskerProjectDetails(
                    projectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(1, 0, 1, 1, 1, 1, 6),
                    []),
                null,
                taskList);
            var details = new TaskerTaskDetails(
                taskId,
                projectId,
                "Vanished",
                null,
                typeId,
                statusId,
                [new TaskerSeriesNumber(seriesId, 17)],
                new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
                "v1",
                [],
                []);
            FixedWorkspaceSource? source = null;
            source = new FixedWorkspaceSource(snapshot, details)
            {
                OnDeleteTask = (_, _) =>
                {
                    source!.Snapshot = snapshot with
                    {
                        TaskList = taskList with { Tasks = [] },
                    };
                    throw new TaskerApiException("Task not found", "entity.notFound", 404);
                },
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
            Dispatcher.UIThread.RunJobs();

            var toastButton = window.FindControl<Button>("ToastButton")!;
            var toastText = window.FindControl<TextBlock>("ToastMessageText")!;
            Assert.False(toastButton.IsVisible);
            Assert.False(vm.HasToastMessage);

            vm.RequestTaskDeleteCommand.Execute(null);
            await vm.ConfirmTaskDeleteCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.IsTaskCardOpen);
            Assert.False(vm.IsTaskCardVisible);
            Assert.DoesNotContain(vm.TaskListRows, row => row.IsTask);
            Assert.False(vm.IsTaskDeleting);
            Assert.False(vm.HasTaskCardActionMessage);
            Assert.True(vm.HasToastMessage);
            Assert.Equal("Task TSK-17 was deleted", vm.ToastMessage);
            Assert.True(vm.IsToastSuccess);
            Assert.False(vm.IsToastFailure);
            Assert.True(toastButton.IsVisible);
            Assert.Equal("Task TSK-17 was deleted", toastText.Text);
            Assert.Contains(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => TextOf(text) == "Task TSK-17 was deleted");

            Assert.Same(vm.DismissToastCommand, toastButton.Command);
            var toastPoint = toastButton.TranslatePoint(
                new Point(toastButton.Bounds.Width / 2, toastButton.Bounds.Height / 2),
                window);
            Assert.NotNull(toastPoint);
            window.MouseDown(toastPoint.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(toastPoint.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.HasToastMessage);
            Assert.False(toastButton.IsVisible);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_field_panel_adds_and_removes_catalog_fields_and_edits_own_fields_in_popup()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-field-management-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var statusSetId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var typeFieldId = Guid.NewGuid();
            var noteId = Guid.NewGuid();
            var tagsId = Guid.NewGuid();
            var enumId = Guid.NewGuid();
            var highId = Guid.NewGuid();
            var lowId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var taskList = new TaskerTaskListData(
                [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                [new TaskerStatusSetSummary(statusSetId, "Default", [statusId])],
                [],
                [new TaskerTaskSummary(taskId, "Field management", statusId, typeId, [], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero))]);
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "e3d50752",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(1, 0, 2, 0, 1, 1, 6), []),
                null,
                taskList);
            var details = new TaskerTaskDetails(
                taskId,
                projectId,
                "Field management",
                "Description",
                typeId,
                statusId,
                [],
                new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
                "v1",
                [
                    new TaskerTaskFieldView(typeFieldId, "Summary", "string", false, true, "type", ["Keep"], ["Keep"]),
                    new TaskerTaskFieldView(noteId, "Note", "string", false, false, "extra", ["old"], ["old"]),
                ],
                []);
            var vocabulary = new TaskerTaskVocabulary(
                [new TaskerTaskTypeSummary(typeId, "Task", statusSetId, [typeFieldId])],
                [
                    new TaskerFieldDefinition(typeFieldId, "Summary", "string", false, null),
                    new TaskerFieldDefinition(noteId, "Note", "string", false, null),
                    new TaskerFieldDefinition(tagsId, "Tags", "string", true, null),
                ],
                [new TaskerFieldEnum(enumId, "Priority", [new TaskerFieldEnumValue(highId, "High"), new TaskerFieldEnumValue(lowId, "Low")])]);
            FixedWorkspaceSource? source = null;
            source = new FixedWorkspaceSource(snapshot, details)
            {
                Vocabulary = vocabulary,
                OnUpdateFieldChanges = (_, changes, _) =>
                {
                    source!.Details = ApplyFieldChanges(source.Details!, changes, vocabulary);
                    return source.Details;
                },
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
            Dispatcher.UIThread.RunJobs();

            var section = window.FindControl<StackPanel>("TaskCardFieldsEditorSection")!;
            var addButton = window.FindControl<Button>("AddTaskFieldButton")!;
            var addMenu = Assert.IsType<MenuFlyout>(addButton.Flyout);
            Assert.True(section.IsVisible);
            Assert.True(addButton.IsVisible);
            Assert.True(addButton.IsEnabled);
            Assert.True(vm.HasTaskCardFields);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<ItemsControl>(),
                control => ReferenceEquals(control.ItemsSource, vm.TaskCardFields));
            var initialMenuItems = addMenu.Items.OfType<MenuItem>().ToArray();
            Assert.Equal(2, initialMenuItems.Length);
            Assert.Contains("Tags", initialMenuItems[0].Header?.ToString());
            Assert.Equal(vm.CreateOwnFieldLabel, initialMenuItems[1].Header?.ToString());
            Assert.IsType<Separator>(addMenu.Items[1]);
            Assert.Equal(vm.BeginCreateOwnFieldCommand, initialMenuItems[1].Command);
            var addItem = initialMenuItems[0];
            Assert.Contains("Tags", addItem.Header?.ToString());
            var addOption = Assert.IsType<TaskFieldCatalogOption>(addItem.CommandParameter);
            Assert.Equal(tagsId, addOption.Id);
            addItem.Command!.Execute(addItem.CommandParameter);
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(vm.TaskCardFieldEditors, item => item.FieldId == tagsId && item.Source == "extra");
            Assert.Equal("not set", vm.TaskCardFieldEditors.Single(item => item.FieldId == tagsId).Value);
            Assert.Empty(vm.AddableTaskFields);
            Assert.True(addButton.IsEnabled);
            Assert.True(vm.CanAddTaskField);
            var ownMenuItem = Assert.IsType<MenuItem>(Assert.Single(addMenu.Items));
            Assert.Equal(vm.CreateOwnFieldLabel, ownMenuItem.Header?.ToString());
            Assert.Equal(vm.BeginCreateOwnFieldCommand, ownMenuItem.Command);
            var removeButtons = window.GetVisualDescendants().OfType<Button>()
                .Where(button => button.IsEffectivelyVisible &&
                                 button.Command is not null &&
                                 ReferenceEquals(button.Command, vm.RequestTaskFieldDeleteCommand))
                .ToArray();
            Assert.DoesNotContain(removeButtons, button =>
                button.DataContext is TaskCardFieldEditorItem { FieldId: var id } && id == typeFieldId);
            Assert.Contains(removeButtons, button =>
                button.DataContext is TaskCardFieldEditorItem { FieldId: var id } && id == noteId);
            Assert.Contains(removeButtons, button =>
                button.DataContext is TaskCardFieldEditorItem { FieldId: var id } && id == tagsId);

            var deleteNote = removeButtons.Single(button =>
                button.DataContext is TaskCardFieldEditorItem { FieldId: var id } && id == noteId);
            deleteNote.Command!.Execute(deleteNote.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            var deletePanel = window.FindControl<Border>("TaskFieldDeleteConfirmPanel")!;
            Assert.True(deletePanel.IsVisible);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Remove the field?", texts);
            Assert.Contains(texts, text => text is not null && text.Contains("Note") && text.Contains("removed"));
            var cancelDelete = window.FindControl<Button>("CancelTaskFieldDeleteButton")!;
            var confirmDelete = window.FindControl<Button>("ConfirmTaskFieldDeleteButton")!;
            Assert.True(cancelDelete.IsEnabled);
            Assert.True(confirmDelete.IsEnabled);
            cancelDelete.Command!.Execute(cancelDelete.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.False(deletePanel.IsVisible);
            Assert.Contains(vm.TaskCardFieldEditors, item => item.FieldId == noteId);

            deleteNote = window.GetVisualDescendants().OfType<Button>().Single(button =>
                button.IsEffectivelyVisible &&
                button.DataContext is TaskCardFieldEditorItem { FieldId: var id } &&
                id == noteId &&
                ReferenceEquals(button.Command, vm.RequestTaskFieldDeleteCommand));
            deleteNote.Command!.Execute(deleteNote.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.True(deletePanel.IsVisible);
            confirmDelete = window.FindControl<Button>("ConfirmTaskFieldDeleteButton")!;
            confirmDelete.Command!.Execute(confirmDelete.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.False(deletePanel.IsVisible);
            Assert.DoesNotContain(vm.TaskCardFieldEditors, item => item.FieldId == noteId);

            ownMenuItem = addMenu.Items.OfType<MenuItem>().Single(item =>
                ReferenceEquals(item.Command, vm.BeginCreateOwnFieldCommand));
            ownMenuItem.Command!.Execute(ownMenuItem.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            var overlay = window.FindControl<Border>("OwnFieldOverlay")!;
            var ownPanel = window.FindControl<Border>("OwnFieldEditorPanel")!;
            var ownNameBox = window.FindControl<TextBox>("OwnFieldNameTextBox")!;
            var ownValueBox = window.FindControl<TextBox>("OwnFieldValueTextBox")!;
            var ownTypeBox = window.FindControl<ComboBox>("OwnFieldTypeComboBox")!;
            var saveOwn = window.FindControl<Button>("SaveOwnFieldButton")!;
            Assert.True(overlay.IsVisible);
            Assert.True(ownPanel.IsVisible);
            Assert.Contains(ownPanel, overlay.GetVisualDescendants());
            Assert.True(overlay.Bounds.Width >= window.Bounds.Width - 1);
            Assert.True(overlay.Bounds.Height >= window.Bounds.Height - 1);
            Assert.True(ownNameBox.IsFocused);
            Assert.Equal(string.Empty, ownNameBox.Text);
            Assert.Equal("string", Assert.IsType<TaskFieldTypeOption>(ownTypeBox.SelectedItem).Value);
            Assert.True(ownValueBox.IsVisible);
            Assert.Equal(vm.OwnFieldEditHeading, AutomationProperties.GetName(ownPanel));
            Assert.Equal(vm.OwnFieldNameLabel, AutomationProperties.GetName(ownNameBox));
            Assert.Equal(vm.OwnFieldTypeLabel, AutomationProperties.GetName(ownTypeBox));
            var namePeer = ControlAutomationPeer.CreatePeerForElement(ownNameBox);
            Assert.NotNull(namePeer);
            Assert.Equal(vm.OwnFieldNameLabel, namePeer!.GetName());
            Assert.Equal(AutomationControlType.Edit, namePeer.GetAutomationControlType());
            var backButton = window.FindControl<Button>("TaskCardBackButton")!;
            var backPoint = backButton.TranslatePoint(
                new Point(backButton.Bounds.Width / 2, backButton.Bounds.Height / 2), window);
            Assert.NotNull(backPoint);
            window.MouseDown(backPoint!.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(backPoint.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsEditingOwnField);
            Assert.True(ownPanel.IsVisible);
            Assert.True(ownNameBox.IsFocused);

            vm.OwnFieldNameDraft = "Estimate";
            vm.OwnFieldSelectedTypeOption = vm.OwnFieldTypeOptions.Single(option => option.Value == "int");
            vm.OwnFieldValueDraft = "7";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Estimate", ownNameBox.Text);
            Assert.Equal("int", Assert.IsType<TaskFieldTypeOption>(ownTypeBox.SelectedItem).Value);
            Assert.True(ownValueBox.IsVisible);
            Assert.Equal("7", ownValueBox.Text);
            Assert.True(saveOwn.IsEnabled);
            saveOwn.Command!.Execute(saveOwn.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.False(overlay.IsVisible);
            Assert.False(ownPanel.IsVisible);
            var estimate = vm.TaskCardFieldEditors.Single(item => item.Name == "Estimate");
            Assert.Equal("7", estimate.Value);
            Assert.Equal("own", estimate.Source);
            Assert.True(estimate.CanEditDefinition);
            Assert.True(estimate.CanRemove);
            Assert.Equal(["7"], source.Details!.FieldViews.Single(field => field.Name == "Estimate").Values);
            Assert.True(vm.HasTaskCardFields);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<ItemsControl>(),
                control => ReferenceEquals(control.ItemsSource, vm.TaskCardFields));
            var ownEditButtons = window.GetVisualDescendants().OfType<Button>()
                .Where(button => button.IsEffectivelyVisible &&
                                 button.DataContext is TaskCardFieldEditorItem &&
                                 ReferenceEquals(button.Command, vm.BeginEditOwnFieldCommand))
                .ToArray();
            var estimateEdit = Assert.Single(ownEditButtons);
            estimateEdit.Command!.Execute(estimateEdit.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.True(overlay.IsVisible);
            Assert.True(ownPanel.IsVisible);
            Assert.Contains(ownPanel, overlay.GetVisualDescendants());
            Assert.Contains("Edit custom field", ownPanel.GetVisualDescendants().OfType<TextBlock>().Select(TextOf));
            Assert.Equal("Estimate", ownNameBox.Text);
            Assert.Equal("7", vm.OwnFieldValueDraft);
            Assert.True(ownValueBox.IsVisible);
            Assert.Equal("7", ownValueBox.Text);

            vm.OwnFieldNameDraft = "Points";
            vm.OwnFieldSelectedTypeOption = vm.OwnFieldTypeOptions.Single(option => option.Value == "float");
            vm.OwnFieldMultipleDraft = true;
            vm.OwnFieldValueDraft = "1.5\n2.5";
            Dispatcher.UIThread.RunJobs();
            saveOwn.Command!.Execute(saveOwn.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.False(overlay.IsVisible);
            Assert.False(ownPanel.IsVisible);
            Assert.DoesNotContain(vm.TaskCardFieldEditors, item => item.Name == "Estimate");
            var points = vm.TaskCardFieldEditors.Single(item => item.Name == "Points");
            Assert.Equal("1.5, 2.5", points.Value);
            Assert.Equal("own", points.Source);
            Assert.NotEqual(estimate.FieldId, points.FieldId);

            ownMenuItem = addMenu.Items.OfType<MenuItem>().Single(item =>
                ReferenceEquals(item.Command, vm.BeginCreateOwnFieldCommand));
            ownMenuItem.Command!.Execute(ownMenuItem.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.True(overlay.IsVisible);
            Assert.True(ownPanel.IsVisible);
            vm.OwnFieldNameDraft = "Temporary";
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsEditingOwnField);
            Assert.False(overlay.IsVisible);
            Assert.False(ownPanel.IsVisible);
            Assert.Equal(string.Empty, vm.OwnFieldNameDraft);
            Assert.DoesNotContain(vm.TaskCardFieldEditors, item => item.Name == "Temporary");

            ownMenuItem = addMenu.Items.OfType<MenuItem>().Single(item =>
                ReferenceEquals(item.Command, vm.BeginCreateOwnFieldCommand));
            ownMenuItem.Command!.Execute(ownMenuItem.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.True(overlay.IsVisible);
            Assert.True(ownNameBox.IsFocused);
            vm.OwnFieldNameDraft = "Hotkey";
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await WaitUntilAsync(() =>
                !vm.IsEditingOwnField && vm.TaskCardFieldEditors.Any(item => item.Name == "Hotkey"));
            Assert.False(overlay.IsVisible);
            Assert.False(ownPanel.IsVisible);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_list_renders_controls_chips_collapses_groups_searches_sorts_and_filters()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-list-controls-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var todoId = Guid.NewGuid();
            var reviewId = Guid.NewGuid();
            var bugTypeId = Guid.NewGuid();
            var featureTypeId = Guid.NewGuid();
            var statusSetId = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var enumId = Guid.NewGuid();
            var highId = Guid.NewGuid();
            var lowId = Guid.NewGuid();
            var priorityId = Guid.NewGuid();
            var flagId = Guid.NewGuid();
            var estimateId = Guid.NewGuid();
            var firstId = Guid.NewGuid();
            var secondId = Guid.NewGuid();
            var thirdId = Guid.NewGuid();
            var high = highId.ToString("D");
            var low = lowId.ToString("D");
            var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
            var vocabulary = new TaskerTaskVocabulary(
                [
                    new TaskerTaskTypeSummary(bugTypeId, "Bug", statusSetId, []),
                    new TaskerTaskTypeSummary(featureTypeId, "Feature", statusSetId, []),
                ],
                [
                    new TaskerFieldDefinition(priorityId, "Priority", "enum", false, enumId),
                    new TaskerFieldDefinition(flagId, "Flag", "bool", false, null),
                    new TaskerFieldDefinition(estimateId, "Estimate", "int", false, null),
                ],
                [new TaskerFieldEnum(enumId, "Priority", [new TaskerFieldEnumValue(highId, "High"), new TaskerFieldEnumValue(lowId, "Low")])]);
            var taskList = new TaskerTaskListData(
                [
                    new TaskerStatusSummary(todoId, "Todo", "#2684FF", ""),
                    new TaskerStatusSummary(reviewId, "Review", "#E0A23B", "review"),
                ],
                [new TaskerStatusSetSummary(statusSetId, "Default", [todoId, reviewId])],
                [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                [
                    new TaskerTaskSummary(
                        firstId,
                        "Zeta bug",
                        todoId,
                        bugTypeId,
                        [new TaskerSeriesNumber(seriesId, 1)],
                        updated,
                        "needle description",
                        [
                            new TaskerTaskFieldSummary(priorityId, [high]),
                            new TaskerTaskFieldSummary(flagId, ["true"]),
                            new TaskerTaskFieldSummary(estimateId, ["3"]),
                        ]),
                    new TaskerTaskSummary(
                        secondId,
                        "Alpha feature",
                        reviewId,
                        featureTypeId,
                        [new TaskerSeriesNumber(seriesId, 2)],
                        updated,
                        null,
                        [new TaskerTaskFieldSummary(priorityId, [low])]),
                    new TaskerTaskSummary(
                        thirdId,
                        "Beta feature",
                        todoId,
                        featureTypeId,
                        [new TaskerSeriesNumber(seriesId, 3)],
                        updated),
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
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(3, 0, 2, 1, 2, 1, 6), []),
                null,
                taskList);
            var source = new FixedWorkspaceSource(snapshot) { Vocabulary = vocabulary };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source,
                taskSearchDebounce: TimeSpan.Zero);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(5, vm.TaskListRows.Count);
            Assert.Equal("Found 3", vm.TaskListFoundText);
            var listArea = window.FindControl<Grid>("TaskListArea")!;
            var list = window.FindControl<ListBox>("TaskListBox")!;
            var sidebarSearch = window.FindControl<Button>("SidebarSearchButton")!;
            var sidebarSearchShortcut = window.FindControl<TextBlock>("SidebarSearchShortcutText")!;
            var sortButton = window.FindControl<Button>("TaskListSortButton")!;
            var statusFilterButton = window.FindControl<Button>("TaskListStatusFilterButton")!;
            var typeFilterButton = window.FindControl<Button>("TaskListTypeFilterButton")!;
            var foundText = window.FindControl<TextBlock>("TaskListFoundText")!;
            var emptyResult = window.FindControl<TextBlock>("TaskListEmptyResultText")!;
            var contentMessage = window.FindControl<TextBlock>("ContentMessage")!;
            var filtersButton = window.FindControl<Button>("TaskListFiltersButton")!;
            var filtersPopover = window.FindControl<Border>("TaskListFiltersPopover")!;
            var modePicker = window.FindControl<Border>("TaskListModePicker")!;
            var modeGroups = window.FindControl<Button>("TaskListModeGroupsButton")!;
            var modeFlat = window.FindControl<Button>("TaskListModeFlatButton")!;
            var modeTree = window.FindControl<Button>("TaskListModeTreeButton")!;

            Assert.True(listArea.IsVisible);
            Assert.True(list.IsVisible);
            Assert.True(sidebarSearch.IsVisible);
            Assert.Same(vm.OpenPaletteCommand, sidebarSearch.Command);
            Assert.Equal("Search and commands", AutomationProperties.GetName(sidebarSearch));
            Assert.Equal("Ctrl+K", sidebarSearchShortcut.Text);
            Assert.True(sortButton.IsVisible);
            Assert.Equal("Sort", AutomationProperties.GetName(sortButton));
            Assert.True(modePicker.IsVisible);
            Assert.True(modeGroups.Classes.Contains("selected"));
            Assert.False(modeFlat.Classes.Contains("selected"));
            Assert.True(modeTree.IsEnabled);
        Assert.False(filtersButton.IsVisible);
            Assert.False(filtersPopover.IsVisible);
            Assert.False(statusFilterButton.IsEffectivelyVisible);
            Assert.False(typeFilterButton.IsEffectivelyVisible);
            Assert.Null(window.FindControl<Button>("TaskListGroupButton"));
            Assert.Null(window.FindControl<Button>("ApplyTaskListQueryButton"));
            Assert.Null(window.FindControl<Border>("TaskListFieldFilterBar"));
            Assert.Equal("Found 3", foundText.Text);
            Assert.False(emptyResult.IsVisible);
            Assert.Null(sortButton.Flyout);
            var sortPopover = window.FindControl<Border>("TaskListSortPopover")!;
            Assert.False(sortPopover.IsVisible);
            Assert.Equal(3, Assert.IsType<MenuFlyout>(statusFilterButton.Flyout).Items.Count);
            Assert.Equal(3, Assert.IsType<MenuFlyout>(typeFilterButton.Flyout).Items.Count);

            sidebarSearch.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsPaletteOpen);
        vm.ClosePaletteCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        sidebarSearch.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var filtersEntry = Assert.Single(vm.PaletteEntries, entry => entry.Id == "task-list-filters");
        vm.ClosePaletteCommand.Execute(null);
        filtersEntry.Run!.Invoke();
        Dispatcher.UIThread.RunJobs();
        Assert.True(filtersButton.IsVisible);
        Assert.True(filtersPopover.IsVisible);
        vm.ToggleTaskListFiltersPopoverCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(filtersButton.IsVisible);
        Assert.False(filtersPopover.IsVisible);

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("High", texts);
            Assert.Contains("Flag", texts);
            Assert.Contains("Estimate 3", texts);
            Assert.Contains("Low", texts);
            Assert.Equal(56, vm.TaskListRows.Single(row => row.TaskId == firstId).Height);

            var taskGroupButton = list.GetVisualDescendants().OfType<Button>().Single(button =>
                button.Classes.Contains("task-group-row") &&
                button.DataContext is TaskListRow row && row.IsGroup && row.Title == "Todo");
            taskGroupButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Null(list.SelectedItem);
            Assert.False(vm.IsTaskCardOpen);
            Assert.Equal(3, vm.TaskListRows.Count);
            var collapsed = vm.TaskListRows.Single(row => row.IsGroup && row.Title == "Todo");
            Assert.True(collapsed.IsCollapsed);
            Assert.Equal("2", collapsed.CountText);
            Assert.Equal("Found 3", foundText.Text);
            Assert.DoesNotContain(vm.TaskListRows, row => row.TaskId == firstId || row.TaskId == thirdId);

            taskGroupButton = list.GetVisualDescendants().OfType<Button>().Single(button =>
                button.Classes.Contains("task-group-row") &&
                button.DataContext is TaskListRow row && row.IsGroup && row.Title == "Todo");
            taskGroupButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(5, vm.TaskListRows.Count);

            vm.TaskListSearchQuery = "needle";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("needle", vm.TaskListSearchQuery);
            Assert.True(vm.HasTaskListSearchText);
            Assert.Equal("Found 1", foundText.Text);
            Assert.Equal(firstId, Assert.Single(vm.TaskListRows, row => row.IsTask).TaskId);

            vm.TaskListSearchQuery = "no-such-task";
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.TaskListRows);
            Assert.True(emptyResult.IsVisible);
            Assert.Equal("No tasks match this query", emptyResult.Text);
            Assert.False(contentMessage.IsVisible);
            Assert.Equal("Found 0", foundText.Text);

            vm.ClearTaskSearchCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(emptyResult.IsVisible);
            Assert.False(vm.HasTaskListSearchText);
            Assert.Equal(5, vm.TaskListRows.Count);
            Assert.Equal("Found 3", foundText.Text);

            vm.SetTaskListSortCommand.Execute(vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Title));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(
                ["Beta feature", "Zeta bug", "Alpha feature"],
                vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));
            var sortPill = window.FindControl<Border>("TaskListSortPill")!;
            Assert.True(sortPill.IsVisible);
            Assert.Equal("↑ Title", vm.TaskListActiveSortLabel);
            Assert.Contains("↑ Title", texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray());

            vm.SetTaskListSortCommand.Execute(vm.TaskListSortOptions.Single(option => option.Mode == TaskListSortMode.Default));
            Dispatcher.UIThread.RunJobs();
            Assert.False(sortPill.IsVisible);
            filtersButton.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(filtersPopover.IsVisible);
            vm.SetTaskListTypeFilterCommand.Execute(
                vm.TaskListTypeFilterOptions.Single(option => option.Id == featureTypeId));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Found 2", foundText.Text);
            Assert.Equal("Type: Feature", vm.TaskListTypeFilterLabel);
            Assert.DoesNotContain(vm.TaskListRows, row => row.TaskId == firstId);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Type: Feature", texts);

            vm.SetTaskListStatusFilterCommand.Execute(
                vm.TaskListStatusFilterOptions.Single(option => option.Id == todoId));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(thirdId, Assert.Single(vm.TaskListRows, row => row.IsTask).TaskId);
            Assert.Equal("Found 1", foundText.Text);

            vm.SetTaskListTypeFilterCommand.Execute(
                vm.TaskListTypeFilterOptions.Single(option => option.Id == bugTypeId));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(firstId, Assert.Single(vm.TaskListRows, row => row.IsTask).TaskId);
            Assert.Equal("Found 1", foundText.Text);
            vm.SetTaskListStatusFilterCommand.Execute(
                vm.TaskListStatusFilterOptions.Single(option => option.Id == reviewId));
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.TaskListRows);
            Assert.True(emptyResult.IsVisible);
            Assert.Equal("Found 0", foundText.Text);
            var clearFilters = window.FindControl<Button>("ClearTaskListFiltersButton")!;
            Assert.True(clearFilters.IsVisible);
            vm.ClearTaskListFiltersCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(clearFilters.IsVisible);
            Assert.Equal(5, vm.TaskListRows.Count);
            Assert.False(emptyResult.IsVisible);

            vm.SetTaskListGroupingCommand.Execute(vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(3, vm.TaskListRows.Count);
            Assert.DoesNotContain(vm.TaskListRows, row => row.IsGroup);
            Assert.True(vm.IsTaskListFlat);
            Assert.True(modeFlat.Classes.Contains("selected"));
            Assert.False(modeGroups.Classes.Contains("selected"));

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_list_sort_popover_search_pills_and_popover_outside_click_esc()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-sortpopover-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var setId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var estimateId = Guid.NewGuid();
            var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
            TaskerTaskSummary Make(string title, string? estimate) => new(
                Guid.NewGuid(),
                title,
                statusId,
                typeId,
                [],
                updated,
                Fields: estimate is null ? null : [new TaskerTaskFieldSummary(estimateId, [estimate])],
                CreatedAt: updated);
            var alpha = Make("Alpha", "3");
            var bravo = Make("Bravo", "10");
            var charlie = Make("Charlie", "2");
            var taskList = new TaskerTaskListData(
                [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                [new TaskerStatusSetSummary(setId, "Default", [statusId])],
                [],
                [alpha, bravo, charlie],
                3);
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
                    new TaskerProjectStats(3, 0, 1, 1, 1, 1, 6),
                    []),
                null,
                taskList);
            var source = new FixedWorkspaceSource(snapshot)
            {
                Vocabulary = new TaskerTaskVocabulary(
                    [new TaskerTaskTypeSummary(typeId, "Task", setId, [])],
                    [new TaskerFieldDefinition(estimateId, "Estimate", "int", false, null)],
                    []),
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Tasks,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            await WaitUntilAsync(() => vm.TaskListSortFieldOptions.Any(option => option.Key == "Estimate"));
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            Dispatcher.UIThread.RunJobs();

            var sortButton = window.FindControl<Button>("TaskListSortButton")!;
            var sortPopover = window.FindControl<Border>("TaskListSortPopover")!;
            var sortSearch = window.FindControl<TextBox>("TaskListSortSearchBox")!;
            var sortPill = window.FindControl<Border>("TaskListSortPill")!;
            var filtersPopover = window.FindControl<Border>("TaskListFiltersPopover")!;
            Assert.False(sortPopover.IsVisible);
            Assert.Equal(
                ["status", "type", "title", "created", "updated", "series", "Estimate"],
                vm.TaskListSortFieldOptions.Select(option => option.Key));

            sortButton.Command!.Execute(null);
            await WaitUntilAsync(() => sortPopover.IsVisible && sortSearch.IsFocused);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(sortButton.Flyout);

            vm.TaskListSortSearch = "est";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["Estimate"], vm.TaskListSortFieldOptions.Select(option => option.Key));
            var fieldButtons = sortPopover.GetVisualDescendants().OfType<Button>()
                .Where(button => button.Classes.Contains("sort-field-row"))
                .ToArray();
            var estimateButton = Assert.Single(fieldButtons);
            Assert.Equal("Estimate", AutomationProperties.GetName(estimateButton));
            estimateButton.Command!.Execute(estimateButton.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["↑ Estimate"], vm.TaskListSortPills.Select(pill => pill.Label));
            Assert.True(sortPopover.IsVisible);
            Assert.True(sortPill.IsVisible);

            vm.TaskListSortSearch = "zzz";
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.TaskListSortFieldOptions);
            Assert.True(window.FindControl<TextBlock>("TaskListSortEmptyText")!.IsVisible);
            vm.TaskListSortSearch = string.Empty;
            vm.ToggleTaskListSortKeyCommand.Execute("title");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["↑ Estimate", "↑ Title"], vm.TaskListSortPills.Select(pill => pill.Label));
            Assert.Equal(
                ["Charlie", "Alpha", "Bravo"],
                vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));

            vm.TaskListSortSearch = "Titl";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["title"], vm.TaskListSortFieldOptions.Select(option => option.Key));
            vm.TaskListSortSearch = string.Empty;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await WaitUntilAsync(() => !sortPopover.IsVisible);
            await WaitUntilAsync(() => sortButton.IsFocused);
            Assert.True(sortPill.IsVisible);

            var pillsControl = window.FindControl<ItemsControl>("TaskListSortPillsList")!;
            Button PillButton(string key, bool toggle)
            {
                return pillsControl.GetVisualDescendants().OfType<Button>().First(button =>
                    button.Classes.Contains("sort-pill-action") == toggle &&
                    button.DataContext is TaskListSortPillItem pill &&
                    pill.Key == key);
            }

            var estimateToggle = PillButton("Estimate", true);
            Assert.Equal("↑ Estimate", AutomationProperties.GetName(estimateToggle));
            estimateToggle.Command!.Execute(estimateToggle.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["↓ Estimate", "↑ Title"], vm.TaskListSortPills.Select(pill => pill.Label));
            Assert.Equal(
                ["Bravo", "Alpha", "Charlie"],
                vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title));
            var titleRemove = PillButton("title", false);
            titleRemove.Command!.Execute(titleRemove.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["↓ Estimate"], vm.TaskListSortPills.Select(pill => pill.Label));
            var saved = store.Load().TaskListStates![projectId.ToString("D")];
            Assert.Equal([new TaskListSortKey("Estimate", true)], saved.SortKeys);

            // The filters popover closes on Esc, stays open for clicks inside and closes on an outside click.
            vm.ToggleTaskListFiltersPopoverCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(filtersPopover.IsVisible);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(filtersPopover.IsVisible);
            Assert.False(vm.IsTaskListFiltersPopoverOpen);

            vm.ToggleTaskListFiltersPopoverCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            // A click inside the popover does not dismiss it (the outside-click handler is tunneled).
            var insidePoint = filtersPopover.TranslatePoint(new Point(20, 14), window);
            Assert.NotNull(insidePoint);
            window.MouseDown(insidePoint.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(insidePoint.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(filtersPopover.IsVisible);
            Assert.True(vm.IsTaskListFiltersPopoverOpen);

            var queryBar = window.FindControl<Border>("TaskListQueryBar")!;
            var outsidePoint = queryBar.TranslatePoint(new Point(12, 12), window);
            Assert.NotNull(outsidePoint);
            window.MouseDown(outsidePoint.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(outsidePoint.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(filtersPopover.IsVisible);
            Assert.False(vm.IsTaskListFiltersPopoverOpen);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_list_tree_mode_renders_real_hierarchy_depths_and_modes_switch()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-tree-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var setId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
            TaskerTaskSummary Make(string title) => new(Guid.NewGuid(), title, statusId, typeId, [], updated);
            var root = Make("Epic root");
            var child = Make("Child task");
            var grandchild = Make("Grandchild task");
            var taskList = new TaskerTaskListData(
                [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                [new TaskerStatusSetSummary(setId, "Default", [statusId])],
                [],
                [root, child, grandchild],
                3);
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
                    new TaskerProjectStats(3, 0, 1, 1, 1, 1, 6),
                    []),
                null,
                taskList);
            var source = new FixedWorkspaceSource(snapshot);
            var treeCalls = new List<(int Offset, int Limit, string? Query)>();
            source.TaskTreeHandler = (_, _, query, offset, limit) =>
            {
                treeCalls.Add((offset, limit, query.Query));
                return new TaskerTaskTreePage(
                    [
                        new TaskerTaskTreeItem(root, 0, false, 1, []),
                        new TaskerTaskTreeItem(child, 1, false, 1, [root.Id]),
                        new TaskerTaskTreeItem(grandchild, 2, false, 0, [child.Id]),
                    ],
                    3,
                    1,
                    offset,
                    limit);
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Tasks,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            var modeGroups = window.FindControl<Button>("TaskListModeGroupsButton")!;
            var modeFlat = window.FindControl<Button>("TaskListModeFlatButton")!;
            var modeTree = window.FindControl<Button>("TaskListModeTreeButton")!;
            Assert.True(modeGroups.Classes.Contains("selected"));
            Assert.True(modeTree.IsEnabled);
            Assert.Equal("Search and commands", vm.SidebarSearchLabel);

            var list = window.FindControl<ListBox>("TaskListBox")!;
            modeTree.Command!.Execute(modeTree.CommandParameter);
            await WaitUntilAsync(() =>
                vm.IsTaskListTree &&
                vm.TaskListRows.Count(row => row.IsTask) == 1 &&
                vm.TaskListRows[0].Depth == 0 &&
                vm.TaskListRows[0].HasTreeChildren);
            Dispatcher.UIThread.RunJobs();

            Assert.True(modeTree.Classes.Contains("selected"));
            Assert.False(modeGroups.Classes.Contains("selected"));
            var treeRows = vm.TaskListRows;
            Assert.DoesNotContain(treeRows, row => row.IsGroup);
            Assert.Equal("Epic root", Assert.Single(treeRows).Title);
            Assert.True(treeRows[0].HasTreeChildren);
            Assert.False(treeRows[0].IsExpanded);
            Assert.True(treeRows[0].ShowTreeCollapsed);
            Assert.Equal("Found 3", window.FindControl<TextBlock>("TaskListFoundText")!.Text);
            Assert.False(window.FindControl<TextBlock>("TaskListTreeLoadingText")!.IsVisible);
            var call = Assert.Single(treeCalls);
            Assert.Equal((0, 500, (string?)null), call);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Epic root", texts);
            Assert.DoesNotContain("Grandchild task", texts);
            var rootToggle = list.GetVisualDescendants().OfType<Button>().Single(button =>
                button.Classes.Contains("tree-toggle-button") &&
                button.DataContext is TaskListRow row && row.IsTask && row.HasTreeChildren);
            Assert.True(rootToggle.IsEffectivelyVisible);
            Assert.Same(vm.ToggleTaskTreeNodeCommand, rootToggle.Command);
            Assert.Equal("Epic root", AutomationProperties.GetName(rootToggle));

            vm.ToggleTaskTreeNodeCommand.Execute(vm.TaskListRows[0]);
            Dispatcher.UIThread.RunJobs();
            treeRows = vm.TaskListRows;
            Assert.Equal([0, 1], treeRows.Select(row => row.Depth));
            Assert.True(treeRows[0].IsExpanded);
            Assert.True(treeRows[1].HasTreeChildren);
            Assert.False(treeRows[1].IsExpanded);

            vm.ToggleTaskTreeNodeCommand.Execute(vm.TaskListRows[1]);
            Dispatcher.UIThread.RunJobs();
            treeRows = vm.TaskListRows;
            Assert.Equal(["Epic root", "Child task", "Grandchild task"], treeRows.Select(row => row.Title));
            Assert.Equal([0, 1, 2], treeRows.Select(row => row.Depth));
            Assert.Equal([20d, 38d, 56d], treeRows.Select(row => row.RowMargin.Left));
            Assert.True(treeRows[1].HasTreeChildren);
            Assert.False(treeRows[2].HasTreeChildren);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Grandchild task", texts);
            Assert.Single(treeCalls);

            // Clicking a tree parent row toggles its children and never opens the task card.
            list.SelectedItem = treeRows[1];
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsTaskCardOpen);
            Assert.Null(list.SelectedItem);
            Assert.Equal(["Epic root", "Child task"], vm.TaskListRows.Select(row => row.Title));
            var savedState = store.Load().TaskListStates![projectId.ToString("D")];
            Assert.Equal([root.Id], savedState.ExpandedTreeNodes);

            vm.ToggleTaskTreeNodeCommand.Execute(vm.TaskListRows[0]);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Epic root", Assert.Single(vm.TaskListRows).Title);
            Assert.False(vm.TaskListRows[0].IsExpanded);
            Assert.Empty(store.Load().TaskListStates![projectId.ToString("D")].ExpandedTreeNodes);
            Assert.Single(treeCalls);

            // A real pointer click on the chevron expands the node exactly once and never opens the card.
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var chevron = list.GetVisualDescendants().OfType<Button>().Single(button =>
                button.Classes.Contains("tree-toggle-button") &&
                button.DataContext is TaskListRow row && row.IsTask && row.HasTreeChildren);
            var chevronPoint = chevron.TranslatePoint(
                new Point(chevron.Bounds.Width / 2, chevron.Bounds.Height / 2),
                window);
            Assert.NotNull(chevronPoint);
            window.MouseDown(chevronPoint.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(chevronPoint.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsTaskCardOpen);
            Assert.Equal(["Epic root", "Child task"], vm.TaskListRows.Select(row => row.Title));

            modeFlat.Command!.Execute(modeFlat.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsTaskListFlat);
            Assert.True(modeFlat.Classes.Contains("selected"));
            Assert.Equal(3, vm.TaskListRows.Count);
            Assert.All(vm.TaskListRows, row =>
            {
                Assert.False(row.IsGroup);
                Assert.Equal(0, row.Depth);
            });

            modeGroups.Command!.Execute(modeGroups.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsTaskListGroupedByStatus);
            Assert.Contains(vm.TaskListRows, row => row.IsGroup && row.Title == "Todo");

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_list_has_no_pager_and_auto_loads_all_rows_when_viewport_is_not_full()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-list-pagination-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var statusSetId = Guid.NewGuid();
            var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
            TaskerTaskSummary MakeTask(string title) =>
                new(Guid.NewGuid(), title, statusId, typeId, [], updated);

            var first = MakeTask("Task B");
            var second = MakeTask("Task A");
            var third = MakeTask("Task D");
            var fourth = MakeTask("Task C");
            var fifth = MakeTask("Task E");
            var allTasks = new[] { first, second, third, fourth, fifth };
            var taskList = new TaskerTaskListData(
                [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                [new TaskerStatusSetSummary(statusSetId, "Default", [statusId])],
                [],
                [first, second],
                TotalCount: 5);
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "e3d50752",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(5, 0, 5, 0, 0, 0, 0), []),
                null,
                taskList);
            var page = 0;
            var source = new FixedWorkspaceSource(snapshot)
            {
                OnLoadMoreTasks = (_, _, _) =>
                {
                    page++;
                    var loaded = page == 1 ? 4 : 5;
                    return Task.FromResult<TaskerTaskListData?>(
                        taskList with { Tasks = allTasks.Take(loaded).ToArray() });
                },
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Light, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source,
                taskSearchDebounce: TimeSpan.Zero);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            // The macOS list has no pager footer and no "Load more" button: content that does not
            // fill the viewport yet keeps asking for pages automatically until it does (or ends).
            Assert.Null(window.FindControl<Border>("TaskListPaginationBar"));
            Assert.Null(window.FindControl<TextBlock>("TaskListPaginationText"));
            Assert.Null(window.FindControl<Button>("LoadMoreTasksButton"));
            await WaitUntilAsync(() => vm.TaskListLoadedCount == 5);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(2, source.LoadMoreCalls);
            Assert.Equal(5, vm.TaskListLoadedCount);
            Assert.False(vm.CanLoadMoreTaskList);
            Assert.Equal(5, vm.TaskListRows.Count(row => row.IsTask));
            Assert.Equal("Loaded 5 of 5", vm.TaskListPaginationText);
            Assert.Equal(
                ["Task A", "Task B", "Task C", "Task D", "Task E"],
                vm.TaskListRows.Where(row => row.IsTask).Select(row => row.Title).OrderBy(title => title));

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_list_auto_loads_the_next_page_when_scrolled_to_the_bottom()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-list-infinite-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var statusSetId = Guid.NewGuid();
            var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
            var allTasks = Enumerable.Range(0, 120)
                .Select(index => new TaskerTaskSummary(Guid.NewGuid(), $"Task {index:D3}", statusId, typeId, [], updated))
                .ToArray();
            var taskList = new TaskerTaskListData(
                [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                [new TaskerStatusSetSummary(statusSetId, "Default", [statusId])],
                [],
                allTasks.Take(60).ToArray(),
                TotalCount: 120);
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "e3d50752",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(120, 0, 120, 0, 0, 0, 0), []),
                null,
                taskList);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var source = new FixedWorkspaceSource(snapshot)
            {
                OnLoadMoreTasks = async (_, _, _) =>
                {
                    await gate.Task;
                    return taskList with { Tasks = allTasks.Take(120).ToArray() };
                },
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Light, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source,
                taskSearchDebounce: TimeSpan.Zero);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            for (var pass = 0; pass < 3; pass++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            var listBox = window.FindControl<ListBox>("TaskListBox")!;
            var viewer = listBox.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.Equal(60, vm.TaskListLoadedCount);
            Assert.True(
                viewer.Extent.Height > viewer.Viewport.Height + 100,
                $"the loaded page must be scrollable: extent {viewer.Extent.Height}, viewport {viewer.Viewport.Height}");
            Assert.True(listBox.GetRealizedContainers().Count() < 60, "the task list must stay virtualized");
            Assert.Equal(0, source.LoadMoreCalls);

            // Reaching the bottom asks for the next page, and only once while it is in flight.
            viewer.Offset = new Vector(0, viewer.ScrollBarMaximum.Y);
            await WaitUntilAsync(() => source.LoadMoreCalls == 1);
            Assert.Equal(1, source.LoadMoreCalls);
            viewer.Offset = new Vector(0, viewer.ScrollBarMaximum.Y);
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(40);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, source.LoadMoreCalls);

            gate.SetResult();
            await WaitUntilAsync(() => vm.TaskListLoadedCount == 120);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(120, vm.TaskListLoadedCount);
            Assert.Equal(120, vm.TaskListRows.Count(row => row.IsTask));
            Assert.False(vm.CanLoadMoreTaskList);
            Assert.Null(window.FindControl<Button>("LoadMoreTasksButton"));
            Assert.True(viewer.Extent.Height > viewer.Viewport.Height + 100);
            // Loading more keeps the list controls and the virtualization.
            Assert.Contains("No groups", vm.TaskListGroupLabel);
            Assert.True(listBox.GetRealizedContainers().Count() < 120);
            Assert.Null(window.FindControl<Border>("TaskListPaginationBar"));

            // Scrolling again at the end of the complete list does not request anything.
            viewer.Offset = new Vector(0, viewer.ScrollBarMaximum.Y);
            for (var pass = 0; pass < 3; pass++)
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(20);
            }

            Assert.Equal(1, source.LoadMoreCalls);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_list_background_refresh_keeps_the_scroll_position()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-list-scroll-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
            var tasks = Enumerable.Range(0, 120)
                .Select(index => new TaskerTaskSummary(Guid.NewGuid(), $"Task {index:D3}", statusId, typeId, [], updated))
                .ToArray();
            TaskerWorkspaceSnapshot MakeSnapshot(TaskerTaskSummary[] items) => new(
                TaskerDaemonState.Running,
                "0.1.0",
                "e3d50752",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(120, 0, 120, 0, 0, 0, 0), []),
                null,
                new TaskerTaskListData(
                    [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                    [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
                    [],
                    items,
                    TotalCount: 120));
            var source = new FixedWorkspaceSource(MakeSnapshot(tasks));
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Light, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source,
                taskSearchDebounce: TimeSpan.Zero);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            for (var pass = 0; pass < 3; pass++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            var listBox = window.FindControl<ListBox>("TaskListBox")!;
            var viewer = listBox.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.True(viewer.Extent.Height > viewer.Viewport.Height + 500);
            viewer.Offset = new Vector(0, 800);
            for (var pass = 0; pass < 2; pass++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            var scrolled = viewer.Offset.Y;
            Assert.InRange(scrolled, 790, 810);
            var changed = tasks.ToArray();
            changed[14] = changed[14] with { Title = "Task 014 LIVE" };
            source.Snapshot = MakeSnapshot(changed);
            await vm.RefreshNowAsync();
            for (var pass = 0; pass < 3; pass++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            Assert.Equal("Task 014 LIVE", vm.TaskListRows.Single(row => row.Title.EndsWith("LIVE", StringComparison.Ordinal)).Title);
            Assert.True(
                Math.Abs(viewer.Offset.Y - scrolled) <= 4,
                $"the background refresh moved the list from {scrolled} to {viewer.Offset.Y}");
            Assert.True(listBox.GetRealizedContainers().Count() < 120);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Task_list_live_task_patch_keeps_scroll_and_updates_the_changed_row()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-list-live-patch-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var updated = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
            var tasks = Enumerable.Range(0, 120)
                .Select(index => new TaskerTaskSummary(Guid.NewGuid(), $"Task {index:D3}", statusId, typeId, [], updated))
                .ToArray();
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "e3d50752",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(120, 0, 120, 0, 0, 0, 0), []),
                null,
                new TaskerTaskListData(
                    [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                    [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
                    [],
                    tasks,
                    TotalCount: 120));
            var detailsById = tasks.ToDictionary(
                task => task.Id,
                task => new TaskerTaskDetails(
                    task.Id, projectId, task.Title, "Description", task.TypeId, task.StatusId,
                    task.SeriesNumbers, updated, updated, "v1", [], []));
            var source = new FixedWorkspaceSource(snapshot) { DetailsById = detailsById };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Light, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source,
                taskSearchDebounce: TimeSpan.Zero,
                liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            vm.SetTaskListGroupingCommand.Execute(
                vm.TaskListGroupOptions.Single(option => option.Mode == TaskListGroupMode.None));
            for (var pass = 0; pass < 3; pass++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            var listBox = window.FindControl<ListBox>("TaskListBox")!;
            var viewer = listBox.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.True(viewer.Extent.Height > viewer.Viewport.Height + 500);
            viewer.Offset = new Vector(0, 800);
            for (var pass = 0; pass < 2; pass++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            var scrolled = viewer.Offset.Y;
            Assert.InRange(scrolled, 790, 810);
            var changed = tasks[14];
            detailsById[changed.Id] = detailsById[changed.Id] with
            {
                Title = "Task 014 LIVE",
                UpdatedAt = updated.AddMinutes(1),
                Version = "v2",
            };
            source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", projectId, changed.Id, null)));
            await WaitUntilAsync(() =>
                vm.TaskListRows.Any(row => row.IsTask && row.Title == "Task 014 LIVE"));
            for (var pass = 0; pass < 3; pass++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            Assert.Equal("Task 014 LIVE", vm.TaskListRows.Single(row => row.TaskId == changed.Id).Title);
            Assert.Equal(1, source.TaskDetailCalls);
            Assert.Equal("Loaded 120 of 120", vm.TaskListPaginationText);
            Assert.True(
                Math.Abs(viewer.Offset.Y - scrolled) <= 4,
                $"the live patch moved the list from {scrolled} to {viewer.Offset.Y}");
            Assert.True(listBox.GetRealizedContainers().Count() < 120);
            Assert.Null(window.FindControl<Border>("TaskListPaginationBar"));

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public void Markdown_view_renders_blocks_and_inline_runs_as_controls()
    {
        var view = new MarkdownView
        {
            Text = string.Join("\n", [
                "## Heading",
                "",
                "Paragraph with **bold** and `code` and TSK-12.",
                "",
                "- item",
                "> quote",
                "```",
                "var x = 1;",
                "```",
                "---",
                "| A | B |",
                "|---|---|",
                "| one | two |",
            ]),
            Prefixes = ["TSK"],
        };
        var window = new Window { Content = view, Width = 600, Height = 500 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
        Assert.Contains("Heading", texts);
        Assert.Contains("Paragraph with bold and code and TSK-12.", texts);
        Assert.Contains("•", texts);
        Assert.Contains("item", texts);
        Assert.Contains("quote", texts);
        Assert.Contains("var x = 1;", texts);
        Assert.Contains("A", texts);
        Assert.Contains("one", texts);
        Assert.DoesNotContain("## Heading", texts);
        Assert.DoesNotContain("Paragraph with **bold**", texts);
        var runs = window.GetVisualDescendants().OfType<TextBlock>()
            .SelectMany(text => text.Inlines?.OfType<Run>() ?? Enumerable.Empty<Run>())
            .ToArray();
        Assert.Contains(runs, run => run.FontWeight == FontWeight.Bold && run.Text == "bold");
        Assert.Contains(runs, run => run.Text == "code" && run.FontFamily?.Name.Contains("mono", StringComparison.OrdinalIgnoreCase) == true);

        window.Close();
    }

    [AvaloniaFact]
    public async Task Boards_section_renders_columns_and_cards_and_returns_to_board_after_card_closes()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-board-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();
            var todoStatus = Guid.NewGuid();
            var doneStatus = Guid.NewGuid();
            var todoColumn = Guid.NewGuid();
            var doneColumn = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var firstTaskId = Guid.NewGuid();
            var secondTaskId = Guid.NewGuid();
            var statuses = new[]
            {
                new TaskerStatusSummary(todoStatus, "Todo", "#2684FF", "dashed"),
                new TaskerStatusSummary(doneStatus, "Done", "#36B37E", "done"),
            };
            var taskList = new TaskerTaskListData(
                statuses,
                [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [todoStatus, doneStatus])],
                [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                []);
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(
                    projectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(2, 1, 2, 1, 1, 1, 6),
                    [new TaskerBoardSummary(boardId, "Main board")]),
                null,
                taskList);
            var details = new TaskerTaskDetails(
                firstTaskId,
                projectId,
                "Board card task",
                "Board card description",
                Guid.NewGuid(),
                todoStatus,
                [new TaskerSeriesNumber(seriesId, 7)],
                new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
                "v1",
                [],
                []);
            var boardData = new TaskerBoardData(
                boardId,
                projectId,
                "Main board",
                [Guid.NewGuid()],
                [
                    new TaskerBoardColumnData(
                        todoColumn,
                        "Todo",
                        [todoStatus],
                        null,
                        [
                            new TaskerTaskSummary(
                                firstTaskId,
                                "First visible board card",
                                todoStatus,
                                Guid.NewGuid(),
                                [new TaskerSeriesNumber(seriesId, 7)],
                                new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero)),
                            new TaskerTaskSummary(
                                secondTaskId,
                                "Second visible board card",
                                todoStatus,
                                Guid.NewGuid(),
                                [new TaskerSeriesNumber(seriesId, 8)],
                                new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero)),
                        ]),
                    new TaskerBoardColumnData(doneColumn, "Done", [doneStatus], "label:done", []),
                ]);
            var source = new FixedWorkspaceSource(snapshot, details)
            {
                BoardHandler = (_, _, id) => id == boardId ? boardData : null,
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Boards,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source,
                boardSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.IsBoardReady);
            Assert.True(vm.IsBoardScreenVisible);
            var boardScreen = window.FindControl<Grid>("BoardScreen")!;
            Assert.True(boardScreen.IsVisible);
            Assert.False(window.FindControl<ListBox>("TaskListBox")!.IsVisible);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Main board", texts);
            Assert.Contains("Todo", texts);
            Assert.Contains("Done", texts);
            Assert.Contains("First visible board card", texts);
            Assert.Contains("Second visible board card", texts);
            Assert.Contains("TSK-7", texts);
            Assert.Contains("label:done", texts);
            Assert.Contains("Cards 2", texts);

            await vm.OpenBoardTaskCommand.ExecuteAsync(firstTaskId);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.IsTaskCardVisible);
            Assert.False(boardScreen.IsVisible);
            Assert.Equal("Board card task", vm.TaskCardTitle);
            Assert.Equal("TSK-7", window.FindControl<TextBlock>("TaskCardReferenceText")!.Text);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Board card description", texts);

            await vm.CloseTaskCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.True(boardScreen.IsVisible);
            Assert.False(vm.IsTaskCardOpen);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("First visible board card", texts);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Create_task_sheet_opens_with_hotkey_shows_dynamic_fields_and_submits_with_ctrl_enter()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-create-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var statusSetId = Guid.NewGuid();
            var todoId = Guid.NewGuid();
            var doneId = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var noteFieldId = Guid.NewGuid();
            var flagFieldId = Guid.NewGuid();
            var dueFieldId = Guid.NewGuid();
            var priorityFieldId = Guid.NewGuid();
            var tagsFieldId = Guid.NewGuid();
            var priorityEnumId = Guid.NewGuid();
            var tagEnumId = Guid.NewGuid();
            var highId = Guid.NewGuid();
            var lowId = Guid.NewGuid();
            var tagAId = Guid.NewGuid();
            var tagBId = Guid.NewGuid();
            var createdId = Guid.NewGuid();
            var statuses = new[]
            {
                new TaskerStatusSummary(todoId, "Todo", "#2684FF", "dashed"),
                new TaskerStatusSummary(doneId, "Done", "#36B37E", "done"),
            };
            var taskList = new TaskerTaskListData(
                statuses,
                [new TaskerStatusSetSummary(statusSetId, "Default", [todoId, doneId])],
                [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                []);
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(
                    projectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(0, 0, 2, 1, 1, 1, 6),
                    []),
                null,
                taskList);
            var vocabulary = new TaskerTaskVocabulary(
                [
                    new TaskerTaskTypeSummary(
                        typeId,
                        "Task",
                        statusSetId,
                        [noteFieldId, flagFieldId, dueFieldId, priorityFieldId, tagsFieldId],
                        [
                            new TaskerTaskTypeField(noteFieldId, true),
                            new TaskerTaskTypeField(flagFieldId, false),
                            new TaskerTaskTypeField(dueFieldId, false),
                            new TaskerTaskTypeField(priorityFieldId, false),
                            new TaskerTaskTypeField(tagsFieldId, false),
                        ]),
                ],
                [
                    new TaskerFieldDefinition(noteFieldId, "Note", "string", false, null),
                    new TaskerFieldDefinition(flagFieldId, "Flag", "bool", false, null),
                    new TaskerFieldDefinition(dueFieldId, "Due", "date", false, null),
                    new TaskerFieldDefinition(priorityFieldId, "Priority", "enum", false, priorityEnumId),
                    new TaskerFieldDefinition(tagsFieldId, "Tags", "enum", true, tagEnumId),
                ],
                [
                    new TaskerFieldEnum(
                        priorityEnumId,
                        "Priority",
                        [new TaskerFieldEnumValue(highId, "High"), new TaskerFieldEnumValue(lowId, "Low")]),
                    new TaskerFieldEnum(
                        tagEnumId,
                        "Tags",
                        [new TaskerFieldEnumValue(tagAId, "A"), new TaskerFieldEnumValue(tagBId, "B")]),
                ]);
            var created = new TaskerTaskDetails(
                createdId,
                projectId,
                "Headless created",
                "Body",
                typeId,
                todoId,
                [new TaskerSeriesNumber(seriesId, 1)],
                new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero),
                "v1",
                [],
                []);
            TaskerTaskDetails? sourceCreated = null;
            var source = new FixedWorkspaceSource(snapshot)
            {
                Vocabulary = vocabulary,
                OnCreateTask = (_, _, _) =>
                {
                    sourceCreated = created;
                    return created;
                },
            };
            source.Details = created;
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Tasks,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            var newTaskButton = window.FindControl<Button>("NewTaskButton")!;
            Assert.True(newTaskButton.IsVisible);
            Assert.True(newTaskButton.IsEnabled);
            Assert.Same(vm.OpenCreateTaskCommand, newTaskButton.Command);

            window.KeyPress(Key.N, RawInputModifiers.Control, PhysicalKey.N, "n");
            await WaitUntilAsync(() => vm.IsCreateTaskReady);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.IsCreateTaskOpen);
            Assert.True(vm.IsCreateTaskReady);
            var overlay = window.FindControl<Border>("CreateTaskOverlay")!;
            var form = window.FindControl<Grid>("CreateTaskForm")!;
            var titleBox = window.FindControl<TextBox>("CreateTaskTitleTextBox")!;
            var descriptionBox = window.FindControl<TextBox>("CreateTaskDescriptionTextBox")!;
            Assert.True(overlay.IsVisible);
            Assert.True(form.IsVisible);
            Assert.True(titleBox.IsVisible);
            Assert.True(descriptionBox.IsVisible);
            Assert.Equal(["Note *", "Flag", "Due", "Priority", "Tags"], vm.CreateTaskFields.Select(field => field.Label));
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Note *", texts);
            Assert.Contains("Priority", texts);
            Assert.Contains("Tags", texts);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBox>(), box => box.PlaceholderText == "yyyy-MM-dd");
            Assert.True(window.GetVisualDescendants().OfType<ToggleSwitch>().Count() >= 3);
            var seriesToggle = window.GetVisualDescendants().OfType<ToggleSwitch>()
                .Single(toggle => Equals(toggle.Content, "TSK"));
            Assert.True(seriesToggle.IsChecked == true);
            Assert.NotNull(seriesToggle.Theme);
            Assert.True(window.GetVisualDescendants().OfType<ComboBox>().Count() >= 3);

            titleBox.Text = "Headless task";
            descriptionBox.Text = "Body";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Headless task", vm.CreateTaskTitle);
            Assert.Equal("Body", vm.CreateTaskDescription);

            var noteBox = window.GetVisualDescendants().OfType<TextBox>()
                .Single(box => box.IsVisible && box.PlaceholderText == "Value");
            noteBox.Text = "  hello  ";
            var flagCheck = window.GetVisualDescendants().OfType<ToggleSwitch>()
                .Single(box => Equals(box.Content, "Flag"));
            flagCheck.IsChecked = true;
            var priorityCombo = window.GetVisualDescendants().OfType<ComboBox>()
                .Single(box => box.IsVisible && box.ItemsSource is IReadOnlyList<TaskFieldEditEnumOption>);
            var priorityField = vm.CreateTaskFields.Single(field => field.Name == "Priority");
            priorityCombo.SelectedItem = priorityField.EnumOptions.Single(option => option.Name == "High");
            var tagCheck = window.GetVisualDescendants().OfType<ToggleSwitch>()
                .Single(box => Equals(box.Content, "A"));
            tagCheck.IsChecked = true;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("  hello  ", vm.CreateTaskFields.Single(field => field.Name == "Note").Value);
            Assert.True(vm.CreateTaskFields.Single(field => field.Name == "Flag").BoolValue);
            Assert.Equal(highId.ToString("D"), priorityField.SelectedEnumOption!.Value);
            Assert.True(vm.CreateTaskFields.Single(field => field.Name == "Tags").EnumChoices
                .Single(choice => choice.Name == "A").IsSelected);
            var submitButton = window.FindControl<Button>("SubmitCreateTaskButton")!;
            Assert.True(submitButton.IsEnabled);
            Assert.Same(vm.SubmitCreateTaskCommand, submitButton.Command);
            Assert.True(window.FindControl<Button>("CancelCreateTaskButton")!.IsEnabled);

            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, "\r");
            await WaitUntilAsync(() => !vm.IsCreateTaskOpen && vm.IsTaskCardReady);
            Dispatcher.UIThread.RunJobs();

            var toastButton = window.FindControl<Button>("ToastButton")!;
            var toastText = window.FindControl<TextBlock>("ToastMessageText")!;
            Assert.True(vm.HasToastMessage);
            Assert.Equal("Created TSK-1", vm.ToastMessage);
            Assert.True(vm.IsToastSuccess);
            Assert.False(vm.IsToastFailure);
            Assert.True(toastButton.IsVisible);
            Assert.Equal("Created TSK-1", toastText.Text);

            var request = Assert.Single(source.CreateRequests);
            Assert.Equal("Headless task", request.Title);
            Assert.Equal("Body", request.Description);
            Assert.Equal(typeId, request.TypeId);
            Assert.Equal(todoId, request.StatusId);
            Assert.Equal([seriesId], request.SeriesIds);
            Assert.NotNull(request.Fields);
            var changes = request.Fields!.ToDictionary(change => change.FieldId, change => change.Values.ToArray());
            Assert.Equal(["hello"], changes[noteFieldId]);
            Assert.Equal(["true"], changes[flagFieldId]);
            Assert.Equal([highId.ToString("D")], changes[priorityFieldId]);
            Assert.Equal([tagAId.ToString("D")], changes[tagsFieldId]);
            Assert.DoesNotContain(dueFieldId, changes.Keys);
            Assert.False(overlay.IsVisible);
            Assert.Equal("Headless created", vm.TaskCardTitle);
            Assert.Equal("TSK-1", window.FindControl<TextBlock>("TaskCardReferenceText")!.Text);
            Assert.True(newTaskButton.IsVisible);
            Assert.Same(created, sourceCreated);

            await vm.CloseTaskCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            await vm.OpenCreateTaskCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(overlay.IsVisible);
            var discardOverlay = window.FindControl<Border>("CreateTaskDiscardOverlay")!;
            var keepEditingButton = window.FindControl<Button>("KeepEditingCreateTaskButton")!;
            var discardButton = window.FindControl<Button>("DiscardCreateTaskButton")!;
            Assert.False(discardOverlay.IsVisible);
            Assert.Same(vm.KeepEditingCreateTaskCommand, keepEditingButton.Command);
            Assert.Same(vm.DiscardCreateTaskCommand, discardButton.Command);
            vm.CreateTaskTitle = "Discard me";
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.HasCreateTaskDraft);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, string.Empty);
            await WaitUntilAsync(() => vm.IsCreateTaskDiscardConfirmOpen);
            Dispatcher.UIThread.RunJobs();

            Assert.True(discardOverlay.IsVisible);
            Assert.True(overlay.IsVisible);
            Assert.True(vm.IsCreateTaskOpen);
            Assert.Equal("Discard me", vm.CreateTaskTitle);
            Assert.Equal("Discard me", titleBox.Text);
            var discardTexts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Close without saving?", discardTexts);
            Assert.Contains("What you entered in the new task will be lost.", discardTexts);
            Assert.Contains("Keep editing", discardTexts);
            Assert.Contains("Close without saving", discardTexts);
            Assert.True(keepEditingButton.IsEnabled);
            Assert.True(discardButton.IsEnabled);
            Assert.Same(keepEditingButton, window.FocusManager?.GetFocusedElement());

            // Esc in the confirmation is the "keep editing" action: the draft survives.
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, string.Empty);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsCreateTaskDiscardConfirmOpen);
            Assert.True(vm.IsCreateTaskOpen);
            Assert.Equal("Discard me", vm.CreateTaskTitle);
            Assert.False(discardOverlay.IsVisible);
            Assert.True(overlay.IsVisible);

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, string.Empty);
            await WaitUntilAsync(() => vm.IsCreateTaskDiscardConfirmOpen);
            Dispatcher.UIThread.RunJobs();
            Assert.True(discardOverlay.IsVisible);
            discardButton.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsCreateTaskOpen);
            Assert.False(vm.IsCreateTaskDiscardConfirmOpen);
            Assert.False(overlay.IsVisible);
            Assert.False(discardOverlay.IsVisible);
            Assert.Equal(string.Empty, vm.CreateTaskTitle);
            Assert.False(vm.IsTaskCardOpen);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Create_task_sheet_shows_parent_and_link_controls_and_submits_selected_links()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-create-links-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var statusSetId = Guid.NewGuid();
            var todoId = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var blocksTypeId = Guid.NewGuid();
            var parentTypeId = Guid.NewGuid();
            var parentId = Guid.NewGuid();
            var blockerId = Guid.NewGuid();
            var createdId = Guid.NewGuid();
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(
                    projectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(0, 0, 1, 1, 1, 1, 6),
                    []),
                null,
                new TaskerTaskListData(
                    [new TaskerStatusSummary(todoId, "Todo", "#2684FF", "dashed")],
                    [new TaskerStatusSetSummary(statusSetId, "Default", [todoId])],
                    [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                    []));
            var vocabulary = new TaskerTaskVocabulary(
                [new TaskerTaskTypeSummary(typeId, "Task", statusSetId, [])],
                [],
                [],
                [
                    new TaskerLinkTypeSummary(
                        blocksTypeId, "Blocks", "blocks", "is blocked by", true, false, false),
                    new TaskerLinkTypeSummary(
                        parentTypeId, "Parent/Child", "includes", "is part of", false, true, false),
                ]);
            var createdAt = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
            var parentTask = new TaskerTaskSummary(
                parentId, "Parent task", todoId, typeId,
                [new TaskerSeriesNumber(seriesId, 12)], createdAt);
            var blocker = new TaskerTaskSummary(
                blockerId, "Blocker task", todoId, typeId,
                [new TaskerSeriesNumber(seriesId, 20)], createdAt);
            var created = new TaskerTaskDetails(
                createdId,
                projectId,
                "Headless linked",
                null,
                typeId,
                todoId,
                [new TaskerSeriesNumber(seriesId, 30)],
                createdAt,
                createdAt,
                "v1",
                [],
                [
                    new TaskerTaskLinkView(
                        parentTypeId, "Parent/Child", "inward", "is part of",
                        new TaskerLinkedTask(parentId, "Parent task", todoId, [new TaskerSeriesNumber(seriesId, 12)])),
                    new TaskerTaskLinkView(
                        blocksTypeId, "Blocks", "outward", "blocks",
                        new TaskerLinkedTask(blockerId, "Blocker task", todoId, [new TaskerSeriesNumber(seriesId, 20)])),
                ]);
            var source = new FixedWorkspaceSource(snapshot)
            {
                Vocabulary = vocabulary,
                Details = created,
                OnResolveReference = (_, _, reference) => reference switch
                {
                    "TSK-12" => parentTask,
                    "TSK-20" => blocker,
                    _ => null,
                },
                OnCreateTask = (_, _, _) => created,
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Tasks,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            await vm.OpenCreateTaskCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.IsCreateTaskReady);
            var parentBox = window.FindControl<TextBox>("CreateTaskParentTextBox")!;
            var parentSection = window.FindControl<StackPanel>("CreateTaskParentSection")!;
            var parentSelected = window.FindControl<Border>("CreateTaskParentSelected")!;
            var noHierarchy = window.FindControl<TextBlock>("CreateTaskNoHierarchyText")!;
            var parentAdd = window.FindControl<Button>("AddCreateTaskParentButton")!;
            var linkTypeCombo = window.FindControl<ComboBox>("CreateTaskLinkTypeComboBox")!;
            var linkTargetBox = window.FindControl<TextBox>("CreateTaskLinkTargetTextBox")!;
            var linkAdd = window.FindControl<Button>("AddCreateTaskLinkButton")!;
            var linkList = window.FindControl<ItemsControl>("CreateTaskLinksList")!;
            var noLinkTypes = window.FindControl<TextBlock>("CreateTaskNoLinkTypesText")!;
            Assert.True(parentSection.IsVisible);
            Assert.False(parentSelected.IsVisible);
            Assert.False(noHierarchy.IsVisible);
            Assert.True(parentBox.IsVisible);
            Assert.Same(vm.AddCreateTaskParentCommand, parentAdd.Command);
            Assert.True(linkTypeCombo.IsVisible);
            Assert.Equal(["blocks →", "← is blocked by"], vm.CreateTaskLinkOptions.Select(option => option.Label));
            Assert.Same(vm.CreateTaskLinkOptions[0], linkTypeCombo.SelectedItem);
            Assert.True(linkTargetBox.IsVisible);
            Assert.Same(vm.AddCreateTaskLinkCommand, linkAdd.Command);
            Assert.False(linkList.IsVisible);
            Assert.False(noLinkTypes.IsVisible);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Parent", texts);
            Assert.Contains("Links", texts);
            Assert.Contains("Link type", texts);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBox>(),
                box => box.PlaceholderText == "Task key (for example, TSK-5)");

            parentBox.Text = "TSK-12";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("TSK-12", vm.CreateTaskParentQuery);
            Assert.True(parentAdd.IsEnabled);
            await vm.AddCreateTaskParentCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.True(parentSelected.IsVisible);
            Assert.Equal(
                "TSK-12 — Parent task",
                window.FindControl<TextBlock>("CreateTaskParentText")!.Text);
            Assert.True(window.FindControl<Button>("RemoveCreateTaskParentButton")!.IsVisible);
            Assert.Equal(string.Empty, parentBox.Text);

            linkTargetBox.Text = "TSK-20";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("TSK-20", vm.CreateTaskLinkQuery);
            Assert.True(linkAdd.IsEnabled);
            await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.True(linkList.IsVisible);
            Assert.Same(vm.CreateTaskLinks, linkList.ItemsSource);
            Assert.Equal("blocks: TSK-20 — Blocker task", Assert.Single(vm.CreateTaskLinks).DisplayText);
            texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("blocks: TSK-20 — Blocker task", texts);
            var removeLinkButton = window.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Command == vm.RemoveCreateTaskLinkCommand);
            Assert.True(removeLinkButton.IsVisible);
            Assert.Equal(string.Empty, linkTargetBox.Text);
            Assert.True(window.FindControl<Button>("SubmitCreateTaskButton")!.IsEnabled);

            window.FindControl<TextBox>("CreateTaskTitleTextBox")!.Text = "Headless linked";
            Dispatcher.UIThread.RunJobs();
            await vm.SubmitCreateTaskCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            await WaitUntilAsync(() => !vm.IsCreateTaskOpen && vm.IsTaskCardOpen);

            var request = Assert.Single(source.CreateRequests);
            Assert.Equal("Headless linked", request.Title);
            Assert.NotNull(request.Links);
            Assert.Equal(2, request.Links!.Count);
            Assert.Equal(parentTypeId, request.Links[0].TypeId);
            Assert.Equal(parentId, request.Links[0].TaskId);
            Assert.False(request.Links[0].Outward);
            Assert.Equal(blocksTypeId, request.Links[1].TypeId);
            Assert.Equal(blockerId, request.Links[1].TaskId);
            Assert.True(request.Links[1].Outward);
            Assert.False(window.FindControl<Border>("CreateTaskOverlay")!.IsVisible);
            Assert.True(vm.IsTaskCardOpen);
            Assert.Equal("Headless linked", vm.TaskCardTitle);
            Assert.Equal(["is part of", "blocks"], vm.TaskCardLinks.Select(link => link.Name));
            Assert.Equal(["TSK-12", "TSK-20"], vm.TaskCardLinks.Select(link => link.Reference));
            Assert.Null(vm.CreateTaskParent);
            Assert.Empty(vm.CreateTaskLinks);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Create_task_sheet_uses_macos_plain_style_in_both_themes_and_small_window()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-create-parity-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var statusSetId = Guid.NewGuid();
            var todoId = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var noteFieldId = Guid.NewGuid();
            var flagFieldId = Guid.NewGuid();
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(
                    projectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(0, 0, 1, 1, 1, 1, 6),
                    []),
                null,
                new TaskerTaskListData(
                    [new TaskerStatusSummary(todoId, "Todo", "#2684FF", "dashed")],
                    [new TaskerStatusSetSummary(statusSetId, "Default", [todoId])],
                    [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                    []));
            var vocabulary = new TaskerTaskVocabulary(
                [
                    new TaskerTaskTypeSummary(
                        typeId,
                        "Task",
                        statusSetId,
                        [noteFieldId, flagFieldId],
                        [
                            new TaskerTaskTypeField(noteFieldId, false),
                            new TaskerTaskTypeField(flagFieldId, false),
                        ]),
                ],
                [
                    new TaskerFieldDefinition(noteFieldId, "Note", "string", false, null),
                    new TaskerFieldDefinition(flagFieldId, "Flag", "bool", false, null),
                ],
                [],
                [
                    new TaskerLinkTypeSummary(
                        Guid.NewGuid(), "Blocks", "blocks", "is blocked by", true, false, false),
                    new TaskerLinkTypeSummary(
                        Guid.NewGuid(), "Parent/Child", "includes", "is part of", false, true, false),
                ]);
            var source = new FixedWorkspaceSource(snapshot) { Vocabulary = vocabulary };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Tasks,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm, Width = 960, Height = 640 };
            window.Show();
            await vm.RefreshNowAsync();
            await vm.OpenCreateTaskCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            var sheet = window.FindControl<Border>("CreateTaskSheet")!;
            var header = window.FindControl<Border>("CreateTaskHeader")!;
            var footer = window.FindControl<Border>("CreateTaskFooter")!;
            var form = window.FindControl<Grid>("CreateTaskForm")!;
            var titleBox = window.FindControl<TextBox>("CreateTaskTitleTextBox")!;
            var descriptionBox = window.FindControl<TextBox>("CreateTaskDescriptionTextBox")!;
            var parentBox = window.FindControl<TextBox>("CreateTaskParentTextBox")!;
            var linkTargetBox = window.FindControl<TextBox>("CreateTaskLinkTargetTextBox")!;
            var statusCombo = window.FindControl<ComboBox>("CreateTaskStatusComboBox")!;
            var typeCombo = window.FindControl<ComboBox>("CreateTaskTypeComboBox")!;
            var linkTypeCombo = window.FindControl<ComboBox>("CreateTaskLinkTypeComboBox")!;
            var mainScroll = window.FindControl<ScrollViewer>("CreateTaskMainScroll")!;
            var propertiesScroll = window.FindControl<ScrollViewer>("CreateTaskPropertiesScroll")!;
            var cancelButton = window.FindControl<Button>("CancelCreateTaskButton")!;
            var submitButton = window.FindControl<Button>("SubmitCreateTaskButton")!;

            // Sheet geometry mirrors TaskCreateView: 880x600 max, 40px header, 48px footer,
            // 290px properties column, an unframed left editor and a single hairline divider.
            Assert.Equal(880, sheet.MaxWidth);
            Assert.Equal(600, sheet.MaxHeight);
            Assert.Equal(new CornerRadius(12), sheet.CornerRadius);
            Assert.InRange(sheet.Bounds.Width, 800, 880.5);
            Assert.InRange(sheet.Bounds.Height, 500, 600.5);
            Assert.Equal(40, header.Bounds.Height);
            Assert.Equal(48, footer.Bounds.Height);
            Assert.Equal(new Thickness(0, 1, 0, 0), footer.BorderThickness);
            Assert.Equal(290, form.ColumnDefinitions[2].Width.Value);
            Assert.Equal(1, window.FindControl<Border>("CreateTaskColumnDivider")!.Width);

            AssertPlainTextBox(titleBox);
            AssertPlainTextBox(descriptionBox);
            AssertPlainTextBox(parentBox);
            AssertPlainTextBox(linkTargetBox);
            Assert.Contains("create-task-title", titleBox.Classes);
            Assert.Contains("create-task-description", descriptionBox.Classes);
            Assert.Contains("create-task-inline-input", parentBox.Classes);
            Assert.Contains("create-task-inline-input", linkTargetBox.Classes);
            Assert.Equal(90, descriptionBox.MinHeight);
            Assert.Equal(180, descriptionBox.MaxHeight);
            Assert.True(descriptionBox.AcceptsReturn);
            Assert.DoesNotContain("field-input", descriptionBox.Classes);

            AssertPlainCombo(statusCombo);
            AssertPlainCombo(typeCombo);
            AssertPlainCombo(linkTypeCombo);
            var fieldTextBox = window.GetVisualDescendants().OfType<TextBox>()
                .First(box => box.Classes.Contains("create-task-field-value") && box.IsVisible);
            AssertPlainTextBox(fieldTextBox);
            Assert.Contains("create-task-inline-input", fieldTextBox.Classes);

            var propertyRows = window.GetVisualDescendants().OfType<Border>()
                .Where(border => border.Classes.Contains("create-task-property-row"))
                .ToArray();
            Assert.True(propertyRows.Length >= 7, $"Expected property rows, got {propertyRows.Length}");
            Assert.All(propertyRows, row =>
            {
                Assert.Equal(default, row.BorderThickness);
                Assert.True(IsTransparent(row.Background));
                Assert.Equal(new Thickness(8, 5, 8, 5), row.Padding);
                Assert.True(row.MinHeight >= 30);
            });
            Assert.All(form.GetVisualDescendants().OfType<TextBox>(), box =>
                Assert.DoesNotContain("field-input", box.Classes));
            Assert.DoesNotContain(form.GetVisualDescendants().OfType<Button>(), button =>
                button.Classes.Contains("comment-secondary") || button.Classes.Contains("comment-danger"));
            Assert.Contains("create-task-cancel", cancelButton.Classes);
            Assert.Equal(default, cancelButton.BorderThickness);
            Assert.True(IsTransparent(cancelButton.Background));
            Assert.Contains("create-task-submit", submitButton.Classes);

            // Both themes flow through the existing design tokens.
            ThemeManager.Apply(AppTheme.Dark);
            Dispatcher.UIThread.RunJobs();
            var darkSheet = ColorOf(sheet.Background);
            var darkTitle = ColorOf(titleBox.Foreground);
            ThemeManager.Apply(AppTheme.Light);
            Dispatcher.UIThread.RunJobs();
            Assert.NotEqual(darkSheet, ColorOf(sheet.Background));
            Assert.NotEqual(darkTitle, ColorOf(titleBox.Foreground));
            AssertPlainCombo(statusCombo);
            AssertPlainCombo(typeCombo);
            AssertPlainCombo(linkTypeCombo);
            AssertPlainTextBox(titleBox);
            AssertPlainTextBox(descriptionBox);

            // At the minimum window size the sheet stays inside the overlay and both
            // columns remain scrollable instead of pushing the footer out.
            window.Width = 640;
            window.Height = 420;
            Dispatcher.UIThread.RunJobs();
            Assert.InRange(sheet.Bounds.Width, 500, 592.5);
            Assert.InRange(sheet.Bounds.Height, 300, 372.5);
            Assert.Equal(48, footer.Bounds.Height);
            Assert.True(footer.Bounds.Bottom <= sheet.Bounds.Height + 0.5,
                $"Footer {footer.Bounds} outside sheet {sheet.Bounds}");
            Assert.True(mainScroll.Viewport.Height > 0);
            Assert.True(propertiesScroll.Viewport.Height > 0);
            Assert.True(mainScroll.Extent.Height > mainScroll.Viewport.Height,
                $"Expected left column to scroll: extent {mainScroll.Extent.Height}, viewport {mainScroll.Viewport.Height}");
            Assert.Contains("create-task-plain", titleBox.Classes);
            Assert.Equal(default, titleBox.BorderThickness);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static bool IsTransparent(IBrush? brush)
    {
        return brush is null || brush is ISolidColorBrush { Color.A: 0 };
    }

    private static Color ColorOf(IBrush? brush)
    {
        return Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
    }

    private static void AssertPlainTextBox(TextBox box)
    {
        Assert.Contains("create-task-plain", box.Classes);
        Assert.Equal(default, box.BorderThickness);
        Assert.True(IsTransparent(box.Background), $"{box.Name} background is not transparent");
        var templateBorder = box.GetVisualDescendants().OfType<Border>()
            .FirstOrDefault(border => border.Name == "PART_BorderElement");
        Assert.NotNull(templateBorder);
        Assert.Equal(default, templateBorder!.BorderThickness);
        Assert.True(IsTransparent(templateBorder.Background));
    }

    private static void AssertPlainCombo(ComboBox combo)
    {
        Assert.Contains("create-task-menu", combo.Classes);
        Assert.Equal(default, combo.BorderThickness);
        Assert.Equal(24, combo.MinHeight);
        var templateBorder = combo.GetVisualDescendants().OfType<Border>()
            .FirstOrDefault(border => border.Name == "Background");
        Assert.NotNull(templateBorder);
        Assert.Equal(default, templateBorder!.BorderThickness);
        Assert.True(IsTransparent(templateBorder.Background));
    }

    [AvaloniaFact]
    public async Task Board_card_click_opens_and_pointer_drag_between_columns_moves_card()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-board-drag-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();
            var setId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var todoStatus = Guid.NewGuid();
            var doneStatus = Guid.NewGuid();
            var todoColumn = Guid.NewGuid();
            var doneColumn = Guid.NewGuid();
            var firstTaskId = Guid.NewGuid();
            var secondTaskId = Guid.NewGuid();
            var statuses = new[]
            {
                new TaskerStatusSummary(todoStatus, "Todo", "#2684FF", "dashed"),
                new TaskerStatusSummary(doneStatus, "Done", "#36B37E", "done"),
            };
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(
                    projectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(2, 1, 2, 1, 1, 1, 6),
                    [new TaskerBoardSummary(boardId, "Main board")]),
                null,
                new TaskerTaskListData(
                    statuses,
                    [new TaskerStatusSetSummary(setId, "Default", [todoStatus, doneStatus])],
                    [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                    []));
            var details = new TaskerTaskDetails(
                firstTaskId,
                projectId,
                "Board card task",
                "Board card description",
                typeId,
                todoStatus,
                [new TaskerSeriesNumber(seriesId, 7)],
                new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
                "v1",
                [],
                []);
            var createdAt = new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);
            var firstTask = new TaskerTaskSummary(
                firstTaskId,
                "First visible board card",
                todoStatus,
                typeId,
                [new TaskerSeriesNumber(seriesId, 7)],
                createdAt,
                Version: "v7",
                CreatedAt: createdAt);
            var secondTask = new TaskerTaskSummary(
                secondTaskId,
                "Second visible board card",
                todoStatus,
                typeId,
                [new TaskerSeriesNumber(seriesId, 8)],
                createdAt.AddHours(1),
                Version: "v3",
                CreatedAt: createdAt.AddHours(1));
            var moved = false;
            TaskerBoardData CurrentBoard()
            {
                var firstInDone = new TaskerTaskSummary(
                    firstTaskId,
                    "First visible board card",
                    doneStatus,
                    typeId,
                    [new TaskerSeriesNumber(seriesId, 7)],
                    createdAt,
                    Version: "v2",
                    CreatedAt: createdAt);
                return new TaskerBoardData(
                    boardId,
                    projectId,
                    "Main board",
                    [setId],
                    [
                        new TaskerBoardColumnData(
                            todoColumn,
                            "Todo",
                            [todoStatus],
                            null,
                            moved ? [secondTask] : [firstTask, secondTask],
                            [new TaskerBoardDropStatus(setId, todoStatus)]),
                        new TaskerBoardColumnData(
                            doneColumn,
                            "Done",
                            [doneStatus],
                            null,
                            moved ? [firstInDone] : [],
                            [new TaskerBoardDropStatus(setId, doneStatus)]),
                    ]);
            }

            var source = new FixedWorkspaceSource(snapshot, details)
            {
                BoardHandler = (_, _, _) => CurrentBoard(),
                MoveHandler = (_, columnId, taskId, version) =>
                {
                    Assert.Equal(doneColumn, columnId);
                    Assert.Equal(firstTaskId, taskId);
                    Assert.Equal("v7", version);
                    moved = true;
                    return new TaskerBoardMoveResult(firstTaskId, doneStatus, "v2", typeId);
                },
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Boards,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source,
                boardSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm, Width = 1200, Height = 800 };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            Button FindCard(Guid taskId) => window.GetVisualDescendants()
                .OfType<Button>()
                .Single(button => button.Classes.Contains("board-card") &&
                                  button.DataContext is BoardCardItem card &&
                                  card.TaskId == taskId);
            Border FindColumn(Guid columnId) => window.GetVisualDescendants()
                .OfType<Border>()
                .Single(border => border.Classes.Contains("board-column") &&
                                  border.DataContext is BoardColumnItem column &&
                                  column.Id == columnId);

            // A plain click is still a click: it opens the card and does not start a drag.
            var secondButton = FindCard(secondTaskId);
            var secondPoint = secondButton.TranslatePoint(
                new Point(secondButton.Bounds.Width / 2, secondButton.Bounds.Height / 2),
                window);
            Assert.NotNull(secondPoint);
            window.MouseDown(secondPoint.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(secondPoint.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            await WaitUntilAsync(() => vm.IsTaskCardOpen);
            Assert.Equal("Board card task", vm.TaskCardTitle);
            Assert.False(vm.IsBoardDragActive);
            await vm.CloseTaskCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            await WaitUntilAsync(() => vm.IsBoardReady && vm.IsBoardScreenVisible);

            var firstButton = FindCard(firstTaskId);
            var cardPoint = firstButton.TranslatePoint(
                new Point(firstButton.Bounds.Width / 2, firstButton.Bounds.Height / 2),
                window);
            Assert.NotNull(cardPoint);
            window.MouseDown(cardPoint.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(
                new Point(cardPoint.Value.X + 8, cardPoint.Value.Y + 2),
                RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.IsBoardDragActive);
            Assert.Equal(firstTaskId, vm.DraggingBoardTaskId);
            Assert.Contains("dragging", firstButton.Classes);
            var ghost = window.FindControl<Border>("BoardDragGhost")!;
            Assert.True(ghost.IsVisible);
            Assert.Equal("TSK-7", window.FindControl<TextBlock>("BoardDragGhostReference")!.Text);
            Assert.Equal("First visible board card", window.FindControl<TextBlock>("BoardDragGhostTitle")!.Text);

            var doneBorder = FindColumn(doneColumn);
            var donePoint = doneBorder.TranslatePoint(
                new Point(doneBorder.Bounds.Width / 2, doneBorder.Bounds.Height / 2),
                window);
            Assert.NotNull(donePoint);
            window.MouseMove(donePoint.Value, RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.BoardColumns[1].IsDropTarget);
            Assert.False(vm.BoardColumns[0].IsDropTarget);
            Assert.Contains("dropTarget", doneBorder.Classes);
            Assert.True(ghost.IsVisible);
            Assert.Empty(source.BoardMoves);

            window.MouseUp(donePoint.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            await WaitUntilAsync(() =>
                !vm.IsBoardMoveInProgress &&
                vm.BoardColumns[1].Cards.Any(card => card.TaskId == firstTaskId));

            Assert.False(ghost.IsVisible);
            Assert.False(vm.IsBoardDragActive);
            Assert.False(vm.IsTaskCardOpen);
            Assert.False(vm.IsBoardError);
            Assert.False(vm.IsBoardMoveError);
            Assert.Equal("TSK-7 → “Done”", vm.BoardMoveMessage);
            Assert.Equal("1", vm.BoardColumns[0].CountText);
            Assert.Equal("1", vm.BoardColumns[1].CountText);
            Assert.Equal("Cards 2", vm.BoardCardsCountText);
            var movedCard = vm.BoardColumns[1].Cards.Single(card => card.TaskId == firstTaskId);
            Assert.Equal(doneStatus, movedCard.StatusId);
            Assert.Equal("v2", movedCard.Version);
            Assert.False(movedCard.IsMoving);
            Assert.False(movedCard.IsDragging);
            var boardMove = Assert.Single(source.BoardMoves);
            Assert.Equal((boardId, doneColumn, firstTaskId, "v7"), boardMove);
            Assert.DoesNotContain("dropTarget", FindColumn(doneColumn).Classes);
            var message = window.FindControl<TextBlock>("BoardMoveMessageText")!;
            Assert.True(message.IsVisible);
            Assert.Equal("TSK-7 → “Done”", message.Text);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Board_card_move_menu_is_keyboard_and_uia_accessible_and_restores_focus()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-board-move-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();
            var setId = Guid.NewGuid();
            var otherSetId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var todoStatus = Guid.NewGuid();
            var doneStatus = Guid.NewGuid();
            var todoColumn = Guid.NewGuid();
            var doneColumn = Guid.NewGuid();
            var secondDoneColumn = Guid.NewGuid();
            var otherColumn = Guid.NewGuid();
            var firstTaskId = Guid.NewGuid();
            var secondTaskId = Guid.NewGuid();
            var statuses = new[]
            {
                new TaskerStatusSummary(todoStatus, "Todo", "#2684FF", "dashed"),
                new TaskerStatusSummary(doneStatus, "Done", "#36B37E", "done"),
            };
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(
                    projectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(2, 1, 2, 1, 1, 1, 6),
                    [new TaskerBoardSummary(boardId, "Main board")]),
                null,
                new TaskerTaskListData(
                    statuses,
                    [new TaskerStatusSetSummary(setId, "Default", [todoStatus, doneStatus])],
                    [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                    []));
            var details = new TaskerTaskDetails(
                firstTaskId,
                projectId,
                "Board card task",
                "Board card description",
                typeId,
                todoStatus,
                [new TaskerSeriesNumber(seriesId, 7)],
                new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
                "v1",
                [],
                []);
            var createdAt = new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);
            var firstTask = new TaskerTaskSummary(
                firstTaskId,
                "First visible board card",
                todoStatus,
                typeId,
                [new TaskerSeriesNumber(seriesId, 7)],
                createdAt,
                Version: "v7",
                CreatedAt: createdAt);
            var secondTask = new TaskerTaskSummary(
                secondTaskId,
                "Second visible board card",
                todoStatus,
                typeId,
                [new TaskerSeriesNumber(seriesId, 8)],
                createdAt.AddHours(1),
                Version: "v3",
                CreatedAt: createdAt.AddHours(1));
            var moved = false;
            TaskerBoardData CurrentBoard()
            {
                var firstInDone = new TaskerTaskSummary(
                    firstTaskId,
                    "First visible board card",
                    doneStatus,
                    typeId,
                    [new TaskerSeriesNumber(seriesId, 7)],
                    createdAt,
                    Version: "v2",
                    CreatedAt: createdAt);
                return new TaskerBoardData(
                    boardId,
                    projectId,
                    "Main board",
                    [setId],
                    [
                        new TaskerBoardColumnData(
                            todoColumn,
                            "Todo",
                            [todoStatus],
                            null,
                            moved ? [secondTask] : [firstTask, secondTask],
                            [new TaskerBoardDropStatus(setId, todoStatus)]),
                        new TaskerBoardColumnData(
                            doneColumn,
                            "Done",
                            [doneStatus],
                            null,
                            moved ? [firstInDone] : [],
                            [new TaskerBoardDropStatus(setId, doneStatus)]),
                        new TaskerBoardColumnData(
                            secondDoneColumn,
                            "Done",
                            [doneStatus],
                            null,
                            [],
                            [new TaskerBoardDropStatus(setId, doneStatus)]),
                        new TaskerBoardColumnData(
                            otherColumn,
                            "Other",
                            [doneStatus],
                            null,
                            [],
                            [new TaskerBoardDropStatus(otherSetId, doneStatus)]),
                    ]);
            }

            var moveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var moveGate = new TaskCompletionSource<TaskerBoardMoveResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var source = new FixedWorkspaceSource(snapshot, details)
            {
                Vocabulary = new TaskerTaskVocabulary(
                    [new TaskerTaskTypeSummary(typeId, "Task", setId, [])],
                    [],
                    []),
                BoardHandler = (_, _, _) => CurrentBoard(),
                MoveHandlerAsync = (_, columnId, taskId, version) =>
                {
                    Assert.Equal(doneColumn, columnId);
                    Assert.Equal(firstTaskId, taskId);
                    Assert.Equal("v7", version);
                    moved = true;
                    moveStarted.TrySetResult();
                    return moveGate.Task;
                },
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Boards,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source,
                boardSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm, Width = 1200, Height = 800 };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            Button FindCard(Guid taskId) => window.GetVisualDescendants()
                .OfType<Button>()
                .Single(button => button.Classes.Contains("board-card") &&
                                  button.DataContext is BoardCardItem card &&
                                  card.TaskId == taskId);
            Button FindMoveButton(Guid taskId) => window.GetVisualDescendants()
                .OfType<Button>()
                .Single(button => button.Classes.Contains("board-card-move") &&
                                  button.DataContext is BoardCardItem card &&
                                  card.TaskId == taskId);

            var moveButton = FindMoveButton(firstTaskId);
            Assert.True(moveButton.IsEffectivelyVisible);
            Assert.True(moveButton.IsEffectivelyEnabled);
            Assert.True(moveButton.Focusable);
            Assert.Equal("Move card TSK-7 “First visible board card”…", AutomationProperties.GetName(moveButton));
            var movePeer = ControlAutomationPeer.CreatePeerForElement(moveButton);
            Assert.Equal("Move card TSK-7 “First visible board card”…", movePeer.GetName());
            Assert.Equal(AutomationControlType.Button, movePeer.GetAutomationControlType());
            Assert.True(movePeer.IsControlElement());

            var contextFlyout = Assert.IsType<MenuFlyout>(FindCard(firstTaskId).ContextFlyout);
            Assert.Equal(2, contextFlyout.Items.Count);

            // Shift+F10 opens the same move choices as a keyboard context menu on the card.
            Assert.True(FindCard(firstTaskId).Focus());
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.F10, RawInputModifiers.Shift, PhysicalKey.F10, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(contextFlyout.IsOpen);
            var contextPresenter = Assert.IsType<MenuFlyoutPresenter>(contextFlyout.Popup.Child);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(
                ["Done — column 2 of 4", "Done — column 3 of 4"],
                Enumerable.Range(0, contextPresenter.ItemCount)
                    .Select(index => Assert.IsType<MenuItem>(contextPresenter.ContainerFromIndex(index)).Header));
            contextFlyout.Hide();
            Dispatcher.UIThread.RunJobs();

            var moveFlyout = Assert.IsType<MenuFlyout>(moveButton.Flyout);
            Assert.False(moveFlyout.IsOpen);

            // Keyboard: Tab reaches the move button and Enter opens its menu.
            Assert.True(moveButton.Focus());
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            Dispatcher.UIThread.RunJobs();

            Assert.True(moveFlyout.IsOpen);
            var presenter = Assert.IsType<MenuFlyoutPresenter>(moveFlyout.Popup.Child);
            Dispatcher.UIThread.RunJobs();
            var menuItems = Enumerable.Range(0, presenter.ItemCount)
                .Select(index => Assert.IsType<MenuItem>(presenter.ContainerFromIndex(index)))
                .ToArray();
            Assert.Equal(
                ["Done — column 2 of 4", "Done — column 3 of 4"],
                menuItems.Select(item => item.Header));
            Assert.All(menuItems, item =>
            {
                Assert.True(item.IsEffectivelyEnabled);
                Assert.Same(vm.MoveBoardCardCommand, item.Command);
                Assert.IsType<BoardMoveTargetItem>(item.CommandParameter);
                Assert.Equal(item.Header, ControlAutomationPeer.CreatePeerForElement(item).GetName());
            });
            Assert.DoesNotContain(menuItems, item => Equals(item.Header, "Todo"));
            Assert.DoesNotContain(menuItems, item => Equals(item.Header, "Other"));

            // Choosing a column from the menu goes through the VM move command.
            menuItems[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            // The real menu interaction handler closes the menu right after the click;
            // the synthetic click above only raises the event, so close it explicitly.
            moveFlyout.Hide();
            Dispatcher.UIThread.RunJobs();
            await moveStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // While the request is in flight both the buttons and the menus are disabled.
            Assert.True(vm.IsBoardMoveInProgress);
            Assert.False(moveButton.IsEffectivelyEnabled);
            Assert.False(FindMoveButton(secondTaskId).IsEffectivelyEnabled);
            Assert.True(FindCard(firstTaskId).Focus());
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.F10, RawInputModifiers.Shift, PhysicalKey.F10, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(contextFlyout.IsOpen);
            var busyPresenter = Assert.IsType<MenuFlyoutPresenter>(contextFlyout.Popup.Child);
            Dispatcher.UIThread.RunJobs();
            var busyItems = Enumerable.Range(0, busyPresenter.ItemCount)
                .Select(index => Assert.IsType<MenuItem>(busyPresenter.ContainerFromIndex(index)))
                .ToArray();
            Assert.Equal(2, busyItems.Length);
            Assert.All(busyItems, item => Assert.False(item.IsEffectivelyEnabled));
            contextFlyout.Hide();
            Dispatcher.UIThread.RunJobs();

            moveGate.SetResult(new TaskerBoardMoveResult(firstTaskId, doneStatus, "v2", typeId));
            await WaitUntilAsync(() =>
                !vm.IsBoardMoveInProgress &&
                vm.BoardColumns[1].Cards.Any(card => card.TaskId == firstTaskId));

            var boardMove = Assert.Single(source.BoardMoves);
            Assert.Equal((boardId, doneColumn, firstTaskId, "v7"), boardMove);
            Assert.False(vm.IsBoardMoveError);
            Assert.Equal("TSK-7 → “Done”", vm.BoardMoveMessage);
            Assert.Equal("1", vm.BoardColumns[0].CountText);
            Assert.Equal("1", vm.BoardColumns[1].CountText);
            Assert.Equal("Cards 2", vm.BoardCardsCountText);
            var movedCard = vm.BoardColumns[1].Cards.Single(card => card.TaskId == firstTaskId);
            Assert.Equal(doneStatus, movedCard.StatusId);
            Assert.Equal("v2", movedCard.Version);
            Assert.False(movedCard.IsMoving);
            Assert.True(movedCard.IsMoveEnabled);
            Assert.DoesNotContain(movedCard.MoveTargets, target => target.ColumnId == doneColumn);

            // After the refresh the card is a new control; keyboard focus follows the card.
            var movedButton = FindMoveButton(firstTaskId);
            await WaitUntilAsync(() => movedButton.IsFocused);
            Assert.True(movedButton.IsEffectivelyEnabled);

            // The main area of the card is still a plain "open" click.
            var mainButton = FindCard(firstTaskId);
            var mainPoint = mainButton.TranslatePoint(
                new Point(mainButton.Bounds.Width / 2, mainButton.Bounds.Height / 2),
                window);
            Assert.NotNull(mainPoint);
            window.MouseDown(mainPoint.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(mainPoint.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            await WaitUntilAsync(() => vm.IsTaskCardOpen);
            Assert.Equal("Board card task", vm.TaskCardTitle);
            Assert.False(vm.IsBoardDragActive);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Board_card_without_move_targets_disables_the_button_and_explains_in_menu()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-board-no-move-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var boardId = Guid.NewGuid();
            var setId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var todoStatus = Guid.NewGuid();
            var todoColumn = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var createdAt = new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(
                    projectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(1, 1, 1, 1, 1, 1, 6),
                    [new TaskerBoardSummary(boardId, "Main board")]),
                null,
                new TaskerTaskListData(
                    [new TaskerStatusSummary(todoStatus, "Todo", "#2684FF", "dashed")],
                    [new TaskerStatusSetSummary(setId, "Default", [todoStatus])],
                    [new TaskerSeriesSummary(seriesId, "Tasks", "TSK")],
                    []));
            var task = new TaskerTaskSummary(
                taskId,
                "Lonely board card",
                todoStatus,
                typeId,
                [new TaskerSeriesNumber(seriesId, 9)],
                createdAt,
                Version: "v1",
                CreatedAt: createdAt);
            var board = new TaskerBoardData(
                boardId,
                projectId,
                "Main board",
                [setId],
                [
                    new TaskerBoardColumnData(
                        todoColumn,
                        "Todo",
                        [todoStatus],
                        null,
                        [task],
                        [new TaskerBoardDropStatus(setId, todoStatus)]),
                ]);
            var source = new FixedWorkspaceSource(snapshot)
            {
                Vocabulary = new TaskerTaskVocabulary(
                    [new TaskerTaskTypeSummary(typeId, "Task", setId, [])],
                    [],
                    []),
                BoardHandler = (_, _, _) => board,
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Light,
                    Language = AppLanguage.En,
                    Section = AppSection.Boards,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source,
                boardSource: source);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm, Width = 1200, Height = 800 };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            var card = Assert.Single(Assert.Single(vm.BoardColumns).Cards);
            Assert.False(card.IsMoveEnabled);
            Assert.False(card.HasMoveTargets);
            var explanation = Assert.Single(card.MoveTargets);
            Assert.False(explanation.IsEnabled);
            Assert.Null(explanation.Command);
            Assert.Equal("No columns available to move to", explanation.Label);
            Assert.False(vm.MoveBoardCardCommand.CanExecute(explanation));

            var moveButton = window.GetVisualDescendants()
                .OfType<Button>()
                .Single(button => button.Classes.Contains("board-card-move") &&
                                  button.DataContext is BoardCardItem item &&
                                  item.TaskId == taskId);
            Assert.True(moveButton.IsEffectivelyVisible);
            Assert.False(moveButton.IsEffectivelyEnabled);
            Assert.Equal("Move card TSK-9 “Lonely board card”…", AutomationProperties.GetName(moveButton));

            var flyout = Assert.IsType<MenuFlyout>(moveButton.Flyout);
            flyout.ShowAt(moveButton);
            Dispatcher.UIThread.RunJobs();
            var presenter = Assert.IsType<MenuFlyoutPresenter>(flyout.Popup.Child);
            Dispatcher.UIThread.RunJobs();
            var placeholder = Assert.IsType<MenuItem>(presenter.ContainerFromIndex(0));
            Assert.Equal(1, presenter.ItemCount);
            Assert.Equal("No columns available to move to", placeholder.Header);
            Assert.False(placeholder.IsEffectivelyEnabled);
            Assert.Null(placeholder.Command);
            Assert.Equal(
                "No columns available to move to",
                ControlAutomationPeer.CreatePeerForElement(placeholder).GetName());
            flyout.Hide();

            Assert.False(vm.IsBoardMoveInProgress);
            Assert.Empty(source.BoardMoves);
            window.Close();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Live_status_indicator_reflects_sse_connection_and_fallback_states()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-live-indicator-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var taskList = new TaskerTaskListData(
                [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
                [new TaskerSeriesSummary(Guid.NewGuid(), "Tasks", "TSK")],
                [new TaskerTaskSummary(taskId, "Live task", statusId, Guid.NewGuid(), [], new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero))]);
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
            var source = new FixedWorkspaceSource(snapshot);
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source,
                liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            var indicator = window.FindControl<Border>("LiveStatusIndicator")!;
            var label = indicator.GetVisualDescendants().OfType<TextBlock>().Single();
            var dot = indicator.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Single();
            Assert.True(indicator.IsEffectivelyVisible);
            Assert.Contains("fallback", indicator.Classes);
            Assert.Equal("connecting…", label.Text);
            Assert.Equal(vm.LiveStatusTooltip, AutomationProperties.GetName(indicator));
            Assert.Equal(vm.LiveStatusTooltip, ToolTip.GetTip(indicator));
            Assert.Equal(Color.Parse("#E0A23B"), Assert.IsType<SolidColorBrush>(dot.Fill).Color);

            source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.Connected());
            await WaitUntilAsync(() => vm.IsLiveConnected);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("connected", indicator.Classes);
            Assert.DoesNotContain("fallback", indicator.Classes);
            Assert.DoesNotContain("offline", indicator.Classes);
            Assert.Equal("live", label.Text);
            Assert.Equal("Live SSE updates are active; background polling is paused", AutomationProperties.GetName(indicator));
            Assert.Equal(vm.LiveStatusTooltip, ToolTip.GetTip(indicator));
            Assert.Equal(Color.Parse("#4CB782"), Assert.IsType<SolidColorBrush>(dot.Fill).Color);

            source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.Disconnected());
            await WaitUntilAsync(() => !vm.IsLiveConnected);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("fallback", indicator.Classes);
            Assert.DoesNotContain("connected", indicator.Classes);
            Assert.Equal("reconnecting…", label.Text);
            Assert.Equal(
                "Live stream unavailable — fallback polling refreshes every 2 seconds",
                AutomationProperties.GetName(indicator));
            Assert.Equal(Color.Parse("#E0A23B"), Assert.IsType<SolidColorBrush>(dot.Fill).Color);

            source.Snapshot = snapshot with { State = TaskerDaemonState.Stopped };
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.True(indicator.IsEffectivelyVisible);
            Assert.Contains("offline", indicator.Classes);
            Assert.DoesNotContain("fallback", indicator.Classes);
            Assert.DoesNotContain("connected", indicator.Classes);
            Assert.Equal("no connection to the daemon", label.Text);
            Assert.Equal("No connection to the daemon — updates are unavailable", AutomationProperties.GetName(indicator));
            Assert.Equal(Color.Parse("#E5604D"), Assert.IsType<SolidColorBrush>(dot.Fill).Color);
            Assert.True(window.FindControl<TextBlock>("BreadcrumbSection")!.IsEffectivelyVisible);
            Assert.True(window.FindControl<Button>("NewTaskButton")!.IsEffectivelyVisible);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 100 && !condition(); attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(condition());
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
                if (index >= 0)
                {
                    var field = views[index];
                    views[index] = field with
                    {
                        Values = change.Values.ToArray(),
                        Texts = Texts(field.Type, field.EnumId, change.Values),
                    };
                }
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
                        id, definition.Name, definition.Type, definition.Multiple, false, "extra", [], [], definition.EnumId));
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

    [AvaloniaFact]
    public async Task Live_card_change_notice_keeps_drafts_and_updates_after_draft_is_cleared_or_reloaded()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-live-card-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var timestamp = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
            var taskList = new TaskerTaskListData(
                [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [statusId])],
                [],
                [new TaskerTaskSummary(taskId, "Live task", statusId, typeId, [], timestamp)]);
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(projectId, "Tasker", "v1", new TaskerProjectStats(1, 0, 1, 1, 1, 1, 1), []),
                null,
                taskList);
            var source = new FixedWorkspaceSource(snapshot)
            {
                Details = new TaskerTaskDetails(
                    taskId,
                    projectId,
                    "Original title",
                    null,
                    typeId,
                    statusId,
                    [],
                    timestamp,
                    timestamp,
                    "v1",
                    [],
                    []),
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: source,
                liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            try
            {
                await vm.RefreshNowAsync();
                Dispatcher.UIThread.RunJobs();
                source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.Connected());
                await WaitUntilAsync(() => vm.IsLiveConnected);
                await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
                Dispatcher.UIThread.RunJobs();
                Assert.True(vm.IsTaskCardReady);
                var banner = window.FindControl<Border>("TaskCardExternalChangeBanner")!;
                var keepButton = window.FindControl<Button>("KeepTaskCardDraftButton")!;
                var reloadButton = window.FindControl<Button>("ReloadTaskCardExternalButton")!;
                Assert.False(banner.IsEffectivelyVisible);

                vm.NewCommentDraft = "local draft";
                vm.TaskTitleDraft = "My local title";
                source.Details = source.Details! with { Title = "Remote title", Version = "v2" };
                source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                    new TaskerWorkspaceChange("task", projectId, taskId, null)));
                await WaitUntilAsync(() => vm.HasTaskCardExternalChangeNotice);
                Dispatcher.UIThread.RunJobs();

                Assert.True(banner.IsEffectivelyVisible);
                Assert.True(keepButton.IsEffectivelyVisible);
                Assert.True(reloadButton.IsEffectivelyVisible);
                Assert.Contains("Task changed elsewhere", banner.GetVisualDescendants().OfType<TextBlock>().Select(TextOf));
                Assert.Contains("Load latest", window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf));
                Assert.Contains("Keep draft", keepButton.Content?.ToString());
                Assert.Equal("Original title", vm.TaskCardTitle);
                Assert.Equal("My local title", vm.TaskTitleDraft);
                Assert.Equal("local draft", vm.NewCommentDraft);
                Assert.True(vm.HasPendingExternalTaskCardChange);

                keepButton.Command!.Execute(keepButton.CommandParameter);
                Dispatcher.UIThread.RunJobs();
                Assert.False(banner.IsEffectivelyVisible);
                Assert.True(vm.HasPendingExternalTaskCardChange);
                Assert.Equal("My local title", vm.TaskTitleDraft);
                Assert.Equal("local draft", vm.NewCommentDraft);
                Assert.Equal("Original title", vm.TaskCardTitle);

                vm.TaskTitleDraft = "Original title";
                vm.NewCommentDraft = string.Empty;
                await WaitUntilAsync(() => vm.TaskCardTitle == "Remote title");
                Dispatcher.UIThread.RunJobs();
                Assert.False(banner.IsEffectivelyVisible);
                Assert.False(vm.HasPendingExternalTaskCardChange);
                Assert.Equal(string.Empty, vm.NewCommentDraft);
                Assert.True(vm.IsTaskCardReady);

                vm.NewCommentDraft = "another local draft";
                source.Details = source.Details! with { Title = "Remote title v3", Version = "v3" };
                source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                    new TaskerWorkspaceChange("task", projectId, taskId, null)));
                await WaitUntilAsync(() => vm.HasTaskCardExternalChangeNotice);
                Dispatcher.UIThread.RunJobs();
                Assert.True(banner.IsEffectivelyVisible);
                reloadButton = window.FindControl<Button>("ReloadTaskCardExternalButton")!;
                reloadButton.Command!.Execute(reloadButton.CommandParameter);
                await WaitUntilAsync(() => vm.TaskCardTitle == "Remote title v3");
                Dispatcher.UIThread.RunJobs();
                Assert.False(banner.IsEffectivelyVisible);
                Assert.False(vm.HasPendingExternalTaskCardChange);
                Assert.Equal(string.Empty, vm.NewCommentDraft);
                Assert.Equal("Remote title v3", vm.TaskCardTitle);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private sealed class FixedWorkspaceSource :
        ITaskerWorkspaceSource,
        ITaskerTaskDetailSource,
        ITaskerBoardSource,
        ITaskerTaskListPager,
        ITaskerTaskTreeSource,
        ITaskerLiveSource
    {
        public Channel<TaskerLiveEvent> LiveChannel { get; } = Channel.CreateUnbounded<TaskerLiveEvent>();

        public int TaskDetailCalls { get; private set; }

        public async IAsyncEnumerable<TaskerLiveEvent> WatchAsync(
            string workspaceKey,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var liveEvent in LiveChannel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return liveEvent;
            }
        }

        public Func<Guid, Guid, string, TaskerTaskDetails>? OnUpdateStatus { get; set; }

        public Func<Guid, string, string, string, TaskerTaskDetails>? OnUpdateContent { get; set; }

        public Func<string, Guid, string, TaskerTaskSummary?>? OnResolveReference { get; set; }

        public List<TaskerTaskComment> Comments { get; } = [];

        public List<(Guid CommentId, string Body, string Version)> CommentUpdates { get; } = [];

        public TimeSpan CommentFetchDelay { get; set; }

        public Func<string, Guid, Guid, string, Guid?, Task<TaskerTaskComment>>? OnAddComment { get; set; }

        public Func<string, Guid, Guid, Guid, string, string, Task<TaskerTaskComment>>? OnUpdateComment { get; set; }

        public Func<string, Guid, Guid, Guid, string, Task>? OnDeleteComment { get; set; }

        public Func<string, Guid, Guid, TaskerBoardData?>? BoardHandler { get; set; }

        public Func<string, Guid, Guid, int, string?, TaskerBoardData?>? BoardPageHandler { get; set; }

        public Func<string, Guid, Guid, TaskerBoardData?>? BoardInfoHandler { get; set; }

        public Func<string, Guid, Guid, Guid, string?, int, int, TaskerBoardColumnPage>? ColumnTasksHandler { get; set; }

        public Func<string, Guid, IReadOnlyList<Guid>, int>? TaskCountHandler { get; set; }

        public Func<string, Guid, IReadOnlyList<Guid>, int, int, TaskerBoardColumnPage>? TasksByTypesHandler
            { get; set; }

        public Func<string, Guid, TaskerBoardDraft, TaskerBoardSummary>? CreateBoardHandler { get; set; }

        public Func<string, Guid, Guid, TaskerBoardDraft, string, TaskerBoardSummary>? UpdateBoardHandler { get; set; }

        public Func<string, Guid, Guid, string, bool>? DeleteBoardHandler { get; set; }

        public Func<Guid, Guid, Guid, string?, TaskerBoardMoveResult>? MoveHandler { get; set; }

        public Func<Guid, Guid, Guid, string?, Task<TaskerBoardMoveResult>>? MoveHandlerAsync { get; set; }

        public List<(Guid BoardId, Guid ColumnId, Guid TaskId, string? Version)> BoardMoves { get; } = [];

        public List<(Guid BoardId, int Limit, string? Query)> BoardPageCalls { get; } = [];

        public List<Guid> BoardInfoCalls { get; } = [];

        public List<(Guid BoardId, Guid ColumnId, string? Query, int Offset, int Limit)> ColumnPageCalls { get; } = [];

        public List<TaskerBoardDraft> CreatedBoards { get; } = [];

        public List<(Guid BoardId, TaskerBoardDraft Draft, string Version)> UpdatedBoards { get; } = [];

        public List<(Guid BoardId, string Version)> DeletedBoards { get; } = [];

        public TaskerWorkspaceSnapshot Snapshot { get; set; }

        public TaskerTaskDetails? Details { get; set; }

        public Dictionary<Guid, TaskerTaskDetails>? DetailsById { get; set; }

        public TaskerTaskVocabulary? Vocabulary { get; set; }

        public Func<Guid, IReadOnlyList<TaskerTaskFieldChange>, string, TaskerTaskDetails>? OnUpdateFields { get; set; }

        public Func<Guid, TaskerTaskFieldChanges, string, TaskerTaskDetails>? OnUpdateFieldChanges { get; set; }

        public Func<Guid, Guid, Guid?, string, TaskerTaskDetails>? OnUpdateType { get; set; }

        public Func<Guid, string, Task>? OnDeleteTask { get; set; }

        public Func<string, Guid, CancellationToken, Task<TaskerTaskListData?>>? OnLoadMoreTasks { get; set; }

        public Func<string, Guid, TaskerTaskListQuery, int, int, TaskerTaskTreePage?>? TaskTreeHandler { get; set; }

        public int LoadMoreCalls { get; private set; }

        public Func<string, Guid, TaskerCreateTaskRequest, TaskerTaskDetails>? OnCreateTask { get; set; }

        public List<TaskerCreateTaskRequest> CreateRequests { get; } = [];

        public FixedWorkspaceSource(TaskerWorkspaceSnapshot snapshot, TaskerTaskDetails? details = null)
        {
            Snapshot = snapshot;
            Details = details;
        }

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Snapshot);
        }

        public Task<TaskerTaskDetails?> GetTaskAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            CancellationToken cancellationToken = default)
        {
            TaskDetailCalls++;
            if (DetailsById is { } byId)
            {
                return Task.FromResult(byId.TryGetValue(taskId, out var details) ? details : null);
            }

            return Task.FromResult(Details);
        }

        public Task<TaskerTaskDetails> CreateTaskAsync(
            string workspaceKey,
            Guid projectId,
            TaskerCreateTaskRequest request,
            CancellationToken cancellationToken = default)
        {
            CreateRequests.Add(request);
            var handler = OnCreateTask ?? throw new TaskerApiException("No create task handler");
            return Task.FromResult(handler(workspaceKey, projectId, request));
        }

        public Task<TaskerBoardData?> GetBoardAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(BoardHandler?.Invoke(workspaceKey, projectId, boardId));
        }

        public Task<TaskerBoardData?> GetBoardPageAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            int columnLimit,
            string? query,
            CancellationToken cancellationToken = default)
        {
            BoardPageCalls.Add((boardId, columnLimit, query));
            if (BoardPageHandler is not null)
            {
                return Task.FromResult(BoardPageHandler(workspaceKey, projectId, boardId, columnLimit, query));
            }

            var data = BoardHandler?.Invoke(workspaceKey, projectId, boardId);
            if (data is null)
            {
                return Task.FromResult<TaskerBoardData?>(null);
            }

            return Task.FromResult<TaskerBoardData?>(data with
            {
                Columns = data.Columns.Select(column =>
                {
                    var total = column.TotalCount > 0 ? column.TotalCount : column.Tasks.Count;
                    return column with
                    {
                        TotalCount = total,
                        Tasks = column.Tasks.Take(columnLimit).ToArray(),
                    };
                }).ToArray(),
            });
        }

        public Task<TaskerBoardData?> GetBoardInfoAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            CancellationToken cancellationToken = default)
        {
            BoardInfoCalls.Add(boardId);
            if (BoardInfoHandler is not null)
            {
                return Task.FromResult(BoardInfoHandler(workspaceKey, projectId, boardId));
            }

            var data = BoardHandler?.Invoke(workspaceKey, projectId, boardId);
            if (data is null)
            {
                return Task.FromResult<TaskerBoardData?>(null);
            }

            return Task.FromResult<TaskerBoardData?>(data with
            {
                Columns = data.Columns.Select(column => column with
                {
                    TotalCount = column.TotalCount > 0 ? column.TotalCount : column.Tasks.Count,
                    Tasks = [],
                }).ToArray(),
            });
        }

        public Task<TaskerBoardColumnPage> GetBoardColumnTasksAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            Guid columnId,
            string? query,
            int offset,
            int limit,
            CancellationToken cancellationToken = default)
        {
            ColumnPageCalls.Add((boardId, columnId, query, offset, limit));
            if (ColumnTasksHandler is not null)
            {
                return Task.FromResult(ColumnTasksHandler(workspaceKey, projectId, boardId, columnId, query, offset, limit));
            }

            var data = BoardHandler?.Invoke(workspaceKey, projectId, boardId)
                ?? throw new TaskerApiException("The board was not found");
            var column = data.Columns.FirstOrDefault(item => item.Id == columnId)
                ?? throw new TaskerApiException("The column was not found");
            return Task.FromResult(new TaskerBoardColumnPage(
                column.Tasks.Skip(offset).Take(limit).ToArray(),
                column.TotalCount > 0 ? column.TotalCount : column.Tasks.Count,
                offset,
                limit));
        }

        public Task<int> GetProjectTaskCountAsync(
            string workspaceKey,
            Guid projectId,
            IReadOnlyList<Guid> typeIds,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(TaskCountHandler?.Invoke(workspaceKey, projectId, typeIds) ?? 0);
        }

        public Task<TaskerBoardColumnPage> GetProjectTasksByTypesAsync(
            string workspaceKey,
            Guid projectId,
            IReadOnlyList<Guid> typeIds,
            int offset,
            int limit,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(TasksByTypesHandler?.Invoke(workspaceKey, projectId, typeIds, offset, limit)
                ?? new TaskerBoardColumnPage([], 0, offset, limit));
        }

        public Task<TaskerBoardSummary> CreateBoardAsync(
            string workspaceKey,
            Guid projectId,
            TaskerBoardDraft draft,
            CancellationToken cancellationToken = default)
        {
            CreatedBoards.Add(draft);
            var handler = CreateBoardHandler ?? throw new TaskerApiException("No create board handler");
            return Task.FromResult(handler(workspaceKey, projectId, draft));
        }

        public Task<TaskerBoardSummary> UpdateBoardAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            TaskerBoardDraft draft,
            string version,
            CancellationToken cancellationToken = default)
        {
            UpdatedBoards.Add((boardId, draft, version));
            var handler = UpdateBoardHandler ?? throw new TaskerApiException("No update board handler");
            return Task.FromResult(handler(workspaceKey, projectId, boardId, draft, version));
        }

        public Task DeleteBoardAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            string version,
            CancellationToken cancellationToken = default)
        {
            DeletedBoards.Add((boardId, version));
            var handler = DeleteBoardHandler ?? throw new TaskerApiException("No delete board handler");
            return Task.FromResult(handler(workspaceKey, projectId, boardId, version));
        }

        public Task<TaskerBoardMoveResult> MoveTaskToBoardColumnAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            Guid columnId,
            Guid taskId,
            string? version,
            CancellationToken cancellationToken = default)
        {
            BoardMoves.Add((boardId, columnId, taskId, version));
            if (MoveHandlerAsync is not null)
            {
                return MoveHandlerAsync(boardId, columnId, taskId, version);
            }

            var handler = MoveHandler ?? throw new TaskerApiException("No board move handler");
            return Task.FromResult(handler(boardId, columnId, taskId, version));
        }

        public Task<TaskerTaskDetails> UpdateTaskStatusAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid statusId,
            string version,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(OnUpdateStatus!(taskId, statusId, version));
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
            return Task.FromResult(OnUpdateContent!(taskId, title, description, version));
        }

        public Task<TaskerTaskSummary?> ResolveTaskReferenceAsync(
            string workspaceKey,
            Guid projectId,
            string reference,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(OnResolveReference?.Invoke(workspaceKey, projectId, reference));
        }

        public async Task<IReadOnlyList<TaskerTaskComment>?> GetTaskCommentsAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            CancellationToken cancellationToken = default)
        {
            if (CommentFetchDelay > TimeSpan.Zero)
            {
                await Task.Delay(CommentFetchDelay, cancellationToken);
            }

            return Comments.ToArray();
        }

        public Task<TaskerTaskComment> AddTaskCommentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            string body,
            Guid? parentId = null,
            CancellationToken cancellationToken = default)
        {
            var handler = OnAddComment ?? throw new TaskerApiException("No add comment handler");
            return handler(workspaceKey, projectId, taskId, body, parentId);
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
            var handler = OnUpdateComment ?? throw new TaskerApiException("No update comment handler");
            return handler(workspaceKey, projectId, taskId, commentId, body, version);
        }

        public Task DeleteTaskCommentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid commentId,
            string version,
            CancellationToken cancellationToken = default)
        {
            var handler = OnDeleteComment ?? throw new TaskerApiException("No delete comment handler");
            return handler(workspaceKey, projectId, taskId, commentId, version);
        }

        public Task<TaskerTaskVocabulary?> GetTaskVocabularyAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Vocabulary);
        }

        public Task<TaskerTaskDetails> UpdateTaskFieldsAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            IReadOnlyList<TaskerTaskFieldChange> changes,
            string version,
            CancellationToken cancellationToken = default)
        {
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
            var handler = OnDeleteTask ?? throw new TaskerApiException("No task delete handler");
            return handler(taskId, version);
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

        public Task<TaskerTaskTreePage?> GetTaskTreeAsync(
            string workspaceKey,
            Guid projectId,
            TaskerTaskListQuery query,
            int offset,
            int limit,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(TaskTreeHandler?.Invoke(workspaceKey, projectId, query, offset, limit)
                ?? new TaskerTaskTreePage([], 0, 0, offset, limit));
    }
}
