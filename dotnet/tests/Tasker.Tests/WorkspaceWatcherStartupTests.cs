using Microsoft.Extensions.Logging.Abstractions;
using Tasker.Core.Tasks;
using Tasker.Storage.Files;
using Tasker.Storage.Files.Index;
using Xunit;

namespace Tasker.Tests;

/// <summary>Запуск наблюдателя файлов не должен терять изменения, сделанные во время первой сверки индекса.</summary>
public class WorkspaceWatcherStartupTests
{
    [Fact]
    public async Task A_change_after_the_initial_reconcile_is_not_lost_by_watcher_startup()
    {
        var created = await CreateWorkspace();
        using var ws = created.Workspace;
        var directory = new TaskerDirectory(ws.Root);
        var index = new WorkspaceIndex(directory, NullLogger<WorkspaceIndex>.Instance);
        var taskFile = Assert.Single(Directory.EnumerateFiles(directory.Project(created.ProjectId).Tasks, "*.yaml"));

        // Крючок срабатывает ровно в конце первой сверки — в тот момент, когда старый Start
        // только собирался включить наблюдатель. Изменение отсюда он уже не мог увидеть.
        index.AfterInitialSyncForTests = () => ChangeTitle(taskFile);

        using var watcher = new WorkspaceWatcher(directory, index, NullLogger<WorkspaceWatcher>.Instance);
        await watcher.Start(CancellationToken.None);
        try
        {
            Assert.Equal("Login changed", await WaitForTitle(index, created.ProjectId, "Login changed"));
        }
        finally
        {
            await watcher.Stop(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_change_after_an_index_reconciled_before_watcher_start_is_not_lost()
    {
        var created = await CreateWorkspace();
        using var ws = created.Workspace;
        var directory = new TaskerDirectory(ws.Root);
        var index = new WorkspaceIndex(directory, NullLogger<WorkspaceIndex>.Instance);
        var taskFile = Assert.Single(Directory.EnumerateFiles(directory.Project(created.ProjectId).Tasks, "*.yaml"));

        // Индекс мог быть сверён и до запуска наблюдателя: EnsureReady тогда уже ничего не читает.
        await index.EnsureReady();
        await ChangeTitle(taskFile);

        using var watcher = new WorkspaceWatcher(directory, index, NullLogger<WorkspaceWatcher>.Instance);
        await watcher.Start(CancellationToken.None);
        try
        {
            Assert.Equal("Login changed", await WaitForTitle(index, created.ProjectId, "Login changed"));
        }
        finally
        {
            await watcher.Stop(CancellationToken.None);
        }
    }

    private static async Task<(TestWorkspace Workspace, Guid ProjectId, Guid TaskId)> CreateWorkspace()
    {
        var ws = TestWorkspace.Create("files");
        try
        {
            var project = await ws.Run("project", "create", "Demo");
            Assert.Equal(0, project.Code);
            Assert.Equal(0, (await ws.Run("status", "create", "Todo")).Code);
            Assert.Equal(0, (await ws.Run("status-set", "create", "Main", "--status", "Todo")).Code);
            Assert.Equal(0, (await ws.Run("task-type", "create", "Task", "--status-set", "Main")).Code);
            var task = (await ws.Run("task", "create", "Login", "--type", "Task")).Id;
            Assert.NotEqual(Guid.Empty, task);
            return (ws, project.Id, task);
        }
        catch
        {
            ws.Dispose();
            throw;
        }
    }

    private static async Task ChangeTitle(string taskFile)
    {
        var yaml = await File.ReadAllTextAsync(taskFile);
        var changed = yaml.Replace("title: Login", "title: Login changed");
        Assert.NotEqual(yaml, changed);
        await File.WriteAllTextAsync(taskFile, changed);
    }

    private static async Task<string?> WaitForTitle(WorkspaceIndex index, Guid projectId, string expected)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        TaskItem? item = null;
        while (DateTime.UtcNow < deadline)
        {
            item = Assert.Single(await index.All<TaskItem>(new IndexQuery(IndexKind.Task) { ProjectId = projectId }));
            if (item.Title == expected)
                break;
            await Task.Delay(50);
        }

        return item?.Title;
    }
}
