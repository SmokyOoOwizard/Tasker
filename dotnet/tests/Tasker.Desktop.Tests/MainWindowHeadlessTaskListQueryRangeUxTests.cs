using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop.Tests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public async Task Task_list_query_error_range_is_underlined_and_date_own_fields_use_their_controls()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-query-range-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var todoId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var dueId = Guid.NewGuid();
            var statuses = new[] { new TaskerStatusSummary(todoId, "Todo", "#2684FF", "") };
            var snapshot = ServerQueryHeadlessSnapshot(
                projectId,
                statuses,
                [
                    new TaskerTaskSummary(
                        Guid.NewGuid(),
                        "Baseline task",
                        todoId,
                        typeId,
                        [],
                        new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero)),
                ]);
            var vocabulary = new TaskerTaskVocabulary(
                [new TaskerTaskTypeSummary(typeId, "Bug", snapshot.TaskList!.StatusSets[0].Id, [])],
                [new TaskerFieldDefinition(dueId, "Due", "date", false, null)],
                [],
                null,
                [new TaskerOwnField("Stage", "string", false, false, null)]);
            var workspace = new FixedWorkspaceSource(snapshot) { Vocabulary = vocabulary };
            var querySource = new TaskListQueryTestSource { Vocabulary = vocabulary };
            querySource.OnAnalyze = (_, _, text, _, _) =>
                text == "BadToken"
                    ? Task.FromResult<TaskerTaskQueryAnalysis?>(
                        new TaskerTaskQueryAnalysis(
                            false,
                            false,
                            [new TaskerTaskQueryError("query.bad", "Broken token", [], 1, 4)],
                            []))
                    : Task.FromResult<TaskerTaskQueryAnalysis?>(
                        new TaskerTaskQueryAnalysis(true, false, [], []));
            querySource.OnFirstPage = (_, _, _, _, _) => Task.FromResult<TaskerTaskListData?>(
                new TaskerTaskListData(
                    statuses,
                    snapshot.TaskList!.StatusSets,
                    [],
                    [new TaskerTaskSummary(
                        Guid.NewGuid(),
                        "Filtered field task",
                        todoId,
                        typeId,
                        [],
                        new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero))],
                    1));
            var vm = new MainWindowViewModel(
                new DesktopSettings { Theme = AppTheme.Dark, Language = AppLanguage.En, Section = AppSection.Tasks },
                store,
                systemCulture: "en-US",
                workspaceSource: workspace,
                pollInterval: TimeSpan.FromHours(1),
                taskDetailSource: querySource,
                taskSearchDebounce: TimeSpan.Zero,
                taskQueryDebounce: TimeSpan.Zero);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            var errorLayer = window.FindControl<Canvas>("TaskListQueryErrorLayer")!;
            var queryBox = window.FindControl<TextBox>("TaskListQueryTextBox")!;
            var editor = window.FindControl<Border>("TaskListFieldFilterEditor")!;
            var datePicker = window.FindControl<CalendarDatePicker>("TaskListFieldFilterDatePicker")!;
            var valueBox = window.FindControl<TextBox>("TaskListFieldFilterValueBox")!;
            var choiceBox = window.FindControl<ComboBox>("TaskListFieldFilterEnumValueBox")!;

            vm.TaskListQueryText = "BadToken";
            await WaitUntilAsync(() => vm.HasTaskListQueryError && vm.TaskListQueryErrors.Count == 1);
            Dispatcher.UIThread.RunJobs();

            var marks = errorLayer.Children.OfType<Border>().ToArray();
            var mark = Assert.Single(marks);
            Assert.Equal(2, mark.Height);
            Assert.True(mark.Width > 0);
            Assert.Equal(8, vm.TaskListQueryCursor);
            Assert.Equal("BadToken", queryBox.Text);
            Assert.True(window.FindControl<TextBlock>("TaskListQueryErrorText")!.IsVisible);
            Assert.False(errorLayer.IsHitTestVisible);

            vm.TaskListQueryText = "GoodToken";
            await WaitUntilAsync(() => !vm.HasTaskListQueryError);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(errorLayer.Children.OfType<Border>());
            Assert.False(vm.HasTaskListQueryError);
            Assert.Equal("GoodToken", queryBox.Text);
            Assert.Equal(9, vm.TaskListQueryCursor);

            await vm.ClearTaskListQueryCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(string.Empty, queryBox.Text);

            vm.ToggleTaskListFieldFilterEditorCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(editor.IsVisible);
            await WaitUntilAsync(() => vm.TaskListFieldFilterFieldOptions.Any(option => option.Name == "Stage"));
            vm.SelectedTaskListFieldFilterField =
                vm.TaskListFieldFilterFieldOptions.Single(option => option.Name == "Due");
            Dispatcher.UIThread.RunJobs();
            Assert.True(datePicker.IsVisible);
            Assert.False(valueBox.IsVisible);
            Assert.False(choiceBox.IsVisible);

            vm.TaskListFieldFilterDateValue = new DateTimeOffset(2027, 2, 3, 0, 0, 0, TimeSpan.Zero);
            Dispatcher.UIThread.RunJobs();
            vm.AddTaskListFieldFilterCommand.Execute(null);
            await WaitUntilAsync(() => querySource.FirstPageRequests.Any(request =>
                request.Query.FieldFilters is ["Due=2027-02-03"]));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal("Due=2027-02-03", Assert.Single(vm.TaskListFieldFilters).Text);

            vm.SelectedTaskListFieldFilterField =
                vm.TaskListFieldFilterFieldOptions.Single(option => option.Name == "Stage");
            Dispatcher.UIThread.RunJobs();
            Assert.False(datePicker.IsVisible);
            Assert.True(valueBox.IsVisible);
            Assert.Contains(
                vm.TaskListFieldFilterFieldOptions,
                option => option.Name == "Stage" && option.IsOwn && option.DisplayLabel.Contains("custom"));
            vm.TaskListFieldFilterValueDraft = "Ready";
            vm.AddTaskListFieldFilterCommand.Execute(null);
            await WaitUntilAsync(() => querySource.FirstPageRequests.Any(request =>
                request.Query.FieldFilters is ["Due=2027-02-03", "Stage=Ready"]));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(2, vm.TaskListFieldFilters.Count);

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
