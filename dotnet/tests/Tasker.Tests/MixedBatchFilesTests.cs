using Tasker.Core.Tasks;
using Tasker.Storage.Files.Storages;
using Xunit;

namespace Tasker.Tests;

public class MixedBatchFilesTests
{
    [Fact]
    public async Task Mixed_add_and_rename_update_and_stale_rejection()
    {
        using var h = new FilesHarness();
        var original = h.NewTask("Original");
        var version = await h.Tasks.Add(original);
        var added = h.NewTask("Added");
        var stale = await h.Tasks.ApplyMixedBatch([added], [new(original with { Title = "Renamed" }, "stale")]);
        Assert.Null(stale);
        Assert.Null(await h.Tasks.GetById(h.ProjectId, added.Id));
        var result = await h.Tasks.ApplyMixedBatch([added], [new(original with { Title = "Renamed" }, version)]);
        Assert.NotNull(result);
        Assert.Equal("Renamed", (await h.Tasks.GetById(h.ProjectId, original.Id))!.Title);
        Assert.Equal(result.Value.Updated[0], (await h.Tasks.GetById(h.ProjectId, original.Id))!.Version);
        Assert.Equal(result.Value.Added[0], (await h.Tasks.GetById(h.ProjectId, added.Id))!.Version);
        Assert.False(File.Exists(h.Project.TaskFile(original.Id, original.Title)));
    }

    [Fact]
    public async Task Committed_mixed_journal_recovers_after_publication_failure()
    {
        using var h = new FilesHarness();
        var original = h.NewTask("Original");
        var version = await h.Tasks.Add(original);
        var added = h.NewTask("Added");
        TaskBatchJournal.CrashTestCheckpoint = phase => { if (phase == "after-publish") throw new IOException("injected"); };
        try
        {
            await Assert.ThrowsAsync<IOException>(() => h.Tasks.ApplyMixedBatch([added], [new(original with { Title = "Renamed" }, version)]));
        }
        finally { TaskBatchJournal.CrashTestCheckpoint = null; }
        Assert.Single(Directory.EnumerateDirectories(h.Directory_.BatchTransactions));
        await h.Scope.Exclusive(h.ProjectId, () => Task.FromResult(0));
        Assert.Equal("Renamed", (await h.Tasks.GetById(h.ProjectId, original.Id))!.Title);
        Assert.NotNull(await h.Tasks.GetById(h.ProjectId, added.Id));
        Assert.Empty(Directory.EnumerateDirectories(h.Directory_.BatchTransactions));
    }

    [Fact]
    public async Task Recovery_preserves_external_edit_of_original()
    {
        using var h = new FilesHarness();
        var original = h.NewTask("Original");
        var version = await h.Tasks.Add(original);
        var path = h.Project.TaskFile(original.Id, original.Title);
        TaskBatchJournal.CrashTestCheckpoint = phase =>
        {
            if (phase == "before-commit") File.AppendAllText(path, "\n# external edit\n");
        };
        try
        {
            await Assert.ThrowsAsync<IOException>(() => h.Tasks.ApplyMixedBatch([], [new(original with { Title = "Renamed" }, version)]));
        }
        finally { TaskBatchJournal.CrashTestCheckpoint = null; }
        await Assert.ThrowsAsync<IOException>(() => h.Scope.Exclusive(h.ProjectId, () => Task.FromResult(0)));
        Assert.Contains("external edit", await File.ReadAllTextAsync(path));
        Assert.Single(Directory.EnumerateDirectories(h.Directory_.BatchTransactions));
    }
}
