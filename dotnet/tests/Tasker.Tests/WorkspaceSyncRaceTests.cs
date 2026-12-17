using Microsoft.Extensions.DependencyInjection;
using Tasker.Daemon.Host;
using Tasker.Global;
using Tasker.Storage.Files.Workspaces;
using Tasker.Web;
using Tasker.Web.Workspaces;
using Xunit;

namespace Tasker.Tests;

public class WorkspaceSyncRaceTests
{
    [Fact]
    public async Task Inflight_reads_and_syncs_cannot_publish_after_close_and_reopen()
    {
        var folder = Directory.CreateTempSubdirectory("tasker-race-").FullName;
        try
        {
            var builder = TaskerWebApp.CreateBuilder<WebTestModule>([], TaskerMode.Local);
            await using var app = builder.Build();
            await using var sync = new WorkspaceSync(app.Services.GetRequiredService<WorkspaceRegistry>(), new DaemonRuntimeState(1, 1), 1);
            var location = WorkspaceLocation.Files(folder);
            var entry = new WorkspaceEntry(WorkspaceKind.Files, folder);
            await sync.Apply([entry]);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            sync.TestHook = async kind => { if (kind == "get") { entered.TrySetResult(); await release.Task; } };
            var read = sync.GetFormats(location, default);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await sync.Apply([]);
            await sync.Apply([entry]);
            release.SetResult();
            Assert.Null(await read);
            sync.TestHook = null;
            Assert.NotNull(await sync.GetFormats(location, default));

            entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            sync.TestHook = async kind => { if (kind == "sync") { entered.TrySetResult(); await release.Task; } };
            var oldSync = sync.Sync(location, default);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await sync.Apply([]);
            await sync.Apply([entry]);
            release.SetResult();
            Assert.Null(await oldSync);
            sync.TestHook = null;
            Assert.NotNull(await sync.GetFormats(location, default));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Concurrent_syncs_are_serialized_before_scanning_and_publishing()
    {
        var folder = Directory.CreateTempSubdirectory("tasker-race-").FullName;
        try
        {
            var builder = TaskerWebApp.CreateBuilder<WebTestModule>([], TaskerMode.Local);
            await using var app = builder.Build();
            await using var sync = new WorkspaceSync(app.Services.GetRequiredService<WorkspaceRegistry>(), new DaemonRuntimeState(1, 1), 1);
            var location = WorkspaceLocation.Files(folder);
            await sync.Apply([new WorkspaceEntry(WorkspaceKind.Files, folder)]);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            sync.TestHook = async kind => { if (kind == "sync" && Interlocked.Increment(ref calls) == 1) { entered.SetResult(); await release.Task; } };
            var first = sync.Sync(location, default);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var second = sync.Sync(location, default);
            Assert.False(second.IsCompleted);
            Assert.Equal(1, calls);
            release.SetResult();
            Assert.NotNull(await first);
            Assert.NotNull(await second);
            Assert.Equal(2, calls);
        }
        finally { Directory.Delete(folder, true); }
    }
}
