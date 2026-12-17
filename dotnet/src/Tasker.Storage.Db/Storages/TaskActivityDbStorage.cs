using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tasker.Core.AgentActivity;

namespace Tasker.Storage.Db.Storages;

internal sealed class TaskActivityDbStorage(AppDbContext context) : IAgentActivityStorage
{

    private static void Parameter(DbCommand command, string name, object? value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }

    public async Task Append(TaskActivityEntry entry, CancellationToken ct = default)
    {
        if (entry.AgentId == Guid.Empty || !Enum.IsDefined(entry.Operation) || !Enum.IsDefined(entry.Outcome))
            throw new ArgumentException("Invalid activity entry", nameof(entry));
        await context.Database.OpenConnectionAsync(ct);
        try
        {
            await using var tx = await context.Database.BeginTransactionAsync(ct);
            // UPDATE takes a write lock on SQLite and a row lock on PostgreSQL, before allocating a sequence.
            await context.Database.ExecuteSqlRawAsync("UPDATE task_activity_lock SET id = id WHERE id = 1", ct);
            await context.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO task_activity(agent, project, task, operation, outcome, at_ticks, before_snapshot, after_snapshot, tool, entity_kind, entity_id, comment_before, comment_after, entity_before, entity_after) VALUES ({entry.AgentId.ToString("D")}, {entry.ProjectId?.ToString("D")}, {entry.TaskId?.ToString("D")}, {(int)entry.Operation}, {(int)entry.Outcome}, {entry.At.UtcTicks}, {(TaskActivitySnapshotPolicy.MayStore(entry) && entry.Before != null ? JsonSerializer.Serialize(entry.Before, ActivityJson.Default.TaskContentSnapshot) : null)}, {(TaskActivitySnapshotPolicy.MayStore(entry) && entry.After != null ? JsonSerializer.Serialize(entry.After, ActivityJson.Default.TaskContentSnapshot) : null)}, {entry.Tool}, {entry.EntityKind}, {entry.EntityId?.ToString("D")}, {(entry.Outcome == TaskActivityOutcome.Success ? entry.CommentBefore : null)}, {(entry.Outcome == TaskActivityOutcome.Success ? entry.CommentAfter : null)}, {(entry.Outcome == TaskActivityOutcome.Success ? entry.EntityBefore?.GetRawText() : null)}, {(entry.Outcome == TaskActivityOutcome.Success ? entry.EntityAfter?.GetRawText() : null)})", ct);
            await context.Database.ExecuteSqlRawAsync("DELETE FROM task_activity WHERE seq <= COALESCE((SELECT seq FROM task_activity ORDER BY seq DESC LIMIT 1 OFFSET 10000), 0)", ct);
            await tx.CommitAsync(ct);
        }
        finally { await context.Database.CloseConnectionAsync(); }
    }

    public async Task<IReadOnlyList<TaskActivityPageItem>> VisiblePage(Guid agentId, IReadOnlyCollection<Guid>? visibleProjects, long? beforeSequence, int limit, CancellationToken ct = default)
    {
        if (agentId == Guid.Empty) throw new ArgumentException("Agent id is required", nameof(agentId));
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        if (beforeSequence is <= 0) throw new ArgumentOutOfRangeException(nameof(beforeSequence));
        var visible = visibleProjects?.Where(x => x != Guid.Empty).Distinct().Select(x => x.ToString("D")).ToArray();
        if (visible is { Length: 0 }) return [];
        await context.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            // JSON table functions avoid parameter limits even for very large visibility sets.
            var filter = visible is null ? "" : context.Database.IsSqlite()
                ? " AND project IN (SELECT value FROM json_each(@projects))"
                : " AND project IN (SELECT jsonb_array_elements_text(CAST(@projects AS jsonb)))";
            command.CommandText = "SELECT seq, agent, project, task, operation, outcome, at_ticks, before_snapshot, after_snapshot, tool, entity_kind, entity_id, comment_before, comment_after, entity_before, entity_after FROM task_activity WHERE agent = @agent AND project IS NOT NULL" + filter + (beforeSequence.HasValue ? " AND seq < @before" : "") + " ORDER BY seq DESC LIMIT @limit";
            Parameter(command, "@agent", agentId.ToString("D"));
            if (visible is not null) Parameter(command, "@projects", System.Text.Json.JsonSerializer.Serialize(visible));
            if (beforeSequence.HasValue) Parameter(command, "@before", beforeSequence.Value);
            Parameter(command, "@limit", limit);
            await using var reader = await command.ExecuteReaderAsync(ct);
            var result = new List<TaskActivityPageItem>();
            while (await reader.ReadAsync(ct))
                result.Add(new(reader.GetInt64(0), new(Guid.Parse(reader.GetString(1)), Guid.Parse(reader.GetString(2)), reader.IsDBNull(3) ? null : Guid.Parse(reader.GetString(3)), (TaskActivityOperation)reader.GetInt32(4), (TaskActivityOutcome)reader.GetInt32(5), new DateTimeOffset(reader.GetInt64(6), TimeSpan.Zero), reader.IsDBNull(7) ? null : JsonSerializer.Deserialize(reader.GetString(7), ActivityJson.Default.TaskContentSnapshot), reader.IsDBNull(8) ? null : JsonSerializer.Deserialize(reader.GetString(8), ActivityJson.Default.TaskContentSnapshot), reader.IsDBNull(9) ? null : reader.GetString(9), reader.IsDBNull(10) ? null : reader.GetString(10), reader.IsDBNull(11) ? null : Guid.Parse(reader.GetString(11)), reader.IsDBNull(12) ? null : reader.GetString(12), reader.IsDBNull(13) ? null : reader.GetString(13), reader.IsDBNull(14) ? null : JsonSerializer.Deserialize(reader.GetString(14), ActivityJson.Default.JsonElement), reader.IsDBNull(15) ? null : JsonSerializer.Deserialize(reader.GetString(15), ActivityJson.Default.JsonElement))));
            return result;
        }
        finally { await context.Database.CloseConnectionAsync(); }
    }
}
