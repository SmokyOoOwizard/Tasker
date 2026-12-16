using Tasker.Core.Tasks;

namespace Tasker.Core.AgentActivity;

/// <summary>
/// A deliberately narrow projection for a future activity journal. Free text and custom field values
/// may contain credentials or sensitive data and must not be copied into journal records.
/// Names are resolved at read time, subject to project access; an absent name can be shown as an id.
/// </summary>
public sealed record TaskActivitySnapshot(Guid ProjectId, Guid TaskId, Guid StatusId, Guid TypeId)
{
    public static TaskActivitySnapshot FromTask(TaskItem task) =>
        new(task.ProjectId, task.Id, task.StatusId, task.TypeId);
}

public enum TaskActivityField { Status, Type }

public sealed record TaskActivityChange(TaskActivityField Field, Guid Before, Guid After);

public static class TaskActivityChanges
{
    /// <summary>Returns only explicitly permitted changes, in stable order; snapshots must describe the same task.</summary>
    public static IReadOnlyList<TaskActivityChange> Compare(TaskActivitySnapshot before, TaskActivitySnapshot after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (before.ProjectId != after.ProjectId || before.TaskId != after.TaskId)
            throw new ArgumentException("Snapshots must describe the same task in the same project.", nameof(after));

        var changes = new List<TaskActivityChange>(2);
        if (before.StatusId != after.StatusId)
            changes.Add(new(TaskActivityField.Status, before.StatusId, after.StatusId));
        if (before.TypeId != after.TypeId)
            changes.Add(new(TaskActivityField.Type, before.TypeId, after.TypeId));
        return changes;
    }
}
