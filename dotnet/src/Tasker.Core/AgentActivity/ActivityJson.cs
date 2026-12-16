using System.Text.Json.Serialization;
using Tasker.Core.Tasks;

namespace Tasker.Core.AgentActivity;

[JsonSerializable(typeof(TaskContentSnapshot))]
[JsonSerializable(typeof(TaskItem))]
public sealed partial class ActivityJson : JsonSerializerContext;
