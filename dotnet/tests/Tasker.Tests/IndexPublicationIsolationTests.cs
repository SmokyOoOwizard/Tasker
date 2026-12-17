using Autofac;
using Tasker.Core.IO;
using Tasker.Storage.Files.Index;
using Xunit;

namespace Tasker.Tests;

public class IndexPublicationIsolationTests
{
    [Fact]
    public async Task Initial_scan_and_later_rescans_wait_for_workspace_writer()
    {
        using var h = new FilesHarness();
        var index = h.Container.Resolve<WorkspaceIndex>();
        Task initial;
        using (await FileLock.Acquire(h.Directory_.WriteLock))
        {
            initial = index.EnsureReady();
            await Task.Delay(200);
            Assert.False(initial.IsCompleted);
        }
        await initial.WaitAsync(TimeSpan.FromSeconds(10));

        Task rescan;
        using (await FileLock.Acquire(h.Directory_.WriteLock))
        {
            rescan = index.RescanExternal();
            await Task.Delay(200);
            Assert.False(rescan.IsCompleted);
        }
        await rescan.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task First_scan_inside_write_scope_and_concurrent_reader_do_not_deadlock()
    {
        using var h = new FilesHarness();
        var index = h.Container.Resolve<WorkspaceIndex>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = FileLock.Run(h.Directory_.WriteLock, async () =>
        {
            entered.SetResult();
            await proceed.Task;
            await index.EnsureReady();
        });
        await entered.Task;
        var reader = index.EnsureReady();
        proceed.SetResult();
        await Task.WhenAll(writer, reader).WaitAsync(TimeSpan.FromSeconds(10));
    }
}
