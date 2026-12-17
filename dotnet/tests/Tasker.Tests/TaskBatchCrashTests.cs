using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Tasker.Core.Tasks;
using Tasker.Storage.Files;
using Tasker.Storage.Files.Storages;
using Xunit;

namespace Tasker.Tests;

public class TaskBatchCrashTests
{
    [Fact]
    public async Task Recovery_rejects_changed_published_file_and_keeps_journal()
    {
        using var h = new FilesHarness();
        var folder = Path.Combine(h.Directory_.BatchTransactions, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "stage"));
        Directory.CreateDirectory(h.Project.Tasks);
        const string name = "task.yaml";
        var expected = System.Text.Encoding.UTF8.GetBytes("original");
        var manifest = new TaskBatchJournal.Manifest(h.ProjectId, true, [name], [Convert.ToHexString(SHA256.HashData(expected))]);
        await File.WriteAllTextAsync(Path.Combine(folder, "manifest.json"), JsonSerializer.Serialize(manifest, BatchJournalJson.Default.Manifest));
        await File.WriteAllTextAsync(Path.Combine(h.Project.Tasks, name), "modified externally");

        await Assert.ThrowsAsync<IOException>(() => TaskBatchJournal.Recover(h.Directory_, default));
        Assert.True(Directory.Exists(folder));
        Assert.Equal("modified externally", await File.ReadAllTextAsync(Path.Combine(h.Project.Tasks, name)));
    }

    [Fact]
    public async Task Process_killed_during_batch_is_recovered_on_restart()
    {
        var childRoot = Environment.GetEnvironmentVariable("TASKER_CRASH_TEST_ROOT");
        if (childRoot != null)
        {
            using var child = new FilesHarness(childRoot);
            var first = child.NewTask("First");
            var second = child.NewTask("Second");
            await File.WriteAllTextAsync(Path.Combine(childRoot, "ids"), $"{child.ProjectId}\n{first.Id}\n{second.Id}");
            var checkpoint = Environment.GetEnvironmentVariable("TASKER_CRASH_TEST_CHECKPOINT");
            TaskBatchJournal.CrashTestCheckpoint = phase =>
            {
                if (phase != checkpoint) return;
                File.WriteAllText(Path.Combine(childRoot, "ready"), phase);
                Thread.Sleep(Timeout.Infinite);
            };
            try { await child.Tasks.AddMany([first, second]); }
            finally { TaskBatchJournal.CrashTestCheckpoint = null; }
            throw new Exception("The parent should have killed this process at the checkpoint");
        }

        foreach (var phase in new[] { "before-commit", "after-publish" })
            await KillAndRecover(phase);
    }

    [Fact]
    public async Task Process_killed_during_mixed_batch_is_recovered_on_restart()
    {
        var childRoot = Environment.GetEnvironmentVariable("TASKER_CRASH_TEST_ROOT");
        if (childRoot != null)
        {
            using var child = new FilesHarness(childRoot);
            var original = child.NewTask("Original");
            var version = await child.Tasks.Add(original);
            var added = child.NewTask("Added");
            await File.WriteAllTextAsync(Path.Combine(childRoot, "ids"), $"{child.ProjectId}\n{original.Id}\n{added.Id}");
            await File.WriteAllTextAsync(Path.Combine(childRoot, "version"), version);
            var checkpoint = Environment.GetEnvironmentVariable("TASKER_CRASH_TEST_CHECKPOINT");
            TaskBatchJournal.CrashTestCheckpoint = phase =>
            {
                if (phase != checkpoint) return;
                File.WriteAllText(Path.Combine(childRoot, "ready"), phase);
                Thread.Sleep(Timeout.Infinite);
            };
            try { await child.Tasks.ApplyMixedBatch([added], [new(original with { Title = "Renamed" }, version)]); }
            finally { TaskBatchJournal.CrashTestCheckpoint = null; }
            throw new Exception("The parent should have killed this process at the checkpoint");
        }

        foreach (var phase in new[] { "before-commit", "after-publish" })
            await KillMixedAndRecover(phase);
    }

    private static async Task KillAndRecover(string phase)
    {
        var root = Path.Combine(Path.GetTempPath(), "tasker-crash-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var project = FindProject();
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        foreach (var arg in new[] { "test", project, "--no-build", "--configuration", configuration, "--filter", "FullyQualifiedName~TaskBatchCrashTests.Process_killed_during_batch_is_recovered_on_restart" })
            start.ArgumentList.Add(arg);
        start.Environment["TASKER_CRASH_TEST_ROOT"] = root;
        start.Environment["TASKER_CRASH_TEST_CHECKPOINT"] = phase;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            var ready = Path.Combine(root, "ready");
            var deadline = DateTime.UtcNow.AddSeconds(60);
            while (!File.Exists(ready) && !process.HasExited && DateTime.UtcNow < deadline)
                await Task.Delay(25);
            if (!File.Exists(ready))
            {
                if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
                throw new Exception($"Child did not reach {phase}: {await output}\n{await error}");
            }
            var ids = (await File.ReadAllLinesAsync(Path.Combine(root, "ids"))).Select(Guid.Parse).ToArray();
            var directory = new TaskerDirectory(root);
            var journal = Assert.Single(Directory.EnumerateDirectories(directory.BatchTransactions));
            Assert.Contains(phase == "before-commit" ? "\"committed\": false" : "\"committed\": true", await File.ReadAllTextAsync(Path.Combine(journal, "manifest.json")));
            var tasksFolder = directory.Project(ids[0]).Tasks;
            Assert.Equal(phase == "before-commit" ? 0 : 1, Directory.Exists(tasksFolder) ? Directory.GetFiles(tasksFolder).Length : 0);

            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            Assert.NotEqual(0, process.ExitCode);
            using (var storage = FileWorkspaceStorage.Open(root))
            {
                await storage.Lifecycle.Start(default);
                foreach (var id in ids.Skip(1))
                    Assert.Equal(phase == "after-publish", await storage.Storage.Tasks.GetById(ids[0], id) != null);
            }
            Assert.False(Directory.Exists(journal));
            using (var storage = FileWorkspaceStorage.Open(root))
            {
                await storage.Lifecycle.Start(default);
                Assert.Equal(phase == "after-publish" ? 2 : 0, (await storage.Storage.Tasks.GetAll(ids[0], new TaskFilter())).Length);
            }
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static async Task KillMixedAndRecover(string phase)
    {
        var root = Path.Combine(Path.GetTempPath(), "tasker-crash-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var project = FindProject();
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        foreach (var arg in new[] { "test", project, "--no-build", "--configuration", configuration, "--filter", "FullyQualifiedName~TaskBatchCrashTests.Process_killed_during_mixed_batch_is_recovered_on_restart" })
            start.ArgumentList.Add(arg);
        start.Environment["TASKER_CRASH_TEST_ROOT"] = root;
        start.Environment["TASKER_CRASH_TEST_CHECKPOINT"] = phase;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            var ready = Path.Combine(root, "ready");
            var deadline = DateTime.UtcNow.AddSeconds(60);
            while (!File.Exists(ready) && !process.HasExited && DateTime.UtcNow < deadline)
                await Task.Delay(25);
            if (!File.Exists(ready))
            {
                if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
                throw new Exception($"Child did not reach {phase}: {await output}\n{await error}");
            }
            var ids = (await File.ReadAllLinesAsync(Path.Combine(root, "ids"))).Select(Guid.Parse).ToArray();
            var directory = new TaskerDirectory(root);
            var journal = Assert.Single(Directory.EnumerateDirectories(directory.BatchTransactions));
            Assert.Contains(phase == "before-commit" ? "\"committed\": false" : "\"committed\": true", await File.ReadAllTextAsync(Path.Combine(journal, "manifest.json")));
            var tasksFolder = directory.Project(ids[0]).Tasks;
            Assert.Equal(phase == "before-commit" ? 1 : 2, Directory.Exists(tasksFolder) ? Directory.GetFiles(tasksFolder).Length : 0);

            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            Assert.NotEqual(0, process.ExitCode);
            using (var storage = FileWorkspaceStorage.Open(root))
            {
                await storage.Lifecycle.Start(default);
                var original = await storage.Storage.Tasks.GetById(ids[0], ids[1]);
                Assert.Equal(phase == "after-publish" ? "Renamed" : "Original", original!.Title);
                Assert.Equal(phase == "after-publish", await storage.Storage.Tasks.GetById(ids[0], ids[2]) != null);
            }
            Assert.False(Directory.Exists(journal));
            using (var storage = FileWorkspaceStorage.Open(root))
            {
                await storage.Lifecycle.Start(default);
                Assert.Equal(phase == "after-publish" ? 2 : 1, (await storage.Storage.Tasks.GetAll(ids[0], new TaskFilter())).Length);
            }
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    private static string FindProject()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "Tasker.Tests.csproj");
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("Cannot find Tasker.Tests.csproj");
    }
}
