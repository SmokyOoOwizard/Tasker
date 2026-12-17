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

    private async Task<(MainWindowViewModel Vm, SettingsCrudStore Store, SettingsCrudTestSource Source)> ReadyAsync(
        Action<SettingsCrudStore>? configure = null)
    {
        var store = new SettingsCrudStore();
        configure?.Invoke(store);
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
        Assert.False(vm.IsSettingsEditorOpen);
        Assert.Equal("Link type saved", vm.SettingsActionMessage);
        Assert.True(store.Settings.LinkTypes.Single(link => link.Id == store.LinkBlocks).IsSymmetric);
        var linkInput = Assert.IsType<TaskerSettingsLinkTypeEdit>(Assert.Single(store.Calls).Input);
        Assert.Equal(("Blocks", "blocks", "blocks"), (linkInput.Name, linkInput.OutwardName, linkInput.InwardName));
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

    [Fact]
    public async Task Field_enum_conversion_conflict_opens_choice_and_applies_mapping_without_losing_draft()
    {
        var stageId = Guid.NewGuid();
        var openId = Guid.NewGuid();
        var closedId = Guid.NewGuid();
        var (vm, store, _) = await ReadyAsync(store => store.Configure(settings => settings with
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
        store.BeforeMutationDetailed = (operation, _, input, _) =>
            operation == "UpdateField" &&
            input is TaskerSettingsFieldEdit { Choice: null }
                ? new TaskerApiException(
                    "Field “Priority” cannot be changed: 1 task has values that do not fit the new definition",
                    "field.conversionBlocked",
                    409)
                : null;

        vm.EditSettingsRowCommand.Execute(Row(vm, 4, "Priority"));
        Assert.True(vm.IsSettingsEditorOpen);
        vm.SettingsSelectedFieldEnumOption = vm.SettingsFieldEnumOptions.Single(option => option.Id == stageId);
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);

        Assert.True(vm.IsSettingsEditorOpen);
        Assert.True(vm.IsSettingsCascadeOpen);
        Assert.True(vm.IsSettingsCascadeFieldConversion);
        Assert.Contains("Priority", vm.SettingsCascadeTitle);
        Assert.Contains("conversion decision", vm.SettingsCascadeMessage);
        Assert.Equal(["clear", "map"], vm.SettingsCascadeModeOptions.Select(option => option.Value));
        Assert.Equal("clear", vm.SettingsCascadeSelectedMode?.Value);
        Assert.False(vm.IsSettingsCascadeMappingVisible);
        Assert.True(vm.CanCancelSettingsCascade);
        Assert.Equal(stageId, vm.SettingsSelectedFieldEnumOption?.Id);
        Assert.NotEqual(string.Empty, vm.SettingsEditorError);
        Assert.Equal(1, store.Calls.Count(call => call.Operation == "UpdateField"));

        vm.CancelSettingsCascadeCommand.Execute(null);
        Assert.False(vm.IsSettingsCascadeOpen);
        Assert.True(vm.IsSettingsEditorOpen);
        Assert.Equal(stageId, vm.SettingsSelectedFieldEnumOption?.Id);
        Assert.Equal("Could not save: " + "Field “Priority” cannot be changed: 1 task has values that do not fit the new definition", vm.SettingsEditorError);

        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);
        Assert.True(vm.IsSettingsCascadeOpen);
        Assert.Equal(["High", "Low"], vm.SettingsFieldMappingDrafts.Select(row => row.FromText));
        Assert.All(vm.SettingsFieldMappingDrafts, row =>
            Assert.Equal("by name, otherwise clear", row.SelectedTarget.Name));
        var highRow = vm.SettingsFieldMappingDrafts[0];
        Assert.Contains(highRow.TargetOptions, option => option.Name == "Open");
        Assert.Contains(highRow.TargetOptions, option => option.Name == "Closed");
        vm.SettingsCascadeSelectedMode = vm.SettingsCascadeModeOptions.Single(option => option.Value == "map");
        Assert.True(vm.IsSettingsCascadeMappingVisible);
        highRow.SelectedTarget = highRow.TargetOptions.Single(option => option.Name == "Open");
        await vm.ApplySettingsCascadeCommand.ExecuteAsync(null);

        Assert.False(vm.IsSettingsCascadeOpen);
        Assert.False(vm.IsSettingsEditorOpen);
        Assert.Equal("Field saved", vm.SettingsActionMessage);
        var updatedField = store.Settings.Fields.Single(field => field.Id == store.FieldPriority);
        Assert.Equal((stageId, false), (updatedField.EnumId, updatedField.Multiple));
        var updates = store.Calls.Where(call => call.Operation == "UpdateField").ToArray();
        Assert.Equal(3, updates.Length);
        Assert.Null(Assert.IsType<TaskerSettingsFieldEdit>(updates[0].Input).Choice);
        Assert.Null(Assert.IsType<TaskerSettingsFieldEdit>(updates[1].Input).Choice);
        var appliedInput = Assert.IsType<TaskerSettingsFieldEdit>(updates[2].Input);
        Assert.NotNull(appliedInput.Choice);
        Assert.True(appliedInput.Choice!.ClearUnconvertible);
        Assert.Null(appliedInput.Choice.Several);
        var mapping = Assert.Single(appliedInput.Choice.Mapping!);
        Assert.Equal(store.EnumHigh.ToString("D"), mapping.From);
        Assert.Equal(openId.ToString("D"), mapping.To);
    }

    [Theory]
    [InlineData("clear")]
    [InlineData("keepFirst")]
    public async Task Field_multiple_to_single_conflict_applies_selected_several_choice(string choice)
    {
        var (vm, store, _) = await ReadyAsync(store => store.Configure(settings => settings with
        {
            Fields = settings.Fields
                .Select(field => field.Id == store.FieldPriority ? field with { Multiple = true } : field)
                .ToArray(),
        }));
        store.BeforeMutationDetailed = (operation, _, input, _) =>
            operation == "UpdateField" &&
            input is TaskerSettingsFieldEdit { Choice: null }
                ? new TaskerApiException(
                    "Field “Priority” cannot be changed: 2 tasks have several values, but the field will hold one",
                    "field.conversionBlocked",
                    409)
                : null;

        vm.EditSettingsRowCommand.Execute(Row(vm, 4, "Priority"));
        Assert.True(vm.SettingsFieldMultipleDraft);
        vm.SettingsSelectedFieldTypeOption = vm.SettingsFieldTypeOptions.Single(option => option.Value == "string");
        vm.SettingsFieldMultipleDraft = false;
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);

        Assert.True(vm.IsSettingsCascadeOpen);
        Assert.Equal(["clear", "keepFirst"], vm.SettingsCascadeModeOptions.Select(option => option.Value));
        Assert.False(vm.IsSettingsCascadeMappingVisible);
        vm.SettingsCascadeSelectedMode = vm.SettingsCascadeModeOptions.Single(option => option.Value == choice);
        await vm.ApplySettingsCascadeCommand.ExecuteAsync(null);

        Assert.False(vm.IsSettingsCascadeOpen);
        Assert.False(vm.IsSettingsEditorOpen);
        var appliedInput = Assert.IsType<TaskerSettingsFieldEdit>(
            store.Calls.Where(call => call.Operation == "UpdateField").Last().Input);
        Assert.NotNull(appliedInput.Choice);
        Assert.True(appliedInput.Choice!.ClearUnconvertible);
        Assert.Equal(choice == "keepFirst" ? "keepFirst" : "clear", appliedInput.Choice.Several);
        Assert.Null(appliedInput.Choice.Mapping);
        var updatedField = store.Settings.Fields.Single(field => field.Id == store.FieldPriority);
        Assert.Equal(("string", false, (Guid?)null), (updatedField.Type, updatedField.Multiple, updatedField.EnumId));
    }

    [Theory]
    [InlineData("keep")]
    [InlineData("clear")]
    public async Task Task_type_removal_conflict_applies_keep_or_clear_removed_fields(string choice)
    {
        var (vm, store, _) = await ReadyAsync();
        store.BeforeMutationDetailed = (operation, _, input, _) =>
            operation == "UpdateTaskType" &&
            input is TaskerSettingsTaskTypeEdit { RemovedFields: null }
                ? new TaskerApiException(
                    "Tasks of type “Task” have values in the fields being removed (Priority): 2 tasks.",
                    "taskType.fieldsHaveValues",
                    409)
                : null;

        vm.EditSettingsRowCommand.Execute(Row(vm, 2, "Task"));
        Assert.Single(vm.SettingsTypeFieldSelected);
        vm.RemoveSettingsTypeFieldCommand.Execute(vm.SettingsTypeFieldSelected[0]);
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);

        Assert.True(vm.IsSettingsEditorOpen);
        Assert.True(vm.IsSettingsCascadeOpen);
        Assert.True(vm.IsSettingsCascadeTaskTypeRemoval);
        Assert.Equal("Field removed from type", vm.SettingsCascadeTitle);
        Assert.Contains("Priority", vm.SettingsCascadeMessage);
        Assert.Contains("What should be done", vm.SettingsCascadeMessage);
        Assert.Equal(["keep", "clear"], vm.SettingsCascadeModeOptions.Select(option => option.Value));
        Assert.Equal("keep", vm.SettingsCascadeSelectedMode?.Value);
        vm.SettingsCascadeSelectedMode = vm.SettingsCascadeModeOptions.Single(option => option.Value == choice);
        await vm.ApplySettingsCascadeCommand.ExecuteAsync(null);

        Assert.False(vm.IsSettingsCascadeOpen);
        Assert.False(vm.IsSettingsEditorOpen);
        Assert.Equal("Type saved", vm.SettingsActionMessage);
        Assert.Empty(store.Settings.TaskTypes.Single(type => type.Id == store.TypeTask).Fields);
        var updates = store.Calls.Where(call => call.Operation == "UpdateTaskType").ToArray();
        Assert.Equal(2, updates.Length);
        Assert.Null(Assert.IsType<TaskerSettingsTaskTypeEdit>(updates[0].Input).RemovedFields);
        Assert.Equal(choice, Assert.IsType<TaskerSettingsTaskTypeEdit>(updates[1].Input).RemovedFields);
    }

    [Theory]
    [InlineData("clear")]
    [InlineData("reassign")]
    public async Task Enum_removal_conflict_applies_clear_or_reassign_choice(string choice)
    {
        var (vm, store, _) = await ReadyAsync();
        store.BeforeMutationDetailed = (operation, _, input, _) =>
            operation == "UpdateEnum" &&
            input is TaskerSettingsEnumEdit { Removed: null }
                ? new TaskerApiException(
                    "Values of enum “Priority” are in use and cannot be removed: Low.",
                    "enum.valuesInUse",
                    409)
                : null;

        vm.EditSettingsRowCommand.Execute(Row(vm, 5, "Priority"));
        vm.RemoveSettingsEnumValueCommand.Execute(vm.SettingsEnumValues.Single(value => value.Id == store.EnumLow));
        await vm.SaveSettingsEditorCommand.ExecuteAsync(null);

        Assert.True(vm.IsSettingsEditorOpen);
        Assert.True(vm.IsSettingsCascadeOpen);
        Assert.True(vm.IsSettingsCascadeEnumValueRemoval);
        Assert.Equal("Removed values are in use", vm.SettingsCascadeTitle);
        Assert.Contains("Low", vm.SettingsCascadeMessage);
        Assert.Equal(["clear", "reassign"], vm.SettingsCascadeModeOptions.Select(option => option.Value));
        Assert.Equal("clear", vm.SettingsCascadeSelectedMode?.Value);
        Assert.False(vm.IsSettingsEnumRemovalReassign);
        Assert.Single(vm.SettingsEnumRemovalTargetOptions);
        Assert.Equal(store.EnumHigh, vm.SettingsEnumRemovalTargetOptions[0].Id);
        Assert.False(vm.ShowSettingsEnumRemovalNoTarget);

        vm.SettingsCascadeSelectedMode = vm.SettingsCascadeModeOptions.Single(option => option.Value == choice);
        Assert.Equal(choice == "reassign", vm.IsSettingsEnumRemovalReassign);
        if (choice == "reassign")
        {
            vm.SettingsSelectedEnumRemovalTarget = vm.SettingsEnumRemovalTargetOptions.Single(option => option.Id == store.EnumHigh);
            Assert.True(vm.CanApplySettingsCascade);
        }

        await vm.ApplySettingsCascadeCommand.ExecuteAsync(null);

        Assert.False(vm.IsSettingsCascadeOpen);
        Assert.False(vm.IsSettingsEditorOpen);
        Assert.Equal("Enum saved", vm.SettingsActionMessage);
        Assert.Equal(["High"], store.Settings.Enums.Single(item => item.Id == store.EnumPriority).Values.Select(value => value.Name));
        var updates = store.Calls.Where(call => call.Operation == "UpdateEnum").ToArray();
        Assert.Equal(2, updates.Length);
        Assert.Null(Assert.IsType<TaskerSettingsEnumEdit>(updates[0].Input).Removed);
        var appliedInput = Assert.IsType<TaskerSettingsEnumEdit>(updates[1].Input);
        Assert.NotNull(appliedInput.Removed);
        Assert.Equal(choice == "clear", appliedInput.Removed!.Clear);
        Assert.Equal(choice == "clear" ? (Guid?)null : store.EnumHigh, appliedInput.Removed.ReassignTo);
    }
}
