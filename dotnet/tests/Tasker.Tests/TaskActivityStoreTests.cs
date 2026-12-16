using Tasker.Storage.Files.Storages;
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
}
