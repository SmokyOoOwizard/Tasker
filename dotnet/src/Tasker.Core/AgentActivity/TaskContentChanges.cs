using Tasker.Core.Tasks;
using Tasker.Core.Links;
using Tasker.Core.TaskSeries;
using Tasker.Core.Fields;

namespace Tasker.Core.AgentActivity;

/// <summary>
/// Task content only, never transport arguments, authorization headers or tokens. It can contain sensitive
/// user-entered data; access must require both agent management and current project visibility.
/// </summary>
public sealed record TaskContentSnapshot(Guid ProjectId, Guid TaskId, string Title, string? Description,
    IReadOnlyList<TaskField> Fields, Guid? TypeId = null, Guid? StatusId = null,
    IReadOnlyList<TaskSeriesNumber>? SeriesNumbers = null, IReadOnlyList<TaskLink>? Links = null,
    IReadOnlyList<TaskSeriesReferenceSnapshot>? SeriesReferences = null,
    string? TypeName = null, string? StatusName = null,
    IReadOnlyList<TaskLinkReferenceSnapshot>? LinkReferences = null,
    IReadOnlyList<TaskFieldReferenceSnapshot>? FieldReferences = null)
{
    public static TaskContentSnapshot FromTask(TaskItem task) => new(task.ProjectId, task.Id, task.Title, task.Description,
        task.Fields.Select(field => new TaskField(field.FieldId, field.Values.ToArray(), field.Own)).ToArray(),
        task.TypeId, task.StatusId, task.SeriesNumbers.ToArray(), task.Links.ToArray());
}

/// <summary>Series prefix as observed when the task snapshot was captured; null if the series could not be resolved.</summary>
public sealed record TaskSeriesReferenceSnapshot(Guid SeriesId, int Number, string? Prefix);

/// <summary>Link names and the target task label as observed when the task snapshot was captured.</summary>
public sealed record TaskLinkReferenceSnapshot(Guid TypeId, Guid TargetId, string? TypeName,
    string? TargetTitle, IReadOnlyList<TaskSeriesReferenceSnapshot>? TargetSeriesReferences);

/// <summary>Field name, definition and display values (enum value names) as observed when the snapshot was captured.</summary>
public sealed record TaskFieldReferenceSnapshot(Guid FieldId, string? Name, FieldType? Type, bool? Required,
    bool? Multiple, Guid? EnumId, IReadOnlyList<string>? Texts);

public sealed record TaskTextChange(string? Before, string? After);
public sealed record TaskFieldChange(Guid FieldId, TaskField? Before, TaskField? After);
public sealed record TaskContentDiff(TaskTextChange? Title, TaskTextChange? Description, IReadOnlyList<TaskFieldChange> Fields);

public static class TaskContentChanges
{
    public static TaskContentDiff Compare(TaskContentSnapshot before, TaskContentSnapshot after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (before.ProjectId != after.ProjectId || before.TaskId != after.TaskId)
            throw new ArgumentException("Snapshots must describe the same task in the same project.", nameof(after));
        var oldFields = before.Fields.ToDictionary(x => x.FieldId);
        var newFields = after.Fields.ToDictionary(x => x.FieldId);
        var fields = new List<TaskFieldChange>();
        foreach (var id in oldFields.Keys.Union(newFields.Keys).Order())
        {
            oldFields.TryGetValue(id, out var oldField);
            newFields.TryGetValue(id, out var newField);
            if (oldField is null || newField is null || oldField.Own != newField.Own || !oldField.Values.SequenceEqual(newField.Values))
                fields.Add(new(id, oldField, newField));
        }
        return new(before.Title == after.Title ? null : new(before.Title, after.Title),
            before.Description == after.Description ? null : new(before.Description, after.Description), fields);
    }
}
