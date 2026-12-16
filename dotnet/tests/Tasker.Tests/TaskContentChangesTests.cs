using Tasker.Core.AgentActivity;
using Tasker.Core.Tasks;
using Xunit;

namespace Tasker.Tests;

public class TaskContentChangesTests
{
    [Fact]
    public void Captures_text_and_field_changes_without_transport_data()
    {
        var id = Guid.NewGuid(); var added = Guid.NewGuid(); var values = new[] { "old" };
        var original = new TaskItem { Id = Guid.NewGuid(), ProjectId = Guid.NewGuid(), TypeId = Guid.NewGuid(), StatusId = Guid.NewGuid(),
            Title = "Before", Description = null, Fields = [new(id, values)], CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow, Version = "auth-not-in-snapshot" };
        var before = TaskContentSnapshot.FromTask(original);
        values[0] = "mutated";
        var after = TaskContentSnapshot.FromTask(original with { Title = "After", Description = "Description", Fields = [new(id, ["new"]), new(added, ["added"])] });
        var diff = TaskContentChanges.Compare(before, after);
        Assert.Equal(new("Before", "After"), diff.Title);
        Assert.Equal(new(null, "Description"), diff.Description);
        Assert.Equal(2, diff.Fields.Count);
        Assert.Equal("old", diff.Fields.Single(x => x.FieldId == id).Before!.Values[0]);
        Assert.Equal("new", diff.Fields.Single(x => x.FieldId == id).After!.Values[0]);
        Assert.Null(diff.Fields.Single(x => x.FieldId == added).Before);
        Assert.DoesNotContain("auth-not-in-snapshot", System.Text.Json.JsonSerializer.Serialize(before));
    }

    [Fact]
    public void Equal_values_are_not_changes_and_cross_task_is_rejected()
    {
        var id = Guid.NewGuid(); var p = Guid.NewGuid(); var t = Guid.NewGuid();
        var first = new TaskContentSnapshot(p, t, "same", "same", [new(id, ["a", "b"])]);
        var second = new TaskContentSnapshot(p, t, "same", "same", [new(id, ["a", "b"])]);
        var diff = TaskContentChanges.Compare(first, second);
        Assert.Null(diff.Title); Assert.Null(diff.Description); Assert.Empty(diff.Fields);
        Assert.Throws<ArgumentException>(() => TaskContentChanges.Compare(first, second with { ProjectId = Guid.NewGuid() }));
        Assert.Throws<ArgumentException>(() => TaskContentChanges.Compare(first, second with { TaskId = Guid.NewGuid() }));
    }
}
