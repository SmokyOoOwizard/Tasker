using Autofac;
using Microsoft.Data.Sqlite;
using Tasker.Core;
using Tasker.Core.AgentActivity;
using Tasker.Storage.Db;
using Tasker.Storage.Db.Configs.Tasker;
using Xunit;

namespace Tasker.Tests;

public class TaskActivityDbTests
{
    [Fact]
    public async Task Existing_database_is_upgraded_and_pages_filter_before_limit()
    {
        var path = Path.Combine(Path.GetTempPath(), $"activity-{Guid.NewGuid():N}.db");
        try
        {
            var builder = new ContainerBuilder();
            builder.RegisterModule(new DbStorageModule(new DbConfigs { SqliteFile = path }));
            using var container = builder.Build();
            await container.Resolve<IStorageLifecycle>().Start(default);
            // Simulate a database created before the activity feature.
            await using (var conn = new SqliteConnection($"Data Source={path}"))
            {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "DROP TABLE task_activity; DROP TABLE task_activity_lock; CREATE TABLE task_activity(seq INTEGER PRIMARY KEY AUTOINCREMENT, agent TEXT NOT NULL, project TEXT, task TEXT, operation INTEGER NOT NULL, outcome INTEGER NOT NULL, at_ticks BIGINT NOT NULL)";
                await cmd.ExecuteNonQueryAsync();
            }
            // Preserve a row from the old schema to verify migration does not invent snapshots.
            var legacyAgent = Guid.NewGuid(); var legacyProject = Guid.NewGuid();
            await using (var conn = new SqliteConnection($"Data Source={path}"))
            {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO task_activity(agent, project, operation, outcome, at_ticks) VALUES ($agent, $project, 1, 1, 0)";
                cmd.Parameters.AddWithValue("$agent", legacyAgent.ToString());
                cmd.Parameters.AddWithValue("$project", legacyProject.ToString());
                await cmd.ExecuteNonQueryAsync();
            }
            await container.Resolve<IStorageLifecycle>().Start(default);
            using var scope = container.BeginLifetimeScope();
            var store = scope.Resolve<IAgentActivityStorage>();
            var legacy = Assert.Single(await store.VisiblePage(legacyAgent, [legacyProject], null, 10)).Entry;
            Assert.Null(legacy.EntityBefore); Assert.Null(legacy.EntityAfter);
            await ActivityStorageAssertions.EntitySnapshots(store, Guid.NewGuid(), legacyProject);
            await ActivityStorageAssertions.PartialLinkErrors(store);
            var agent = Guid.NewGuid(); var visible = Guid.NewGuid(); var hidden = Guid.NewGuid();
            var statusId = Guid.NewGuid();
            var text = string.Concat(Enumerable.Repeat("длинный комментарий 🐈\n", 12000));
            async Task Add(Guid? project) => await store.Append(new(agent, project, null, TaskActivityOperation.Other, TaskActivityOutcome.Success, DateTimeOffset.UtcNow, Tool: "create_status", EntityKind: "status", EntityId: statusId));
            var snapshot = new TaskContentSnapshot(visible, Guid.NewGuid(), "title", "description", [new(Guid.NewGuid(), ["value"])]);
            await store.Append(new(agent, visible, snapshot.TaskId, TaskActivityOperation.Create, TaskActivityOutcome.Success, DateTimeOffset.UtcNow, null, snapshot, CommentBefore: text, CommentAfter: text + "after"));
            await Add(visible); await Add(hidden); await Add(null);
            var page = await store.VisiblePage(agent, [visible], null, 1);
            Assert.Single(page);
            Assert.Equal("create_status", page[0].Entry.Tool);
            Assert.Equal("status", page[0].Entry.EntityKind);
            Assert.Equal(statusId, page[0].Entry.EntityId);
            var next = await store.VisiblePage(agent, [visible], page[0].Sequence, 1);
            Assert.Single(next); Assert.True(next[0].Sequence < page[0].Sequence);
            Assert.Equal("value", next[0].Entry.After!.Fields[0].Values[0]);
            Assert.Equal(text, next[0].Entry.CommentBefore);
            Assert.Equal(text + "after", next[0].Entry.CommentAfter);
            Assert.Equal(3, (await store.VisiblePage(agent, null, null, 100)).Count);
            Assert.Empty(await store.VisiblePage(agent, [], null, 1));
            await store.Append(new(agent, visible, null, TaskActivityOperation.Other, TaskActivityOutcome.Error, DateTimeOffset.UtcNow, CommentBefore: text, CommentAfter: text));
            var failed = (await store.VisiblePage(agent, [visible], null, 1))[0].Entry;
            Assert.Null(failed.CommentBefore); Assert.Null(failed.CommentAfter);
        }
        finally { SqliteConnection.ClearAllPools(); File.Delete(path); }
    }

