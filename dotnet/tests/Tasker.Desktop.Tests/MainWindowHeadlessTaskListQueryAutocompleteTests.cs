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
    [AvaloniaFact]
    public async Task Task_list_query_autocomplete_navigates_with_keyboard_and_enum_filter_uses_project_values()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-desktop-list-autocomplete-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var todoId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var baselineId = Guid.NewGuid();
            var levelId = Guid.NewGuid();
            var estimateId = Guid.NewGuid();
            var enumId = Guid.NewGuid();
            var statuses = new[] { new TaskerStatusSummary(todoId, "Todo", "#2684FF", "") };
            var snapshot = ServerQueryHeadlessSnapshot(
                projectId,
                statuses,
                [
                    new TaskerTaskSummary(
                        baselineId,
                        "Baseline task",
                        todoId,
                        typeId,
                        [],
                        new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero)),
                ]);
            var vocabulary = new TaskerTaskVocabulary(
                [new TaskerTaskTypeSummary(typeId, "Bug", snapshot.TaskList!.StatusSets[0].Id, [])],
                [
                    new TaskerFieldDefinition(levelId, "Level", "enum", false, enumId),
                    new TaskerFieldDefinition(estimateId, "Estimate", "int", false, null),
                ],
                [
                    new TaskerFieldEnum(
                        enumId,
                        "Levels",
                        [
                            new TaskerFieldEnumValue(Guid.NewGuid(), "High"),
                            new TaskerFieldEnumValue(Guid.NewGuid(), "Low"),
                        ]),
                ]);
            var workspace = new FixedWorkspaceSource(snapshot) { Vocabulary = vocabulary };
            var querySource = new TaskListQueryTestSource { Vocabulary = vocabulary };
            querySource.OnAnalyze = (_, _, text, _, _) =>
            {
                if (text == ".Sta")
                {
                    return Task.FromResult<TaskerTaskQueryAnalysis?>(
                        new TaskerTaskQueryAnalysis(
                            true,
                            false,
                            [],
                            [
                                new TaskerTaskQuerySuggestion("property", ".Status", ".Status ", 0, 4, 8, null),
                                new TaskerTaskQuerySuggestion("property", ".Series", ".Series ", 0, 4, 8, "series"),
                            ]));
                }

                if (text == "Bad")
                {
                    return Task.FromResult<TaskerTaskQueryAnalysis?>(
                        new TaskerTaskQueryAnalysis(
                            false,
                            false,
                            [new TaskerTaskQueryError("query.bad", "Broken token", [], 1, 2)],
                            []));
                }

                return Task.FromResult<TaskerTaskQueryAnalysis?>(
                    new TaskerTaskQueryAnalysis(true, false, [], []));
            };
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

            var queryBox = window.FindControl<TextBox>("TaskListQueryTextBox")!;
            var suggestionList = window.FindControl<Border>("TaskListQuerySuggestionList")!;
            var suggestionListBox = window.FindControl<ListBox>("TaskListQuerySuggestionListBox")!;
            var hintText = window.FindControl<TextBlock>("TaskListQueryHintText")!;
            var errorText = window.FindControl<TextBlock>("TaskListQueryErrorText")!;
            var fieldFilterButton = window.FindControl<Button>("TaskListFieldFilterButton")!;
            var editor = window.FindControl<Border>("TaskListFieldFilterEditor")!;
            var enumBox = window.FindControl<ComboBox>("TaskListFieldFilterEnumValueBox")!;
            var valueBox = window.FindControl<TextBox>("TaskListFieldFilterValueBox")!;

            queryBox.Focus();
            Dispatcher.UIThread.RunJobs();
            vm.TaskListQueryText = ".Sta";
            await WaitUntilAsync(() => vm.IsTaskListQuerySuggestionOpen && vm.TaskListQuerySuggestions.Count == 2);
            Dispatcher.UIThread.RunJobs();

            Assert.True(suggestionList.IsVisible);
            Assert.True(suggestionListBox.IsVisible);
            Assert.Contains("↑↓", hintText.Text);
            Assert.Equal(2, vm.TaskListQuerySuggestions.Count);
            Assert.Contains(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => TextOf(text) == ".Status");

            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, vm.SelectedTaskListQuerySuggestionIndex);
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, vm.SelectedTaskListQuerySuggestionIndex);
            window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, vm.SelectedTaskListQuerySuggestionIndex);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await WaitUntilAsync(() => vm.TaskListQueryText == ".Status ");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(".Status ", queryBox.Text);
            Assert.Empty(querySource.FirstPageRequests);

            vm.TaskListQueryText = ".Sta";
            await WaitUntilAsync(() => vm.IsTaskListQuerySuggestionOpen && vm.SelectedTaskListQuerySuggestionIndex is null);
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            await WaitUntilAsync(() => vm.TaskListQueryText == ".Status ");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(".Status ", queryBox.Text);
            Assert.Empty(querySource.FirstPageRequests);

            vm.TaskListQueryText = ".Sta";
            await WaitUntilAsync(() => vm.IsTaskListQuerySuggestionOpen);
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsTaskListQuerySuggestionOpen);
            Assert.False(suggestionList.IsVisible);
            Assert.Equal(".Sta", vm.TaskListQueryText);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await WaitUntilAsync(() => vm.TaskListQueryText.Length == 0);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(string.Empty, queryBox.Text);

            vm.TaskListQueryText = "Bad";
            await WaitUntilAsync(() => vm.HasTaskListQueryError && vm.TaskListQueryErrors.Count == 1);
            Dispatcher.UIThread.RunJobs();
            var error = Assert.Single(vm.TaskListQueryErrors);
            Assert.Equal(1, error.Start);
            Assert.Equal(2, error.End);
            Assert.True(errorText.IsVisible);
            Assert.Contains("Broken token", errorText.Text);
            Assert.Equal("Bad", vm.TaskListQueryText);

            await vm.ClearTaskListQueryCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.HasTaskListQueryError);

            vm.ToggleTaskListFiltersPopoverCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<Border>("TaskListFiltersPopover")!.IsVisible);

            vm.ToggleTaskListFieldFilterEditorCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(editor.IsVisible);
            vm.SelectedTaskListFieldFilterField =
                vm.TaskListFieldFilterFieldOptions.Single(option => option.Name == "Level");
            Dispatcher.UIThread.RunJobs();
            Assert.True(enumBox.IsVisible);
            Assert.False(valueBox.IsVisible);
            Assert.Equal(["High", "Low"], vm.TaskListFieldFilterValueOptions.Select(option => option.Label));
            vm.SelectedTaskListFieldFilterValueOption =
                vm.TaskListFieldFilterValueOptions.Single(option => option.Value == "High");
            Dispatcher.UIThread.RunJobs();
            vm.AddTaskListFieldFilterCommand.Execute(null);
            await WaitUntilAsync(() => querySource.FirstPageRequests.Any(request =>
                request.Query.FieldFilters is ["Level=High"]));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Level=High", Assert.Single(vm.TaskListFieldFilters).Text);
            Assert.Equal("Fields: 1", fieldFilterButton.Content);
            Assert.Contains(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => TextOf(text) == "Level=High");
            vm.SelectedTaskListFieldFilterField =
                vm.TaskListFieldFilterFieldOptions.Single(option => option.Name == "Estimate");
            Dispatcher.UIThread.RunJobs();
            Assert.False(enumBox.IsVisible);
            Assert.True(valueBox.IsVisible);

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
