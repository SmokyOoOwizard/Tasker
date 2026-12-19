using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.ComponentModel;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop.Tests;

public sealed class SettingsCrudHeadlessTests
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

    private static Button ActionButton(MainWindow window, System.Windows.Input.ICommand command, object? parameter = null) =>
        window.GetVisualDescendants().OfType<Button>().Single(button =>
            ReferenceEquals(button.Command, command) && Equals(button.CommandParameter, parameter));

    private async Task<(MainWindow Window, MainWindowViewModel Vm, SettingsCrudStore Store)> OpenSettingsAsync(
        Action<SettingsCrudStore>? configure = null)
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "tasker-desktop-settings-ui-" + Guid.NewGuid().ToString("N"));
        var store = new SettingsCrudStore();
        configure?.Invoke(store);
        var source = new SettingsCrudTestSource(store);
        var vm = new MainWindowViewModel(
            new DesktopSettings
            {
                Theme = AppTheme.Dark,
                Language = AppLanguage.En,
                Section = AppSection.Tasks,
            },
            new DesktopSettingsStore(Path.Combine(directory, "desktop.json")),
            systemCulture: "en-US",
            workspaceSource: source,
            pollInterval: TimeSpan.FromHours(1),
            administrationSource: source);
        ThemeManager.Apply(vm.SelectedTheme);
        var window = new MainWindow { DataContext = vm };
        window.Show();
        await vm.RefreshNowAsync();
        Dispatcher.UIThread.RunJobs();
        vm.SelectSectionCommand.Execute(AppSection.Settings);
        await WaitUntilAsync(() => vm.IsSettingsReady);
        return (window, vm, store);
    }

    [AvaloniaFact]
    public async Task Settings_editor_overlay_creates_edits_and_deletes_status_with_keyboard_and_confirmation()
    {
        var (window, vm, store) = await OpenSettingsAsync();
        try
        {
            var settingsScreen = window.FindControl<Grid>("SettingsScreen")!;
            Assert.True(settingsScreen.IsVisible);
            var hint = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Project catalogs are editable; changes apply to all tasks in the project.", hint);
            Assert.DoesNotContain("Read-only lists; editing is not connected yet.", hint);

            var createStatusButton = ActionButton(window, vm.BeginCreateSettingsCommand, "statuses");
            Assert.True(createStatusButton.IsVisible);
            Assert.True(createStatusButton.IsEnabled);
            Assert.Equal("New status", AutomationProperties.GetName(createStatusButton));
            foreach (var kind in new[] { "statusSets", "taskTypes", "series", "fields", "enums", "linkTypes" })
            {
                var button = ActionButton(window, vm.BeginCreateSettingsCommand, kind);
                Assert.True(button.IsVisible);
                Assert.True(button.IsEnabled);
            }

            foreach (var section in vm.SettingsSections)
            {
                foreach (var row in section.Rows)
                {
                    var sectionEditButton = ActionButton(window, vm.EditSettingsRowCommand, row);
                    var sectionDeleteButton = ActionButton(window, vm.RequestDeleteSettingsRowCommand, row);
                    Assert.True(sectionEditButton.IsVisible);
                    Assert.True(sectionDeleteButton.IsVisible);
                    Assert.Equal("Edit", AutomationProperties.GetName(sectionEditButton));
                    Assert.Equal("Delete", AutomationProperties.GetName(sectionDeleteButton));
                }
            }

            createStatusButton.Command!.Execute(createStatusButton.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            var overlay = window.FindControl<Border>("SettingsEditorOverlay")!;
            var panel = window.FindControl<Border>("SettingsEditorPanel")!;
            var nameBox = window.FindControl<TextBox>("SettingsNameBox")!;
            var colorBox = window.FindControl<TextBox>("SettingsStatusColorBox")!;
            var iconBox = window.FindControl<ComboBox>("SettingsStatusIconBox")!;
            var descriptionBox = window.FindControl<TextBox>("SettingsStatusDescriptionBox")!;
            var selectedList = window.FindControl<ItemsControl>("SettingsStatusSetSelectedList")!;
            Assert.True(overlay.IsVisible);
            Assert.True(panel.IsVisible);
            Assert.Contains(panel, overlay.GetVisualDescendants());
            Assert.True(overlay.Bounds.Width >= window.Bounds.Width - 1);
            Assert.True(overlay.Bounds.Height >= window.Bounds.Height - 1);
            Assert.True(nameBox.IsFocused);
            Assert.Equal("New status", AutomationProperties.GetName(panel));
            Assert.Equal("Title", AutomationProperties.GetName(nameBox));
            var peer = ControlAutomationPeer.CreatePeerForElement(nameBox);
            Assert.NotNull(peer);
            Assert.Equal(AutomationControlType.Edit, peer!.GetAutomationControlType());
            Assert.True(colorBox.IsVisible);
            Assert.True(iconBox.IsVisible);
            Assert.True(descriptionBox.IsVisible);
            Assert.False(selectedList.IsVisible);
            var refreshButton = window.FindControl<Button>("RefreshSettingsButton")!;
            var refreshPoint = refreshButton.TranslatePoint(
                new Point(refreshButton.Bounds.Width / 2, refreshButton.Bounds.Height / 2), window);
            Assert.NotNull(refreshPoint);
            window.MouseDown(refreshPoint!.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(refreshPoint.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsSettingsEditorOpen);
            Assert.True(panel.IsVisible);
            Assert.True(nameBox.IsFocused);

            vm.SettingsNameDraft = "Review";
            vm.SettingsColorDraft = "#E0A23B";
            vm.SettingsDescriptionDraft = "Review step";
            vm.SettingsSelectedIconOption = vm.SettingsStatusIconOptions.Single(option => option.Value == "review");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Review", nameBox.Text);
            Assert.Equal("#E0A23B", colorBox.Text);
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await WaitUntilAsync(() => !vm.IsSettingsEditorOpen);
            Assert.False(overlay.IsVisible);
            Assert.False(panel.IsVisible);
            Assert.Contains(vm.SettingsSections[0].Rows, row => row.Title == "Review");
            var actionMessage = window.FindControl<TextBlock>("SettingsActionMessage")!;
            Assert.Equal("Status saved", actionMessage.Text);
            Assert.True(actionMessage.IsEffectivelyVisible);

            var reviewRow = vm.SettingsSections[0].Rows.Single(row => row.Title == "Review");
            var editButton = ActionButton(window, vm.EditSettingsRowCommand, reviewRow);
            editButton.Command!.Execute(editButton.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.True(overlay.IsVisible);
            Assert.True(nameBox.IsFocused);
            Assert.Equal("Review", nameBox.Text);
            Assert.Equal("Status", vm.SettingsEditorTitle);
            Assert.Equal("Save", vm.SettingsEditorSaveLabel);
            vm.SettingsNameDraft = "Should not save";
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(overlay.IsVisible);
            Assert.False(panel.IsVisible);
            Assert.Contains(vm.SettingsSections[0].Rows, row => row.Title == "Review");
            Assert.DoesNotContain(vm.SettingsSections[0].Rows, row => row.Title == "Should not save");

            var deleteButton = ActionButton(window, vm.RequestDeleteSettingsRowCommand, reviewRow);
            deleteButton.Command!.Execute(deleteButton.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            var deleteOverlay = window.FindControl<Border>("SettingsDeleteOverlay")!;
            var deletePanel = window.FindControl<Border>("SettingsDeletePanel")!;
            var cancelDelete = window.FindControl<Button>("CancelSettingsDeleteButton")!;
            Assert.True(deleteOverlay.IsVisible);
            Assert.True(deletePanel.IsVisible);
            Assert.Contains("Review", window.FindControl<TextBlock>("SettingsDeleteMessageText")!.Text);
            Assert.True(cancelDelete.IsFocused);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(deleteOverlay.IsVisible);
            Assert.Contains(store.Settings.Statuses, status => status.Name == "Review");

            deleteButton = ActionButton(window, vm.RequestDeleteSettingsRowCommand, reviewRow);
            deleteButton.Command!.Execute(deleteButton.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            var confirmDelete = window.FindControl<Button>("ConfirmSettingsDeleteButton")!;
            Assert.True(confirmDelete.IsVisible);
            confirmDelete.Command!.Execute(confirmDelete.CommandParameter);
            await WaitUntilAsync(() => !vm.IsSettingsDeleteOpen);
            Assert.False(deleteOverlay.IsVisible);
            Assert.DoesNotContain(store.Settings.Statuses, status => status.Name == "Review");
            Assert.DoesNotContain(vm.SettingsSections[0].Rows, row => row.Title == "Review");
            Assert.Equal("Status deleted", actionMessage.Text);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Settings_editor_shows_every_catalog_form_and_its_data_templates()
    {
        var (window, vm, store) = await OpenSettingsAsync();
        try
        {
            var overlay = window.FindControl<Border>("SettingsEditorOverlay")!;
            var panel = window.FindControl<Border>("SettingsEditorPanel")!;
            vm.BeginCreateSettingsCommand.Execute("statusSets");
            Dispatcher.UIThread.RunJobs();
            Assert.True(overlay.IsVisible);
            var availableList = window.FindControl<ItemsControl>("SettingsStatusSetAvailableList")!;
            Assert.True(availableList.IsVisible);
            var addStatusButton = availableList.GetVisualDescendants().OfType<Button>().First(button =>
                ReferenceEquals(button.Command, vm.AddSettingsStatusSetStatusCommand));
            addStatusButton.Command!.Execute(addStatusButton.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(vm.SettingsStatusSetSelected);
            Assert.True(window.FindControl<ItemsControl>("SettingsStatusSetSelectedList")!.IsVisible);
            vm.CloseSettingsEditorCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(overlay.IsVisible);

            vm.BeginCreateSettingsCommand.Execute("taskTypes");
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<ComboBox>("SettingsTypeStatusSetBox")!.IsVisible);
            Assert.True(window.FindControl<TextBox>("SettingsTypeDescriptionBox")!.IsVisible);
            Assert.False(window.FindControl<ItemsControl>("SettingsTypeFieldsSelectedList")!.IsVisible);
            var addFieldButton = window.FindControl<ItemsControl>("SettingsTypeFieldsAvailableList")!
                .GetVisualDescendants().OfType<Button>().First(button =>
                    ReferenceEquals(button.Command, vm.AddSettingsTypeFieldCommand));
            addFieldButton.Command!.Execute(addFieldButton.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(vm.SettingsTypeFieldSelected);
            Assert.True(window.FindControl<ItemsControl>("SettingsTypeFieldsSelectedList")!.IsVisible);
            var requiredCheck = window.GetVisualDescendants().OfType<CheckBox>().First(checkBox =>
                Equals(checkBox.Content, "required"));
            Assert.False(requiredCheck.IsChecked);
            requiredCheck.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.SettingsTypeFieldSelected[0].Required);
            vm.CloseSettingsEditorCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            vm.BeginCreateSettingsCommand.Execute("series");
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<TextBox>("SettingsSeriesPrefixBox")!.IsVisible);
            vm.CloseSettingsEditorCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            vm.BeginCreateSettingsCommand.Execute("fields");
            Dispatcher.UIThread.RunJobs();
            var fieldTypeBox = window.FindControl<ComboBox>("SettingsFieldTypeBox")!;
            var multipleCheck = window.FindControl<CheckBox>("SettingsFieldMultipleCheckBox")!;
            Assert.True(fieldTypeBox.IsVisible);
            Assert.True(multipleCheck.IsVisible);
            Assert.False(window.FindControl<ComboBox>("SettingsFieldEnumBox")!.IsEffectivelyVisible);
            vm.SettingsSelectedFieldTypeOption = vm.SettingsFieldTypeOptions.Single(option => option.Value == "enum");
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<ComboBox>("SettingsFieldEnumBox")!.IsEffectivelyVisible);
            Assert.Contains(vm.SettingsFieldEnumOptions, option => option.Id == store.EnumPriority);
            vm.CloseSettingsEditorCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            vm.BeginCreateSettingsCommand.Execute("enums");
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.FindControl<ItemsControl>("SettingsEnumValuesList")!.IsVisible);
            Assert.True(window.FindControl<TextBox>("SettingsEnumNewValueBox")!.IsVisible);
            vm.SettingsNameDraft = "Stage";
            vm.SettingsEnumNewValueDraft = "Draft";
            Dispatcher.UIThread.RunJobs();
            window.FindControl<Button>("SettingsEnumAddValueButton")!.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(vm.SettingsEnumValues);
            Assert.True(window.FindControl<ItemsControl>("SettingsEnumValuesList")!.IsVisible);
            vm.CloseSettingsEditorCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            vm.BeginCreateSettingsCommand.Execute("linkTypes");
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<TextBox>("SettingsLinkOutwardBox")!.IsVisible);
            Assert.True(window.FindControl<TextBox>("SettingsLinkInwardBox")!.IsVisible);
            var allowCycles = window.FindControl<CheckBox>("SettingsLinkAllowCyclesCheckBox")!;
            var hierarchical = window.FindControl<CheckBox>("SettingsLinkHierarchicalCheckBox")!;
            Assert.True(allowCycles.IsVisible);
            Assert.True(allowCycles.IsEnabled);
            Assert.True(hierarchical.IsVisible);
            hierarchical.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.SettingsLinkHierarchicalDraft);
            Assert.False(allowCycles.IsChecked);
            Assert.False(allowCycles.IsEnabled);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(overlay.IsVisible);
            Assert.False(panel.IsVisible);
            Assert.Empty(store.Calls);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Settings_cascade_dialog_maps_old_enum_values_and_returns_to_editor_on_escape()
    {
        var stageId = Guid.NewGuid();
        var openId = Guid.NewGuid();
        var closedId = Guid.NewGuid();
        var (window, vm, store) = await OpenSettingsAsync(store => store.Configure(settings => settings with
        {
            Enums =
            [
                .. settings.Enums,
                new TaskerSettingsEnum(
                    stageId,
                    "Stage",
                    [new TaskerFieldEnumValue(openId, "Open"), new TaskerFieldEnumValue(closedId, "Closed")],
                    "e2"),
            ],
        }));
        try
        {
            store.BeforeMutationDetailed = (operation, _, input, _) =>
                operation == "UpdateField" &&
                input is TaskerSettingsFieldEdit { Choice: null }
                    ? new TaskerApiException(
                        "Field “Priority” cannot be changed: 1 task has values that do not fit the new definition",
                        "field.conversionBlocked",
                        409)
                    : null;

            vm.EditSettingsRowCommand.Execute(vm.SettingsSections[4].Rows.Single(row => row.Title == "Priority"));
            Dispatcher.UIThread.RunJobs();
            var editorOverlay = window.FindControl<Border>("SettingsEditorOverlay")!;
            var enumBox = window.FindControl<ComboBox>("SettingsFieldEnumBox")!;
            vm.SettingsSelectedFieldEnumOption = vm.SettingsFieldEnumOptions.Single(option => option.Id == stageId);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(stageId, Assert.IsType<TaskFieldEnumOption>(enumBox.SelectedItem).Id);
            await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            var cascadeOverlay = window.FindControl<Border>("SettingsCascadeOverlay")!;
            var cascadePanel = window.FindControl<Border>("SettingsCascadePanel")!;
            var cascadeMode = window.FindControl<ComboBox>("SettingsCascadeModeBox")!;
            Assert.True(cascadeOverlay.IsVisible);
            Assert.True(cascadePanel.IsVisible);
            Assert.Contains(cascadePanel, cascadeOverlay.GetVisualDescendants());
            Assert.True(cascadeMode.IsFocused);
            Assert.Equal("Changing the type of field “Priority”", AutomationProperties.GetName(cascadePanel));
            Assert.Equal("Changing the type of field “Priority”", window.FindControl<TextBlock>("SettingsCascadeTitleText")!.Text);
            Assert.Equal("clear", Assert.IsType<SettingsCascadeModeOption>(cascadeMode.SelectedItem).Value);
            Assert.False(window.FindControl<ItemsControl>("SettingsFieldMappingList")!.IsEffectivelyVisible);
            Assert.True(editorOverlay.IsVisible);

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(cascadeOverlay.IsVisible);
            Assert.True(editorOverlay.IsVisible);
            Assert.True(vm.IsSettingsEditorOpen);
            Assert.Equal(stageId, vm.SettingsSelectedFieldEnumOption?.Id);

            await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(cascadeOverlay.IsVisible);
            vm.SettingsCascadeSelectedMode = vm.SettingsCascadeModeOptions.Single(option => option.Value == "map");
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<ItemsControl>("SettingsFieldMappingList")!.IsEffectivelyVisible);
            Assert.Equal(["High", "Low"], vm.SettingsFieldMappingDrafts.Select(row => row.FromText));
            vm.SettingsFieldMappingDrafts[0].SelectedTarget =
                vm.SettingsFieldMappingDrafts[0].TargetOptions.Single(option => option.Name == "Open");
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
            await WaitUntilAsync(() => !vm.IsSettingsEditorOpen && !vm.IsSettingsCascadeOpen);

            Assert.False(cascadeOverlay.IsVisible);
            Assert.False(editorOverlay.IsVisible);
            Assert.Equal(stageId, store.Settings.Fields.Single(field => field.Id == store.FieldPriority).EnumId);
            var appliedInput = Assert.IsType<TaskerSettingsFieldEdit>(
                store.Calls.Where(call => call.Operation == "UpdateField").Last().Input);
            Assert.NotNull(appliedInput.Choice);
            Assert.Equal(openId.ToString("D"), Assert.Single(appliedInput.Choice!.Mapping!).To);
            Assert.Equal("Field saved", vm.SettingsActionMessage);
        }
        finally
        {
            window.Close();
        }
    }
}
