using Microsoft.Data.Sqlite;
using System.Text.Json;
using Tasker.Core.AgentActivity;

namespace Tasker.Storage.Files.Storages;

// Local bounded activity store. Snapshots may contain sensitive task content; access is gated by the reader.
internal sealed class TaskActivityStore : IAgentActivityStorage
{
    private readonly string connectionString;
    private readonly int maximumEntries;

    public TaskActivityStore(string databaseFile, int maximumEntries = 10000)
    {
        if (maximumEntries <= 0) throw new ArgumentOutOfRangeException(nameof(maximumEntries));
        maximumEntries = Math.Min(maximumEntries, 100000);
        this.maximumEntries = maximumEntries;
        connectionString = new SqliteConnectionStringBuilder { DataSource = databaseFile, DefaultTimeout = 30, Pooling = false }.ToString();
    }

    private async Task<SqliteConnection> Open(CancellationToken ct)
    {
        var connection = new SqliteConnection(connectionString);
        try
        {
            await connection.OpenAsync(ct);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS task_activity (
                    seq INTEGER PRIMARY KEY AUTOINCREMENT, agent TEXT NOT NULL, project TEXT, task TEXT,
                    operation INTEGER NOT NULL, outcome INTEGER NOT NULL, at_ticks INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS task_activity_agent_seq ON task_activity(agent, seq DESC);
                """;
            await cmd.ExecuteNonQueryAsync(ct);
            // Serialize schema upgrades across processes; old rows remain NULL.
            using var migration = connection.BeginTransaction();
            cmd.Transaction = migration;
            foreach (var column in new[] { "before_snapshot", "after_snapshot", "tool", "entity_kind", "entity_id", "comment_before", "comment_after", "entity_before", "entity_after" })
            {
                cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('task_activity') WHERE name = '{column}'";
                if (Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) == 0)
                {
                    cmd.CommandText = $"ALTER TABLE task_activity ADD COLUMN {column} TEXT";
                    await cmd.ExecuteNonQueryAsync(ct);
                }
            }
            migration.Commit();
            return connection;
        }
        catch { await connection.DisposeAsync(); throw; }
    }

    public async Task Append(TaskActivityEntry entry, CancellationToken ct = default)
    {
        if (entry.AgentId == Guid.Empty || !Enum.IsDefined(entry.Operation) || !Enum.IsDefined(entry.Outcome))
            throw new ArgumentException("Invalid activity entry", nameof(entry));
        await using var connection = await Open(ct);
        using var transaction = connection.BeginTransaction();
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO task_activity(agent, project, task, operation, outcome, at_ticks, before_snapshot, after_snapshot, tool, entity_kind, entity_id, comment_before, comment_after, entity_before, entity_after)
            VALUES ($agent, $project, $task, $operation, $outcome, $at, $beforeSnapshot, $afterSnapshot, $tool, $kind, $entity, $commentBefore, $commentAfter, $entityBefore, $entityAfter);
            DELETE FROM task_activity WHERE seq <= COALESCE(
                (SELECT seq FROM task_activity ORDER BY seq DESC LIMIT 1 OFFSET $limit), 0);
            """;
        cmd.Parameters.AddWithValue("$agent", entry.AgentId.ToString("D"));
        cmd.Parameters.AddWithValue("$project", (object?)entry.ProjectId?.ToString("D") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$task", (object?)entry.TaskId?.ToString("D") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$operation", (int)entry.Operation);
        cmd.Parameters.AddWithValue("$outcome", (int)entry.Outcome);
        cmd.Parameters.AddWithValue("$at", entry.At.UtcTicks);
        cmd.Parameters.AddWithValue("$beforeSnapshot", TaskActivitySnapshotPolicy.MayStore(entry) && entry.Before != null ? JsonSerializer.Serialize(entry.Before, ActivityJson.Default.TaskContentSnapshot) : DBNull.Value);
        cmd.Parameters.AddWithValue("$afterSnapshot", TaskActivitySnapshotPolicy.MayStore(entry) && entry.After != null ? JsonSerializer.Serialize(entry.After, ActivityJson.Default.TaskContentSnapshot) : DBNull.Value);
        cmd.Parameters.AddWithValue("$tool", (object?)entry.Tool ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$kind", (object?)entry.EntityKind ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$entity", (object?)entry.EntityId?.ToString("D") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$commentBefore", entry.Outcome == TaskActivityOutcome.Success ? (object?)entry.CommentBefore ?? DBNull.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$commentAfter", entry.Outcome == TaskActivityOutcome.Success ? (object?)entry.CommentAfter ?? DBNull.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$entityBefore", entry.Outcome == TaskActivityOutcome.Success && entry.EntityBefore is { } eb ? eb.GetRawText() : DBNull.Value);
        cmd.Parameters.AddWithValue("$entityAfter", entry.Outcome == TaskActivityOutcome.Success && entry.EntityAfter is { } ea ? ea.GetRawText() : DBNull.Value);
        cmd.Parameters.AddWithValue("$limit", maximumEntries);
        await cmd.ExecuteNonQueryAsync(ct);
        transaction.Commit();
    }

    // Internal only: callers must enforce agent ownership and per-project visibility before exposing records.
    public async Task<IReadOnlyList<TaskActivityEntry>> Recent(Guid agentId, int limit, CancellationToken ct = default)
    {
        if (agentId == Guid.Empty || limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        await using var connection = await Open(ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT agent, project, task, operation, outcome, at_ticks, before_snapshot, after_snapshot, tool, entity_kind, entity_id, comment_before, comment_after, entity_before, entity_after FROM task_activity WHERE agent = $agent ORDER BY seq DESC LIMIT $limit";
        cmd.Parameters.AddWithValue("$agent", agentId.ToString("D"));
        cmd.Parameters.AddWithValue("$limit", limit);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var result = new List<TaskActivityEntry>();
        while (await reader.ReadAsync(ct))
            result.Add(new(Guid.Parse(reader.GetString(0)), reader.IsDBNull(1) ? null : Guid.Parse(reader.GetString(1)),
                reader.IsDBNull(2) ? null : Guid.Parse(reader.GetString(2)), (TaskActivityOperation)reader.GetInt32(3),
                (TaskActivityOutcome)reader.GetInt32(4), new DateTimeOffset(reader.GetInt64(5), TimeSpan.Zero), Snapshot(reader, 6), Snapshot(reader, 7), Text(reader, 8), Text(reader, 9), Id(reader, 10), Text(reader, 11), Text(reader, 12), Json(reader, 13), Json(reader, 14)));
        return result;
    }
    /// <summary>
    /// Keyset page, newest first. Project visibility is applied inside SQL before LIMIT to avoid leaking
    /// counts or starving a page with hidden entries. Project-less entries are excluded deliberately.
    /// The caller must first verify that the current human may manage the agent.
    /// </summary>
    public async Task<IReadOnlyList<TaskActivityPageItem>> VisiblePage(Guid agentId, IReadOnlyCollection<Guid>? visibleProjects,
        long? beforeSequence, int limit, CancellationToken ct = default)
    {
        if (agentId == Guid.Empty) throw new ArgumentException("Agent id is required", nameof(agentId));
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        if (beforeSequence is <= 0) throw new ArgumentOutOfRangeException(nameof(beforeSequence));
        var visible = visibleProjects?.Distinct().Where(id => id != Guid.Empty).ToHashSet();
        if (visible is { Count: 0 }) return [];
        await using var connection = await Open(ct);
        await using var cmd = connection.CreateCommand();
        // Use a temporary table rather than a dynamic IN list: there is no parameter-count limit and
        // only canonical Guid values enter it. Temp tables are connection-local, even under concurrency.
        cmd.CommandText = "CREATE TEMP TABLE visible_projects (id TEXT PRIMARY KEY)";
        await cmd.ExecuteNonQueryAsync(ct);
        foreach (var id in visible ?? [])
        {
            cmd.CommandText = "INSERT INTO visible_projects(id) VALUES ($id)";
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$id", id.ToString("D"));
            await cmd.ExecuteNonQueryAsync(ct);
        }
        cmd.Parameters.Clear();
        cmd.CommandText = """
            SELECT seq, agent, project, task, operation, outcome, at_ticks, before_snapshot, after_snapshot, tool, entity_kind, entity_id, comment_before, comment_after, entity_before, entity_after
            FROM task_activity WHERE agent = $agent
              AND project IS NOT NULL AND ($all = 1 OR project IN (SELECT id FROM visible_projects))
              AND ($before IS NULL OR seq < $before)
            ORDER BY seq DESC LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$agent", agentId.ToString("D"));
        cmd.Parameters.AddWithValue("$before", (object?)beforeSequence ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$all", visible is null ? 1 : 0);
        cmd.Parameters.AddWithValue("$limit", limit);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<TaskActivityPageItem>();
        while (await reader.ReadAsync(ct))
            rows.Add(new(reader.GetInt64(0), new(Guid.Parse(reader.GetString(1)), Guid.Parse(reader.GetString(2)),
                reader.IsDBNull(3) ? null : Guid.Parse(reader.GetString(3)), (TaskActivityOperation)reader.GetInt32(4),
                (TaskActivityOutcome)reader.GetInt32(5), new DateTimeOffset(reader.GetInt64(6), TimeSpan.Zero), Snapshot(reader, 7), Snapshot(reader, 8), Text(reader, 9), Text(reader, 10), Id(reader, 11), Text(reader, 12), Text(reader, 13), Json(reader, 14), Json(reader, 15))));
        return rows;
    }

    private static JsonElement? Json(SqliteDataReader reader, int index) => reader.IsDBNull(index) ? null : JsonSerializer.Deserialize(reader.GetString(index), ActivityJson.Default.JsonElement);
    private static string? Text(SqliteDataReader reader, int index) => reader.IsDBNull(index) ? null : reader.GetString(index);
    private static Guid? Id(SqliteDataReader reader, int index) => reader.IsDBNull(index) ? null : Guid.Parse(reader.GetString(index));

    private static TaskContentSnapshot? Snapshot(SqliteDataReader reader, int index) => reader.IsDBNull(index) ? null : JsonSerializer.Deserialize(reader.GetString(index), ActivityJson.Default.TaskContentSnapshot);
}
