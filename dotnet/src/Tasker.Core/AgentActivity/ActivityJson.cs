using System.Text.Json.Serialization;
using Tasker.Core.Tasks;

namespace Tasker.Core.AgentActivity;

[JsonSerializable(typeof(TaskContentSnapshot))]
[JsonSerializable(typeof(TaskItem))]
[JsonSerializable(typeof(Tasker.Core.Comments.TaskComment))]
[JsonSerializable(typeof(Tasker.Core.Locks.LockInfo))]
[JsonSerializable(typeof(System.Text.Json.JsonElement))]
[JsonSerializable(typeof(Tasker.Core.Projects.Project))]
[JsonSerializable(typeof(Tasker.Core.Statuses.Status))]
[JsonSerializable(typeof(Tasker.Core.Statuses.StatusSet))]
[JsonSerializable(typeof(Tasker.Core.Tasks.TaskType))]
[JsonSerializable(typeof(Tasker.Core.Boards.Board))]
[JsonSerializable(typeof(Tasker.Core.Links.LinkType))]
[JsonSerializable(typeof(Tasker.Core.TaskSeries.Series))]
[JsonSerializable(typeof(Tasker.Core.Fields.FieldDefinition))]
[JsonSerializable(typeof(Tasker.Core.Fields.FieldEnum))]
public sealed partial class ActivityJson : JsonSerializerContext;
