using System.Text.Json;
using Tasker.Storage.Files.Storages;
using Tasker.Core.AgentActivity;
using Xunit;

namespace Tasker.Tests;

public class TaskActivityStoreTests
{
    [Fact]
    public void Legacy_snapshot_has_no_invented_series_references()
    {
        var project = Guid.NewGuid(); var task = Guid.NewGuid(); var series = Guid.NewGuid();
        var old = $"{{\"ProjectId\":\"{project}\",\"TaskId\":\"{task}\",\"Title\":\"old\",\"Fields\":[],\"SeriesNumbers\":[{{\"SeriesId\":\"{series}\",\"Number\":7}}]}}";
        var snapshot = JsonSerializer.Deserialize(old, ActivityJson.Default.TaskContentSnapshot)!;
        Assert.Equal(7, snapshot.SeriesNumbers![0].Number);
        Assert.Null(snapshot.SeriesReferences);
    }

    [Fact]
    public async Task Old_schema_migrates_and_snapshots_round_trip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"activity-{Guid.NewGuid():N}.db");
        try
        {
            var agent = Guid.NewGuid(); var project = Guid.NewGuid(); var task = Guid.NewGuid();
            await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
            {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "CREATE TABLE task_activity(seq INTEGER PRIMARY KEY AUTOINCREMENT, agent TEXT NOT NULL, project TEXT, task TEXT, operation INTEGER NOT NULL, outcome INTEGER NOT NULL, at_ticks INTEGER NOT NULL); INSERT INTO task_activity(agent,project,operation,outcome,at_ticks) VALUES ($agent,$project,1,1,0)";
                cmd.Parameters.AddWithValue("$agent", agent.ToString()); cmd.Parameters.AddWithValue("$project", project.ToString());
                await cmd.ExecuteNonQueryAsync();
            }
            var store = new TaskActivityStore(path);
            await ActivityStorageAssertions.EntitySnapshots(store, Guid.NewGuid(), project);
            await ActivityStorageAssertions.PartialLinkErrors(store);
            var snapshot = new TaskContentSnapshot(project, task, "title", "description", [new(Guid.NewGuid(), ["value"])]);
            var text = string.Concat(Enumerable.Repeat("длинный комментарий 🐈\n", 12000));
            await store.Append(new(agent, project, task, TaskActivityOperation.Update, TaskActivityOutcome.Success, DateTimeOffset.UtcNow, snapshot, snapshot, "update_task", "task", task, text, text + "after"));
            var rows = await store.VisiblePage(agent, [project], null, 10);
            Assert.Equal(text, rows[0].Entry.CommentBefore);
            Assert.Equal(text + "after", rows[0].Entry.CommentAfter);
            Assert.Equal("value", rows[0].Entry.After!.Fields[0].Values[0]);
            Assert.Equal("description", rows[0].Entry.Before!.Description);
            Assert.Equal("update_task", rows[0].Entry.Tool);
            Assert.Equal("task", rows[0].Entry.EntityKind);
            Assert.Equal(task, rows[0].Entry.EntityId);
            Assert.Null(rows[1].Entry.Before); Assert.Null(rows[1].Entry.After);
            Assert.Null(rows[1].Entry.CommentBefore); Assert.Null(rows[1].Entry.CommentAfter);
            Assert.Null(rows[1].Entry.EntityBefore); Assert.Null(rows[1].Entry.EntityAfter);
            await store.Append(new(agent, project, task, TaskActivityOperation.Other, TaskActivityOutcome.Error, DateTimeOffset.UtcNow, CommentBefore: text, CommentAfter: text));
            var failed = (await store.VisiblePage(agent, [project], null, 1))[0].Entry;
            Assert.Null(failed.CommentBefore); Assert.Null(failed.CommentAfter);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(path); }
    }

    [Fact]
    public async Task Persists_orders_and_bounds_records_without_mixing_agents()
    {
        var dir = Path.Combine(Path.GetTempPath(), "tasker-activity-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "activity.db");
            var a = Guid.NewGuid(); var b = Guid.NewGuid(); var project = Guid.NewGuid(); var task = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            var store = new TaskActivityStore(path, 3);
            await store.Append(new(a, project, task, TaskActivityOperation.Create, TaskActivityOutcome.Success, now));
            await store.Append(new(b, project, task, TaskActivityOperation.Update, TaskActivityOutcome.Error, now.AddSeconds(1)));
            await store.Append(new(a, project, task, TaskActivityOperation.Update, TaskActivityOutcome.Success, now.AddSeconds(2)));
            await store.Append(new(a, project, task, TaskActivityOperation.Delete, TaskActivityOutcome.Success, now.AddSeconds(3)));
            var reopened = new TaskActivityStore(path, 3);
            var entries = await reopened.Recent(a, 10);
            Assert.Equal(2, entries.Count);
            Assert.Equal(TaskActivityOperation.Delete, entries[0].Operation);
            Assert.Equal(TaskActivityOperation.Update, entries[1].Operation);
            Assert.Single(await reopened.Recent(b, 10));
            Assert.Equal(task, entries[0].TaskId);
            Assert.Equal(now.AddSeconds(3), entries[0].At);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reopened.Recent(a, 101));
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Concurrent_writers_keep_all_records_under_limit()
    {
        var dir = Path.Combine(Path.GetTempPath(), "tasker-activity-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "activity.db"); var agent = Guid.NewGuid();
            var stores = Enumerable.Range(0, 4).Select(_ => new TaskActivityStore(path, 100)).ToArray();
            // Initialize schema before simultaneous writers.
            await stores[0].Recent(agent, 1);
            await Task.WhenAll(Enumerable.Range(0, 40).Select(i => stores[i % stores.Length].Append(
                new(agent, null, null, TaskActivityOperation.Create, TaskActivityOutcome.Error, DateTimeOffset.UtcNow))));
            Assert.Equal(40, (await stores[0].Recent(agent, 100)).Count);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); }
    }
    [Fact]
    public async Task Pages_filter_projects_before_limit_and_cursor_is_stable_across_new_writes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "tasker-activity-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var store = new TaskActivityStore(Path.Combine(dir, "activity.db"));
            var agent = Guid.NewGuid(); var otherAgent = Guid.NewGuid(); var visible = Guid.NewGuid(); var hidden = Guid.NewGuid();
            async Task Add(Guid a, Guid? p) => await store.Append(new(a, p, Guid.NewGuid(), TaskActivityOperation.Update, TaskActivityOutcome.Success, DateTimeOffset.UtcNow));
            await Add(agent, visible); await Add(agent, hidden); await Add(agent, visible);
            await Add(otherAgent, visible); await Add(agent, null); await Add(agent, hidden);
            var first = await store.VisiblePage(agent, [visible], null, 1);
            Assert.Single(first);
            await Add(agent, visible);
            var next = await store.VisiblePage(agent, [visible], first[0].Sequence, 10);
            Assert.Single(next);
            Assert.True(next[0].Sequence < first[0].Sequence);
            Assert.Equal(visible, next[0].Entry.ProjectId);
            Assert.Empty(await store.VisiblePage(agent, [], null, 10));
            Assert.Equal(5, (await store.VisiblePage(agent, null, null, 100)).Count);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.VisiblePage(agent, [visible], 0, 1));
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); }
    }

}

