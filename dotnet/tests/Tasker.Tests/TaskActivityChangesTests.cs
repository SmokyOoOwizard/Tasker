using System.Text.Json;
using Tasker.Core.AgentActivity;
using Tasker.Core.Tasks;
using Xunit;

namespace Tasker.Tests;

public class TaskActivityChangesTests
{
    private static TaskItem TaskWithText(string title, string description) => new()
    {
        Id = Guid.NewGuid(), ProjectId = Guid.NewGuid(), StatusId = Guid.NewGuid(), TypeId = Guid.NewGuid(),
        Title = title, Description = description, Version = "version", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
    };

    [Fact]
    public void Projection_never_contains_free_text_or_version()
    {
        var task = TaskWithText("secret-title", "secret-description");
        var snapshot = TaskActivitySnapshot.FromTask(task);
        var json = JsonSerializer.Serialize(snapshot);
        Assert.DoesNotContain("secret", json);
        Assert.DoesNotContain("version", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(task.Id, snapshot.TaskId);
        Assert.Equal(task.ProjectId, snapshot.ProjectId);
    }

    [Fact]
    public void Compare_reports_allowed_changes_in_order_and_ignores_text()
    {
        var task = TaskWithText("before", "secret");
        var updated = task with { Title = "after", StatusId = Guid.NewGuid(), TypeId = Guid.NewGuid() };
        var changes = TaskActivityChanges.Compare(TaskActivitySnapshot.FromTask(task), TaskActivitySnapshot.FromTask(updated));
        Assert.Equal([new(TaskActivityField.Status, task.StatusId, updated.StatusId), new(TaskActivityField.Type, task.TypeId, updated.TypeId)], changes);
        Assert.Empty(TaskActivityChanges.Compare(TaskActivitySnapshot.FromTask(task), TaskActivitySnapshot.FromTask(task with { Title = "different" })));
    }

    [Fact]
    public void Compare_rejects_mismatched_task_or_project()
    {
        var s = TaskActivitySnapshot.FromTask(TaskWithText("a", "b"));
        Assert.Throws<ArgumentException>(() => TaskActivityChanges.Compare(s, s with { TaskId = Guid.NewGuid() }));
        Assert.Throws<ArgumentException>(() => TaskActivityChanges.Compare(s, s with { ProjectId = Guid.NewGuid() }));
    }
}
