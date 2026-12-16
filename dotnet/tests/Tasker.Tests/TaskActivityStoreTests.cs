using Tasker.Storage.Files.Storages;
using Tasker.Core.AgentActivity;
using Xunit;

namespace Tasker.Tests;

public class TaskActivityStoreTests
{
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
