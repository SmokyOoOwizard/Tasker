using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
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
    public async Task Field_editor_uses_date_picker_draft_rows_and_switch_controls()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-field-ux-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var projectId = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var setId = Guid.NewGuid();
            var taskId = Guid.NewGuid();
            var seriesId = Guid.NewGuid();
            var dateId = Guid.NewGuid();
            var tagsId = Guid.NewGuid();
            var colorsId = Guid.NewGuid();
            var flagId = Guid.NewGuid();
            var enumId = Guid.NewGuid();
            var redId = Guid.NewGuid();
            var blueId = Guid.NewGuid();
            var statuses = new[]
            {
                new TaskerStatusSummary(statusId, "Todo", "#2684FF", ""),
            };
            var series = new[] { new TaskerSeriesSummary(seriesId, "Tasks", "TSK") };
            var taskList = new TaskerTaskListData(
                statuses,
                [new TaskerStatusSetSummary(setId, "Set", [statusId])],
                series,
                [
                    new TaskerTaskSummary(
                        taskId, "Field UX task", statusId, typeId,
                        [new TaskerSeriesNumber(seriesId, 287)],
                        new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero)),
                ]);
            var snapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "test",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Tasker", "v1")],
                new TaskerProjectDetails(
                    projectId, "Tasker", "v1", new TaskerProjectStats(1, 0, 1, 1, 1, 1, 1), []),
                null,
                taskList);
            var details = new TaskerTaskDetails(
                taskId,
                projectId,
                "Field UX task",
                "Description",
                typeId,
                statusId,
                [new TaskerSeriesNumber(seriesId, 287)],
                new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
                "v1",
                [
                    new TaskerTaskFieldView(dateId, "Due", "date", false, false, "catalog", ["2026-12-20"], ["2026-12-20"]),
                    new TaskerTaskFieldView(tagsId, "Tags", "string", true, false, "catalog", ["a", "b"], ["a", "b"]),
                    new TaskerTaskFieldView(colorsId, "Colors", "enum", true, false, "catalog", [redId.ToString("D")], ["Red"], enumId),
                    new TaskerTaskFieldView(flagId, "Flag", "bool", false, false, "type", ["false"], ["false"]),
                ],
                []);
            var vocabulary = new TaskerTaskVocabulary(
                [new TaskerTaskTypeSummary(typeId, "Task", setId, [])],
                [],
                [
                    new TaskerFieldEnum(
                        enumId,
                        "Colors",
                        [new TaskerFieldEnumValue(redId, "Red"), new TaskerFieldEnumValue(blueId, "Blue")]),
                ]);
            FixedWorkspaceSource? source = null;
            source = new FixedWorkspaceSource(snapshot, details)
            {
                Vocabulary = vocabulary,
                OnUpdateFields = (_, changes, version) =>
                {
                    var update = Assert.Single(changes);
                    var values = update.Values.ToArray();
                    var texts = update.FieldId == colorsId
                        ? values.Select(value => value == redId.ToString("D") ? "Red" : "Blue").ToArray()
                        : values.ToArray();
                    source!.Details = source.Details! with
                    {
                        Version = "v" + (source.Details.Version.Length + 1),
                        FieldViews = source.Details.FieldViews
                            .Select(field => field.FieldId == update.FieldId
                                ? field with { Values = values, Texts = texts }
                                : field)
                            .ToArray(),
                    };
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
            var window = new MainWindow { DataContext = vm, Width = 1100, Height = 800 };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();
            await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
            Dispatcher.UIThread.RunJobs();
            TaskCardFieldEditorItem Item(Guid id) =>
                vm.TaskCardFieldEditors.Single(item => item.FieldId == id);

            var editorPanel = window.FindControl<Border>("TaskFieldEditorPanel")!;
            var editBox = window.FindControl<TextBox>("TaskFieldEditTextBox")!;
            var datePicker = window.FindControl<CalendarDatePicker>("TaskFieldEditDatePicker")!;
            var boolSwitch = window.FindControl<ToggleSwitch>("TaskFieldEditBoolCheckBox")!;
            Assert.NotNull(datePicker);
            Assert.NotNull(boolSwitch);

            vm.BeginTaskFieldEditCommand.Execute(Item(dateId));
            Dispatcher.UIThread.RunJobs();

            Assert.True(editorPanel.IsVisible);
            Assert.True(datePicker.IsVisible);
            Assert.False(editBox.IsVisible);
            Assert.Equal("yyyy-MM-dd", datePicker.CustomDateFormatString);
            Assert.Equal("2026-12-20", datePicker.SelectedDate?.ToString("yyyy-MM-dd"));
            datePicker.SelectedDate = new DateTime(2027, 2, 3);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("2027-02-03", vm.FieldEditDraft);
            await vm.SaveTaskFieldCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("2027-02-03", Item(dateId).Value);
            Assert.False(editorPanel.IsVisible);

            vm.BeginTaskFieldEditCommand.Execute(Item(tagsId));
            Dispatcher.UIThread.RunJobs();

            var draftsPanel = window.FindControl<StackPanel>("TaskFieldEditMultipleDraftsPanel")!;
            var draftsList = window.FindControl<ItemsControl>("TaskFieldEditDraftsList")!;
            Assert.True(draftsPanel.IsVisible);
            Assert.True(draftsList.IsVisible);
            Assert.False(editBox.IsVisible);
            Assert.False(datePicker.IsVisible);
            var draftBoxes = window.GetVisualDescendants().OfType<TextBox>()
                .Where(box => box.IsVisible && box.PlaceholderText == "Value")
                .ToArray();
            Assert.Equal(2, draftBoxes.Length);
            Assert.Equal(["a", "b"], draftBoxes.Select(box => box.Text));
            draftBoxes[0].Text = "alpha";
            draftBoxes[1].Text = "beta";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["alpha", "beta"], vm.FieldEditDrafts.Select(draft => draft.Value));
            await vm.SaveTaskFieldCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("alpha, beta", Item(tagsId).Value);

            vm.BeginTaskFieldEditCommand.Execute(Item(colorsId));
            Dispatcher.UIThread.RunJobs();

            var choices = window.GetVisualDescendants().OfType<ToggleSwitch>()
                .Where(toggle => toggle.IsVisible)
                .ToArray();
            Assert.Equal(2, choices.Length);
            var redSwitch = choices.Single(toggle => Equals(toggle.Content, "Red"));
            var blueSwitch = choices.Single(toggle => Equals(toggle.Content, "Blue"));
            Assert.True(redSwitch.IsChecked == true);
            Assert.False(blueSwitch.IsChecked == true);
            Assert.NotNull(redSwitch.Theme);
            Assert.True(redSwitch.Focusable);
            ClickFieldControl(window, blueSwitch);
            Dispatcher.UIThread.RunJobs();
            Assert.True(blueSwitch.IsChecked == true);
            Assert.True(vm.FieldEditEnumChoices.Single(choice => choice.Name == "Blue").IsSelected);
            Assert.True(blueSwitch.Focus());
            await WaitUntilAsync(() => blueSwitch.IsFocused);
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(blueSwitch.IsChecked == true);
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(blueSwitch.IsChecked == true);
            ThemeManager.Apply(AppTheme.Light);
            Dispatcher.UIThread.RunJobs();
            Assert.True(blueSwitch.IsChecked == true);
            Assert.True(blueSwitch.IsVisible);
            ThemeManager.Apply(AppTheme.Dark);
            Dispatcher.UIThread.RunJobs();
            await vm.SaveTaskFieldCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Red, Blue", Item(colorsId).Value);

            vm.BeginTaskFieldEditCommand.Execute(Item(flagId));
            Dispatcher.UIThread.RunJobs();
            Assert.True(boolSwitch.IsVisible);
            Assert.False(editBox.IsVisible);
            Assert.False(datePicker.IsVisible);
            Assert.False(draftsPanel.IsVisible);
            Assert.False(window.FindControl<ItemsControl>("TaskFieldEditEnumChoicesList")!.IsVisible);
            boolSwitch.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.FieldEditBoolDraft);
            await vm.SaveTaskFieldCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Yes", Item(flagId).Value);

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

    private static void ClickFieldControl(Window window, Control control)
    {
        var point = control.TranslatePoint(
            new Point(control.Bounds.Width / 2, control.Bounds.Height / 2),
            window);
        Assert.NotNull(point);
        window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
    }
}