    [Fact]
    public async Task Concurrent_scopes_do_not_lose_records()
    {
        var path = Path.Combine(Path.GetTempPath(), $"activity-{Guid.NewGuid():N}.db");
        try
        {
            var builder = new ContainerBuilder();
            builder.RegisterModule(new DbStorageModule(new DbConfigs { SqliteFile = path }));
            using var container = builder.Build();
            await container.Resolve<IStorageLifecycle>().Start(default);
            var agent = Guid.NewGuid(); var project = Guid.NewGuid();
            await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => Task.Run(async () => {
                using var scope = container.BeginLifetimeScope();
                await scope.Resolve<IAgentActivityStorage>().Append(new(agent, project, null, TaskActivityOperation.Update, TaskActivityOutcome.Success, DateTimeOffset.UtcNow));
            })));
            using var readScope = container.BeginLifetimeScope();
            var rows = await readScope.Resolve<IAgentActivityStorage>().VisiblePage(agent, null, null, 100);
            Assert.Equal(40, rows.Count);
            Assert.Equal(40, rows.Select(x => x.Sequence).Distinct().Count());
        }
        finally { SqliteConnection.ClearAllPools(); File.Delete(path); }
    }
    [Fact]
    public async Task Append_prunes_oldest_beyond_retention_limit()
    {
        var path = Path.Combine(Path.GetTempPath(), $"activity-{Guid.NewGuid():N}.db");
        try
        {
            var builder = new ContainerBuilder();
            builder.RegisterModule(new DbStorageModule(new DbConfigs { SqliteFile = path }));
            using var container = builder.Build();
            await container.Resolve<IStorageLifecycle>().Start(default);
            var agent = Guid.NewGuid(); var project = Guid.NewGuid();
            await using (var conn = new SqliteConnection($"Data Source={path}"))
            {
                await conn.OpenAsync();
                await using var command = conn.CreateCommand();
                command.CommandText = """
                    WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<10000)
                    INSERT INTO task_activity(agent, project, operation, outcome, at_ticks)
                    SELECT $agent, $project, 1, 1, x FROM n;
                    """;
                command.Parameters.AddWithValue("$agent", agent.ToString("D"));
                command.Parameters.AddWithValue("$project", project.ToString("D"));
                await command.ExecuteNonQueryAsync();
            }
            using var scope = container.BeginLifetimeScope();
            await scope.Resolve<IAgentActivityStorage>().Append(new(agent, project, null, TaskActivityOperation.Delete, TaskActivityOutcome.Success, DateTimeOffset.UtcNow));
            await using var check = new SqliteConnection($"Data Source={path}");
            await check.OpenAsync();
            await using var query = check.CreateCommand();
            query.CommandText = "SELECT COUNT(*) FROM task_activity";
            Assert.Equal(10000L, (long)(await query.ExecuteScalarAsync())!);
            query.CommandText = "SELECT MIN(seq) FROM task_activity";
            Assert.Equal(2L, (long)(await query.ExecuteScalarAsync())!);
            Assert.Equal(TaskActivityOperation.Delete, (await scope.Resolve<IAgentActivityStorage>().VisiblePage(agent, null, null, 1))[0].Entry.Operation);
        }
        finally { SqliteConnection.ClearAllPools(); File.Delete(path); }
    }

}
