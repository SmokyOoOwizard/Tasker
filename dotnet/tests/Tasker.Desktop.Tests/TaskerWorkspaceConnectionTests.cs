using Tasker.Desktop.Services;

namespace Tasker.Desktop.Tests;

public sealed class TaskerWorkspaceConnectionTests
{
    private static readonly Guid TaskerProjectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
    private static readonly Guid OtherProjectId = Guid.Parse("8db8f29b-d6d5-4987-a61d-745df39b1ded");

    [Fact]
    public async Task No_daemon_file_returns_stopped_without_creating_client()
    {
        var created = 0;
        await using var connection = new TaskerWorkspaceConnection(
            () => null,
            _ =>
            {
                created++;
                return new FakeDaemonClient();
            });

        var snapshot = await connection.RefreshAsync(null, null);

        Assert.Equal(TaskerDaemonState.Stopped, snapshot.State);
        Assert.Equal(0, created);
        Assert.Empty(snapshot.Projects);
    }

    [Fact]
    public async Task Selects_requested_workspace_and_loads_project_stats_and_boards()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var status = Status(
            info,
            new TaskerDaemonWorkspace(@"D:\work\DentaCRM", "open", "DentaCRM"),
            new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew"));
        var board = new TaskerBoardSummary(Guid.NewGuid(), "Roadmap");
        var details = Details(TaskerProjectId, "Tasker", tasks: 263, board);
        var fake = new FakeDaemonClient
        {
            Status = () => status,
            Projects = key => key == "TaskerNew" ? [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")] : [],
            Project = (_, id) => id == TaskerProjectId ? details : null,
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);

        var snapshot = await connection.RefreshAsync(@"D:\work\TaskerNew", null);

        Assert.Equal(TaskerDaemonState.Running, snapshot.State);
        Assert.Equal("TaskerNew", snapshot.WorkspaceKey);
        Assert.Equal(@"D:\work\TaskerNew", snapshot.WorkspacePath);
        Assert.Equal("Tasker", snapshot.SelectedProject!.Name);
        Assert.Equal(263, snapshot.SelectedProject.Stats.Tasks);
        Assert.Single(snapshot.SelectedProject.Boards);
        Assert.Equal(1, fake.ProjectsCalls);
        Assert.Equal(TaskerProjectId, fake.LastProjectId);
    }

    [Fact]
    public async Task Preferred_project_id_chooses_that_project()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var status = Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew"));
        var first = new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1");
        var second = new TaskerProjectSummary(OtherProjectId, "Demo", "v2");
        var fake = new FakeDaemonClient
        {
            Status = () => status,
            Projects = _ => [first, second],
            Project = (_, id) => id == first.Id ? Details(first.Id, "Tasker", 263) : Details(second.Id, "Demo", 7),
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);

        var selected = await connection.RefreshAsync(null, second.Id);
        var fallback = await connection.RefreshAsync(null, null);

        Assert.Equal(OtherProjectId, selected.SelectedProject!.Id);
        Assert.Equal("Demo", selected.SelectedProject.Name);
        Assert.Equal(TaskerProjectId, fallback.SelectedProject!.Id);
        Assert.Equal("Tasker", fallback.SelectedProject.Name);
    }

    [Fact]
    public async Task Opening_workspace_does_not_query_graphql()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var status = Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "opening", null));
        var fake = new FakeDaemonClient { Status = () => status };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);

        var snapshot = await connection.RefreshAsync(null, null);

        Assert.Equal(TaskerDaemonState.Running, snapshot.State);
        Assert.Equal("opening", snapshot.WorkspaceState);
        Assert.Null(snapshot.SelectedProject);
        Assert.Equal(0, fake.ProjectsCalls);
    }

    [Fact]
    public async Task GraphQL_failure_returns_error_snapshot_and_next_poll_retries()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var status = Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew"));
        var calls = 0;
        var fake = new FakeDaemonClient
        {
            Status = () => status,
            Projects = _ =>
            {
                calls++;
                if (calls == 1)
                {
                    throw new TaskerApiException("boom");
                }

                return [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")];
            },
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 263),
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);

        var failed = await connection.RefreshAsync(null, null);
        var recovered = await connection.RefreshAsync(null, null);

        Assert.Equal(TaskerDaemonState.Error, failed.State);
        Assert.Contains("boom", failed.ErrorMessage);
        Assert.Equal(@"D:\work\TaskerNew", failed.WorkspacePath);
        Assert.Equal(TaskerDaemonState.Running, recovered.State);
        Assert.Equal("Tasker", recovered.SelectedProject!.Name);
    }

    [Fact]
    public async Task Restarted_daemon_gets_new_client_and_recovers_after_stop()
    {
        var infoA = new TaskerDaemonInfo(10, 5719, "a");
        var infoB = new TaskerDaemonInfo(20, 5720, "b");
        TaskerDaemonInfo? current = infoA;
        var first = new FakeDaemonClient
        {
            Status = () => Status(infoA, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 263),
        };
        var second = new FakeDaemonClient
        {
            Status = () => Status(infoB, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 264),
        };
        var created = 0;
        await using var connection = new TaskerWorkspaceConnection(
            () => current,
            info =>
            {
                created++;
                return info.Pid == 10 ? first : second;
            });

        var initial = await connection.RefreshAsync(null, null);
        current = null;
        var stopped = await connection.RefreshAsync(null, null);
        current = infoB;
        var recovered = await connection.RefreshAsync(null, null);
        var polledAgain = await connection.RefreshAsync(null, null);

        Assert.Equal(TaskerDaemonState.Running, initial.State);
        Assert.Equal(TaskerDaemonState.Stopped, stopped.State);
        Assert.True(first.Disposed);
        Assert.Equal(2, created);
        Assert.Equal(TaskerDaemonState.Running, recovered.State);
        Assert.Equal(264, recovered.SelectedProject!.Stats.Tasks);
        Assert.Equal(2, created);
        Assert.False(second.Disposed);
        Assert.Equal(264, polledAgain.SelectedProject!.Stats.Tasks);
    }

    private static TaskerDaemonStatus Status(TaskerDaemonInfo info, params TaskerDaemonWorkspace[] workspaces)
    {
        return new TaskerDaemonStatus(info.Pid, info.Port, "0.1.0", "e3d50752", workspaces);
    }

    private static TaskerProjectDetails Details(Guid id, string name, int tasks, params TaskerBoardSummary[] boards)
    {
        return new TaskerProjectDetails(
            id,
            name,
            "v1",
            new TaskerProjectStats(tasks, boards.Length, 6, 1, 3, 1, 6),
            boards);
    }

    private sealed class FakeDaemonClient : ITaskerDaemonClient
    {
        public Func<TaskerDaemonStatus?> Status { get; init; } = () => null;

        public Func<string, IReadOnlyList<TaskerProjectSummary>> Projects { get; init; } = _ => [];

        public Func<string, Guid, TaskerProjectDetails?> Project { get; init; } = (_, _) => null;

        public int ProjectsCalls { get; private set; }

        public Guid? LastProjectId { get; private set; }

        public bool Disposed { get; private set; }

        public Task<TaskerDaemonStatus?> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Status());
        }

        public Task<IReadOnlyList<TaskerProjectSummary>> GetProjectsAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            ProjectsCalls++;
            return Task.FromResult(Projects(workspaceKey));
        }

        public Task<TaskerProjectDetails?> GetProjectAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            LastProjectId = projectId;
            return Task.FromResult(Project(workspaceKey, projectId));
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
