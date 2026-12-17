using Tasker.Core.AgentActivity;
using Tasker.Core.Tasks;
using Tasker.Core;
using Tasker.Core.Fields;
using System.Text.Json;
using Tasker.Core.TaskSeries;
using Tasker.Core.Links;
using Xunit;

namespace Tasker.Tests;

public class TaskContentChangesTests
{
    [Fact]
    public void Generated_mcp_json_reads_string_enums_and_preserves_full_content()
    {
        var content = new string('я', 12000) + "\nконец";
        var item = new TaskItem { Id = Guid.NewGuid(), ProjectId = Guid.NewGuid(), TypeId = Guid.NewGuid(), StatusId = Guid.NewGuid(),
            Title = content, Description = content, Fields = [new(Guid.NewGuid(), [content], new("Своё", FieldType.String, true, true, null))],
            SeriesNumbers = [new TaskSeriesNumber(Guid.NewGuid(), 42)], Links = [new TaskLink(Guid.NewGuid(), Guid.NewGuid())],
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, Version = "v" };
        var wire = JsonSerializer.Serialize(item, TaskerJson.Options);
        var context = new ActivityJson(TaskerJson.Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var parsed = JsonSerializer.Deserialize(wire, context.TaskItem)!;
        var snapshot = TaskContentSnapshot.FromTask(parsed);
        var saved = JsonSerializer.Serialize(snapshot, ActivityJson.Default.TaskContentSnapshot);
        var restored = JsonSerializer.Deserialize(saved, ActivityJson.Default.TaskContentSnapshot)!;
        Assert.Equal(content, restored.Title);
        Assert.Equal(content, restored.Description);
        Assert.Equal(content, restored.Fields[0].Values[0]);
        Assert.Equal(item.Fields[0].Own, restored.Fields[0].Own);
        Assert.Equal(item.TypeId, restored.TypeId);
        Assert.Equal(item.StatusId, restored.StatusId);
        Assert.Equal(item.SeriesNumbers, restored.SeriesNumbers);
        Assert.Equal(item.Links, restored.Links);
    }

    [Fact]
    public void Legacy_snapshot_without_extended_fields_is_readable()
    {
        var json = $$"""{"ProjectId":"{{Guid.NewGuid()}}","TaskId":"{{Guid.NewGuid()}}","Title":"old","Description":null,"Fields":[]}""";
        var snapshot = JsonSerializer.Deserialize(json, ActivityJson.Default.TaskContentSnapshot)!;
        Assert.Equal("old", snapshot.Title);
        Assert.Null(snapshot.TypeId); Assert.Null(snapshot.StatusId);
        Assert.Null(snapshot.SeriesNumbers); Assert.Null(snapshot.Links);
    }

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
