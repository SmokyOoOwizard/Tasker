using Autofac;
using Tasker.Core.Dto;
using Tasker.Core.Workspace;
using Tasker.Web.Workspaces;
using Xunit;

namespace Tasker.Tests;

public class WorkspaceEventsBatchTests
{
    private sealed class Index : IWorkspaceIndex
    {
        public event Action<IReadOnlyList<WorkspaceFileChange>>? Changed;
        public void Emit(params WorkspaceFileChange[] changes) => Changed?.Invoke(changes);
        public Task Rescan(CancellationToken ct = default) => Task.CompletedTask;
        public Task RescanInBatches(CancellationToken ct = default) => Task.CompletedTask;
        public Task<ListDto<WorkspaceProblem>> GetProblems(Page page, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Large_batch_across_index_notifications_yields_reload_and_preserves_locks()
    {
        var index = new Index();
        using var events = new WorkspaceEvents(index);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await using var stream = events.Watch(stop.Token).GetAsyncEnumerator();
        var project = Guid.NewGuid();
        var lockId = Guid.NewGuid();
        events.PublishLock(lockId);
        var files = Enumerable.Range(0, 500).Select(i =>
            new WorkspaceFileChange($"projects/p/tasks/{i}.yaml", Guid.NewGuid(), project)).ToArray();
        foreach (var chunk in files.Chunk(50)) index.Emit(chunk);

        Assert.True(await stream.MoveNextAsync());
        var first = stream.Current;
        Assert.True(await stream.MoveNextAsync());
        var received = new[] { first, stream.Current };
        Assert.Contains(received, x => x.Entity == "unknown" && x.ProjectId == null && x.Id == null && x.Author == null);
        Assert.Contains(received, x => x.Entity == "lock" && x.Id == lockId);
        var next = stream.MoveNextAsync().AsTask();
        await Task.Delay(400);
        Assert.False(next.IsCompleted);
        stop.Cancel();
        Assert.False(await next);
    }

    [Fact]
    public async Task Small_batch_preserves_individual_events_and_deduplicates()
    {
        var index = new Index();
        using var events = new WorkspaceEvents(index);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await using var stream = events.Watch(stop.Token).GetAsyncEnumerator();
        var project = Guid.NewGuid();
        var id = Guid.NewGuid();
        var file = new WorkspaceFileChange("projects/p/tasks/a.yaml", id, project);
        index.Emit(file, file);
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal(new WorkspaceChange("task", project, id), stream.Current);
        var next = stream.MoveNextAsync().AsTask();
        await Task.Delay(400);
        Assert.False(next.IsCompleted);
        stop.Cancel();
        Assert.False(await next);
    }
    [Fact]
    public async Task Large_file_storage_batch_is_visible_when_reload_is_delivered()
    {
        using var h = new FilesHarness();
        var index = h.Container.Resolve<IWorkspaceIndex>();
        await index.Rescan();
        using var events = new WorkspaceEvents(index);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var stream = events.Watch(stop.Token).GetAsyncEnumerator();
        var tasks = Enumerable.Range(1, 201).Select(i => h.NewTask($"Batch task {i}")).ToArray();
        await h.Scope.Exclusive(h.ProjectId, () => h.Tasks.AddMany(tasks));
        // После слияния с main перед записью приходит уведомление о проверенной папке (task без id),
        // а большой пакет — отдельным событием полной перезагрузки.
        while (true)
        {
            Assert.True(await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
            if (stream.Current.Entity == "unknown")
                break;
        }
        Assert.Equal(201, await h.Tasks.Count(h.ProjectId, new Tasker.Core.Tasks.TaskFilter()));
    }

}
