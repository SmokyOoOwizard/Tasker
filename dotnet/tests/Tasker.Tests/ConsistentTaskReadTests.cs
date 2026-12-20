using Autofac;
using Tasker.Core.IO;
using Tasker.Core.Tasks;
using Tasker.Storage.Files.Storages;
using Xunit;

namespace Tasker.Tests;

public class ConsistentTaskReadTests
{
    [Fact]
    public async Task Indexed_and_file_reads_wait_for_writer_even_after_index_is_ready()
    {
        using var h = new FilesHarness();
        var task = h.NewTask("before");
        await h.Tasks.Add(task);
        await h.Tasks.GetAll(h.ProjectId, new TaskFilter());
        Task<TaskItem[]> list;
        Task<TaskItem?> get;
        using (await FileLock.Acquire(h.Directory_.WriteLock))
        {
            list = h.Tasks.GetAll(h.ProjectId, new TaskFilter());
            get = h.Tasks.GetById(h.ProjectId, task.Id);
            await Task.Delay(150);
            Assert.False(list.IsCompleted);
            Assert.False(get.IsCompleted);
        }
        Assert.Single(await list.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.NotNull(await get.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task First_read_completes_failed_mixed_publication(bool byId)
    {
        using var h = new FilesHarness();
        var old = h.NewTask("old");
        var version = await h.Tasks.Add(old);
        var added = h.NewTask("added");
        // Инициализированный независимый индекс как у уже работающего демона.
        var reader = h.Open().Resolve<ITaskStorage>();
        await reader.GetAll(h.ProjectId, new TaskFilter());
        TaskBatchJournal.CrashTestCheckpoint = phase => { if (phase == "after-publish") throw new IOException("injected"); };
        try { await Assert.ThrowsAsync<IOException>(() => h.Tasks.ApplyMixedBatch([added], [new(old with { Title = "new" }, version)])); }
        finally { TaskBatchJournal.CrashTestCheckpoint = null; }
        if (byId)
            Assert.Equal("new", (await reader.GetById(h.ProjectId, old.Id))!.Title);
        else
        {
            var all = await reader.GetAll(h.ProjectId, new TaskFilter());
            Assert.Contains(all, x => x.Id == old.Id && x.Title == "new");
            Assert.Contains(all, x => x.Id == added.Id);
        }
        Assert.Empty(Directory.EnumerateDirectories(h.Directory_.BatchTransactions));
    }
}
