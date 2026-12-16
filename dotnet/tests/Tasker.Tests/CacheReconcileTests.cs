using Tasker.Core.Workspace;
using Tasker.Global;
using Tasker.Storage.Files.Index;
using Xunit;

namespace Tasker.Tests;

/// <summary>Страховочная сверка индекса, запускаемая демоном при пропуске файловых событий.</summary>
public class CacheReconcileTests
{
    [Fact]
    public async Task Batched_rescan_removes_a_file_missing_from_disk()
    {
        using var workspace = TestWorkspace.Create("files");
        Assert.Equal(0, (await workspace.Run("project", "create", "Demo")).Code);

        await using var session = await Session.Open(new WorkspaceSettings(workspace.Root), CancellationToken.None);
        var projectFile = Assert.Single(Directory.EnumerateFiles(Path.Combine(workspace.Root, ".tasker", "projects"), "project.yaml", SearchOption.AllDirectories));
        File.Delete(projectFile);

        await session.Get<IWorkspaceIndex>().RescanInBatches();

        var listed = await workspace.Run("project", "list");
        Assert.Equal(0, listed.Code);
        Assert.DoesNotContain("Demo", listed.Out);
    }

    [Fact]
    public async Task Periodic_daemon_reconcile_recovers_a_change_when_watcher_misses_it()
    {
        using var daemon = new DaemonFixture();
        using var noWatcher = AppEnvironment.Override("TASKER_TEST_DISABLE_WATCHER", "1");
        await daemon.Store.Update(x => x with { Mcp = x.Mcp with { CacheReconcileIntervalSeconds = 1 } });
        var folder = await daemon.Workspace("a", "Alpha");
        var initial = Assert.Single((await daemon.Start()).Workspaces).LastCacheReconcileAt;
        Assert.NotNull(initial);

        // Событие не будет доставлено WorkspaceWatcher-у; остаётся только периодическая страховочная сверка.
        var projectFile = Assert.Single(Directory.EnumerateFiles(Path.Combine(folder, ".tasker", "projects"), "project.yaml", SearchOption.AllDirectories));
        File.Delete(projectFile);

        await Eventually(async () =>
        {
            var current = Assert.Single((await daemon.Status())!.Workspaces).LastCacheReconcileAt;
            return current > initial;
        });

        var key = Assert.Single((await daemon.Status())!.Workspaces).Key;
        Assert.Empty(DaemonFixture.ProjectNames(await daemon.CallTool(key, "list_projects")));
    }

    [Fact]
    public async Task Another_process_reads_between_large_rescan_batches()
    {
        using var workspace = TestWorkspace.Create("files");
        Assert.Equal(0, (await workspace.Run("project", "create", "Demo")).Code);

        await using var session = await Session.Open(new WorkspaceSettings(workspace.Root), CancellationToken.None);
        var projectFile = Assert.Single(Directory.EnumerateFiles(Path.Combine(workspace.Root, ".tasker", "projects"), "project.yaml", SearchOption.AllDirectories));
        var projects = Path.Combine(workspace.Root, ".tasker", "projects");
        for (var i = 0; i < 129; i++)
        {
            var copy = Path.Combine(projects, $"copy-{i:D3}", "project.yaml");
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(projectFile, copy);
        }

        var firstBatchFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRescan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        WorkspaceIndex.AfterRescanBatchForTests = (batchNumber, ct) =>
        {
            if (batchNumber != 1)
                return Task.CompletedTask;
            firstBatchFinished.TrySetResult();
            return releaseRescan.Task.WaitAsync(ct);
        };

        Task? rescan = null;

        try
        {
            rescan = session.Get<IWorkspaceIndex>().RescanInBatches(stop.Token);
            await firstBatchFinished.Task.WaitAsync(TimeSpan.FromSeconds(15));

            // Настоящий отдельный процесс должен прочитать индекс до снятия барьера, то есть не ждать
            // оставшуюся полную сверку. До барьера первая из двух пачек уже завершилась и отпустила lock.
            using var reader = TaskerProcess.Start(["project", "list", .. workspace.Location]);
            var output = reader.StandardOutput.ReadToEndAsync();
            var error = reader.StandardError.ReadToEndAsync();
            await reader.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));

            Assert.False(releaseRescan.Task.IsCompleted, "the reader must finish before the full rescan is released");
            Assert.True(reader.ExitCode == 0, await error);
            Assert.Contains("Demo", await output);
        }
        finally
        {
            releaseRescan.TrySetResult();
            if (rescan != null)
                await rescan;
            WorkspaceIndex.AfterRescanBatchForTests = null;
        }
    }

    private static async Task Eventually(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 100; i++)
        {
            if (await condition())
                return;
            await Task.Delay(100);
        }

        Assert.True(await condition(), "the expected condition did not occur in 10 seconds");
    }
}
