using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Tests;

public sealed partial class MainWindowViewModelTests
{
    [Fact]
    public async Task Date_field_uses_date_picker_state_and_still_validates_required()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var dueId = Guid.NewGuid();
        var requiredDueId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task") with
        {
            TypeId = typeId,
            Version = "v1",
            FieldViews =
            [
                new TaskerTaskFieldView(dueId, "Due", "date", false, false, "catalog", ["2026-12-20"], ["2026-12-20"]),
                new TaskerTaskFieldView(requiredDueId, "Required due", "date", false, true, "catalog", [], []),
            ],
        };
        var version = 1;
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            OnUpdateFields = (_, changes, _) =>
            {
                var updates = changes.ToDictionary(change => change.FieldId, change => change.Values.ToArray());
                currentDetails = currentDetails with
                {
                    Version = "v" + (++version),
                    FieldViews = currentDetails.FieldViews
                        .Select(field => updates.TryGetValue(field.FieldId, out var values)
                            ? field with { Values = values, Texts = values }
                            : field)
                        .ToArray(),
                };
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
        TaskCardFieldEditorItem Item(Guid id) => vm.TaskCardFieldEditors.Single(item => item.FieldId == id);

        vm.BeginTaskFieldEditCommand.Execute(Item(dueId));

        Assert.True(vm.FieldEditIsSingleDate);
        Assert.False(vm.FieldEditIsMultipleDraft);
        Assert.False(vm.FieldEditUsesTextInput);
        Assert.Equal("2026-12-20", vm.FieldEditDate?.ToString("yyyy-MM-dd"));
        vm.FieldEditDate = new DateTime(2027, 2, 3);
        Assert.Equal("2027-02-03", vm.FieldEditDraft);
        Assert.False(vm.HasTaskFieldValidationMessage);
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);

        Assert.Equal(["2027-02-03"], source.FieldUpdates[0].Changes.Single().Values);
        Assert.Equal("2027-02-03", Item(dueId).Value);
        Assert.False(vm.IsEditingTaskField);

        vm.BeginTaskFieldEditCommand.Execute(Item(dueId));
        vm.FieldEditDraft = "2029-04-05";
        Assert.Equal("2029-04-05", vm.FieldEditDate?.ToString("yyyy-MM-dd"));
        vm.CancelTaskFieldEditCommand.Execute(null);

