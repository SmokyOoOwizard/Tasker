using Autofac;
using Tasker.Core.Projects;
using Tasker.Core.Tasks;
using Tasker.Storage.Files.Index;
using Tasker.Storage.Files.Storages;
using Xunit;

namespace Tasker.Tests;

public class BatchRecoveryRegressionTests
{
    [Fact]
    public async Task Initialized_index_read_recovers_failed_committed_batch_and_rescans()
    {
        using var h = new FilesHarness();
        var index = h.Container.Resolve<WorkspaceIndex>();
        await index.EnsureReady();
        var first = h.NewTask("first");
        var second = h.NewTask("second");
        TaskBatchJournal.CrashTestCheckpoint = phase => { if (phase == "after-publish") throw new IOException("injected"); };
        try { await Assert.ThrowsAsync<IOException>(() => h.Tasks.AddMany([first, second])); }
        finally { TaskBatchJournal.CrashTestCheckpoint = null; }
        var tasks = await index.All<TaskItem>(new IndexQuery(IndexKind.Task) { ProjectId = h.ProjectId });
        Assert.Contains(tasks, x => x.Id == first.Id);
        Assert.Contains(tasks, x => x.Id == second.Id);
        Assert.Empty(Directory.EnumerateDirectories(h.Directory_.BatchTransactions));
    }

    [Fact]
    public async Task Failed_initial_index_creation_can_be_retried_on_same_instance()
    {
        using var h = new FilesHarness();
        var index = h.Container.Resolve<WorkspaceIndex>();
        Directory.CreateDirectory(h.Directory_.IndexFile);
        await Assert.ThrowsAnyAsync<Exception>(() => index.EnsureReady());
        Directory.Delete(h.Directory_.IndexFile);
        await index.EnsureReady();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Mixed_journal_survives_external_project_folder_rename(bool legacy)
    {
        using var h = new FilesHarness();
        var projects = h.Container.Resolve<IProjectStorage>();
        await projects.Add(new Project { Id = h.ProjectId, Name = "Before", CreatedAt = DateTimeOffset.UnixEpoch, Version = "" });
        var original = h.NewTask("original");
        var version = await h.Tasks.Add(original);
        var added = h.NewTask("added");
        TaskBatchJournal.CrashTestCheckpoint = phase => { if (phase == "after-publish") throw new IOException("injected"); };
        try { await Assert.ThrowsAsync<IOException>(() => h.Tasks.ApplyMixedBatch([added], [new(original with { Title = "renamed" }, version)])); }
        finally { TaskBatchJournal.CrashTestCheckpoint = null; }
        var oldPath = Path.GetDirectoryName(h.Project.Tasks)!;
        if (legacy)
        {
            var manifestPath = Path.Combine(Assert.Single(Directory.EnumerateDirectories(h.Directory_.BatchTransactions)), "manifest.json");
            var json = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!;
            json["projectRelative"] = false;
            var prefix = Path.GetRelativePath(h.Directory_.Root, h.Project.Tasks);
            foreach (var entry in json["mixed"]!.AsArray())
            {
                entry!["destination"] = Path.Combine(prefix, (string)entry["destination"]!);
                if (entry["original"] != null) entry["original"] = Path.Combine(prefix, (string)entry["original"]!);
            }
            await File.WriteAllTextAsync(manifestPath, json.ToJsonString());
        }
        var newPath = Path.Combine(h.Directory_.Projects, ProjectFolders.FolderName("After", h.ProjectId));
        Directory.Move(oldPath, newPath);
        await h.Scope.Exclusive(h.ProjectId, () => Task.FromResult(0));
        Assert.Equal("renamed", (await h.Tasks.GetById(h.ProjectId, original.Id))!.Title);
        Assert.NotNull(await h.Tasks.GetById(h.ProjectId, added.Id));
        Assert.Empty(Directory.EnumerateDirectories(h.Directory_.BatchTransactions));
    }
}
