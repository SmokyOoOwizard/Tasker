using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop.Tests;

public sealed partial class MainWindowHeadlessTests
{
    private static TaskerWorkspaceSnapshot ServerQueryHeadlessSnapshot(
        Guid projectId,
        IReadOnlyList<TaskerStatusSummary> statuses,
        params TaskerTaskSummary[] tasks)
    {
        var statusSet = new TaskerStatusSetSummary(Guid.NewGuid(), "Default", statuses.Select(status => status.Id).ToArray());
        var taskList = new TaskerTaskListData(statuses, [statusSet], [], tasks);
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
                new TaskerProjectStats(tasks.Length, 0, statuses.Count, 1, 1, 0, 6),
                []),
            null,
            taskList);
    }

    [AvaloniaFact]
    public async Task Task_list_query_bar_and_field_filter_editor_show_applied_state_errors_and_chips()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-list-query-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var todoId = Guid.NewGuid();
            var reviewId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var baselineOneId = Guid.NewGuid();
            var baselineTwoId = Guid.NewGuid();
            var filteredId = Guid.NewGuid();
            var estimateId = Guid.NewGuid();
            var statuses = new[]
            {
                new TaskerStatusSummary(todoId, "Todo", "#2684FF", ""),
                new TaskerStatusSummary(reviewId, "Review", "#E0A23B", ""),
            };
            var baseline = new[]
            {
                new TaskerTaskSummary(
                    baselineOneId,
                    "Baseline one",
                    todoId,
                    typeId,
                    [],
                    new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero)),
                new TaskerTaskSummary(
                    baselineTwoId,
                    "Baseline two",
                    reviewId,
                    typeId,
                    [],
                    new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero)),
            };
            var snapshot = ServerQueryHeadlessSnapshot(projectId, statuses, baseline);
            var vocabulary = new TaskerTaskVocabulary(
                [new TaskerTaskTypeSummary(typeId, "Bug", snapshot.TaskList!.StatusSets[0].Id, [])],
                [new TaskerFieldDefinition(estimateId, "Estimate", "int", false, null)],
                []);
            var workspace = new FixedWorkspaceSource(snapshot) { Vocabulary = vocabulary };
            var querySource = new TaskListQueryTestSource { Vocabulary = vocabulary };
            querySource.OnAnalyze = (_, _, text, _, _) => Task.FromResult<TaskerTaskQueryAnalysis?>(
                text.StartsWith(".Status", StringComparison.Ordinal)
                    ? new TaskerTaskQueryAnalysis(true, true, [], [])
                    : new TaskerTaskQueryAnalysis(
                        false,
                        false,
                        [new TaskerTaskQueryError("query.unexpected", "Unexpected token", [], 0, 1)],
                        []));
            querySource.OnFirstPage = (_, _, query, _, _) => Task.FromResult<TaskerTaskListData?>(
                query.Query is not null
                    ? new TaskerTaskListData(
                        statuses,
                        snapshot.TaskList!.StatusSets,
                        [],
                        [
                            new TaskerTaskSummary(
                                filteredId,
                                "Filtered task",
                                todoId,
                                typeId,
                                [],
                                new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero)),
                        ],
                        1)
                    : new TaskerTaskListData(
                        statuses,
                        snapshot.TaskList!.StatusSets,
                        [],
                        baseline,
                        baseline.Length));
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: workspace,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: querySource,
                taskSearchDebounce: TimeSpan.Zero);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            var queryBar = window.FindControl<Border>("TaskListQueryBar")!;
            var queryBox = window.FindControl<TextBox>("TaskListQueryTextBox")!;
            var clearQuery = window.FindControl<Button>("ClearTaskListQueryButton")!;
            var errorText = window.FindControl<TextBlock>("TaskListQueryErrorText")!;
            var sortButton = window.FindControl<Button>("TaskListSortButton")!;
            var filtersButton = window.FindControl<Button>("TaskListFiltersButton")!;
            var filtersPopover = window.FindControl<Border>("TaskListFiltersPopover")!;
            vm.ToggleTaskListFiltersPopoverCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var fieldFilterButton = window.FindControl<Button>("TaskListFieldFilterButton")!;
            var editor = window.FindControl<Border>("TaskListFieldFilterEditor")!;
            var valueBox = window.FindControl<TextBox>("TaskListFieldFilterValueBox")!;

            Assert.True(queryBar.IsVisible);
            Assert.True(queryBox.IsEnabled);
            Assert.Equal(string.Empty, queryBox.Text);
            Assert.False(vm.CanApplyTaskListQuery);
            Assert.False(clearQuery.IsVisible);
            Assert.False(errorText.IsVisible);
            Assert.True(fieldFilterButton.IsEnabled);
            Assert.True(filtersButton.IsVisible);
            Assert.True(filtersPopover.IsVisible);
            Assert.False(editor.IsVisible);
            Assert.True(sortButton.IsEnabled);
            Assert.Equal("Field…", fieldFilterButton.Content);
            Assert.Equal(2, vm.TaskListRows.Count(row => row.IsTask));

            vm.TaskListQueryText = "BadQuery";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("BadQuery", queryBox.Text);
            Assert.True(vm.CanApplyTaskListQuery);
            Assert.True(clearQuery.IsVisible);
            queryBox.Focus();
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await WaitUntilAsync(() => vm.HasTaskListQueryError);
            Dispatcher.UIThread.RunJobs();

            Assert.True(errorText.IsVisible);
            Assert.Contains("Unexpected token", errorText.Text);
            Assert.Equal("BadQuery", queryBox.Text);
            Assert.Equal(2, vm.TaskListRows.Count(row => row.IsTask));
            Assert.True(sortButton.IsEnabled);

            vm.TaskListQueryText = ".Status == \"Todo\"";
            Dispatcher.UIThread.RunJobs();
            queryBox.Focus();
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await WaitUntilAsync(() => vm.TaskListRows.Count(row => row.IsTask) == 1 &&
                                       vm.TaskListRows.Single(row => row.IsTask).Title == "Filtered task");
            Dispatcher.UIThread.RunJobs();

            Assert.False(errorText.IsVisible);
            Assert.Equal(".Status == \"Todo\"", queryBox.Text);
            Assert.Equal("Filtered task", vm.TaskListRows.Single(row => row.IsTask).Title);
            Assert.False(sortButton.IsEnabled);
            Assert.True(clearQuery.IsVisible);

            await vm.ClearTaskListQueryCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(string.Empty, queryBox.Text);
            Assert.False(errorText.IsVisible);
            Assert.True(sortButton.IsEnabled);
            Assert.Equal(2, vm.TaskListRows.Count(row => row.IsTask));

            vm.ToggleTaskListFieldFilterEditorCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(editor.IsVisible);
            vm.SelectedTaskListFieldFilterField = vm.TaskListFieldFilterFieldOptions.Single(option => option.Name == "Estimate");
            vm.SelectedTaskListFieldFilterOperator =
                vm.TaskListFieldFilterOperatorOptions.Single(option => option.Value == ">=");
            vm.TaskListFieldFilterValueDraft = "3";
            Dispatcher.UIThread.RunJobs();
            Assert.True(valueBox.IsVisible);
            vm.AddTaskListFieldFilterCommand.Execute(null);
            await WaitUntilAsync(() => querySource.FirstPageRequests.Any(request =>
                request.Query.FieldFilters is ["Estimate>=3"]));
            Dispatcher.UIThread.RunJobs();

            var filterItem = Assert.Single(vm.TaskListFieldFilters);
            Assert.Equal("Estimate>=3", filterItem.Text);
            Assert.Equal("Fields: 1", fieldFilterButton.Content);
            Assert.True(window.GetVisualDescendants().OfType<TextBlock>().Any(text => TextOf(text) == "Estimate>=3"));
            Assert.Equal(
                ["Estimate>=3"],
                querySource.FirstPageRequests[^1].Query.FieldFilters);

            vm.RemoveTaskListFieldFilterCommand.Execute(filterItem);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.TaskListFieldFilters);
            Assert.Equal("Field…", fieldFilterButton.Content);
            Assert.DoesNotContain(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => TextOf(text) == "Estimate>=3");
            Assert.True(sortButton.IsEnabled);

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
}
