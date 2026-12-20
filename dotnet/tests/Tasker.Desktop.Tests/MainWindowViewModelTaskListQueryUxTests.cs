using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Tests;

public sealed partial class MainWindowViewModelTests
{
    [Fact]
    public async Task Server_field_filter_supports_date_value_own_fields_and_own_date_fields()
    {
        var projectId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var statuses = new[] { new TaskerStatusSummary(todoId, "Todo", "#2684FF", "") };
        var snapshot = ServerQuerySnapshot(
            projectId,
            statuses,
            ServerTask(Guid.NewGuid(), "Baseline task", todoId, typeId));
        var (_, source, vm) = CreateServerQueryVm(snapshot);
        var dueId = Guid.NewGuid();
        source.Vocabulary = new TaskerTaskVocabulary(
            [new TaskerTaskTypeSummary(typeId, "Bug", snapshot.TaskList!.StatusSets[0].Id, [])],
            [new TaskerFieldDefinition(dueId, "Due", "date", false, null)],
            [],
            null,
            [
                new TaskerOwnField("Stage", "string", false, false, null),
                new TaskerOwnField("Ship", "date", false, false, null),
            ]);
        source.OnFirstPage = (_, _, _, _, _) => Task.FromResult<TaskerTaskListData?>(
            new TaskerTaskListData(
                statuses,
                snapshot.TaskList!.StatusSets,
                [],
                [ServerTask(Guid.NewGuid(), "Filtered field task", todoId, typeId)],
                1));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => vm.TaskListFieldFilterFieldOptions.Count == 3);
            var due = vm.TaskListFieldFilterFieldOptions.Single(option => option.Name == "Due");
            var stage = vm.TaskListFieldFilterFieldOptions.Single(option => option.Name == "Stage");
            var ship = vm.TaskListFieldFilterFieldOptions.Single(option => option.Name == "Ship");
            Assert.False(due.IsOwn);
            Assert.True(stage.IsOwn);
            Assert.Contains("custom", stage.DisplayLabel);

            vm.SelectedTaskListFieldFilterField = due;
            Assert.True(vm.IsTaskListFieldFilterDateField);
            Assert.True(vm.IsTaskListFieldFilterDateVisible);
            Assert.False(vm.IsTaskListFieldFilterTextValueVisible);
            Assert.False(vm.CanAddTaskListFieldFilter);
            vm.TaskListFieldFilterDateValue =
                new DateTimeOffset(2027, 2, 3, 0, 0, 0, TimeSpan.Zero);
            Assert.True(vm.CanAddTaskListFieldFilter);
            vm.AddTaskListFieldFilterCommand.Execute(null);
            await WaitUntilAsync(() => source.FirstPageRequests.Any(request =>
                request.Query.FieldFilters is ["Due=2027-02-03"]));
            Assert.Equal("Due=2027-02-03", Assert.Single(vm.TaskListFieldFilters).Text);

            vm.SelectedTaskListFieldFilterField = stage;
            Assert.False(vm.IsTaskListFieldFilterDateField);
            Assert.True(vm.IsTaskListFieldFilterTextValueVisible);
            vm.TaskListFieldFilterValueDraft = "Ready";
            vm.AddTaskListFieldFilterCommand.Execute(null);
            await WaitUntilAsync(() => source.FirstPageRequests.Any(request =>
                request.Query.FieldFilters is ["Due=2027-02-03", "Stage=Ready"]));

            vm.SelectedTaskListFieldFilterField = ship;
            Assert.True(vm.IsTaskListFieldFilterDateField);
            Assert.True(vm.IsTaskListFieldFilterDateVisible);
            vm.TaskListFieldFilterDateValue =
                new DateTimeOffset(2027, 3, 4, 0, 0, 0, TimeSpan.Zero);
            vm.AddTaskListFieldFilterCommand.Execute(null);
            await WaitUntilAsync(() => source.FirstPageRequests.Any(request =>
                request.Query.FieldFilters is ["Due=2027-02-03", "Stage=Ready", "Ship=2027-03-04"]));

            Assert.Equal(
                ["Due=2027-02-03", "Stage=Ready", "Ship=2027-03-04"],
                vm.TaskListFieldFilters.Select(item => item.Text));
            var saved = NewStore().Load().TaskListStates![projectId.ToString("D")];
            Assert.Equal(
                ["Due=2027-02-03", "Stage=Ready", "Ship=2027-03-04"],
                saved.FieldFilters);
            Assert.Contains(vm.TaskListRows, row => row.IsTask && row.Title == "Filtered field task");
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }
}
