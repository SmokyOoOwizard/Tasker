using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Tests;

public sealed class TaskCreateViewModelTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-desktop-create-vm-" + Guid.NewGuid().ToString("N"));

    private DesktopSettingsStore NewStore() => new(Path.Combine(_directory, "desktop.json"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Opening_create_form_loads_vocabulary_and_sets_defaults()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource
        {
            Snapshot = ids.Snapshot(),
            Vocabulary = ids.Vocabulary(),
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        Assert.True(vm.CanOpenCreateTask);
        Assert.False(vm.IsCreateTaskOpen);

        await vm.OpenCreateTaskCommand.ExecuteAsync(null);

        Assert.True(vm.IsCreateTaskOpen);
        Assert.True(vm.IsCreateTaskReady);
        Assert.False(vm.IsCreateTaskLoading);
        Assert.False(vm.IsCreateTaskLoadError);
        Assert.Equal(2, source.VocabularyCalls);
        Assert.Equal(AppSection.Tasks, vm.SelectedSection);
        Assert.Equal(["Task", "Bug"], vm.CreateTaskTypes.Select(type => type.Name));
        Assert.Equal(ids.TypeTask, vm.CreateTaskTypeId);
        Assert.Same(vm.CreateTaskTypes[0], vm.SelectedCreateTaskType);
        Assert.Equal(["Todo", "Done"], vm.CreateTaskStatuses.Select(status => status.Name));
        Assert.Equal(ids.StatusTodo, vm.CreateTaskStatusId);
        Assert.Equal("#2684FF", vm.CreateTaskStatuses[0].ColorHex);
        Assert.Equal(7, vm.CreateTaskFields.Count);
        Assert.Equal(
            ["Note *", "Count *", "Ratio *", "Flag *", "Due *", "Priority *", "Tags *"],
            vm.CreateTaskFields.Select(field => field.Label));
        var fields = vm.CreateTaskFields.ToDictionary(field => field.Name);
        Assert.True(fields["Note"].UsesTextInput);
        Assert.True(fields["Note"].AcceptsReturn);
        Assert.Equal("String", fields["Note"].TypeLabel);
        Assert.Equal("yyyy-MM-dd", fields["Due"].Placeholder);
        Assert.Equal("Decimal", fields["Ratio"].TypeLabel);
        Assert.True(fields["Flag"].IsBool);
        Assert.False(fields["Flag"].UsesTextInput);
        Assert.True(fields["Priority"].IsSingleEnum);
        Assert.Equal(["Clear", "High", "Low"], fields["Priority"].EnumOptions.Select(option => option.Name));
        Assert.Equal(string.Empty, fields["Priority"].SelectedEnumOption!.Value);
        Assert.True(fields["Tags"].IsMultipleEnum);
        Assert.Equal(["A", "B"], fields["Tags"].EnumChoices.Select(choice => choice.Name));
        Assert.All(fields["Tags"].EnumChoices, choice => Assert.False(choice.IsSelected));
        Assert.Equal(["TSK", "BUG"], vm.CreateTaskSeriesOptions.Select(series => series.Name));
        Assert.Equal([true, false], vm.CreateTaskSeriesOptions.Select(series => series.IsSelected));
        Assert.Equal("New task", vm.CreateTaskHeaderTitle);
        Assert.Equal("Create", vm.CreateTaskSubmitLabel);
        Assert.Equal("Create task", vm.CreateTaskActionLabel);
        Assert.Contains("N", vm.CreateTaskShortcut);
        Assert.True(vm.CanSubmitCreateTask);
        Assert.True(vm.CanEditCreateTask);
        Assert.True(vm.CanCloseCreateTask);
        Assert.False(vm.HasCreateTaskMessage);
        Assert.Empty(source.CreateTaskRequests);
    }

    [Fact]
    public async Task Create_form_validates_title_and_required_fields()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);

        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);

        Assert.Empty(source.CreateTaskRequests);
        Assert.True(vm.IsCreateTaskOpen);
        Assert.True(vm.HasCreateTaskMessage);
        Assert.Equal("Enter a title", vm.CreateTaskMessage);

        vm.CreateTaskTitle = "Do it";
        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);

        Assert.Empty(source.CreateTaskRequests);
        Assert.True(vm.IsCreateTaskOpen);
        Assert.Equal(
            "Fill in the required fields: Note, Count, Ratio, Flag, Due, Priority, Tags",
            vm.CreateTaskMessage);
        Assert.True(vm.IsCreateTaskReady);
        Assert.True(vm.CanSubmitCreateTask);
    }

    [Fact]
    public async Task Invalid_field_formats_are_rejected_before_request()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        vm.CreateTaskTitle = "Invalid task";
        FillAllTaskFields(vm);
        var fields = vm.CreateTaskFields.ToDictionary(field => field.Name);

        fields["Count"].Value = "not a number";
        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);
        Assert.Equal("Count: Invalid value", vm.CreateTaskMessage);
        Assert.Empty(source.CreateTaskRequests);

        fields["Count"].Value = " 42 ";
        fields["Ratio"].Value = "nope";
        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);
        Assert.Equal("Ratio: Invalid value", vm.CreateTaskMessage);
        Assert.Empty(source.CreateTaskRequests);

        fields["Ratio"].Value = "1,5";
        fields["Due"].Value = "31.12.2026";
        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);
        Assert.Equal("Due: Invalid value", vm.CreateTaskMessage);
        Assert.Empty(source.CreateTaskRequests);

        fields["Due"].Value = "2026-12-31";
        fields["Note"].Value = new string('x', 2001);
        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);
        Assert.Equal("Note: Invalid value", vm.CreateTaskMessage);
        Assert.Empty(source.CreateTaskRequests);
        Assert.True(vm.IsCreateTaskOpen);

        fields["Note"].Value = "valid";
        fields["Count"].Value = "42";
        fields["Ratio"].Value = "1.5";
        fields["Flag"].BoolValue = false;
        fields["Priority"].SelectedEnumOption = fields["Priority"].EnumOptions.Single(option => option.Name == "Low");
        fields["Tags"].EnumChoices[0].IsSelected = true;
        var created = ids.CreatedDetails(Guid.NewGuid(), ids.TypeTask, ids.StatusTodo, "Invalid task");
        source.OnCreateTask = (_, _, _, _) => Task.FromResult(created);
        source.TaskDetailsAsync = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(created);

        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);

        Assert.Single(source.CreateTaskRequests);
        Assert.False(vm.IsCreateTaskOpen);
        Assert.True(vm.IsTaskCardOpen);
    }

    [Fact]
    public async Task Successful_create_normalizes_fields_refreshes_and_opens_created_task()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        var createdId = Guid.NewGuid();
        var created = ids.CreatedDetails(
            createdId,
            ids.TypeTask,
            ids.StatusTodo,
            "Created task",
            "Body **markdown**",
            [new TaskerSeriesNumber(ids.SeriesA, 1)]);
        source.OnCreateTask = (_, _, _, _) => Task.FromResult(created);
        source.TaskDetailsAsync = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(created);
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        vm.CreateTaskTitle = "  New task  ";
        vm.CreateTaskDescription = "  Body **markdown**  ";
        vm.CreateTaskFields.ToDictionary(field => field.Name)["Note"].Value = "  hello  ";
        vm.CreateTaskFields.ToDictionary(field => field.Name)["Count"].Value = " 0042 ";
        vm.CreateTaskFields.ToDictionary(field => field.Name)["Ratio"].Value = "1,5";
        vm.CreateTaskFields.ToDictionary(field => field.Name)["Flag"].BoolValue = true;
        vm.CreateTaskFields.ToDictionary(field => field.Name)["Due"].Value = "2026-12-31";
        var priority = vm.CreateTaskFields.Single(field => field.Name == "Priority");
        priority.SelectedEnumOption = priority.EnumOptions.Single(option => option.Name == "High");
        var tags = vm.CreateTaskFields.Single(field => field.Name == "Tags");
        foreach (var choice in tags.EnumChoices)
        {
            choice.IsSelected = true;
        }

        vm.CreateTaskSeriesOptions[1].IsSelected = true;
        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);

        var request = Assert.Single(source.CreateTaskRequests);
        Assert.Equal("New task", request.Title);
        Assert.Equal("  Body **markdown**  ", request.Description);
        Assert.Equal(ids.TypeTask, request.TypeId);
        Assert.Equal(ids.StatusTodo, request.StatusId);
        Assert.Equal([ids.SeriesA, ids.SeriesB], request.SeriesIds);
        Assert.NotNull(request.Fields);
        var changes = request.Fields!.ToDictionary(change => change.FieldId, change => change.Values.ToArray());
        Assert.Equal(["hello"], changes[ids.NoteField]);
        Assert.Equal(["42"], changes[ids.CountField]);
        Assert.Equal(["1.5"], changes[ids.RatioField]);
        Assert.Equal(["true"], changes[ids.FlagField]);
        Assert.Equal(["2026-12-31"], changes[ids.DueField]);
        Assert.Equal([ids.HighId.ToString("D")], changes[ids.PriorityField]);
        Assert.Equal([ids.TagAId.ToString("D"), ids.TagBId.ToString("D")], changes[ids.TagsField]);
        Assert.Equal(7, changes.Count);
        Assert.Equal(1, source.CreateTaskCalls);
        Assert.Equal(2, source.RefreshCalls);
        Assert.False(vm.IsCreateTaskOpen);
        Assert.False(vm.IsCreateTaskSubmitting);
        Assert.Equal(string.Empty, vm.CreateTaskTitle);
        Assert.Empty(vm.CreateTaskFields);
        Assert.True(vm.IsTaskCardOpen);
        Assert.True(vm.IsTaskCardVisible);
        Assert.True(vm.IsTaskCardReady);
        Assert.Equal(createdId, Assert.Single(source.TaskDetailIds));
        Assert.Equal("Created task", vm.TaskCardTitle);
        Assert.Equal("TSK-1", vm.TaskCardReference);
        Assert.Equal("Body **markdown**", vm.TaskCardDescription);
        Assert.True(vm.CanOpenCreateTask);
    }

    [Fact]
    public async Task Switching_type_resets_fields_and_picks_status_for_new_status_set()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        vm.CreateTaskTitle = "Keep title";
        vm.CreateTaskFields.Single(field => field.Name == "Note").Value = "old value";
        vm.CreateTaskSeriesOptions[1].IsSelected = true;
        vm.SelectedCreateTaskStatus = vm.CreateTaskStatuses.Single(status => status.Name == "Done");

        vm.SelectedCreateTaskType = vm.CreateTaskTypes.Single(option => option.Name == "Bug");

        Assert.Equal(ids.TypeBug, vm.CreateTaskTypeId);
        Assert.Equal("Bug", vm.SelectedCreateTaskType!.Name);
        Assert.Equal(["In Progress", "Todo"], vm.CreateTaskStatuses.Select(status => status.Name));
        Assert.Equal(ids.StatusProgress, vm.CreateTaskStatusId);
        Assert.Equal("In Progress", vm.SelectedCreateTaskStatus!.Name);
        Assert.Equal(["Note", "Flag"], vm.CreateTaskFields.Select(field => field.Name));
        Assert.Equal(["Note", "Flag"], vm.CreateTaskFields.Select(field => field.Label));
        Assert.All(vm.CreateTaskFields, field => Assert.False(field.Required));
        Assert.All(vm.CreateTaskFields, field => Assert.Equal(string.Empty, field.Value));
        Assert.False(vm.CreateTaskFields.Single(field => field.Name == "Flag").BoolTouched);
        Assert.Equal("Keep title", vm.CreateTaskTitle);
        Assert.Equal([true, true], vm.CreateTaskSeriesOptions.Select(series => series.IsSelected));

        vm.SelectedCreateTaskType = vm.CreateTaskTypes.Single(option => option.Name == "Task");

        Assert.Equal(ids.TypeTask, vm.CreateTaskTypeId);
        Assert.Equal(ids.StatusTodo, vm.CreateTaskStatusId);
        Assert.Equal(["Todo", "Done"], vm.CreateTaskStatuses.Select(status => status.Name));
        Assert.Equal(7, vm.CreateTaskFields.Count);
        Assert.Equal("Keep title", vm.CreateTaskTitle);
    }

    [Fact]
    public async Task Create_form_server_error_keeps_draft_and_retry_after_409_succeeds()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        var calls = 0;
        var created = ids.CreatedDetails(Guid.NewGuid(), ids.TypeBug, ids.StatusTodo, "Draft title");
        source.OnCreateTask = (_, _, _, _) =>
        {
            calls++;
            if (calls == 1)
            {
                throw new TaskerApiException("Task was changed", "entity.modified", 409);
            }

            return Task.FromResult(created);
        };
        source.TaskDetailsAsync = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(created);
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        vm.SelectedCreateTaskType = vm.CreateTaskTypes.Single(option => option.Name == "Bug");
        vm.CreateTaskTitle = "Draft title";
        vm.CreateTaskFields.Single(field => field.Name == "Note").Value = "draft value";

        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);

        Assert.Equal(1, source.CreateTaskCalls);
        Assert.True(vm.IsCreateTaskOpen);
        Assert.True(vm.IsCreateTaskReady);
        Assert.False(vm.IsCreateTaskSubmitting);
        Assert.True(vm.CanSubmitCreateTask);
        Assert.True(vm.HasCreateTaskMessage);
        Assert.Equal("Could not create the task: Task was changed", vm.CreateTaskMessage);
        Assert.Equal("Draft title", vm.CreateTaskTitle);
        Assert.Equal("draft value", vm.CreateTaskFields.Single(field => field.Name == "Note").Value);
        Assert.False(vm.IsTaskCardOpen);
        Assert.Equal(ids.TypeBug, source.CreateTaskRequests[0].TypeId);
        Assert.Equal("Draft title", source.CreateTaskRequests[0].Title);

        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);

        Assert.Equal(2, source.CreateTaskCalls);
        var request = source.CreateTaskRequests[1];
        Assert.Equal("Draft title", request.Title);
        Assert.Null(request.Description);
        Assert.Equal(ids.TypeBug, request.TypeId);
        Assert.Equal(ids.StatusTodo, request.StatusId);
        Assert.NotNull(request.Fields);
        var change = Assert.Single(request.Fields!);
        Assert.Equal(ids.NoteField, change.FieldId);
        Assert.Equal(["draft value"], change.Values);
        Assert.DoesNotContain(request.Fields!, item => item.FieldId == ids.FlagField);
        Assert.False(vm.IsCreateTaskOpen);
        Assert.Equal(string.Empty, vm.CreateTaskMessage);
        Assert.True(vm.IsTaskCardOpen);
        Assert.Equal("Draft title", vm.TaskCardTitle);
    }

    [Fact]
    public async Task Create_form_blocks_while_submitting_and_project_change_cancels()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        vm.SelectedCreateTaskType = vm.CreateTaskTypes.Single(option => option.Name == "Bug");
        vm.CreateTaskTitle = "Slow task";
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<TaskerTaskDetails>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.OnCreateTask = async (_, _, _, token) =>
        {
            started.TrySetResult();
            return await gate.Task.WaitAsync(token);
        };

        var submitTask = vm.SubmitCreateTaskCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(vm.IsCreateTaskSubmitting);
        Assert.False(vm.CanCloseCreateTask);
        Assert.False(vm.CanSubmitCreateTask);
        Assert.False(vm.CanEditCreateTask);
        vm.CloseCreateTaskCommand.Execute(null);
        Assert.True(vm.IsCreateTaskOpen);

        source.Snapshot = ids.Snapshot(Guid.NewGuid());
        await vm.RefreshNowAsync();
        await submitTask.WaitAsync(TimeSpan.FromSeconds(5));
        gate.TrySetResult(ids.CreatedDetails(Guid.NewGuid(), ids.TypeBug, ids.StatusProgress, "Slow task"));

        Assert.False(vm.IsCreateTaskOpen);
        Assert.False(vm.IsCreateTaskSubmitting);
        Assert.Equal(string.Empty, vm.CreateTaskTitle);
        Assert.Empty(vm.CreateTaskFields);
        Assert.False(vm.IsTaskCardOpen);
        Assert.Equal(1, source.CreateTaskCalls);
        Assert.Equal(2, source.RefreshCalls);
        Assert.True(vm.CanOpenCreateTask);
    }

    [Fact]
    public async Task Cancel_closes_form_and_resets_draft_for_next_open()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        vm.CreateTaskTitle = "Temporary";
        vm.CreateTaskDescription = "Will be lost";
        vm.CreateTaskFields[0].Value = "value";
        vm.CreateTaskSeriesOptions[1].IsSelected = true;

        vm.CloseCreateTaskCommand.Execute(null);

        Assert.True(vm.IsCreateTaskDiscardConfirmOpen);
        Assert.True(vm.IsCreateTaskOpen);
        Assert.True(vm.HasCreateTaskDraft);
        Assert.Equal("Temporary", vm.CreateTaskTitle);
        Assert.Equal("Will be lost", vm.CreateTaskDescription);
        Assert.Equal("value", vm.CreateTaskFields[0].Value);
        Assert.True(vm.CreateTaskSeriesOptions[1].IsSelected);
        Assert.Equal("Close without saving?", vm.CreateTaskDiscardTitle);
        Assert.Equal("What you entered in the new task will be lost.", vm.CreateTaskDiscardMessage);
        Assert.Equal("Close without saving", vm.CreateTaskDiscardConfirmLabel);
        Assert.Equal("Keep editing", vm.CreateTaskKeepEditingLabel);
        Assert.True(vm.CanKeepEditingCreateTask);
        Assert.True(vm.CanConfirmDiscardCreateTask);
        Assert.Empty(source.CreateTaskRequests);

        vm.KeepEditingCreateTaskCommand.Execute(null);

        Assert.False(vm.IsCreateTaskDiscardConfirmOpen);
        Assert.True(vm.IsCreateTaskOpen);
        Assert.True(vm.HasCreateTaskDraft);
        Assert.Equal("Temporary", vm.CreateTaskTitle);
        Assert.Equal("Will be lost", vm.CreateTaskDescription);
        Assert.Equal("value", vm.CreateTaskFields[0].Value);
        Assert.True(vm.CreateTaskSeriesOptions[1].IsSelected);

        vm.CloseCreateTaskCommand.Execute(null);
        Assert.True(vm.IsCreateTaskDiscardConfirmOpen);
        vm.DiscardCreateTaskCommand.Execute(null);

        Assert.False(vm.IsCreateTaskOpen);
        Assert.False(vm.IsCreateTaskReady);
        Assert.False(vm.IsCreateTaskSubmitting);
        Assert.False(vm.IsCreateTaskDiscardConfirmOpen);
        Assert.False(vm.HasCreateTaskDraft);
        Assert.Equal(string.Empty, vm.CreateTaskTitle);
        Assert.Equal(string.Empty, vm.CreateTaskDescription);
        Assert.Empty(vm.CreateTaskFields);
        Assert.Empty(vm.CreateTaskStatuses);
        Assert.Empty(vm.CreateTaskSeriesOptions);
        Assert.False(vm.IsTaskCardOpen);
        Assert.Empty(source.CreateTaskRequests);
        Assert.True(vm.CanOpenCreateTask);

        await vm.OpenCreateTaskCommand.ExecuteAsync(null);

        Assert.True(vm.IsCreateTaskReady);
        Assert.Equal(string.Empty, vm.CreateTaskTitle);
        Assert.Equal(string.Empty, vm.CreateTaskDescription);
        Assert.Equal(7, vm.CreateTaskFields.Count);
        Assert.Equal([true, false], vm.CreateTaskSeriesOptions.Select(series => series.IsSelected));
        Assert.Equal(3, source.VocabularyCalls);
    }

    [Fact]
    public async Task Close_empty_create_form_closes_without_confirmation_and_default_series_is_not_a_draft()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);

        Assert.True(vm.CreateTaskSeriesOptions[0].IsSelected);
        Assert.All(vm.CreateTaskSeriesOptions.Skip(1), series => Assert.False(series.IsSelected));
        Assert.False(vm.HasCreateTaskDraft);

        vm.CloseCreateTaskCommand.Execute(null);

        Assert.False(vm.IsCreateTaskDiscardConfirmOpen);
        Assert.False(vm.IsCreateTaskOpen);
        Assert.False(vm.HasCreateTaskDraft);

        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        vm.CreateTaskTitle = "   ";
        vm.CreateTaskDescription = " \n\t ";

        Assert.False(vm.HasCreateTaskDraft);
        vm.CloseCreateTaskCommand.Execute(null);

        Assert.False(vm.IsCreateTaskDiscardConfirmOpen);
        Assert.False(vm.IsCreateTaskOpen);
    }

    [Theory]
    [InlineData("title")]
    [InlineData("description")]
    [InlineData("text-field")]
    [InlineData("number-field")]
    [InlineData("bool-field")]
    [InlineData("single-enum")]
    [InlineData("multiple-enum")]
    [InlineData("date-field")]
    [InlineData("series-second")]
    [InlineData("series-none")]
    [InlineData("parent")]
    [InlineData("link")]
    public async Task Create_form_cancel_with_any_draft_part_asks_to_confirm_and_keeps_input_until_discard(
        string part)
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        Assert.False(vm.HasCreateTaskDraft);

        await ApplyCreateDraftPartAsync(vm, source, ids, part);
        Assert.True(vm.HasCreateTaskDraft);
        var before = DraftSnapshot(vm);

        vm.CloseCreateTaskCommand.Execute(null);

        Assert.True(vm.IsCreateTaskDiscardConfirmOpen);
        Assert.True(vm.IsCreateTaskOpen);
        Assert.Equal(before, DraftSnapshot(vm));
        Assert.False(vm.CanSubmitCreateTask);
        Assert.True(vm.CanKeepEditingCreateTask);
        Assert.True(vm.CanConfirmDiscardCreateTask);

        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);
        Assert.Empty(source.CreateTaskRequests);
        Assert.True(vm.IsCreateTaskDiscardConfirmOpen);

        vm.KeepEditingCreateTaskCommand.Execute(null);

        Assert.False(vm.IsCreateTaskDiscardConfirmOpen);
        Assert.True(vm.IsCreateTaskOpen);
        Assert.Equal(before, DraftSnapshot(vm));
        Assert.True(vm.HasCreateTaskDraft);
        Assert.True(vm.CanSubmitCreateTask);

        vm.CloseCreateTaskCommand.Execute(null);
        Assert.True(vm.IsCreateTaskDiscardConfirmOpen);
        vm.DiscardCreateTaskCommand.Execute(null);

        Assert.False(vm.IsCreateTaskOpen);
        Assert.False(vm.IsCreateTaskDiscardConfirmOpen);
        Assert.False(vm.HasCreateTaskDraft);
        Assert.Equal(string.Empty, vm.CreateTaskTitle);
        Assert.Equal(string.Empty, vm.CreateTaskDescription);
        Assert.Empty(vm.CreateTaskFields);
        Assert.Empty(vm.CreateTaskSeriesOptions);
        Assert.Null(vm.CreateTaskParent);
        Assert.Empty(vm.CreateTaskLinks);
        Assert.Empty(source.CreateTaskRequests);
        Assert.True(vm.CanOpenCreateTask);
    }

    [Fact]
    public async Task Successful_create_skips_discard_confirmation_shows_created_toast_and_keeps_card_open()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        var createdId = Guid.NewGuid();
        var created = ids.CreatedDetails(
            createdId,
            ids.TypeTask,
            ids.StatusTodo,
            "Toast task",
            null,
            [new TaskerSeriesNumber(ids.SeriesA, 7)]);
        source.OnCreateTask = (_, _, _, _) => Task.FromResult(created);
        source.TaskDetailsAsync = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(created);
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        vm.SelectedCreateTaskType = vm.CreateTaskTypes.Single(option => option.Name == "Bug");
        vm.CreateTaskTitle = "Toast task";

        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);

        Assert.False(vm.IsCreateTaskOpen);
        Assert.False(vm.IsCreateTaskDiscardConfirmOpen);
        Assert.False(vm.HasCreateTaskDraft);
        Assert.True(vm.IsTaskCardOpen);
        Assert.True(vm.IsTaskCardReady);
        Assert.Equal(createdId, vm.TaskCardTaskId);
        Assert.Equal("TSK-7", vm.TaskCardReference);
        Assert.True(vm.HasToastMessage);
        Assert.Equal("Created TSK-7", vm.ToastMessage);
        Assert.True(vm.IsToastSuccess);
        Assert.False(vm.IsToastFailure);

        vm.DismissToastCommand.Execute(null);

        Assert.False(vm.HasToastMessage);
        Assert.Equal(string.Empty, vm.ToastMessage);
        Assert.False(vm.IsToastSuccess);
        Assert.False(vm.IsToastFailure);
        Assert.True(vm.IsTaskCardOpen);
        Assert.True(vm.IsTaskCardReady);
    }

    private static string DraftSnapshot(MainWindowViewModel vm) => string.Join(
        "\u001f",
        vm.CreateTaskTitle,
        vm.CreateTaskDescription,
        string.Join(
            "\u001e",
            vm.CreateTaskFields.Select(field =>
                $"{field.Name}\u001d{field.Value}\u001d{field.BoolValue}\u001d{field.BoolTouched}" +
                $"\u001d{field.SelectedEnumOption?.Value}\u001d" +
                string.Join(",", field.EnumChoices.Where(choice => choice.IsSelected).Select(choice => choice.Name)))),
        string.Join(",", vm.CreateTaskSeriesOptions.Select(series => series.IsSelected ? "1" : "0")),
        vm.CreateTaskParent?.Reference ?? string.Empty,
        string.Join("\u001e", vm.CreateTaskLinks.Select(link => link.DisplayText)));

    private static async Task ApplyCreateDraftPartAsync(
        MainWindowViewModel vm,
        CreateTaskTestSource source,
        CreateIds ids,
        string part)
    {
        var fields = vm.CreateTaskFields.ToDictionary(field => field.Name);
        switch (part)
        {
            case "title":
                vm.CreateTaskTitle = "Draft title";
                break;
            case "description":
                vm.CreateTaskDescription = "Draft description";
                break;
            case "text-field":
                fields["Note"].Value = "draft";
                break;
            case "number-field":
                fields["Count"].Value = "42";
                break;
            case "bool-field":
                fields["Flag"].BoolValue = true;
                break;
            case "single-enum":
                fields["Priority"].SelectedEnumOption =
                    fields["Priority"].EnumOptions.Single(option => option.Name == "High");
                break;
            case "multiple-enum":
                fields["Tags"].EnumChoices[0].IsSelected = true;
                break;
            case "date-field":
                fields["Due"].Value = "2026-12-31";
                break;
            case "series-second":
                vm.CreateTaskSeriesOptions[1].IsSelected = true;
                break;
            case "series-none":
                vm.CreateTaskSeriesOptions[0].IsSelected = false;
                break;
            case "parent":
                source.ResolveTaskAsync = (_, _, reference, _) => Task.FromResult<TaskerTaskSummary?>(
                    reference == "TSK-12"
                        ? new TaskerTaskSummary(
                            Guid.NewGuid(),
                            "Parent task",
                            ids.StatusTodo,
                            ids.TypeTask,
                            [new TaskerSeriesNumber(ids.SeriesA, 12)],
                            new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero))
                        : null);
                vm.CreateTaskParentQuery = "TSK-12";
                await vm.AddCreateTaskParentCommand.ExecuteAsync(null);
                Assert.True(vm.HasCreateTaskParent);
                break;
            case "link":
                source.ResolveTaskAsync = (_, _, reference, _) => Task.FromResult<TaskerTaskSummary?>(
                    reference == "TSK-20"
                        ? new TaskerTaskSummary(
                            Guid.NewGuid(),
                            "Blocker task",
                            ids.StatusTodo,
                            ids.TypeTask,
                            [new TaskerSeriesNumber(ids.SeriesA, 20)],
                            new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero))
                        : null);
                vm.CreateTaskLinkQuery = "TSK-20";
                await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);
                Assert.Single(vm.CreateTaskLinks);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(part), part, null);
        }
    }

    [Fact]
    public async Task Vocabulary_load_error_can_be_retried()
    {
        var ids = new CreateIds();
        var attempts = 0;
        var source = new CreateTaskTestSource
        {
            Snapshot = ids.Snapshot(),
            Vocabulary = ids.Vocabulary(),
            TaskVocabularyAsync = (_, _, _) =>
            {
                attempts++;
                return attempts <= 2
                    ? Task.FromException<TaskerTaskVocabulary?>(new TaskerApiException("offline"))
                    : Task.FromResult<TaskerTaskVocabulary?>(ids.Vocabulary());
            },
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        await vm.OpenCreateTaskCommand.ExecuteAsync(null);

        Assert.True(vm.IsCreateTaskOpen);
        Assert.True(vm.IsCreateTaskLoadError);
        Assert.False(vm.IsCreateTaskReady);
        Assert.False(vm.CanSubmitCreateTask);
        Assert.True(vm.CanCloseCreateTask);
        Assert.Equal("Couldn't load the task: offline", vm.CreateTaskLoadError);
        Assert.Equal("Retry", vm.CreateTaskRetryLabel);

        await vm.RetryCreateTaskLoadCommand.ExecuteAsync(null);

        Assert.False(vm.IsCreateTaskLoadError);
        Assert.True(vm.IsCreateTaskReady);
        Assert.Equal(3, attempts);
        Assert.Equal(2, vm.CreateTaskTypes.Count);
        Assert.Equal(7, vm.CreateTaskFields.Count);
    }

    [Fact]
    public async Task Create_form_builds_parent_and_link_options_from_link_types()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        await vm.OpenCreateTaskCommand.ExecuteAsync(null);

        Assert.True(vm.HasCreateTaskHierarchy);
        Assert.False(vm.ShowCreateTaskNoHierarchy);
        Assert.True(vm.HasCreateTaskLinkOptions);
        Assert.False(vm.ShowCreateTaskNoLinkTypes);
        Assert.Equal(["blocks →", "← is blocked by"], vm.CreateTaskLinkOptions.Select(option => option.Label));
        Assert.Equal(ids.BlocksType, vm.CreateTaskLinkOptions[0].LinkTypeId);
        Assert.Equal("blocks", vm.CreateTaskLinkOptions[0].LinkName);
        Assert.True(vm.CreateTaskLinkOptions[0].Outward);
        Assert.False(vm.CreateTaskLinkOptions[1].Outward);
        Assert.Same(vm.CreateTaskLinkOptions[0], vm.SelectedCreateTaskLinkOption);
        Assert.Empty(vm.CreateTaskLinks);
        Assert.False(vm.HasCreateTaskLinks);
        Assert.False(vm.HasCreateTaskParent);
        Assert.Null(vm.CreateTaskParent);
        Assert.Equal(string.Empty, vm.CreateTaskParentText);
        Assert.False(vm.CanAddCreateTaskParent);
        Assert.False(vm.CanAddCreateTaskLink);
        Assert.False(vm.HasCreateTaskParentError);
        Assert.False(vm.HasCreateTaskLinkError);
        Assert.False(vm.IsCreateTaskParentResolving);
        Assert.False(vm.IsCreateTaskLinkResolving);
        Assert.Equal("Parent", vm.CreateTaskParentTitle);
        Assert.Equal("Links", vm.CreateTaskLinksTitle);
        Assert.Equal("Link type", vm.CreateTaskLinkTypeLabel);
        Assert.Equal("Add", vm.CreateTaskAddLabel);
        Assert.Equal("Remove", vm.CreateTaskRemoveLabel);
        Assert.Equal("Task key (for example, TSK-5)", vm.CreateTaskReferencePlaceholder);
    }

    [Fact]
    public async Task Create_form_shows_hints_when_link_types_are_missing()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource
        {
            Snapshot = ids.Snapshot(),
            Vocabulary = ids.Vocabulary() with { LinkTypes = [] },
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        await vm.OpenCreateTaskCommand.ExecuteAsync(null);

        Assert.False(vm.HasCreateTaskHierarchy);
        Assert.True(vm.ShowCreateTaskNoHierarchy);
        Assert.Equal(
            "The project has no hierarchical link type — a parent cannot be selected.",
            vm.CreateTaskNoHierarchicalTypeText);
        Assert.False(vm.HasCreateTaskLinkOptions);
        Assert.True(vm.ShowCreateTaskNoLinkTypes);
        Assert.Equal("The project has no link types to add.", vm.CreateTaskNoLinkTypesText);
        Assert.Empty(vm.CreateTaskLinkOptions);
        Assert.Null(vm.SelectedCreateTaskLinkOption);
        Assert.False(vm.CanAddCreateTaskLink);

        vm.CreateTaskParentQuery = "TSK-1";
        Assert.False(vm.CanAddCreateTaskParent);
        await vm.AddCreateTaskParentCommand.ExecuteAsync(null);
        Assert.True(vm.HasCreateTaskParentError);
        Assert.Equal(
            "The project has no hierarchical link type — a parent cannot be selected.",
            vm.CreateTaskParentError);
        await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);
        Assert.True(vm.HasCreateTaskLinkError);
        Assert.Equal("Choose a link type.", vm.CreateTaskLinkError);
        Assert.Empty(source.ResolveCalls);
        Assert.False(vm.HasCreateTaskParent);
        Assert.Empty(vm.CreateTaskLinks);
    }

    [Fact]
    public async Task Create_form_resolves_parent_and_removes_it()
    {
        var ids = new CreateIds();
        var parentId = Guid.NewGuid();
        var parentTask = new TaskerTaskSummary(
            parentId,
            "Parent task",
            ids.StatusTodo,
            ids.TypeTask,
            [new TaskerSeriesNumber(ids.SeriesA, 12)],
            new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<TaskerTaskSummary?>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.ResolveTaskAsync = async (_, _, reference, token) =>
        {
            Assert.Equal("TSK-12", reference);
            started.TrySetResult();
            return await gate.Task.WaitAsync(token);
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);

        vm.CreateTaskParentQuery = "TSK-12";
        Assert.True(vm.CanAddCreateTaskParent);
        var add = vm.AddCreateTaskParentCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(vm.IsCreateTaskParentResolving);
        Assert.False(vm.CanEditCreateTask);
        Assert.False(vm.CanSubmitCreateTask);
        Assert.False(vm.CanAddCreateTaskParent);
        Assert.True(vm.CanCloseCreateTask);
        Assert.False(vm.HasCreateTaskParent);

        gate.SetResult(parentTask);
        await add.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsCreateTaskParentResolving);
        Assert.True(vm.CanEditCreateTask);
        Assert.True(vm.CanSubmitCreateTask);
        Assert.True(vm.HasCreateTaskParent);
        Assert.NotNull(vm.CreateTaskParent);
        Assert.Equal(parentId, vm.CreateTaskParent!.TaskId);
        Assert.Equal("TSK-12 — Parent task", vm.CreateTaskParentText);
        Assert.Equal("TSK-12 — Parent task", vm.CreateTaskParent!.DisplayText);
        Assert.Equal(string.Empty, vm.CreateTaskParentQuery);
        Assert.False(vm.HasCreateTaskParentError);
        var call = Assert.Single(source.ResolveCalls);
        Assert.Equal("TaskerNew", call.WorkspaceKey);
        Assert.Equal(ids.ProjectId, call.ProjectId);
        Assert.Equal("TSK-12", call.Reference);

        vm.RemoveCreateTaskParentCommand.Execute(null);

        Assert.False(vm.HasCreateTaskParent);
        Assert.Null(vm.CreateTaskParent);
        Assert.Equal(string.Empty, vm.CreateTaskParentText);
        Assert.False(vm.HasCreateTaskParentError);
        Assert.False(vm.IsCreateTaskParentResolving);
    }

    [Fact]
    public async Task Create_form_parent_lookup_errors_keep_query_and_are_cleared_by_editing()
    {
        var ids = new CreateIds();
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        source.ResolveTaskAsync = (_, _, reference, _) =>
        {
            if (reference == "TSK-500")
            {
                return Task.FromException<TaskerTaskSummary?>(new TaskerApiException("offline"));
            }

            return Task.FromResult<TaskerTaskSummary?>(null);
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);

        vm.CreateTaskParentQuery = "TSK-404";
        await vm.AddCreateTaskParentCommand.ExecuteAsync(null);

        Assert.False(vm.IsCreateTaskParentResolving);
        Assert.False(vm.HasCreateTaskParent);
        Assert.True(vm.HasCreateTaskParentError);
        Assert.Equal("Task not found: TSK-404", vm.CreateTaskParentError);
        Assert.Equal("TSK-404", vm.CreateTaskParentQuery);
        Assert.True(vm.CanAddCreateTaskParent);
        Assert.True(vm.CanSubmitCreateTask);

        vm.CreateTaskParentQuery = "TSK-500";

        Assert.False(vm.HasCreateTaskParentError);
        Assert.Equal(string.Empty, vm.CreateTaskParentError);
        await vm.AddCreateTaskParentCommand.ExecuteAsync(null);

        Assert.True(vm.HasCreateTaskParentError);
        Assert.Equal("Could not resolve the task: offline", vm.CreateTaskParentError);
        Assert.Equal("TSK-500", vm.CreateTaskParentQuery);
        Assert.False(vm.HasCreateTaskParent);
        Assert.Equal(2, source.ResolveCalls.Count);
    }

    [Fact]
    public async Task Create_form_adds_valid_links_validates_unknown_duplicate_and_removes()
    {
        var ids = new CreateIds();
        var blockerId = Guid.NewGuid();
        var parentId = Guid.NewGuid();
        var blocker = new TaskerTaskSummary(
            blockerId,
            "Blocker task",
            ids.StatusTodo,
            ids.TypeTask,
            [new TaskerSeriesNumber(ids.SeriesA, 20)],
            new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var parentTask = new TaskerTaskSummary(
            parentId,
            "Parent task",
            ids.StatusTodo,
            ids.TypeTask,
            [new TaskerSeriesNumber(ids.SeriesA, 12)],
            new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        source.ResolveTaskAsync = (_, _, reference, _) =>
        {
            if (reference == "TSK-500")
            {
                return Task.FromException<TaskerTaskSummary?>(new TaskerApiException("offline"));
            }

            TaskerTaskSummary? task = reference switch
            {
                "TSK-20" => blocker,
                "TSK-12" => parentTask,
                _ => null,
            };
            return Task.FromResult(task);
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        var outward = vm.CreateTaskLinkOptions.Single(option => option.Outward);
        var inward = vm.CreateTaskLinkOptions.Single(option => !option.Outward);

        vm.CreateTaskLinkQuery = "TSK-20";
        Assert.True(vm.CanAddCreateTaskLink);
        await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);

        var first = Assert.Single(vm.CreateTaskLinks);
        Assert.True(vm.HasCreateTaskLinks);
        Assert.Equal(ids.BlocksType, first.LinkTypeId);
        Assert.Equal("blocks", first.LinkName);
        Assert.True(first.Outward);
        Assert.Equal("→", first.DirectionGlyph);
        Assert.Equal(blockerId, first.Target.TaskId);
        Assert.Equal("TSK-20", first.Target.Reference);
        Assert.Equal("Blocker task", first.Target.Title);
        Assert.Equal("blocks: TSK-20 — Blocker task", first.DisplayText);
        Assert.Same(vm.RemoveCreateTaskLinkCommand, first.RemoveCommand);
        Assert.Equal(string.Empty, vm.CreateTaskLinkQuery);
        Assert.False(vm.HasCreateTaskLinkError);
        Assert.Equal("TSK-20", source.ResolveCalls[^1].Reference);

        vm.SelectedCreateTaskLinkOption = inward;
        vm.CreateTaskLinkQuery = "TSK-12";
        await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.CreateTaskLinks.Count);
        var second = vm.CreateTaskLinks[1];
        Assert.Equal("is blocked by", second.LinkName);
        Assert.False(second.Outward);
        Assert.Equal("←", second.DirectionGlyph);
        Assert.Equal(parentId, second.Target.TaskId);
        Assert.Equal("TSK-12", second.Target.Reference);
        Assert.Equal("is blocked by: TSK-12 — Parent task", second.DisplayText);

        vm.SelectedCreateTaskLinkOption = outward;
        vm.CreateTaskLinkQuery = "TSK-20";
        await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.CreateTaskLinks.Count);
        Assert.True(vm.HasCreateTaskLinkError);
        Assert.Equal("This link is already added.", vm.CreateTaskLinkError);
        Assert.Equal("TSK-20", vm.CreateTaskLinkQuery);

        vm.CreateTaskLinkQuery = "TSK-999";
        Assert.False(vm.HasCreateTaskLinkError);
        await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.CreateTaskLinks.Count);
        Assert.True(vm.HasCreateTaskLinkError);
        Assert.Equal("Task not found: TSK-999", vm.CreateTaskLinkError);
        Assert.Equal("TSK-999", vm.CreateTaskLinkQuery);

        vm.CreateTaskLinkQuery = "TSK-500";
        await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.CreateTaskLinks.Count);
        Assert.Equal("Could not resolve the task: offline", vm.CreateTaskLinkError);
        Assert.Equal("TSK-500", vm.CreateTaskLinkQuery);

        vm.CreateTaskLinkQuery = string.Empty;
        await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.CreateTaskLinks.Count);
        Assert.Equal("Enter a task to link.", vm.CreateTaskLinkError);

        vm.CreateTaskLinkQuery = "TSK-20";
        Assert.False(vm.HasCreateTaskLinkError);
        vm.RemoveCreateTaskLinkCommand.Execute(vm.CreateTaskLinks[0]);

        var remaining = Assert.Single(vm.CreateTaskLinks);
        Assert.Equal("is blocked by", remaining.LinkName);
        Assert.Equal(parentId, remaining.Target.TaskId);
        Assert.False(vm.HasCreateTaskLinkError);

        vm.RemoveCreateTaskLinkCommand.Execute(remaining);

        Assert.Empty(vm.CreateTaskLinks);
        Assert.False(vm.HasCreateTaskLinks);
        Assert.True(vm.CanSubmitCreateTask);
        Assert.False(vm.IsCreateTaskLinkResolving);
    }

    [Fact]
    public async Task Create_form_submits_parent_and_links_and_opens_card_with_link_views()
    {
        var ids = new CreateIds();
        var createdId = Guid.NewGuid();
        var parentId = Guid.NewGuid();
        var blockerId = Guid.NewGuid();
        var blockedId = Guid.NewGuid();
        var parentTask = new TaskerTaskSummary(
            parentId, "Parent task", ids.StatusTodo, ids.TypeTask,
            [new TaskerSeriesNumber(ids.SeriesA, 12)], new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var blocker = new TaskerTaskSummary(
            blockerId, "Blocker task", ids.StatusTodo, ids.TypeTask,
            [new TaskerSeriesNumber(ids.SeriesA, 20)], new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var blocked = new TaskerTaskSummary(
            blockedId, "Blocked task", ids.StatusTodo, ids.TypeTask,
            [new TaskerSeriesNumber(ids.SeriesA, 21)], new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var created = ids.CreatedDetails(
            createdId,
            ids.TypeBug,
            ids.StatusTodo,
            "Linked child",
            linkViews:
            [
                new TaskerTaskLinkView(
                    ids.ParentType, "Parent/Child", "inward", "is part of",
                    new TaskerLinkedTask(parentId, "Parent task", ids.StatusTodo, [new TaskerSeriesNumber(ids.SeriesA, 12)])),
                new TaskerTaskLinkView(
                    ids.BlocksType, "Blocks", "outward", "blocks",
                    new TaskerLinkedTask(blockerId, "Blocker task", ids.StatusTodo, [new TaskerSeriesNumber(ids.SeriesA, 20)])),
                new TaskerTaskLinkView(
                    ids.BlocksType, "Blocks", "inward", "is blocked by",
                    new TaskerLinkedTask(blockedId, "Blocked task", ids.StatusTodo, [new TaskerSeriesNumber(ids.SeriesA, 21)])),
            ]);
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        source.ResolveTaskAsync = (_, _, reference, _) => Task.FromResult<TaskerTaskSummary?>(
            reference switch
            {
                "TSK-12" => parentTask,
                "TSK-20" => blocker,
                "TSK-21" => blocked,
                _ => null,
            });
        source.OnCreateTask = (_, _, _, _) => Task.FromResult(created);
        source.TaskDetailsAsync = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(created);
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        vm.SelectedCreateTaskType = vm.CreateTaskTypes.Single(option => option.Name == "Bug");
        vm.CreateTaskTitle = "Linked child";
        vm.CreateTaskParentQuery = "TSK-12";
        await vm.AddCreateTaskParentCommand.ExecuteAsync(null);
        vm.CreateTaskLinkQuery = "TSK-20";
        await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);
        vm.SelectedCreateTaskLinkOption = vm.CreateTaskLinkOptions.Single(option => !option.Outward);
        vm.CreateTaskLinkQuery = "TSK-21";
        await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);
        Assert.True(vm.HasCreateTaskParent);
        Assert.Equal(2, vm.CreateTaskLinks.Count);

        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);

        var request = Assert.Single(source.CreateTaskRequests);
        Assert.NotNull(request.Links);
        Assert.Equal(3, request.Links!.Count);
        Assert.Equal(ids.ParentType, request.Links[0].TypeId);
        Assert.Equal(parentId, request.Links[0].TaskId);
        Assert.False(request.Links[0].Outward);
        Assert.Equal(ids.BlocksType, request.Links[1].TypeId);
        Assert.Equal(blockerId, request.Links[1].TaskId);
        Assert.True(request.Links[1].Outward);
        Assert.Equal(ids.BlocksType, request.Links[2].TypeId);
        Assert.Equal(blockedId, request.Links[2].TaskId);
        Assert.False(request.Links[2].Outward);
        Assert.False(vm.IsCreateTaskOpen);
        Assert.True(vm.IsTaskCardOpen);
        Assert.Equal("Linked child", vm.TaskCardTitle);
        Assert.Equal([createdId], source.TaskDetailIds);
        Assert.Equal(["is part of", "blocks", "is blocked by"], vm.TaskCardLinks.Select(link => link.Name));
        Assert.Equal(["TSK-12", "TSK-20", "TSK-21"], vm.TaskCardLinks.Select(link => link.Reference));
        Assert.Null(vm.CreateTaskParent);
        Assert.Empty(vm.CreateTaskLinks);
    }

    [Fact]
    public async Task Create_form_409_keeps_parent_and_link_drafts_and_retries()
    {
        var ids = new CreateIds();
        var parentId = Guid.NewGuid();
        var blockerId = Guid.NewGuid();
        var parentTask = new TaskerTaskSummary(
            parentId, "Parent task", ids.StatusTodo, ids.TypeTask,
            [new TaskerSeriesNumber(ids.SeriesA, 12)], new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var blocker = new TaskerTaskSummary(
            blockerId, "Blocker task", ids.StatusTodo, ids.TypeTask,
            [new TaskerSeriesNumber(ids.SeriesA, 20)], new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var created = ids.CreatedDetails(Guid.NewGuid(), ids.TypeTask, ids.StatusTodo, "Linked draft");
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        source.ResolveTaskAsync = (_, _, reference, _) => Task.FromResult<TaskerTaskSummary?>(
            reference switch
            {
                "TSK-12" => parentTask,
                "TSK-20" => blocker,
                _ => null,
            });
        var attempts = 0;
        source.OnCreateTask = (_, _, _, _) =>
        {
            attempts++;
            if (attempts == 1)
            {
                throw new TaskerApiException("Task was changed", "entity.modified", 409);
            }

            return Task.FromResult(created);
        };
        source.TaskDetailsAsync = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(created);
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        FillAllTaskFields(vm);
        vm.CreateTaskTitle = "Linked draft";
        vm.CreateTaskParentQuery = "TSK-12";
        await vm.AddCreateTaskParentCommand.ExecuteAsync(null);
        vm.CreateTaskLinkQuery = "TSK-20";
        await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);

        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);

        Assert.Equal(1, attempts);
        Assert.True(vm.IsCreateTaskOpen);
        Assert.True(vm.IsCreateTaskReady);
        Assert.False(vm.IsCreateTaskSubmitting);
        Assert.True(vm.CanSubmitCreateTask);
        Assert.True(vm.HasCreateTaskMessage);
        Assert.Equal("Could not create the task: Task was changed", vm.CreateTaskMessage);
        Assert.Equal("Linked draft", vm.CreateTaskTitle);
        Assert.True(vm.HasCreateTaskParent);
        Assert.Equal(parentId, vm.CreateTaskParent!.TaskId);
        var pending = Assert.Single(vm.CreateTaskLinks);
        Assert.Equal(blockerId, pending.Target.TaskId);
        Assert.Equal("blocks: TSK-20 — Blocker task", pending.DisplayText);
        Assert.False(vm.IsTaskCardOpen);
        Assert.Equal(2, Assert.Single(source.CreateTaskRequests).Links!.Count);

        await vm.SubmitCreateTaskCommand.ExecuteAsync(null);

        Assert.Equal(2, attempts);
        Assert.False(vm.IsCreateTaskOpen);
        Assert.True(vm.IsTaskCardOpen);
        var retryRequest = source.CreateTaskRequests[1];
        Assert.Equal(2, retryRequest.Links!.Count);
        Assert.Equal(ids.ParentType, retryRequest.Links[0].TypeId);
        Assert.Equal(parentId, retryRequest.Links[0].TaskId);
        Assert.False(retryRequest.Links[0].Outward);
        Assert.Equal(ids.BlocksType, retryRequest.Links[1].TypeId);
        Assert.Equal(blockerId, retryRequest.Links[1].TaskId);
        Assert.True(retryRequest.Links[1].Outward);
        Assert.Null(vm.CreateTaskParent);
        Assert.Empty(vm.CreateTaskLinks);
    }

    [Fact]
    public async Task Create_form_close_discards_parent_and_link_drafts()
    {
        var ids = new CreateIds();
        var parentId = Guid.NewGuid();
        var blockerId = Guid.NewGuid();
        var parentTask = new TaskerTaskSummary(
            parentId, "Parent task", ids.StatusTodo, ids.TypeTask,
            [new TaskerSeriesNumber(ids.SeriesA, 12)], new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var blocker = new TaskerTaskSummary(
            blockerId, "Blocker task", ids.StatusTodo, ids.TypeTask,
            [new TaskerSeriesNumber(ids.SeriesA, 20)], new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var source = new CreateTaskTestSource { Snapshot = ids.Snapshot(), Vocabulary = ids.Vocabulary() };
        source.ResolveTaskAsync = (_, _, reference, _) => Task.FromResult<TaskerTaskSummary?>(
            reference switch
            {
                "TSK-12" => parentTask,
                "TSK-20" => blocker,
                _ => null,
            });
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenCreateTaskCommand.ExecuteAsync(null);
        vm.CreateTaskParentQuery = "TSK-12";
        await vm.AddCreateTaskParentCommand.ExecuteAsync(null);
        vm.CreateTaskLinkQuery = "TSK-20";
        await vm.AddCreateTaskLinkCommand.ExecuteAsync(null);
        Assert.True(vm.HasCreateTaskParent);
        Assert.Single(vm.CreateTaskLinks);

        vm.CloseCreateTaskCommand.Execute(null);
        Assert.True(vm.IsCreateTaskDiscardConfirmOpen);
        Assert.True(vm.IsCreateTaskOpen);
        vm.DiscardCreateTaskCommand.Execute(null);

        Assert.False(vm.IsCreateTaskOpen);
        Assert.False(vm.HasCreateTaskParent);
        Assert.Null(vm.CreateTaskParent);
        Assert.Empty(vm.CreateTaskLinks);
        Assert.Empty(vm.CreateTaskLinkOptions);
        Assert.Null(vm.SelectedCreateTaskLinkOption);
        Assert.False(vm.HasCreateTaskParentError);
        Assert.False(vm.HasCreateTaskLinkError);
        Assert.False(vm.IsCreateTaskParentResolving);
        Assert.False(vm.IsCreateTaskLinkResolving);
        Assert.Empty(source.CreateTaskRequests);

        await vm.OpenCreateTaskCommand.ExecuteAsync(null);

        Assert.True(vm.IsCreateTaskReady);
        Assert.False(vm.HasCreateTaskParent);
        Assert.Empty(vm.CreateTaskLinks);
        Assert.Equal(["blocks →", "← is blocked by"], vm.CreateTaskLinkOptions.Select(option => option.Label));
        Assert.Same(vm.CreateTaskLinkOptions[0], vm.SelectedCreateTaskLinkOption);
    }

    private MainWindowViewModel CreateViewModel(CreateTaskTestSource source)
    {
        return new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Tasks },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            pollInterval: TimeSpan.FromHours(1));
    }

    private static void FillAllTaskFields(MainWindowViewModel vm)
    {
        var fields = vm.CreateTaskFields.ToDictionary(field => field.Name);
        fields["Note"].Value = "  hello  ";
        fields["Count"].Value = " 0042 ";
        fields["Ratio"].Value = "1,5";
        fields["Flag"].BoolValue = true;
        fields["Due"].Value = "2026-12-31";
        fields["Priority"].SelectedEnumOption =
            fields["Priority"].EnumOptions.Single(option => option.Name == "High");
        foreach (var choice in fields["Tags"].EnumChoices)
        {
            choice.IsSelected = true;
        }
    }

    private sealed class CreateIds
    {
        public Guid ProjectId { get; } = Guid.NewGuid();

        public Guid SeriesA { get; } = Guid.NewGuid();

        public Guid SeriesB { get; } = Guid.NewGuid();

        public Guid StatusTodo { get; } = Guid.NewGuid();

        public Guid StatusDone { get; } = Guid.NewGuid();

        public Guid StatusProgress { get; } = Guid.NewGuid();

        public Guid SetDefault { get; } = Guid.NewGuid();

        public Guid SetFeature { get; } = Guid.NewGuid();

        public Guid TypeTask { get; } = Guid.NewGuid();

        public Guid TypeBug { get; } = Guid.NewGuid();

        public Guid NoteField { get; } = Guid.NewGuid();

        public Guid CountField { get; } = Guid.NewGuid();

        public Guid RatioField { get; } = Guid.NewGuid();

        public Guid FlagField { get; } = Guid.NewGuid();

        public Guid DueField { get; } = Guid.NewGuid();

        public Guid PriorityField { get; } = Guid.NewGuid();

        public Guid TagsField { get; } = Guid.NewGuid();

        public Guid PriorityEnum { get; } = Guid.NewGuid();

        public Guid TagEnum { get; } = Guid.NewGuid();

        public Guid HighId { get; } = Guid.NewGuid();

        public Guid LowId { get; } = Guid.NewGuid();

        public Guid TagAId { get; } = Guid.NewGuid();

        public Guid TagBId { get; } = Guid.NewGuid();

        public Guid BlocksType { get; } = Guid.NewGuid();

        public Guid ParentType { get; } = Guid.NewGuid();

        public TaskerTaskVocabulary Vocabulary()
        {
            return new TaskerTaskVocabulary(
                [
                    new TaskerTaskTypeSummary(
                        TypeTask,
                        "Task",
                        SetDefault,
                        [NoteField, CountField, RatioField, FlagField, DueField, PriorityField, TagsField],
                        [
                            new TaskerTaskTypeField(NoteField, true),
                            new TaskerTaskTypeField(CountField, true),
                            new TaskerTaskTypeField(RatioField, true),
                            new TaskerTaskTypeField(FlagField, true),
                            new TaskerTaskTypeField(DueField, true),
                            new TaskerTaskTypeField(PriorityField, true),
                            new TaskerTaskTypeField(TagsField, true),
                        ]),
                    new TaskerTaskTypeSummary(
                        TypeBug,
                        "Bug",
                        SetFeature,
                        [NoteField, FlagField],
                        [
                            new TaskerTaskTypeField(NoteField, false),
                            new TaskerTaskTypeField(FlagField, false),
                        ]),
                ],
                [
                    new TaskerFieldDefinition(NoteField, "Note", "string", false, null),
                    new TaskerFieldDefinition(CountField, "Count", "int", false, null),
                    new TaskerFieldDefinition(RatioField, "Ratio", "float", false, null),
                    new TaskerFieldDefinition(FlagField, "Flag", "bool", false, null),
                    new TaskerFieldDefinition(DueField, "Due", "date", false, null),
                    new TaskerFieldDefinition(PriorityField, "Priority", "enum", false, PriorityEnum),
                    new TaskerFieldDefinition(TagsField, "Tags", "enum", true, TagEnum),
                ],
                [
                    new TaskerFieldEnum(
                        PriorityEnum,
                        "Priority",
                        [new TaskerFieldEnumValue(HighId, "High"), new TaskerFieldEnumValue(LowId, "Low")]),
                    new TaskerFieldEnum(
                        TagEnum,
                        "Tags",
                        [new TaskerFieldEnumValue(TagAId, "A"), new TaskerFieldEnumValue(TagBId, "B")]),
                ],
                [
                    new TaskerLinkTypeSummary(
                        BlocksType,
                        "Blocks",
                        "blocks",
                        "is blocked by",
                        AllowCycles: true,
                        Hierarchical: false,
                        IsSymmetric: false),
                    new TaskerLinkTypeSummary(
                        ParentType,
                        "Parent/Child",
                        "includes",
                        "is part of",
                        AllowCycles: false,
                        Hierarchical: true,
                        IsSymmetric: false),
                ]);
        }

        public TaskerWorkspaceSnapshot Snapshot(Guid? projectId = null)
        {
            var pid = projectId ?? ProjectId;
            return new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(pid, "Tasker", "v1")],
                new TaskerProjectDetails(
                    pid,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(0, 0, 3, 2, 2, 2, 6),
                    []),
                null,
                new TaskerTaskListData(
                    [
                        new TaskerStatusSummary(StatusTodo, "Todo", "#2684FF", "dashed"),
                        new TaskerStatusSummary(StatusDone, "Done", "#36B37E", "done"),
                        new TaskerStatusSummary(StatusProgress, "In Progress", "#E0A23B", "review"),
                    ],
                    [
                        new TaskerStatusSetSummary(SetDefault, "Default", [StatusTodo, StatusDone]),
                        new TaskerStatusSetSummary(SetFeature, "Feature", [StatusProgress, StatusTodo]),
                    ],
                    [
                        new TaskerSeriesSummary(SeriesA, "Tasks", "TSK"),
                        new TaskerSeriesSummary(SeriesB, "Bugs", "BUG"),
                    ],
                    []));
        }

        public TaskerTaskDetails CreatedDetails(
            Guid taskId,
            Guid typeId,
            Guid statusId,
            string title,
            string? description = null,
            IReadOnlyList<TaskerSeriesNumber>? seriesNumbers = null,
            IReadOnlyList<TaskerTaskLinkView>? linkViews = null)
        {
            return new TaskerTaskDetails(
                taskId,
                ProjectId,
                title,
                description,
                typeId,
                statusId,
                seriesNumbers ?? [],
                new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero),
                "v1",
                [],
                linkViews ?? []);
        }
    }

    private sealed class CreateTaskTestSource : ITaskerWorkspaceSource, ITaskerTaskDetailSource, IAsyncDisposable
    {
        public TaskerWorkspaceSnapshot Snapshot { get; set; } = TaskerWorkspaceSnapshot.Stopped();

        public TaskerTaskVocabulary? Vocabulary { get; set; }

        public Func<string, Guid, CancellationToken, Task<TaskerTaskVocabulary?>>? TaskVocabularyAsync { get; set; }

        public Func<string, Guid, TaskerCreateTaskRequest, CancellationToken, Task<TaskerTaskDetails>>? OnCreateTask { get; set; }

        public Func<string, Guid, Guid, CancellationToken, Task<TaskerTaskDetails?>>? TaskDetailsAsync { get; set; }

        public Func<string, Guid, string, CancellationToken, Task<TaskerTaskSummary?>>? ResolveTaskAsync { get; set; }

        public List<(string WorkspaceKey, Guid ProjectId, string Reference)> ResolveCalls { get; } = [];

        public List<TaskerCreateTaskRequest> CreateTaskRequests { get; } = [];

        public List<Guid> TaskDetailIds { get; } = [];

        public int RefreshCalls { get; private set; }

        public int CreateTaskCalls { get; private set; }

        public int VocabularyCalls { get; private set; }

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            RefreshCalls++;
            return Task.FromResult(Snapshot);
        }

        public Task<TaskerTaskDetails?> GetTaskAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            CancellationToken cancellationToken = default)
        {
            TaskDetailIds.Add(taskId);
            return TaskDetailsAsync is not null
                ? TaskDetailsAsync(workspaceKey, projectId, taskId, cancellationToken)
                : Task.FromResult<TaskerTaskDetails?>(null);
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

        public Task<TaskerTaskVocabulary?> GetTaskVocabularyAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            VocabularyCalls++;
            return TaskVocabularyAsync is not null
                ? TaskVocabularyAsync(workspaceKey, projectId, cancellationToken)
                : Task.FromResult(Vocabulary);
        }

        public Task<TaskerTaskDetails> UpdateTaskStatusAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid statusId,
            string version,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No update handler");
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
            throw new TaskerApiException("No content update handler");
        }

        public Task<TaskerTaskDetails> UpdateTaskFieldsAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            IReadOnlyList<TaskerTaskFieldChange> changes,
            string version,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No field update handler");
        }

        public Task<TaskerTaskDetails> UpdateTaskFieldChangesAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            TaskerTaskFieldChanges changes,
            string version,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No field changes handler");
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
            throw new TaskerApiException("No type update handler");
        }

        public Task DeleteTaskAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            string version,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No task delete handler");
        }

        public Task<TaskerTaskSummary?> ResolveTaskReferenceAsync(
            string workspaceKey,
            Guid projectId,
            string reference,
            CancellationToken cancellationToken = default)
        {
            ResolveCalls.Add((workspaceKey, projectId, reference));
            return ResolveTaskAsync is not null
                ? ResolveTaskAsync(workspaceKey, projectId, reference, cancellationToken)
                : Task.FromResult<TaskerTaskSummary?>(null);
        }

        public Task<IReadOnlyList<TaskerTaskComment>?> GetTaskCommentsAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            CancellationToken cancellationToken = default)
        {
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
            throw new TaskerApiException("No add comment handler");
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
            throw new TaskerApiException("No update comment handler");
        }

        public Task DeleteTaskCommentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid commentId,
            string version,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No delete comment handler");
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
