using Tasker.Core.Workspace;
using Tasker.Daemon;
using Tasker.Daemon.Host;
using Tasker.Global;
using Tasker.Storage.Files.Index;
using Xunit;

namespace Tasker.Tests;

/// <summary>Страховочная сверка индекса, запускаемая демоном при пропуске файловых событий.</summary>
public class CacheReconcileTests
{
    [Fact]
    public async Task Reconcile_scheduler_does_not_overlap_and_stop_cancels_the_running_operation()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;

        await using var scheduler = new CacheReconcileScheduler(async ct =>
        {
            Interlocked.Increment(ref calls);
            started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            finally
            {
                if (ct.IsCancellationRequested)
                    cancelled.TrySetResult();
            }
        });
        scheduler.Schedule(TimeSpan.FromMilliseconds(10));

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(100);
        Assert.Equal(1, Volatile.Read(ref calls));

        await scheduler.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task Status_refresh_signal_in_final_window_starts_another_publish()
    {
        var secondPublish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publishes = 0;
        CoalescingTask? refresh = null;
        var afterIdleCheckCalls = 0;

        refresh = new CoalescingTask(() =>
        {
            if (Interlocked.Increment(ref publishes) == 2)
                secondPublish.TrySetResult();
            return Task.CompletedTask;
        }, afterIdleCheck: () =>
        {
            if (Interlocked.Increment(ref afterIdleCheckCalls) == 1)
                refresh!.Signal();
        });

        refresh.Signal();
        await secondPublish.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, Volatile.Read(ref publishes));
    }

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
        await daemon.Store.Update(x => x with { Mcp = x.Mcp with { CacheReconcileIntervalSeconds = 1 } });
        var folder = await daemon.Workspace("a", "Alpha");
        using var stopping = new CancellationTokenSource();
        var run = daemon.RunInProcess(stopping.Token, watchFiles: false);

        try
        {
            await Eventually(async () => (await daemon.Status())?.Workspaces is [{ State: WorkspaceState.Open }]);
            var initial = Assert.Single((await daemon.Status())!.Workspaces).LastCacheReconcileAt;
            Assert.NotNull(initial);

            // В этом тестовом container lifecycle индексирует стартовую папку, но watcher не регистрируется.
            var projectFile = Assert.Single(Directory.EnumerateFiles(Path.Combine(folder, ".tasker", "projects"), "project.yaml", SearchOption.AllDirectories));
            File.Delete(projectFile);

            var key = Assert.Single((await daemon.Status())!.Workspaces).Key;
            await Eventually(async () =>
            {
                var current = Assert.Single((await daemon.Status())!.Workspaces).LastCacheReconcileAt;
                if (current <= initial)
                    return false;
                // Сверка с интервалом в секунду могла начаться ещё до удаления файла и завершиться
                // уже после него: время обновится, но её снимок ещё содержал проект. Ждём именно
                // сверку, которая увидела удаление.
                return DaemonFixture.ProjectNames(await daemon.CallTool(key, "list_projects")).Length == 0;
            });

            Assert.Empty(DaemonFixture.ProjectNames(await daemon.CallTool(key, "list_projects")));
        }
        finally
        {
            await stopping.CancelAsync();
            Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(15)));
        }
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