internal static class ActivityStorageAssertions
{
    internal static async Task EntitySnapshots(IAgentActivityStorage store, Guid agent, Guid project)
    {
        using var beforeDocument = JsonDocument.Parse("""{"name":"до 🐈","nested":{"values":[1,true,null]}}""");
        using var afterDocument = JsonDocument.Parse("""{"name":"после","nested":{"values":[2,false,"x"]}}""");
        var before = beforeDocument.RootElement.Clone();
        var after = afterDocument.RootElement.Clone();
        var entry = new TaskActivityEntry(agent, project, null, TaskActivityOperation.Update,
            TaskActivityOutcome.Success, DateTimeOffset.UtcNow, EntityBefore: before, EntityAfter: after);
        await store.Append(entry);
        var saved = (await store.VisiblePage(agent, [project], null, 1))[0].Entry;
        Assert.Equal(before.GetRawText(), saved.EntityBefore!.Value.GetRawText());
        Assert.Equal(after.GetRawText(), saved.EntityAfter!.Value.GetRawText());
        await store.Append(entry with { Outcome = TaskActivityOutcome.Error });
        var failed = (await store.VisiblePage(agent, [project], null, 1))[0].Entry;
        Assert.Null(failed.EntityBefore); Assert.Null(failed.EntityAfter);
    }

    internal static async Task PartialLinkErrors(IAgentActivityStorage store)
    {
        var agent = Guid.NewGuid(); var project = Guid.NewGuid(); var task = Guid.NewGuid();
        var before = new TaskContentSnapshot(project, task, "secret", null, [], Links: [new(Guid.NewGuid(), Guid.NewGuid())]);
        var after = before with { Links = [] };
        var entry = new TaskActivityEntry(agent, project, task, TaskActivityOperation.Update, TaskActivityOutcome.Error,
            DateTimeOffset.UtcNow, before, after, "unlink_tasks", "task", task, "private", "private");
        await store.Append(entry);
        var saved = Assert.Single(await store.VisiblePage(agent, [project], null, 10)).Entry;
        Assert.Single(saved.Before!.Links!); Assert.Empty(saved.After!.Links!);
        Assert.Null(saved.CommentBefore); Assert.Null(saved.CommentAfter);
        foreach (var rejected in new[] { entry with { Tool = "update_task" }, entry with { After = before },
                     entry with { EntityId = Guid.NewGuid() }, entry with { After = after with { TaskId = Guid.NewGuid() } } })
        {
            await store.Append(rejected);
            var row = (await store.VisiblePage(agent, [project], null, 1))[0].Entry;
            Assert.Null(row.Before); Assert.Null(row.After);
        }
    }
}
