using Autofac;

using Tasker.Core.Boards;
using Tasker.Core.Dto;
using Tasker.Core.Projects;
using Tasker.Core.TaskSeries;
using Tasker.Core.Tasks;
using Tasker.Mcp.Tools;
using Xunit;

namespace Tasker.Tests;

public class BoardSnapshotTests
{
    private sealed class PausedBoards(IBoardStorage inner) : IBoardStorage
    {
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Continue = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<Board?> GetById(Guid project, Guid id, CancellationToken ct = default)
        {
            var result = await inner.GetById(project, id, ct);
            Entered.TrySetResult();
            await Continue.Task.WaitAsync(ct);
            return result;
        }
        public Task<Board[]> GetAll(Guid p, CancellationToken ct = default) => inner.GetAll(p, ct);
        public Task<ListDto<Board>> GetRange(Guid p, Page page, CancellationToken ct = default) => inner.GetRange(p, page, ct);
        public Task<string> Add(Board b, CancellationToken ct = default) => inner.Add(b, ct);
        public Task<string?> Update(Board b, string v, CancellationToken ct = default) => inner.Update(b, v, ct);
        public Task<bool> Delete(Guid p, Guid id, string v, CancellationToken ct = default) => inner.Delete(p, id, v, ct);
    }

    [Fact]
    public async Task GetBoard_holds_cooperative_writer_until_every_column_is_read()
    {
        using var h = new FilesHarness();
        await using var session = await Session.Open(new WorkspaceSettings(h.Root), default);
        var projects = session.Get<IProjectStorage>();
        await projects.Add(new Project { Id = h.ProjectId, Name = "P", CreatedAt = DateTimeOffset.UtcNow, Version = "" });
        var boards = session.Get<IBoardStorage>();
        var board = new Board { Id = Guid.NewGuid(), ProjectId = h.ProjectId, Name = "B", StatusSetIds = [], Version = "", Columns =
            [new BoardColumn { Id = Guid.NewGuid(), Name = "A", StatusIds = [], DropStatuses = new Dictionary<Guid, Guid>() },
             new BoardColumn { Id = Guid.NewGuid(), Name = "B", StatusIds = [], DropStatuses = new Dictionary<Guid, Guid>() }] };
        await boards.Add(board);
        var paused = new PausedBoards(boards);
        var read = BoardTools.GetBoard(session.Get<ProjectService>(), paused, session.Get<BoardService>(), session.Get<TaskService>(), session.Get<IWriteScope>(), h.ProjectId, board.Id);
        await paused.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var writer = h.Open().Resolve<Tasker.Core.Tasks.ITaskStorage>().Add(h.NewTask("concurrent"));
        try { await Task.Delay(150); Assert.False(writer.IsCompleted); }
        finally { paused.Continue.TrySetResult(); }
        var view = await read.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(2, view.Columns.Length);
        await writer.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
