using Autofac;
using Tasker.Core.Tasks;
using Tasker.Core.Workspace;
using Xunit;

namespace Tasker.Tests;

public class BatchEventsTests
{
    [Fact]
    public async Task AddMany_publishes_one_task_notification_after_tasks_are_visible()
    {
        using var h = new FilesHarness();
        var index = h.Container.Resolve<IWorkspaceIndex>();
        await index.Rescan();
        var batches = new List<IReadOnlyList<WorkspaceFileChange>>();
        index.Changed += changes => batches.Add(changes);
        var tasks = Enumerable.Range(1, 3).Select(i => h.NewTask($"Task {i}")).ToArray();

        await h.Scope.Exclusive(h.ProjectId, () => h.Tasks.AddMany(tasks));

        // main добавляет перед записью отдельное уведомление о проверенной папке (без id);
        // пакет задач приходит одной нотификацией, и в ней видны все три задачи.
        var changes = Assert.Single(batches, batch => batch.Any(x => x.Id.HasValue));
        Assert.Equal(tasks.Select(x => x.Id).Order(), changes.Where(x => x.Id.HasValue).Select(x => x.Id!.Value).Order());
        Assert.Equal(3, await h.Tasks.Count(h.ProjectId, new TaskFilter()));
    }
}
