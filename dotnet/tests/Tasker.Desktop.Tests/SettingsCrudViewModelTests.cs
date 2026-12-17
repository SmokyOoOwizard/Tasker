using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Tests;

public sealed class SettingsCrudViewModelTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-desktop-settings-vm-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private async Task<(MainWindowViewModel Vm, SettingsCrudStore Store, SettingsCrudTestSource Source)> ReadyAsync()
    {
        var store = new SettingsCrudStore();
        var source = new SettingsCrudTestSource(store);
        var vm = new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Settings },
            new DesktopSettingsStore(Path.Combine(_directory, "desktop.json")),
            systemCulture: "en-US",
            workspaceSource: source,
            pollInterval: TimeSpan.FromHours(1),
            administrationSource: source);
        await vm.RefreshNowAsync();
        Assert.True(vm.IsSettingsReady);
        Assert.True(vm.CanEditSettings);
        Assert.Equal("Project catalogs are editable; changes apply to all tasks in the project.", vm.SettingsReadOnlyHint);
        return (vm, store, source);
    }

    private static InfoRowItem Row(MainWindowViewModel vm, int section, string title) =>
        vm.SettingsSections[section].Rows.Single(row => row.Title == title);

    [Fact]
    public async Task Status_status_set_and_task_type_crud_round_trip_with_versions_and_refresh()
    {
        var (vm, store, _) = await ReadyAsync();

        vm.BeginCreateSettingsCommand.Execute("statuses");
        Assert.True(vm.IsSettingsEditorOpen);
        Assert.True(vm.IsSettingsEditorStatuses);
        Assert.Equal("New status", vm.SettingsEditorTitle);
        Assert.Equal("Create", vm.SettingsEditorSaveLabel);
        vm.SettingsNameDraft = "Review";
        vm.SettingsColorDraft = "#E0A23B";
        vm.SettingsDescriptionDraft = "Review step";
        vm.SettingsSelectedIconOption = vm.SettingsStatusIconOptions.Single(option => option.Value == "review");
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);

        Assert.False(vm.IsSettingsEditorOpen);
        Assert.Equal("Status saved", vm.SettingsActionMessage);
        var created = store.Settings.Statuses.Single(status => status.Name == "Review");
        var createCall = store.Calls.Last();
        Assert.Equal("CreateStatus", createCall.Operation);
        var createInput = Assert.IsType<TaskerSettingsStatusEdit>(createCall.Input);
        Assert.Equal(("#E0A23B", "Review step", "review"), (createInput.Color, createInput.Description, createInput.Icon));
        Assert.Contains(vm.SettingsSections[0].Rows, row => row.Title == "Review" && row.Meta == "#E0A23B");

        var editRow = Row(vm, 0, "Review");
        vm.EditSettingsRowCommand.Execute(editRow);
        Assert.Equal("Status", vm.SettingsEditorTitle);
        Assert.Equal("Save", vm.SettingsEditorSaveLabel);
        Assert.Equal("Review", vm.SettingsNameDraft);
        Assert.Equal("#E0A23B", vm.SettingsColorDraft);
        vm.SettingsNameDraft = "Code review";
        vm.SettingsDescriptionDraft = "Updated";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);

        Assert.False(vm.IsSettingsEditorOpen);
        var updateCall = store.Calls.Last();
        Assert.Equal("UpdateStatus", updateCall.Operation);
        Assert.Equal(created.Version, updateCall.Version);
        Assert.Contains(store.Settings.Statuses, status => status.Name == "Code review");
        Assert.Contains(vm.SettingsSections[0].Rows, row => row.Title == "Code review" && row.Subtitle == "Updated");

        vm.RequestDeleteSettingsRowCommand.Execute(Row(vm, 0, "Code review"));
        Assert.True(vm.IsSettingsDeleteOpen);
        Assert.Contains("Code review", vm.SettingsDeleteMessage);
        await vm.ConfirmSettingsDeleteCommand.ExecuteAsync(null);
        Assert.False(vm.IsSettingsDeleteOpen);
        Assert.Equal("Status deleted", vm.SettingsActionMessage);
        Assert.DoesNotContain(store.Settings.Statuses, status => status.Name == "Code review");
        Assert.DoesNotContain(vm.SettingsSections[0].Rows, row => row.Title == "Code review");

        vm.BeginCreateSettingsCommand.Execute("statusSets");
        Assert.True(vm.IsSettingsEditorStatusSets);
        vm.SettingsNameDraft = "Flow";
        vm.AddSettingsStatusSetStatusCommand.Execute(vm.SettingsStatusSetAvailable.Single(item => item.Id == store.StatusDone));
        vm.AddSettingsStatusSetStatusCommand.Execute(vm.SettingsStatusSetAvailable.Single(item => item.Id == store.StatusTodo));
        Assert.Equal(["Done", "Todo"], vm.SettingsStatusSetSelected.Select(item => item.Name));
        vm.MoveSettingsStatusSetStatusUpCommand.Execute(vm.SettingsStatusSetSelected.Single(item => item.Id == store.StatusTodo));
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);

        Assert.Equal("Set saved", vm.SettingsActionMessage);
        var createdSet = store.Settings.StatusSets.Single(set => set.Name == "Flow");
        Assert.Equal([store.StatusTodo, store.StatusDone], createdSet.StatusIds);
        var setCreate = store.Calls.Last();
        Assert.Equal("CreateStatusSet", setCreate.Operation);
        var setInput = Assert.IsType<TaskerSettingsStatusSetEdit>(setCreate.Input);
        Assert.Equal([store.StatusTodo, store.StatusDone], setInput.StatusIds);

        vm.EditSettingsRowCommand.Execute(Row(vm, 1, "Flow"));
        vm.SettingsNameDraft = "Delivery";
        Assert.Equal(["Todo", "Done"], vm.SettingsStatusSetSelected.Select(item => item.Name));
        vm.MoveSettingsStatusSetStatusUpCommand.Execute(vm.SettingsStatusSetSelected.Single(item => item.Id == store.StatusDone));
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);

        var updatedSet = store.Settings.StatusSets.Single(set => set.Name == "Delivery");
        Assert.Equal([store.StatusDone, store.StatusTodo], updatedSet.StatusIds);
        Assert.Equal(createdSet.Version, store.Calls.Last().Version);

        vm.BeginCreateSettingsCommand.Execute("taskTypes");
        Assert.True(vm.IsSettingsEditorTaskTypes);
        vm.SettingsNameDraft = "Review task";
        vm.SettingsDescriptionDraft = "A type for reviews";
        vm.SettingsSelectedStatusSetOption = vm.SettingsStatusSetOptions.Single(option => option.Name == "Delivery");
        Assert.True(vm.SettingsTypeFieldsEmpty);
        vm.AddSettingsTypeFieldCommand.Execute(vm.SettingsTypeFieldAvailable.Single(item => item.FieldId == store.FieldPriority));
        Assert.Single(vm.SettingsTypeFieldSelected);
        vm.SettingsTypeFieldSelected[0].Required = true;
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);

        Assert.Equal("Type saved", vm.SettingsActionMessage);
        var createdType = store.Settings.TaskTypes.Single(type => type.Name == "Review task");
        Assert.Equal(updatedSet.Id, createdType.StatusSetId);
        Assert.Equal([new TaskerTaskTypeField(store.FieldPriority, true)], createdType.Fields);
        var typeInput = Assert.IsType<TaskerSettingsTaskTypeEdit>(store.Calls.Last().Input);
        Assert.Equal([new TaskerSettingsTaskTypeField(store.FieldPriority, true)], typeInput.Fields);

        vm.EditSettingsRowCommand.Execute(Row(vm, 2, "Review task"));
        Assert.Equal("Task type", vm.SettingsEditorTitle);
        Assert.Equal("Review task", vm.SettingsNameDraft);
        Assert.Equal("Delivery", vm.SettingsSelectedStatusSetOption?.Name);
        Assert.True(Assert.Single(vm.SettingsTypeFieldSelected).Required);
        vm.SettingsNameDraft = "Reviewed";
        vm.SettingsTypeFieldSelected[0].Required = false;
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);

        Assert.Equal(createdType.Version, store.Calls.Last().Version);
        var updatedType = store.Settings.TaskTypes.Single(type => type.Name == "Reviewed");
        Assert.False(Assert.Single(updatedType.Fields).Required);
        Assert.Equal("Type saved", vm.SettingsActionMessage);

        var createdTypeRow = Row(vm, 2, "Reviewed");
        vm.RequestDeleteSettingsRowCommand.Execute(createdTypeRow);
        Assert.Contains("Reviewed", vm.SettingsDeleteMessage);
        await vm.ConfirmSettingsDeleteCommand.ExecuteAsync(null);
        Assert.Equal("Type deleted", vm.SettingsActionMessage);
        Assert.DoesNotContain(store.Settings.TaskTypes, type => type.Name == "Reviewed");

        vm.RequestDeleteSettingsRowCommand.Execute(Row(vm, 1, "Delivery"));
        await vm.ConfirmSettingsDeleteCommand.ExecuteAsync(null);
        Assert.Equal("Set deleted", vm.SettingsActionMessage);
        Assert.DoesNotContain(store.Settings.StatusSets, set => set.Name == "Delivery");
    }

    [Fact]
    public async Task Series_field_enum_and_link_type_crud_round_trip_and_refresh()
    {
        var (vm, store, _) = await ReadyAsync();

        vm.BeginCreateSettingsCommand.Execute("series");
        Assert.True(vm.IsSettingsEditorSeries);
        vm.SettingsNameDraft = "Bugs";
        vm.SettingsPrefixDraft = "BUG";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Series saved", vm.SettingsActionMessage);
        Assert.Contains(store.Settings.Series, series => series.Name == "Bugs" && series.Prefix == "BUG");
        Assert.Contains(vm.SettingsSections[3].Rows, row => row.Title == "BUG" && row.Subtitle == "Bugs");

        vm.EditSettingsRowCommand.Execute(vm.SettingsSections[3].Rows.Single(row => row.Title == "BUG"));
        Assert.Equal("Bugs", vm.SettingsNameDraft);
        Assert.Equal("BUG", vm.SettingsPrefixDraft);
        vm.SettingsNameDraft = "Bug reports";
        vm.SettingsPrefixDraft = "BR";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Series saved", vm.SettingsActionMessage);
        Assert.Contains(store.Settings.Series, series => series.Name == "Bug reports" && series.Prefix == "BR");
        Assert.Contains(vm.SettingsSections[3].Rows, row => row.Title == "BR" && row.Subtitle == "Bug reports");

        vm.RequestDeleteSettingsRowCommand.Execute(vm.SettingsSections[3].Rows.Single(row => row.Title == "BR"));
        Assert.Contains("Bug reports", vm.SettingsDeleteMessage);
        await vm.ConfirmSettingsDeleteCommand.ExecuteAsync(null);
        Assert.Equal("Series deleted", vm.SettingsActionMessage);
        Assert.DoesNotContain(store.Settings.Series, series => series.Prefix == "BR");

        vm.BeginCreateSettingsCommand.Execute("fields");
        Assert.True(vm.IsSettingsEditorFields);
        vm.SettingsNameDraft = "TeamNote";
        vm.SettingsFieldMultipleDraft = true;
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Field saved", vm.SettingsActionMessage);
        var createdField = store.Settings.Fields.Single(item => item.Name == "TeamNote");
        Assert.Equal(("string", true, (Guid?)null), (createdField.Type, createdField.Multiple, createdField.EnumId));

        vm.EditSettingsRowCommand.Execute(Row(vm, 4, "TeamNote"));
        Assert.Equal("string", vm.SettingsSelectedFieldTypeOption?.Value);
        vm.SettingsSelectedFieldTypeOption = vm.SettingsFieldTypeOptions.Single(option => option.Value == "enum");
        Assert.True(vm.IsSettingsFieldEnum);
        Assert.Equal("Choose an enum (create one first if there are none)", vm.SettingsFieldEnumRequiredText);
        vm.SettingsSelectedFieldEnumOption = vm.SettingsFieldEnumOptions.Single(option => option.Id == store.EnumPriority);
        vm.SettingsFieldMultipleDraft = false;
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        var updatedField = store.Settings.Fields.Single(item => item.Name == "TeamNote");
        Assert.Equal(("enum", false, (Guid?)store.EnumPriority), (updatedField.Type, updatedField.Multiple, updatedField.EnumId));
        Assert.Equal(createdField.Version, store.Calls.Last().Version);
        Assert.Contains("enum “Priority”", Row(vm, 4, "TeamNote").Subtitle);

        vm.BeginCreateSettingsCommand.Execute("enums");
        Assert.True(vm.IsSettingsEditorEnums);
        vm.SettingsNameDraft = "Stage";
        vm.SettingsEnumNewValueDraft = "Draft\nReview\nDone";
        vm.AddSettingsEnumValueCommand.Execute(null);
        Assert.Equal(["Draft", "Review", "Done"], vm.SettingsEnumValues.Select(value => value.Name));
        Assert.Equal(string.Empty, vm.SettingsEnumNewValueDraft);
        vm.MoveSettingsEnumValueUpCommand.Execute(vm.SettingsEnumValues[2]);
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Enum saved", vm.SettingsActionMessage);
        var createdEnum = store.Settings.Enums.Single(item => item.Name == "Stage");
        Assert.Equal(["Draft", "Done", "Review"], createdEnum.Values.Select(value => value.Name));
        Assert.All(createdEnum.Values, value => Assert.NotEqual(Guid.Empty, value.Id));

        vm.EditSettingsRowCommand.Execute(Row(vm, 5, "Stage"));
        var firstValue = vm.SettingsEnumValues[0];
        var originalFirstId = firstValue.Id;
        firstValue.Name = "Drafting";
        vm.SettingsEnumNewValueDraft = "Published";
        vm.AddSettingsEnumValueCommand.Execute(null);
        vm.MoveSettingsEnumValueDownCommand.Execute(vm.SettingsEnumValues[0]);
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        var updatedEnum = store.Settings.Enums.Single(item => item.Name == "Stage");
        Assert.Equal(originalFirstId, updatedEnum.Values.Single(value => value.Name == "Drafting").Id);
        Assert.Equal(["Done", "Drafting", "Review", "Published"], updatedEnum.Values.Select(value => value.Name));
        Assert.Equal(createdEnum.Version, store.Calls.Last().Version);

        vm.RequestDeleteSettingsRowCommand.Execute(Row(vm, 5, "Stage"));
        await vm.ConfirmSettingsDeleteCommand.ExecuteAsync(null);
        Assert.Equal("Enum deleted", vm.SettingsActionMessage);
        Assert.DoesNotContain(store.Settings.Enums, item => item.Name == "Stage");

        vm.BeginCreateSettingsCommand.Execute("linkTypes");
        Assert.True(vm.IsSettingsEditorLinkTypes);
        vm.SettingsNameDraft = "Relates";
        vm.SettingsLinkOutwardDraft = "relates to";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Link type saved", vm.SettingsActionMessage);
        var createdLink = store.Settings.LinkTypes.Single(item => item.Name == "Relates");
        Assert.True(createdLink.IsSymmetric);
        Assert.Equal(createdLink.OutwardName, createdLink.InwardName);

        vm.EditSettingsRowCommand.Execute(Row(vm, 6, "Relates"));
        Assert.Equal("relates to", vm.SettingsLinkOutwardDraft);
        Assert.Equal("relates to", vm.SettingsLinkInwardDraft);
        vm.SettingsNameDraft = "Includes";
        vm.SettingsLinkOutwardDraft = "includes";
        vm.SettingsLinkInwardDraft = "is part of";
        vm.SettingsLinkAllowCyclesDraft = true;
        vm.SettingsLinkHierarchicalDraft = true;
        Assert.False(vm.SettingsLinkAllowCyclesDraft);
        Assert.False(vm.SettingsLinkAllowCyclesEnabled);
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        var updatedLink = store.Settings.LinkTypes.Single(item => item.Name == "Includes");
        Assert.True(updatedLink.Hierarchical);
        Assert.False(updatedLink.AllowCycles);
        Assert.False(updatedLink.IsSymmetric);
        Assert.Equal(createdLink.Version, store.Calls.Last().Version);

        vm.RequestDeleteSettingsRowCommand.Execute(Row(vm, 6, "Includes"));
        await vm.ConfirmSettingsDeleteCommand.ExecuteAsync(null);
        Assert.Equal("Link type deleted", vm.SettingsActionMessage);
        Assert.DoesNotContain(store.Settings.LinkTypes, item => item.Name == "Includes");

        vm.RequestDeleteSettingsRowCommand.Execute(Row(vm, 4, "TeamNote"));
        await vm.ConfirmSettingsDeleteCommand.ExecuteAsync(null);
        Assert.Equal("Field deleted", vm.SettingsActionMessage);
        Assert.DoesNotContain(store.Settings.Fields, item => item.Name == "TeamNote");
    }

    [Fact]
    public async Task Settings_crud_validates_names_prefixes_values_and_link_rules()
    {
        var (vm, store, _) = await ReadyAsync();

        vm.BeginCreateSettingsCommand.Execute("statuses");
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Enter a title", vm.SettingsEditorError);
        vm.SettingsNameDraft = "Todo";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("A status with this name already exists", vm.SettingsEditorError);
        vm.SettingsNameDraft = "Review";
        vm.SettingsColorDraft = "red";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Color must be in #RRGGBB format", vm.SettingsEditorError);
        Assert.Empty(store.Calls);
        Assert.True(vm.IsSettingsEditorOpen);
        vm.CloseSettingsEditorCommand.Execute(null);
        Assert.False(vm.IsSettingsEditorOpen);

        vm.BeginCreateSettingsCommand.Execute("statusSets");
        vm.SettingsNameDraft = "Empty";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Add at least one status", vm.SettingsEditorError);
        vm.CloseSettingsEditorCommand.Execute(null);

        vm.BeginCreateSettingsCommand.Execute("taskTypes");
        vm.SettingsNameDraft = "No set";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Choose a status set", vm.SettingsEditorError);
        vm.CloseSettingsEditorCommand.Execute(null);

        vm.BeginCreateSettingsCommand.Execute("series");
        vm.SettingsNameDraft = "Bugs";
        vm.SettingsPrefixDraft = "bad prefix";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Prefix: 1 to 20 Latin letters or digits", vm.SettingsEditorError);
        vm.SettingsPrefixDraft = "TSK";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Prefix “TSK” is already used in the project", vm.SettingsEditorError);
        vm.CloseSettingsEditorCommand.Execute(null);

        vm.BeginCreateSettingsCommand.Execute("fields");
        vm.SettingsNameDraft = "Bad Name";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Name: letters and digits only", vm.SettingsEditorError);
        vm.SettingsNameDraft = "Priority";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("A field with this name already exists", vm.SettingsEditorError);
        vm.SettingsNameDraft = "Other";
        vm.SettingsSelectedFieldTypeOption = vm.SettingsFieldTypeOptions.Single(option => option.Value == "enum");
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Choose an enum (create one first if there are none)", vm.SettingsEditorError);
        vm.CloseSettingsEditorCommand.Execute(null);

        vm.BeginCreateSettingsCommand.Execute("enums");
        vm.SettingsNameDraft = "Stage";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("At least one value is required", vm.SettingsEditorError);
        vm.SettingsEnumNewValueDraft = "One\none";
        vm.AddSettingsEnumValueCommand.Execute(null);
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Value “one” is duplicated", vm.SettingsEditorError);
        vm.CloseSettingsEditorCommand.Execute(null);

        vm.BeginCreateSettingsCommand.Execute("linkTypes");
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("Enter a name and the outward side", vm.SettingsEditorError);
        vm.SettingsNameDraft = "Includes";
        vm.SettingsLinkOutwardDraft = "includes";
        vm.SettingsLinkHierarchicalDraft = true;
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("A hierarchical type needs two different sides", vm.SettingsEditorError);
        vm.SettingsLinkInwardDraft = "includes";
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("A hierarchical type needs two different sides", vm.SettingsEditorError);
        vm.CloseSettingsEditorCommand.Execute(null);

        vm.EditSettingsRowCommand.Execute(Row(vm, 6, "Blocks"));
        vm.SettingsLinkInwardDraft = string.Empty;
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.Equal("The inward side of a directed link type cannot be cleared after creation.", vm.SettingsEditorError);
        Assert.True(vm.IsSettingsEditorOpen);
        vm.CloseSettingsEditorCommand.Execute(null);
        Assert.Empty(store.Calls);
    }

    [Fact]
    public async Task Settings_crud_delete_in_use_and_conflict_keep_confirmation_or_draft()
    {
        var (vm, store, _) = await ReadyAsync();

        vm.RequestDeleteSettingsRowCommand.Execute(Row(vm, 0, "Todo"));
        Assert.True(vm.IsSettingsDeleteOpen);
        await vm.ConfirmSettingsDeleteCommand.ExecuteAsync(null);
        Assert.True(vm.IsSettingsDeleteOpen);
        Assert.Contains("Status “Todo” is in use", vm.SettingsDeleteError);
        Assert.True(vm.CanCancelSettingsDelete);
        var loadCount = store.LoadCalls;
        Assert.Equal(loadCount, store.LoadCalls);
        vm.CancelSettingsDeleteCommand.Execute(null);
        Assert.False(vm.IsSettingsDeleteOpen);
        Assert.Contains(store.Settings.Statuses, status => status.Id == store.StatusTodo);

        vm.RequestDeleteSettingsRowCommand.Execute(Row(vm, 1, "Default"));
        await vm.ConfirmSettingsDeleteCommand.ExecuteAsync(null);
        Assert.True(vm.IsSettingsDeleteOpen);
        Assert.Contains("Status set “Default” is in use", vm.SettingsDeleteError);
        vm.CancelSettingsDeleteCommand.Execute(null);

        vm.RequestDeleteSettingsRowCommand.Execute(Row(vm, 4, "Priority"));
        await vm.ConfirmSettingsDeleteCommand.ExecuteAsync(null);
        Assert.True(vm.IsSettingsDeleteOpen);
        Assert.Contains("Field “Priority” is in use", vm.SettingsDeleteError);
        vm.CancelSettingsDeleteCommand.Execute(null);

        vm.RequestDeleteSettingsRowCommand.Execute(Row(vm, 5, "Priority"));
        await vm.ConfirmSettingsDeleteCommand.ExecuteAsync(null);
        Assert.True(vm.IsSettingsDeleteOpen);
        Assert.Contains("Enum “Priority” is in use", vm.SettingsDeleteError);
        vm.CancelSettingsDeleteCommand.Execute(null);

        vm.EditSettingsRowCommand.Execute(Row(vm, 0, "Todo"));
        var originalVersion = store.Settings.Statuses.Single(status => status.Id == store.StatusTodo).Version;
        vm.SettingsNameDraft = "To do";
        store.BeforeMutation = operation =>
        {
            if (operation != "UpdateStatus")
            {
                return null;
            }

            store.BumpStatusVersion(store.StatusTodo);
            store.BeforeMutation = null;
            return new TaskerApiException("Someone else modified this status", "entity.modified", 409);
        };
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.True(vm.IsSettingsEditorOpen);
        Assert.Equal("To do", vm.SettingsNameDraft);
        Assert.Equal("Someone else changed this item. Fresh data loaded — check the draft and try again.", vm.SettingsEditorError);
        var freshVersion = store.Settings.Statuses.Single(status => status.Id == store.StatusTodo).Version;
        Assert.NotEqual(originalVersion, freshVersion);
        Assert.True(vm.CanSaveSettingsEditor);

        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.False(vm.IsSettingsEditorOpen);
        var updates = store.Calls.Where(call => call.Operation == "UpdateStatus").ToArray();
        Assert.Equal(2, updates.Length);
        Assert.Equal(originalVersion, updates[0].Version);
        Assert.Equal(freshVersion, updates[1].Version);
        Assert.Equal("To do", store.Settings.Statuses.Single(status => status.Id == store.StatusTodo).Name);
        Assert.Equal("Status saved", vm.SettingsActionMessage);

        vm.EditSettingsRowCommand.Execute(Row(vm, 6, "Blocks"));
        var linkVersion = store.Settings.LinkTypes.Single(link => link.Id == store.LinkBlocks).Version;
        vm.SettingsNameDraft = "Blocking";
        store.BeforeMutation = operation =>
            operation == "UpdateLinkType"
                ? new TaskerApiException("Server rejected the link", "validation.invalid", 400)
                : null;
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.True(vm.IsSettingsEditorOpen);
        Assert.Equal("Blocking", vm.SettingsNameDraft);
        Assert.Equal("Could not save: Server rejected the link", vm.SettingsEditorError);
        Assert.Equal(linkVersion, store.Settings.LinkTypes.Single(link => link.Id == store.LinkBlocks).Version);

        store.BeforeMutation = null;
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.False(vm.IsSettingsEditorOpen);
        Assert.Equal("Blocking", store.Settings.LinkTypes.Single(link => link.Id == store.LinkBlocks).Name);
    }
}