        vm.BeginTaskFieldEditCommand.Execute(Item(requiredDueId));
        Assert.Null(vm.FieldEditDate);
        Assert.Equal(string.Empty, vm.FieldEditDraft);
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);

        Assert.Single(source.FieldUpdates);
        Assert.True(vm.IsEditingTaskField);
        Assert.Equal("Required", vm.TaskFieldValidationMessage);
        vm.FieldEditDate = new DateTime(2028, 1, 1);
        Assert.False(vm.HasTaskFieldValidationMessage);
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);

        Assert.Equal(["2028-01-01"], source.FieldUpdates[1].Changes.Single().Values);
        Assert.Equal("2028-01-01", Item(requiredDueId).Value);
        Assert.False(vm.IsEditingTaskField);
    }

    [Fact]
    public async Task Multiple_values_use_editable_draft_rows_and_reject_embedded_line_breaks()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var tagsId = Guid.NewGuid();
        var requiredTagsId = Guid.NewGuid();
        var snapshot = SnapshotFor(projectId, TaskSummary(taskId, statusId));
        var currentDetails = SimpleTaskDetails(taskId, projectId, statusId, "Task") with
        {
            TypeId = typeId,
            Version = "v1",
            FieldViews =
            [
                new TaskerTaskFieldView(tagsId, "Tags", "string", true, false, "catalog", ["a", "b"], ["a", "b"]),
                new TaskerTaskFieldView(requiredTagsId, "Required tags", "string", true, true, "catalog", [], []),
            ],
        };
        var version = 1;
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            OnUpdateFields = (_, changes, _) =>
            {
                var updates = changes.ToDictionary(change => change.FieldId, change => change.Values.ToArray());
                currentDetails = currentDetails with
                {
                    Version = "v" + (++version),
                    FieldViews = currentDetails.FieldViews
                        .Select(field => updates.TryGetValue(field.FieldId, out var values)
                            ? field with { Values = values, Texts = values }
                            : field)
                        .ToArray(),
                };
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
        TaskCardFieldEditorItem Item(Guid id) => vm.TaskCardFieldEditors.Single(item => item.FieldId == id);

        vm.BeginTaskFieldEditCommand.Execute(Item(tagsId));

        Assert.True(vm.FieldEditIsMultipleDraft);
        Assert.False(vm.FieldEditUsesTextInput);
        Assert.False(vm.FieldEditIsMultipleEnum);
        Assert.Equal(["a", "b"], vm.FieldEditDrafts.Select(draft => draft.Value));
        vm.AddTaskFieldDraftCommand.Execute(null);
        Assert.Equal(3, vm.FieldEditDrafts.Count);
        Assert.Equal(string.Empty, vm.FieldEditDrafts[2].Value);
        vm.FieldEditDrafts[0].Value = " x ";
        vm.FieldEditDrafts[1].Value = " y ";
        Assert.Equal(" x \n y \n", vm.FieldEditDraft);
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);

        Assert.Equal(["x", "y"], source.FieldUpdates[0].Changes.Single().Values);
        Assert.Equal("x, y", Item(tagsId).Value);
        Assert.False(vm.IsEditingTaskField);

        vm.BeginTaskFieldEditCommand.Execute(Item(tagsId));
        vm.AddTaskFieldDraftCommand.Execute(null);
        vm.FieldEditDrafts[0].Value = "bad\nvalue";
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);

        Assert.Single(source.FieldUpdates);
        Assert.True(vm.IsEditingTaskField);
        Assert.Equal("A value cannot contain a line break", vm.TaskFieldValidationMessage);
        vm.FieldEditDrafts[0].Value = "z";
        Assert.False(vm.HasTaskFieldValidationMessage);
        vm.RemoveTaskFieldDraftCommand.Execute(vm.FieldEditDrafts[1]);
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);

        Assert.Equal(["z"], source.FieldUpdates[1].Changes.Single().Values);
        Assert.Equal("z", Item(tagsId).Value);

        vm.BeginTaskFieldEditCommand.Execute(Item(requiredTagsId));
        Assert.Empty(vm.FieldEditDrafts);
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);
        Assert.True(vm.IsEditingTaskField);
        Assert.Equal("Required", vm.TaskFieldValidationMessage);
        vm.AddTaskFieldDraftCommand.Execute(null);
        vm.FieldEditDrafts[0].Value = "ok";
        await vm.SaveTaskFieldCommand.ExecuteAsync(null);
        Assert.Equal(["ok"], source.FieldUpdates[2].Changes.Single().Values);
        Assert.Equal("ok", Item(requiredTagsId).Value);
    }

    [Fact]
    public async Task Task_type_change_preserves_field_draft_and_shows_server_error_hint()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var oldTypeId = Guid.NewGuid();
        var newTypeId = Guid.NewGuid();
        var setId = Guid.NewGuid();
        var noteId = Guid.NewGuid();
        var snapshot = SnapshotWithStatuses(
            projectId,
            [new TaskerStatusSummary(todoId, "Todo", "#2684FF", "")],
            [new TaskerStatusSetSummary(setId, "Set", [todoId])],
            TaskSummary(taskId, todoId));
        var currentDetails = SimpleTaskDetails(taskId, projectId, todoId, "Task") with
        {
            TypeId = oldTypeId,
            Version = "v1",
            FieldViews = [new TaskerTaskFieldView(noteId, "Note", "string", false, true, "type", ["old"], ["old"])],
        };
        var vocabulary = new TaskerTaskVocabulary(
            [
                new TaskerTaskTypeSummary(oldTypeId, "Task", setId, [noteId]),
                new TaskerTaskTypeSummary(newTypeId, "Feature", setId, [noteId]),
            ],
            [],
            []);
        var typeAttempts = 0;
        var source = new DelegateWorkspaceSource((_, _) => Task.FromResult(snapshot))
        {
            TaskDetails = (_, _, _, _) => Task.FromResult<TaskerTaskDetails?>(currentDetails),
            TaskVocabularyAsync = (_, _, _) => Task.FromResult<TaskerTaskVocabulary?>(vocabulary),
            OnUpdateType = (_, typeId, _, _) =>
            {
                typeAttempts++;
                if (typeAttempts == 1)
                {
                    throw new TaskerApiException("A required field is missing", "task.invalidFields", 400);
                }

                currentDetails = currentDetails with { TypeId = typeId, Version = "v2" };
                return currentDetails;
            },
            OnUpdateFields = (_, changes, _) =>
            {
                var update = Assert.Single(changes);
                var values = update.Values.ToArray();
                currentDetails = currentDetails with
                {
                    Version = "v3",
                    FieldViews = currentDetails.FieldViews
                        .Select(field => field.FieldId == update.FieldId
                            ? field with { Values = values, Texts = values }
                            : field)
                        .ToArray(),
                };
                return currentDetails;
            },
        };
        var vm = CreateTaskViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenTaskCommand.ExecuteAsync(vm.TaskListRows.Single(row => row.IsTask));
        var newType = vm.TaskTypeOptions.Single(option => option.Id == newTypeId);
        vm.BeginTaskFieldEditCommand.Execute(vm.TaskCardFieldEditors.Single(item => item.FieldId == noteId));
        vm.FieldEditDraft = "draft kept";

        await vm.ChangeTaskTypeCommand.ExecuteAsync(newType);

        Assert.Equal(1, typeAttempts);
        Assert.Single(source.TypeUpdates);
        Assert.Equal("Task", vm.TaskCardTypeName);
        Assert.True(vm.IsEditingTaskField);
        Assert.Equal("draft kept", vm.FieldEditDraft);
        Assert.True(vm.HasTaskCardActionMessage);
        Assert.Equal("Couldn't save: A required field is missing", vm.TaskCardActionMessage);

        await vm.ChangeTaskTypeCommand.ExecuteAsync(newType);

        Assert.Equal(2, typeAttempts);
        Assert.Equal(2, source.TypeUpdates.Count);
        Assert.Equal(newTypeId, source.TypeUpdates[^1].TypeId);
        Assert.Equal("Feature", vm.TaskCardTypeName);
        Assert.False(vm.HasTaskCardActionMessage);
        Assert.True(vm.IsEditingTaskField);
        Assert.Equal("draft kept", vm.FieldEditDraft);

        await vm.SaveTaskFieldCommand.ExecuteAsync(null);

        Assert.Equal(["draft kept"], source.FieldUpdates.Single().Changes.Single().Values);
        Assert.Equal("draft kept", vm.TaskCardFieldEditors.Single(item => item.FieldId == noteId).Value);
    }
}
