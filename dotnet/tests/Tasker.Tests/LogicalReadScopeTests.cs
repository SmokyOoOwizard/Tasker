using Autofac;
using Tasker.Core.Tasks;
using Tasker.Storage.Files.Storages;
using Xunit;

namespace Tasker.Tests;

public class LogicalReadScopeTests
{
    [Fact]
    public async Task Read_holds_writer_out_between_reads_and_nested_read_is_reentrant()
    {
        using var h = new FilesHarness();
        var item = h.NewTask("before");
        await h.Tasks.Add(item);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = h.Scope.Read(h.ProjectId, async () =>
        {
            var first = await h.Tasks.GetById(h.ProjectId, item.Id);
            entered.SetResult();
            await proceed.Task;
            var second = await h.Scope.Read(h.ProjectId, () => h.Tasks.GetById(h.ProjectId, item.Id));
            return (first, second);
        });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var writer = h.Open().Resolve<ITaskStorage>().Add(h.NewTask("after"));
        try
        {
            await Task.Delay(150);
            Assert.False(writer.IsCompleted);
        }
        finally { proceed.TrySetResult(); }
        var result = await reading.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(result.first, result.second);
        await writer.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Read_recovers_before_action_and_refreshes_independent_index()
    {
        using var h = new FilesHarness();
        var old = h.NewTask("old");
        var version = await h.Tasks.Add(old);
        var added = h.NewTask("added");
        var other = h.Open();
        var reader = other.Resolve<ITaskStorage>();
        await reader.GetAll(h.ProjectId, new TaskFilter());
        TaskBatchJournal.CrashTestCheckpoint = phase => { if (phase == "after-publish") throw new IOException("injected"); };
        try { await Assert.ThrowsAsync<IOException>(() => h.Tasks.ApplyMixedBatch([added], [new(old with { Title = "new" }, version)])); }
        finally { TaskBatchJournal.CrashTestCheckpoint = null; }
        var scope = other.Resolve<Tasker.Core.TaskSeries.IWriteScope>();
        var all = await scope.Read(h.ProjectId, () => reader.GetAll(h.ProjectId, new TaskFilter())).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains(all, x => x.Id == old.Id && x.Title == "new");
        Assert.Contains(all, x => x.Id == added.Id);
        Assert.Empty(Directory.EnumerateDirectories(h.Directory_.BatchTransactions));
    }
    [Fact]
    public async Task Recovery_index_failure_keeps_journal_until_successful_retry()
    {
        using var h = new FilesHarness();
        var readerContainer = h.Open();
        var reader = readerContainer.Resolve<ITaskStorage>();
        var scope = readerContainer.Resolve<Tasker.Core.TaskSeries.IWriteScope>();
        await reader.GetAll(h.ProjectId, new TaskFilter());
        var item = h.NewTask("recovered");
        TaskBatchJournal.CrashTestCheckpoint = phase => { if (phase == "after-publish") throw new IOException("publish failure"); };
        try { await Assert.ThrowsAsync<IOException>(() => h.Tasks.AddMany([item])); }
        finally { TaskBatchJournal.CrashTestCheckpoint = null; }

        TaskBatchJournal.CrashTestCheckpoint = phase => { if (phase == "before-recovery-index-sync") throw new IOException("index failure"); };
        try { await Assert.ThrowsAsync<IOException>(() => scope.Read(h.ProjectId, () => reader.GetAll(h.ProjectId, new TaskFilter()))); }
        finally { TaskBatchJournal.CrashTestCheckpoint = null; }
        Assert.NotEmpty(Directory.EnumerateDirectories(h.Directory_.BatchTransactions));
        var result = await scope.Read(h.ProjectId, () => reader.GetAll(h.ProjectId, new TaskFilter()));
        Assert.Contains(result, x => x.Id == item.Id);
        Assert.Empty(Directory.EnumerateDirectories(h.Directory_.BatchTransactions));
    }
}
