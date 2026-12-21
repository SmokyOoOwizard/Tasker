using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Tasker.Desktop.Tests;

public sealed class BoardViewModelTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-desktop-board-vm-" + Guid.NewGuid().ToString("N"));

    private DesktopSettingsStore NewStore() => new(Path.Combine(_directory, "desktop.json"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Boards_load_first_board_columns_statuses_and_cards()
    {
        var ids = new BoardIds();
        var source = new BoardTestSource();
        source.RefreshHandler = (_, _) => ids.Snapshot(ids.BoardA, ids.BoardB);
        source.BoardHandler = (_, _, boardId, _) => Task.FromResult<TaskerBoardData?>(
            boardId == ids.BoardA ? ids.MainBoard() : ids.SprintBoard());
        var vm = CreateViewModel(source);

        await vm.RefreshNowAsync();

        var call = Assert.Single(source.BoardCalls);
        Assert.Equal("TaskerNew", call.WorkspaceKey);
        Assert.Equal(ids.ProjectId, call.ProjectId);
        Assert.Equal(ids.BoardA, call.BoardId);
        Assert.Equal(ids.BoardA, vm.SelectedBoardId);
        Assert.Equal("Main", vm.BoardName);
        Assert.Equal("Cards 2", vm.BoardCardsCountText);
        Assert.True(vm.IsBoardReady);
        Assert.False(vm.IsBoardLoading);
        Assert.False(vm.IsBoardError);
        Assert.False(vm.IsBoardEmpty);
        Assert.True(vm.IsBoardScreenVisible);
        Assert.True(vm.HasBoardChoices);
        Assert.Equal(["Main", "Sprint"], vm.BoardChoices.Select(choice => choice.Name));
        Assert.Equal([true, false], vm.BoardChoices.Select(choice => choice.IsSelected));
        Assert.All(vm.BoardChoices, choice => Assert.Same(vm.SelectBoardCommand, choice.SelectCommand));

        Assert.Equal(2, vm.BoardColumns.Count);
        var todo = vm.BoardColumns[0];
        Assert.Equal(ids.TodoColumn, todo.Id);
        Assert.Equal("Todo", todo.Name);
        Assert.Equal("2", todo.CountText);
        Assert.False(todo.HasQuery);
        Assert.False(todo.IsEmpty);
        var todoStatus = Assert.Single(todo.Statuses);
        Assert.Equal("Todo", todoStatus.Name);
        Assert.Equal("#2684FF", todoStatus.ColorHex);
        Assert.Equal(2, todo.Cards.Count);
        var first = todo.Cards[0];
        Assert.Equal(ids.FirstTask, first.TaskId);
        Assert.Equal("TSK-7", first.Reference);
        Assert.Equal("First board task", first.Title);
        Assert.Equal("#2684FF", first.StatusColorHex);
        Assert.NotNull(first.StatusGlyph);
        Assert.Equal("Dec 17", first.DateText);
        Assert.Same(vm.OpenBoardTaskCommand, first.OpenCommand);
        Assert.Equal("TSK-8", todo.Cards[1].Reference);

        var done = vm.BoardColumns[1];
        Assert.Equal("Done", done.Name);
        Assert.Equal("0", done.CountText);
        Assert.True(done.IsEmpty);
        Assert.False(done.HasCards);
        Assert.True(done.HasQuery);
        Assert.Equal("label:done", done.Query);
        Assert.Equal("Done", Assert.Single(done.Statuses).Name);
        Assert.Equal("#36B37E", done.Statuses[0].ColorHex);
    }

    [Fact]
    public async Task Poll_refresh_keeps_ready_board_visible_without_restarting_its_load()
    {
        var ids = new BoardIds();
        var source = new BoardTestSource();
        source.RefreshHandler = (_, _) => ids.Snapshot(ids.BoardA);
        var boardLoads = 0;
        source.BoardHandler = (_, _, _, _) =>
        {
            boardLoads++;
            if (boardLoads > 1)
            {
                throw new InvalidOperationException("A polling tick must not restart a loaded board");
            }

            return Task.FromResult<TaskerBoardData?>(ids.MainBoard());
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        Assert.True(vm.IsBoardReady);
        Assert.Single(source.BoardCalls);

        await vm.RefreshNowAsync();

        Assert.True(vm.IsBoardReady);
        Assert.False(vm.IsBoardLoading);
        Assert.Single(source.BoardCalls);
        Assert.Equal(2, vm.BoardColumns.Count);
    }

    [Fact]
    public async Task Selecting_another_board_loads_its_columns()
    {
        var ids = new BoardIds();
        var source = new BoardTestSource();
        source.RefreshHandler = (_, _) => ids.Snapshot(ids.BoardA, ids.BoardB);
        source.BoardHandler = (_, _, boardId, _) => Task.FromResult<TaskerBoardData?>(
            boardId == ids.BoardA ? ids.MainBoard() : ids.SprintBoard());
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        await vm.SelectBoardCommand.ExecuteAsync(ids.BoardB);

        Assert.Equal(ids.BoardB, vm.SelectedBoardId);
        Assert.Equal("Sprint", vm.BoardName);
        Assert.Equal([ids.BoardA, ids.BoardB], source.BoardCalls.Select(call => call.BoardId));
        Assert.Equal([false, true], vm.BoardChoices.Select(choice => choice.IsSelected));
        var column = Assert.Single(vm.BoardColumns);
        Assert.Equal("Sprint column", column.Name);
        Assert.Equal("Sprint card", Assert.Single(column.Cards).Title);
        Assert.Equal("Cards 1", vm.BoardCardsCountText);
        Assert.True(vm.IsBoardReady);
    }

    [Fact]
    public async Task Empty_project_shows_empty_board_state_without_loading_a_board()
    {
        var ids = new BoardIds();
        var source = new BoardTestSource();
        source.RefreshHandler = (_, _) => ids.Snapshot([]);
        var vm = CreateViewModel(source);

        await vm.RefreshNowAsync();

        Assert.True(vm.IsBoardEmpty);
        Assert.False(vm.IsBoardReady);
        Assert.False(vm.IsBoardLoading);
        Assert.False(vm.IsBoardError);
        Assert.True(vm.IsBoardScreenVisible);
        Assert.Empty(vm.BoardChoices);
        Assert.Empty(vm.BoardColumns);
        Assert.Equal("The project has no boards yet", vm.BoardEmptyText);
        Assert.Equal(string.Empty, vm.BoardCardsCountText);
        Assert.Empty(source.BoardCalls);
    }

    [Fact]
    public async Task Selecting_boards_section_loads_board_on_demand()
    {
        var ids = new BoardIds();
        var source = new BoardTestSource();
        source.RefreshHandler = (_, _) => ids.Snapshot(ids.BoardA);
        source.BoardHandler = (_, _, _, _) => Task.FromResult<TaskerBoardData?>(ids.MainBoard());
        var vm = CreateViewModel(source, AppSection.Tasks);

        await vm.RefreshNowAsync();

        Assert.Empty(source.BoardCalls);
        Assert.False(vm.IsBoardScreenVisible);
        Assert.Equal(AppSection.Tasks, vm.SelectedSection);

        vm.SelectSectionCommand.Execute(AppSection.Boards);

        Assert.True(vm.IsBoardScreenVisible);
        Assert.True(vm.IsBoardReady);
        Assert.NotNull(vm.SelectedBoardId);
        Assert.Equal("Main", vm.BoardName);
        Assert.Single(source.BoardCalls);
        Assert.Equal(2, vm.BoardColumns.Count);
    }

    [Fact]
    public async Task Board_load_failure_sets_error_and_retry_recovers()
    {
        var ids = new BoardIds();
        var source = new BoardTestSource();
        source.RefreshHandler = (_, _) => ids.Snapshot(ids.BoardA);
        var fail = true;
        source.BoardHandler = (_, _, _, _) => fail
            ? Task.FromException<TaskerBoardData?>(new TaskerApiException("boom"))
            : Task.FromResult<TaskerBoardData?>(ids.MainBoard());
        var vm = CreateViewModel(source);

        var exception = await Record.ExceptionAsync(() => vm.RefreshNowAsync());

        Assert.Null(exception);
        Assert.True(vm.IsBoardError);
        Assert.False(vm.IsBoardLoading);
        Assert.False(vm.IsBoardReady);
        Assert.Equal("Could not open the board: boom", vm.BoardErrorText);
        Assert.Equal("Retry", vm.BoardRetryLabel);
        Assert.Empty(vm.BoardColumns);
        Assert.True(vm.IsBoardScreenVisible);
        Assert.Equal(ids.BoardA, vm.SelectedBoardId);

        fail = false;
        await vm.RetryBoardCommand.ExecuteAsync(null);

        Assert.False(vm.IsBoardError);
        Assert.True(vm.IsBoardReady);
        Assert.Equal(string.Empty, vm.BoardErrorText);
        Assert.Equal(2, vm.BoardColumns.Count);
        Assert.Equal(2, source.BoardCalls.Count);
    }

    [Fact]
    public async Task Switching_board_cancels_in_flight_request_and_ignores_stale_response()
    {
        var ids = new BoardIds();
        var source = new BoardTestSource();
        source.RefreshHandler = (_, _) => ids.Snapshot(ids.BoardA, ids.BoardB);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstGate = new TaskCompletionSource<TaskerBoardData?>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.BoardHandler = async (_, _, boardId, token) =>
        {
            if (boardId == ids.BoardA)
            {
                firstStarted.TrySetResult();
                try
                {
                    return await firstGate.Task.WaitAsync(token);
                }
                catch (OperationCanceledException)
                {
                    firstCancelled.TrySetResult();
                    throw;
                }
            }

            return ids.SprintBoard();
        };
        var vm = CreateViewModel(source);

        var refreshTask = vm.RefreshNowAsync();
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var selectTask = vm.SelectBoardCommand.ExecuteAsync(ids.BoardB);
        await selectTask;
        Assert.Equal(ids.BoardB, vm.SelectedBoardId);
        Assert.True(vm.IsBoardReady);
        Assert.Equal([ids.BoardA, ids.BoardB], source.BoardCalls.Select(call => call.BoardId));
        Assert.True(source.BoardCalls[0].CancellationToken.IsCancellationRequested);
        await firstCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));

        firstGate.SetResult(ids.MainBoard());
        var exception = await Record.ExceptionAsync(() => refreshTask);

        Assert.Null(exception);
        Assert.Equal(ids.BoardB, vm.SelectedBoardId);
        Assert.Equal("Sprint", vm.BoardName);
        Assert.Equal("Sprint card", Assert.Single(Assert.Single(vm.BoardColumns).Cards).Title);
        Assert.True(vm.IsBoardReady);
        Assert.True(source.BoardCalls[0].CancellationToken.IsCancellationRequested);
        Assert.False(source.BoardCalls[1].CancellationToken.IsCancellationRequested);
    }

    [Fact]
    public async Task Opening_board_card_loads_task_and_closing_returns_to_board()
    {
        var ids = new BoardIds();
        var source = new BoardTestSource();
        source.RefreshHandler = (_, _) => ids.Snapshot(ids.BoardA);
        source.BoardHandler = (_, _, _, _) => Task.FromResult<TaskerBoardData?>(ids.MainBoard());
        source.TaskDetailsHandler = (_, _, taskId) => taskId == ids.FirstTask
            ? TaskDetails(ids.FirstTask, ids.ProjectId, ids.TodoStatus, "Board task title", "First board task description")
            : null;
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        var card = vm.BoardColumns[0].Cards[0];
        Assert.Same(vm.OpenBoardTaskCommand, card.OpenCommand);

        await vm.OpenBoardTaskCommand.ExecuteAsync(card.TaskId);

        Assert.True(vm.IsTaskCardOpen);
        Assert.True(vm.IsTaskCardVisible);
        Assert.True(vm.IsTaskCardReady);
        Assert.Equal("Board task title", vm.TaskCardTitle);
        Assert.False(vm.IsBoardScreenVisible);
        Assert.Contains(ids.FirstTask, source.TaskDetailIds);
        Assert.Equal("First board task description", vm.TaskCardDescription);
        Assert.Equal(AppSection.Boards, vm.SelectedSection);

        await vm.CloseTaskCommand.ExecuteAsync(null);

        Assert.False(vm.IsTaskCardOpen);
        Assert.False(vm.IsTaskCardVisible);
        Assert.True(vm.IsBoardScreenVisible);
        Assert.True(vm.IsBoardReady);
        Assert.Equal(2, vm.BoardColumns.Count);
        Assert.Equal("Main", vm.BoardName);
    }

    [Fact]
    public async Task Status_change_refreshes_board_columns_behind_open_card()
    {
        var ids = new BoardIds();
        var source = new BoardTestSource();
        source.RefreshHandler = (_, _) => ids.Snapshot(ids.BoardA);
        var moved = false;
        source.BoardHandler = (_, _, _, _) => Task.FromResult<TaskerBoardData?>(
            moved ? ids.MainBoardMovedToDone() : ids.MainBoard());
        source.TaskDetailsHandler = (_, _, taskId) => taskId == ids.FirstTask
            ? TaskDetails(ids.FirstTask, ids.ProjectId, ids.TodoStatus, "Board task title")
            : null;
        source.UpdateStatusHandler = (_, _, _, statusId, _) =>
        {
            moved = true;
            return TaskDetails(ids.FirstTask, ids.ProjectId, statusId, "Board task title", version: "v2");
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        await vm.OpenBoardTaskCommand.ExecuteAsync(ids.FirstTask);
        var option = vm.TaskStatusOptions.Single(status => status.Id == ids.DoneStatus);

        await vm.ChangeTaskStatusCommand.ExecuteAsync(option);

        Assert.True(moved);
        Assert.Equal(ids.DoneStatus, Assert.Single(source.StatusUpdates).StatusId);
        Assert.True(vm.IsTaskCardOpen);
        Assert.True(vm.IsTaskCardReady);
        Assert.Equal("Done", vm.TaskCardStatusName);
        Assert.True(source.BoardCalls.Count >= 2);
        var todoColumn = vm.BoardColumns.Single(column => column.Id == ids.TodoColumn);
        var doneColumn = vm.BoardColumns.Single(column => column.Id == ids.DoneColumn);
        Assert.True(todoColumn.IsEmpty);
        Assert.Equal(ids.FirstTask, Assert.Single(doneColumn.Cards).TaskId);
        Assert.Equal("1", doneColumn.CountText);
        Assert.Equal("Cards 1", vm.BoardCardsCountText);

        await vm.CloseTaskCommand.ExecuteAsync(null);

        Assert.True(vm.IsBoardScreenVisible);
        Assert.True(vm.IsBoardReady);
        var movedCard = Assert.Single(
            Assert.Single(vm.BoardColumns, column => column.Id == ids.DoneColumn).Cards);
        Assert.Equal("#36B37E", movedCard.StatusColorHex);
        Assert.NotNull(movedCard.StatusGlyph);
    }

    [Fact]
    public async Task Switching_project_resets_selected_board_and_loads_first_board_of_new_project()
    {
        var first = new BoardIds();
        var second = new BoardIds();
        var source = new BoardTestSource();
        source.RefreshHandler = (_, preferredProjectId) => preferredProjectId == second.ProjectId
            ? second.Snapshot(second.BoardB)
            : first.Snapshot(first.BoardA);
        source.BoardHandler = (_, projectId, boardId, _) => Task.FromResult<TaskerBoardData?>(
            projectId == second.ProjectId
                ? second.SprintBoard()
                : first.MainBoard());
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        Assert.Equal(first.BoardA, vm.SelectedBoardId);

        await vm.SelectProjectCommand.ExecuteAsync(new TaskerProjectSummary(second.ProjectId, "Second", "v1"));

        Assert.Equal(second.BoardB, vm.SelectedBoardId);
        Assert.Equal("Sprint", vm.BoardName);
        Assert.Equal("Sprint", Assert.Single(vm.BoardChoices).Name);
        Assert.True(vm.IsBoardReady);
        Assert.Equal("Sprint card", Assert.Single(Assert.Single(vm.BoardColumns).Cards).Title);
        Assert.Equal(second.BoardB, source.BoardCalls[^1].BoardId);
        Assert.Equal(second.ProjectId, source.BoardCalls[^1].ProjectId);
    }

    [Fact]
    public async Task Board_drop_resolves_status_for_each_task_status_set()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        Assert.True(vm.IsBoardReady);
        Assert.Equal(3, vm.BoardColumns.Count);
        var todo = vm.BoardColumns[0];
        var cardA = todo.Cards.Single(card => card.TaskId == fixture.TaskA);
        var cardB = todo.Cards.Single(card => card.TaskId == fixture.TaskB);
        Assert.Equal(fixture.SetA, cardA.StatusSetId);
        Assert.Equal(fixture.SetB, cardB.StatusSetId);
        Assert.Equal("v7", cardA.Version);
        Assert.Equal("v3", cardB.Version);

        Assert.True(vm.TryResolveBoardDropStatus(fixture.TaskA, fixture.DoneColumn, out var targetA));
        Assert.Equal(fixture.ADone, targetA);
        Assert.True(vm.TryResolveBoardDropStatus(fixture.TaskB, fixture.DoneColumn, out var targetB));
        Assert.Equal(fixture.BDone, targetB);
        Assert.True(vm.TryResolveBoardDropStatus(fixture.TaskA, fixture.OnlyAColumn, out var targetOnlyA));
        Assert.Equal(fixture.ADone, targetOnlyA);
        Assert.False(vm.TryResolveBoardDropStatus(fixture.TaskB, fixture.OnlyAColumn, out _));

        Assert.False(vm.CanDropBoardCard(fixture.TaskA, fixture.TodoColumn));
        Assert.True(vm.CanDropBoardCard(fixture.TaskA, fixture.DoneColumn));
        Assert.True(vm.CanDropBoardCard(fixture.TaskB, fixture.DoneColumn));
        Assert.False(vm.CanDropBoardCard(fixture.TaskB, fixture.OnlyAColumn));
        Assert.False(vm.CanDropBoardCard(Guid.NewGuid(), fixture.DoneColumn));
    }

    [Fact]
    public async Task Board_drag_marks_source_and_valid_target_and_cancel_clears_state()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        var todo = vm.BoardColumns[0];
        var done = vm.BoardColumns[1];
        var onlyA = vm.BoardColumns[2];
        var cardA = todo.Cards.Single(card => card.TaskId == fixture.TaskA);
        var cardB = todo.Cards.Single(card => card.TaskId == fixture.TaskB);

        vm.BeginBoardDrag(fixture.TaskA);

        Assert.True(vm.IsBoardDragActive);
        Assert.Equal(fixture.TaskA, vm.DraggingBoardTaskId);
        Assert.True(cardA.IsDragging);
        Assert.True(cardA.IsDimmed);
        Assert.False(cardA.IsMoving);
        Assert.False(vm.IsBoardMoveInProgress);
        Assert.Equal("Moving the card…", vm.BoardMoveBusyText);
        Assert.Equal(string.Empty, vm.BoardMoveMessage);

        vm.UpdateBoardDropTarget(fixture.DoneColumn);
        Assert.True(done.IsDropTarget);
        Assert.False(todo.IsDropTarget);

        vm.UpdateBoardDropTarget(fixture.TodoColumn);
        Assert.All(vm.BoardColumns, column => Assert.False(column.IsDropTarget));

        vm.UpdateBoardDropTarget(fixture.OnlyAColumn);
        Assert.True(onlyA.IsDropTarget);
        vm.UpdateBoardDropTarget(fixture.DoneColumn);
        Assert.True(done.IsDropTarget);
        Assert.False(onlyA.IsDropTarget);

        vm.CancelBoardDrag();
        Assert.False(vm.IsBoardDragActive);
        Assert.Null(vm.DraggingBoardTaskId);
        Assert.All(vm.BoardColumns, column => Assert.False(column.IsDropTarget));
        Assert.False(cardA.IsDragging);
        Assert.False(cardA.IsDimmed);
        Assert.Empty(source.BoardMoves);

        vm.BeginBoardDrag(fixture.TaskB);
        vm.UpdateBoardDropTarget(fixture.OnlyAColumn);
        Assert.False(onlyA.IsDropTarget);
        Assert.True(cardB.IsDragging);
        vm.UpdateBoardDropTarget(fixture.DoneColumn);
        Assert.True(done.IsDropTarget);
        vm.CancelBoardDrag();
        Assert.False(cardB.IsDragging);
        Assert.False(done.IsDropTarget);
    }

    [Fact]
    public async Task Board_drop_success_moves_card_updates_counts_and_uses_version()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<TaskerBoardMoveResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.MoveHandler = (boardId, columnId, taskId, version) =>
        {
            Assert.Equal(fixture.BoardId, boardId);
            Assert.Equal(fixture.DoneColumn, columnId);
            Assert.Equal(fixture.TaskA, taskId);
            Assert.Equal("v7", version);
            started.TrySetResult();
            return gate.Task;
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        var todo = vm.BoardColumns[0];
        var done = vm.BoardColumns[1];
        var card = todo.Cards.Single(item => item.TaskId == fixture.TaskA);

        var drop = vm.DropBoardCardAsync(fixture.TaskA, fixture.DoneColumn);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(vm.IsBoardMoveInProgress);
        Assert.False(vm.IsBoardDragActive);
        Assert.True(card.IsMoving);
        Assert.True(card.IsDimmed);
        Assert.Equal("Moving the card…", vm.BoardMoveBusyText);
        Assert.Single(source.BoardCalls);
        Assert.False(vm.CanDropBoardCard(fixture.TaskB, fixture.DoneColumn));
        Assert.Contains(card, vm.BoardColumns[0].Cards);
        Assert.Equal("2", vm.BoardColumns[0].CountText);
        Assert.Equal("0", vm.BoardColumns[1].CountText);

        fixture.CurrentBoard = fixture.Board(aInDone: true, aDoneVersion: "v2");
        gate.SetResult(new TaskerBoardMoveResult(fixture.TaskA, fixture.ADone, "v2", fixture.TypeA));
        await drop.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsBoardMoveInProgress);
        Assert.True(vm.IsBoardReady);
        Assert.Equal(2, source.BoardCalls.Count);
        var movedTodo = vm.BoardColumns[0];
        var movedDone = vm.BoardColumns[1];
        Assert.DoesNotContain(movedTodo.Cards, item => item.TaskId == fixture.TaskA);
        var moved = movedDone.Cards.Single(item => item.TaskId == fixture.TaskA);
        Assert.Equal(fixture.ADone, moved.StatusId);
        Assert.Equal("v2", moved.Version);
        Assert.Equal("#36B37E", moved.StatusColorHex);
        Assert.Equal("1", movedTodo.CountText);
        Assert.Equal("1", movedDone.CountText);
        Assert.Equal("Cards 2", vm.BoardCardsCountText);
        Assert.False(moved.IsMoving);
        Assert.False(moved.IsDragging);
        Assert.True(vm.HasBoardMoveMessage);
        Assert.False(vm.IsBoardMoveError);
        Assert.Equal("TSK-7 → “Done A”", vm.BoardMoveMessage);
        var move = Assert.Single(source.BoardMoves);
        Assert.Equal((fixture.BoardId, fixture.DoneColumn, fixture.TaskA, "v7"), move);
    }

    [Fact]
    public async Task Board_drop_conflict_refreshes_version_keeps_card_and_retry_succeeds()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var attempts = 0;
        source.MoveHandler = (boardId, columnId, taskId, version) =>
        {
            attempts++;
            if (attempts == 1)
            {
                fixture.CurrentBoard = fixture.Board(aVersion: "v2");
                return Task.FromException<TaskerBoardMoveResult>(
                    new TaskerApiException("The task was changed", "entity.modified", 409));
            }

            fixture.CurrentBoard = fixture.Board(aInDone: true, aDoneVersion: "v3");
            return Task.FromResult(new TaskerBoardMoveResult(fixture.TaskA, fixture.ADone, "v3", fixture.TypeA));
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        await vm.DropBoardCardAsync(fixture.TaskA, fixture.DoneColumn);

        Assert.Equal(1, attempts);
        Assert.Equal(2, source.BoardCalls.Count);
        Assert.True(vm.IsBoardReady);
        Assert.False(vm.IsBoardMoveInProgress);
        var todo = vm.BoardColumns[0];
        var kept = todo.Cards.Single(item => item.TaskId == fixture.TaskA);
        Assert.Equal(fixture.ATodo, kept.StatusId);
        Assert.Equal("v2", kept.Version);
        Assert.False(kept.IsMoving);
        Assert.False(kept.IsDragging);
        Assert.Empty(vm.BoardColumns[1].Cards);
        Assert.Equal("Could not move TSK-7: The task was changed", vm.BoardMoveMessage);
        Assert.True(vm.IsBoardMoveError);
        Assert.Equal(["v7"], source.BoardMoves.Select(move => move.Version));

        await vm.DropBoardCardAsync(fixture.TaskA, fixture.DoneColumn);

        Assert.Equal(2, attempts);
        Assert.Equal(["v7", "v2"], source.BoardMoves.Select(move => move.Version));
        var done = vm.BoardColumns[1];
        var moved = done.Cards.Single(item => item.TaskId == fixture.TaskA);
        Assert.Equal(fixture.ADone, moved.StatusId);
        Assert.Equal("v3", moved.Version);
        Assert.True(vm.IsBoardReady);
        Assert.False(vm.IsBoardMoveError);
        Assert.False(vm.IsBoardMoveInProgress);
        Assert.Equal("TSK-7 → “Done A”", vm.BoardMoveMessage);
    }

    [Fact]
    public async Task Board_drop_error_keeps_card_and_retry_succeeds()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var attempts = 0;
        source.MoveHandler = (boardId, columnId, taskId, version) =>
        {
            attempts++;
            if (attempts == 1)
            {
                return Task.FromException<TaskerBoardMoveResult>(new TaskerApiException("offline"));
            }

            fixture.CurrentBoard = fixture.Board(aInDone: true, aDoneVersion: "v2");
            return Task.FromResult(new TaskerBoardMoveResult(fixture.TaskA, fixture.ADone, "v2", fixture.TypeA));
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        await vm.DropBoardCardAsync(fixture.TaskA, fixture.DoneColumn);

        Assert.Single(source.BoardCalls);
        Assert.True(vm.IsBoardReady);
        Assert.False(vm.IsBoardMoveInProgress);
        var kept = vm.BoardColumns[0].Cards.Single(item => item.TaskId == fixture.TaskA);
        Assert.Equal(fixture.ATodo, kept.StatusId);
        Assert.Equal("v7", kept.Version);
        Assert.False(kept.IsMoving);
        Assert.Empty(vm.BoardColumns[1].Cards);
        Assert.Equal("Could not move TSK-7: offline", vm.BoardMoveMessage);
        Assert.True(vm.IsBoardMoveError);
        Assert.Equal("2", vm.BoardColumns[0].CountText);
        Assert.Equal("0", vm.BoardColumns[1].CountText);

        await vm.DropBoardCardAsync(fixture.TaskA, fixture.DoneColumn);

        Assert.Equal(2, attempts);
        Assert.Equal(["v7", "v7"], source.BoardMoves.Select(move => move.Version));
        var moved = vm.BoardColumns[1].Cards.Single(item => item.TaskId == fixture.TaskA);
        Assert.Equal(fixture.ADone, moved.StatusId);
        Assert.Equal("v2", moved.Version);
        Assert.False(vm.IsBoardMoveError);
        Assert.Equal("TSK-7 → “Done A”", vm.BoardMoveMessage);
        Assert.Equal("Cards 2", vm.BoardCardsCountText);
    }

    [Fact]
    public async Task Board_drop_without_rule_or_to_same_column_does_not_call_api()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        var before = vm.BoardColumns;

        vm.BeginBoardDrag(fixture.TaskB);
        vm.UpdateBoardDropTarget(fixture.OnlyAColumn);
        Assert.All(vm.BoardColumns, column => Assert.False(column.IsDropTarget));
        await vm.DropBoardCardAsync(fixture.TaskB, fixture.OnlyAColumn);

        Assert.Empty(source.BoardMoves);
        Assert.Single(source.BoardCalls);
        Assert.False(vm.IsBoardDragActive);
        Assert.False(vm.IsBoardMoveInProgress);
        Assert.True(vm.IsBoardMoveError);
        Assert.Equal(
            "Could not move TSK-8: There is no drop rule for this column",
            vm.BoardMoveMessage);
        var cardB = vm.BoardColumns[0].Cards.Single(item => item.TaskId == fixture.TaskB);
        Assert.False(cardB.IsDragging);
        Assert.False(cardB.IsMoving);
        Assert.Same(before, vm.BoardColumns);

        vm.BeginBoardDrag(fixture.TaskA);
        Assert.Equal(string.Empty, vm.BoardMoveMessage);
        Assert.False(vm.IsBoardMoveError);
        await vm.DropBoardCardAsync(fixture.TaskA, fixture.TodoColumn);

        Assert.Empty(source.BoardMoves);
        Assert.Single(source.BoardCalls);
        Assert.False(vm.IsBoardDragActive);
        Assert.Equal(string.Empty, vm.BoardMoveMessage);
        Assert.False(vm.IsBoardMoveError);
        Assert.Equal(2, vm.BoardColumns[0].Cards.Count);
    }

    [Fact]
    public async Task Board_live_change_is_deferred_while_dragging_and_applied_after_cancel()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        source.EnableLive = true;
        var vm = CreateViewModel(source, liveRefreshDebounce: TimeSpan.FromMilliseconds(30));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            Assert.Single(source.BoardCalls);
            var columns = vm.BoardColumns;
            var card = vm.BoardColumns[0].Cards.Single(item => item.TaskId == fixture.TaskA);

            vm.BeginBoardDrag(fixture.TaskA);
            vm.UpdateBoardDropTarget(fixture.DoneColumn);
            source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", fixture.ProjectId, fixture.TaskA, null)));
            await Task.Delay(160);

            Assert.Single(source.BoardCalls);
            Assert.True(vm.IsBoardDragActive);
            Assert.Equal(fixture.TaskA, vm.DraggingBoardTaskId);
            Assert.True(card.IsDragging);
            Assert.True(vm.BoardColumns[1].IsDropTarget);
            Assert.Same(columns, vm.BoardColumns);
            Assert.True(vm.IsBoardReady);

            vm.CancelBoardDrag();

            Assert.False(vm.IsBoardDragActive);
            Assert.False(card.IsDragging);
            Assert.All(vm.BoardColumns, column => Assert.False(column.IsDropTarget));
            await WaitUntilAsync(() => source.ColumnPageCalls.Count >= 1);
            await WaitUntilAsync(() => vm.IsBoardReady);
            // The live change touched one task: only its column is re-read, the board page
            // and the other columns stay cached.
            Assert.Single(source.BoardCalls);
            Assert.Single(source.BoardInfoCalls);
            var pageCall = Assert.Single(source.ColumnPageCalls);
            Assert.Equal(fixture.TodoColumn, pageCall.ColumnId);
            Assert.Null(pageCall.Query);
            Assert.Equal(0, pageCall.Offset);
            Assert.Equal(["Task A", "Task B"], vm.BoardColumns[0].Cards.Select(card => card.Title));
            Assert.False(vm.IsBoardDragActive);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Board_live_change_during_move_does_not_disturb_busy_card()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        source.EnableLive = true;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<TaskerBoardMoveResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.MoveHandler = (_, _, _, _) =>
        {
            started.TrySetResult();
            return gate.Task;
        };
        var vm = CreateViewModel(source, liveRefreshDebounce: TimeSpan.FromMilliseconds(30));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            var drop = vm.DropBoardCardAsync(fixture.TaskA, fixture.DoneColumn);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(vm.IsBoardMoveInProgress);
            Assert.True(vm.BoardColumns[0].Cards.Single(item => item.TaskId == fixture.TaskA).IsMoving);

            source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", fixture.ProjectId, fixture.TaskA, null)));
            await Task.Delay(160);

            Assert.Single(source.BoardCalls);
            Assert.True(vm.IsBoardMoveInProgress);
            var busy = vm.BoardColumns[0].Cards.Single(item => item.TaskId == fixture.TaskA);
            Assert.True(busy.IsMoving);
            Assert.Equal(fixture.TodoColumn, vm.BoardColumns[0].Id);

            fixture.CurrentBoard = fixture.Board(aInDone: true, aDoneVersion: "v2");
            gate.SetResult(new TaskerBoardMoveResult(fixture.TaskA, fixture.ADone, "v2", fixture.TypeA));
            await drop.WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() =>
                source.BoardCalls.Count >= 2 &&
                !vm.IsBoardMoveInProgress &&
                vm.BoardColumns[1].Cards.Any(item => item.TaskId == fixture.TaskA));
            await Task.Delay(180);

            Assert.True(vm.IsBoardReady);
            Assert.False(vm.IsBoardMoveInProgress);
            Assert.False(vm.IsBoardDragActive);
            var moved = vm.BoardColumns[1].Cards.Single(item => item.TaskId == fixture.TaskA);
            Assert.Equal(fixture.ADone, moved.StatusId);
            Assert.Equal("v2", moved.Version);
            Assert.False(moved.IsMoving);
            Assert.Equal("TSK-7 → “Done A”", vm.BoardMoveMessage);
            Assert.False(vm.IsBoardMoveError);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Board_refresh_requested_during_drag_is_deferred_until_cancel()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var vm = CreateViewModel(source, liveRefreshDebounce: TimeSpan.FromMilliseconds(10));
        await vm.RefreshNowAsync();
        Assert.Single(source.BoardCalls);
        var card = vm.BoardColumns[0].Cards.Single(item => item.TaskId == fixture.TaskA);

        vm.BeginBoardDrag(fixture.TaskA);
        await vm.RefreshNowAsync(refreshBoard: true);

        Assert.Single(source.BoardCalls);
        Assert.True(vm.IsBoardDragActive);
        Assert.True(card.IsDragging);
        Assert.True(vm.IsBoardReady);

        vm.CancelBoardDrag();

        await WaitUntilAsync(() => source.BoardCalls.Count >= 2 && vm.IsBoardReady);
        Assert.Equal(2, source.BoardCalls.Count);
        Assert.False(vm.IsBoardDragActive);
        Assert.True(vm.IsBoardReady);
    }

    [Fact]
    public async Task Board_card_move_menu_lists_only_columns_allowed_by_drop_rules()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        var todo = vm.BoardColumns[0];
        var cardA = todo.Cards.Single(card => card.TaskId == fixture.TaskA);
        var cardB = todo.Cards.Single(card => card.TaskId == fixture.TaskB);

        Assert.True(cardA.HasMoveTargets);
        Assert.True(cardA.IsMoveEnabled);
        Assert.Equal(["Done", "Only A"], cardA.MoveTargets.Select(target => target.Label));
        Assert.Equal(
            [fixture.DoneColumn, fixture.OnlyAColumn],
            cardA.MoveTargets.Select(target => target.ColumnId));
        Assert.All(cardA.MoveTargets, target =>
        {
            Assert.True(target.IsEnabled);
            Assert.Equal(fixture.TaskA, target.TaskId);
            Assert.Same(vm.MoveBoardCardCommand, target.Command);
            Assert.True(vm.MoveBoardCardCommand.CanExecute(target));
        });
        Assert.Equal("Move card TSK-7 “Task A”…", cardA.MoveLabel);

        Assert.Equal(["Done"], cardB.MoveTargets.Select(target => target.Label));
        var targetB = Assert.Single(cardB.MoveTargets);
        Assert.Equal(fixture.DoneColumn, targetB.ColumnId);
        Assert.True(vm.MoveBoardCardCommand.CanExecute(targetB));

        var disallowed = new BoardMoveTargetItem(
            fixture.TaskB,
            fixture.OnlyAColumn,
            "Only A",
            vm.MoveBoardCardCommand);
        Assert.False(vm.MoveBoardCardCommand.CanExecute(disallowed));
        Assert.False(vm.MoveBoardCardCommand.CanExecute(null));
    }

    [Fact]
    public async Task Board_card_without_allowed_targets_gets_disabled_explanation_instead_of_menu()
    {
        var fixture = new DragBoardFixture();
        var full = fixture.Board();
        var board = full with { Columns = [full.Columns[0], full.Columns[2]] };
        var source = fixture.CreateSource(board);
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        var todo = vm.BoardColumns[0];
        var cardA = todo.Cards.Single(card => card.TaskId == fixture.TaskA);
        var cardB = todo.Cards.Single(card => card.TaskId == fixture.TaskB);

        Assert.Equal([fixture.OnlyAColumn], cardA.MoveTargets.Select(target => target.ColumnId));
        Assert.True(cardA.IsMoveEnabled);
        Assert.True(vm.MoveBoardCardCommand.CanExecute(Assert.Single(cardA.MoveTargets)));

        var explanation = Assert.Single(cardB.MoveTargets);
        Assert.False(explanation.IsEnabled);
        Assert.Null(explanation.Command);
        Assert.Equal(Guid.Empty, explanation.ColumnId);
        Assert.Equal("No columns available to move to", explanation.Label);
        Assert.False(cardB.HasMoveTargets);
        Assert.False(cardB.IsMoveEnabled);
        Assert.False(vm.MoveBoardCardCommand.CanExecute(explanation));
        Assert.Empty(source.BoardMoves);
    }

    [Fact]
    public async Task Board_card_move_menu_disambiguates_columns_with_the_same_name()
    {
        var fixture = new DragBoardFixture();
        var full = fixture.Board();
        var secondDone = new TaskerBoardColumnData(
            Guid.NewGuid(),
            "Done",
            [fixture.ADone, fixture.BDone],
            null,
            [],
            [
                new TaskerBoardDropStatus(fixture.SetA, fixture.ADone),
                new TaskerBoardDropStatus(fixture.SetB, fixture.BDone),
            ]);
        var board = full with
        {
            Columns = [full.Columns[0], full.Columns[1], secondDone, full.Columns[2]],
        };
        var source = fixture.CreateSource(board);
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        var cardA = vm.BoardColumns[0].Cards.Single(card => card.TaskId == fixture.TaskA);
        Assert.Equal(
            ["Done — column 2 of 4", "Done — column 3 of 4", "Only A"],
            cardA.MoveTargets.Select(target => target.Label));
        Assert.Equal(
            [fixture.DoneColumn, secondDone.Id, fixture.OnlyAColumn],
            cardA.MoveTargets.Select(target => target.ColumnId));
        Assert.Equal(3, cardA.MoveTargets.Select(target => target.Label).Distinct().Count());

        var cardB = vm.BoardColumns[0].Cards.Single(card => card.TaskId == fixture.TaskB);
        Assert.Equal(
            ["Done — column 2 of 4", "Done — column 3 of 4"],
            cardB.MoveTargets.Select(target => target.Label));
    }

    [Fact]
    public async Task Board_card_move_command_uses_drop_rules_updates_board_and_requests_focus()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<TaskerBoardMoveResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        source.MoveHandler = (boardId, columnId, taskId, version) =>
        {
            Assert.Equal(fixture.BoardId, boardId);
            Assert.Equal(fixture.DoneColumn, columnId);
            Assert.Equal(fixture.TaskA, taskId);
            Assert.Equal("v7", version);
            started.TrySetResult();
            return gate.Task;
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        var focusRequests = new List<Guid>();
        vm.BoardCardFocusRequested += taskId => focusRequests.Add(taskId);
        var cardA = vm.BoardColumns[0].Cards.Single(card => card.TaskId == fixture.TaskA);
        var target = cardA.MoveTargets.Single(item => item.ColumnId == fixture.DoneColumn);

        var move = vm.MoveBoardCardCommand.ExecuteAsync(target);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(vm.IsBoardMoveInProgress);
        Assert.True(cardA.IsMoving);
        Assert.Empty(focusRequests);
        Assert.All(
            vm.BoardColumns.SelectMany(column => column.Cards),
            card => Assert.False(card.IsMoveEnabled));
        Assert.False(vm.MoveBoardCardCommand.CanExecute(target));
        Assert.False(vm.MoveBoardCardCommand.CanExecute(new BoardMoveTargetItem(
            fixture.TaskB,
            fixture.DoneColumn,
            "Done",
            vm.MoveBoardCardCommand)));

        fixture.CurrentBoard = fixture.Board(aInDone: true, aDoneVersion: "v2");
        gate.SetResult(new TaskerBoardMoveResult(fixture.TaskA, fixture.ADone, "v2", fixture.TypeA));
        await move.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([fixture.TaskA], focusRequests);
        Assert.False(vm.IsBoardMoveInProgress);
        Assert.True(vm.IsBoardReady);
        Assert.Equal(2, source.BoardCalls.Count);
        Assert.Equal("1", vm.BoardColumns[0].CountText);
        Assert.Equal("1", vm.BoardColumns[1].CountText);
        Assert.Equal("Cards 2", vm.BoardCardsCountText);
        Assert.Equal("TSK-7 → “Done A”", vm.BoardMoveMessage);
        Assert.False(vm.IsBoardMoveError);
        var moved = Assert.Single(vm.BoardColumns[1].Cards);
        Assert.Equal(fixture.TaskA, moved.TaskId);
        Assert.Equal(fixture.ADone, moved.StatusId);
        Assert.Equal("v2", moved.Version);
        Assert.False(moved.IsMoving);
        Assert.True(moved.IsMoveEnabled);
        Assert.Equal(["Todo", "Only A"], moved.MoveTargets.Select(item => item.Label));
        Assert.DoesNotContain(moved.MoveTargets, item => item.ColumnId == fixture.DoneColumn);
        Assert.True(vm.MoveBoardCardCommand.CanExecute(moved.MoveTargets[0]));
        var cardB = vm.BoardColumns[0].Cards.Single(card => card.TaskId == fixture.TaskB);
        Assert.True(cardB.IsMoveEnabled);
        var boardMove = Assert.Single(source.BoardMoves);
        Assert.Equal((fixture.BoardId, fixture.DoneColumn, fixture.TaskA, "v7"), boardMove);
    }

    [Fact]
    public async Task Board_card_move_command_keeps_card_on_error_and_conflict_and_retry_succeeds()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var attempts = 0;
        source.MoveHandler = (_, _, _, _) =>
        {
            attempts++;
            if (attempts == 1)
            {
                return Task.FromException<TaskerBoardMoveResult>(new TaskerApiException("offline"));
            }

            if (attempts == 2)
            {
                fixture.CurrentBoard = fixture.Board(aVersion: "v2");
                return Task.FromException<TaskerBoardMoveResult>(
                    new TaskerApiException("The task was changed", "entity.modified", 409));
            }

            fixture.CurrentBoard = fixture.Board(aInDone: true, aDoneVersion: "v3");
            return Task.FromResult(new TaskerBoardMoveResult(fixture.TaskA, fixture.ADone, "v3", fixture.TypeA));
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        var focusRequests = new List<Guid>();
        vm.BoardCardFocusRequested += taskId => focusRequests.Add(taskId);

        BoardMoveTargetItem DoneTarget()
        {
            var card = vm.BoardColumns[0].Cards.Single(item => item.TaskId == fixture.TaskA);
            return card.MoveTargets.Single(item => item.ColumnId == fixture.DoneColumn);
        }

        await vm.MoveBoardCardCommand.ExecuteAsync(DoneTarget());

        Assert.Equal(1, attempts);
        Assert.Single(source.BoardCalls);
        Assert.True(vm.IsBoardMoveError);
        Assert.Equal("Could not move TSK-7: offline", vm.BoardMoveMessage);
        Assert.False(vm.IsBoardMoveInProgress);
        var kept = vm.BoardColumns[0].Cards.Single(item => item.TaskId == fixture.TaskA);
        Assert.Equal(fixture.ATodo, kept.StatusId);
        Assert.Equal("v7", kept.Version);
        Assert.True(kept.IsMoveEnabled);
        Assert.Equal("2", vm.BoardColumns[0].CountText);
        Assert.Equal("0", vm.BoardColumns[1].CountText);
        Assert.Equal([fixture.TaskA], focusRequests);

        await vm.MoveBoardCardCommand.ExecuteAsync(DoneTarget());

        Assert.Equal(2, attempts);
        Assert.Equal(2, source.BoardCalls.Count);
        Assert.True(vm.IsBoardReady);
        Assert.False(vm.IsBoardMoveInProgress);
        Assert.True(vm.IsBoardMoveError);
        Assert.Equal("Could not move TSK-7: The task was changed", vm.BoardMoveMessage);
        var refreshed = vm.BoardColumns[0].Cards.Single(item => item.TaskId == fixture.TaskA);
        Assert.Equal("v2", refreshed.Version);
        Assert.Equal(fixture.ATodo, refreshed.StatusId);
        Assert.True(refreshed.IsMoveEnabled);
        Assert.Equal([fixture.TaskA, fixture.TaskA], focusRequests);

        await vm.MoveBoardCardCommand.ExecuteAsync(DoneTarget());

        Assert.Equal(3, attempts);
        Assert.Equal(["v7", "v7", "v2"], source.BoardMoves.Select(move => move.Version));
        Assert.False(vm.IsBoardMoveError);
        Assert.False(vm.IsBoardMoveInProgress);
        Assert.True(vm.IsBoardReady);
        var moved = Assert.Single(vm.BoardColumns[1].Cards);
        Assert.Equal(fixture.TaskA, moved.TaskId);
        Assert.Equal(fixture.ADone, moved.StatusId);
        Assert.Equal("v3", moved.Version);
        Assert.Equal("TSK-7 → “Done A”", vm.BoardMoveMessage);
        Assert.Equal([fixture.TaskA, fixture.TaskA, fixture.TaskA], focusRequests);
    }

    [Fact]
    public async Task Board_loads_first_page_and_show_all_loads_the_remaining_cards()
    {
        var fixture = new DragBoardFixture();
        var baseBoard = fixture.Board();
        var start = new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);
        var manyTasks = Enumerable.Range(0, 120)
            .Select(index => new TaskerTaskSummary(
                Guid.NewGuid(),
                $"Card {index:D3}",
                fixture.ATodo,
                fixture.TypeA,
                [new TaskerSeriesNumber(fixture.SeriesId, 100 + index)],
                start.AddMinutes(index),
                Version: "v1",
                CreatedAt: start.AddMinutes(index)))
            .ToArray();
        var columns = baseBoard.Columns.ToArray();
        columns[0] = columns[0] with { Tasks = manyTasks, TotalCount = 120 };
        var board = baseBoard with { Columns = columns, Version = "v7" };
        var source = fixture.CreateSource(board);
        source.ColumnTasksHandler = (_, _, _, columnId, query, offset, limit, _) =>
        {
            var tasks = columnId == fixture.TodoColumn ? manyTasks.Skip(offset).Take(limit).ToArray() : [];
            var total = columnId == fixture.TodoColumn ? manyTasks.Length : 0;
            return Task.FromResult(new TaskerBoardColumnPage(tasks, total, offset, limit));
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        var todo = vm.BoardColumns[0];
        Assert.Equal(50, todo.Cards.Count);
        Assert.Equal(120, todo.TotalCount);
        Assert.Equal("120", todo.CountText);
        Assert.Equal(70, todo.HiddenCount);
        Assert.True(todo.HasMoreCards);
        Assert.True(todo.CanLoadMoreCards);
        Assert.Equal("show all 120", todo.ShowAllLabel);
        Assert.Same(vm.LoadMoreBoardColumnCommand, todo.LoadMoreCommand);
        Assert.Equal("Card 000", todo.Cards[0].Title);
        Assert.Equal("Card 049", todo.Cards[^1].Title);
        Assert.Equal("Cards 50", vm.BoardCardsCountText);
        var pageCall = Assert.Single(source.BoardPageCalls);
        Assert.Equal((board.Id, 50, (string?)null), (pageCall.BoardId, pageCall.Limit, pageCall.Query));
        Assert.Single(source.BoardCalls);
        Assert.Empty(source.ColumnPageCalls);

        await vm.LoadMoreBoardColumnCommand.ExecuteAsync(fixture.TodoColumn);

        todo = vm.BoardColumns[0];
        Assert.Equal(120, todo.Cards.Count);
        Assert.Equal(120, todo.TotalCount);
        Assert.Equal(0, todo.HiddenCount);
        Assert.False(todo.HasMoreCards);
        Assert.Equal("Card 119", todo.Cards[^1].Title);
        Assert.Equal("Cards 120", vm.BoardCardsCountText);
        var loadedPage = Assert.Single(source.ColumnPageCalls);
        Assert.Equal(
            (fixture.TodoColumn, (string?)null, 50, 200),
            (loadedPage.ColumnId, loadedPage.Query, loadedPage.Offset, loadedPage.Limit));

        // A column without hidden cards never asks the server again.
        await vm.LoadMoreBoardColumnCommand.ExecuteAsync(fixture.DoneColumn);
        Assert.Single(source.ColumnPageCalls);
    }

    [Fact]
    public async Task Board_cache_survives_section_switch_and_poll_refreshes_only_first_pages()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        Assert.Single(source.BoardCalls);
        Assert.Single(source.BoardPageCalls);
        Assert.Empty(source.BoardInfoCalls);
        var columns = vm.BoardColumns;

        vm.SelectSectionCommand.Execute(AppSection.Tasks);
        Assert.False(vm.IsBoardScreenVisible);
        Assert.True(vm.IsBoardReady);
        Assert.Equal(3, vm.BoardColumns.Count); // the board screen is hidden; the cache is VM-side

        vm.SelectSectionCommand.Execute(AppSection.Boards);
        Assert.True(vm.IsBoardReady);
        Assert.False(vm.IsBoardLoading);
        Assert.Same(columns, vm.BoardColumns);
        Assert.Single(source.BoardCalls);
        Assert.Single(source.BoardPageCalls);
        Assert.Empty(source.BoardInfoCalls);
        Assert.Equal(3, vm.BoardColumns.Count);

        // After the TTL the same section entry quietly reloads first pages without a Loading flash.
        BackdateBoardFetch(vm, 11);
        vm.SelectSectionCommand.Execute(AppSection.Tasks);
        vm.SelectSectionCommand.Execute(AppSection.Boards);
        await WaitUntilAsync(() => source.BoardPageCalls.Count == 2 && vm.IsBoardReady);
        Assert.True(vm.IsBoardReady);
        Assert.Equal(2, source.BoardCalls.Count);
        Assert.Equal(2, source.BoardPageCalls.Count);

        // Poll fallback (no live stream): metadata + first page of every column, never the full board.
        BackdateBoardFetch(vm, 11);
        await vm.RefreshNowAsync();
        await WaitUntilAsync(() => source.BoardInfoCalls.Count == 1 && vm.IsBoardReady);
        Assert.Equal(2, source.BoardCalls.Count);
        Assert.Equal(2, source.BoardPageCalls.Count);
        Assert.Equal(3, source.ColumnPageCalls.Count);
        Assert.All(source.ColumnPageCalls, call =>
        {
            Assert.Equal(0, call.Offset);
            Assert.Equal(50, call.Limit);
            Assert.Null(call.Query);
        });
        Assert.Equal(
            [fixture.TodoColumn, fixture.DoneColumn, fixture.OnlyAColumn],
            source.ColumnPageCalls.Select(call => call.ColumnId));

        // The next poll within the interval uses the cache and makes no board requests.
        var infoCalls = source.BoardInfoCalls.Count;
        var columnCalls = source.ColumnPageCalls.Count;
        await vm.RefreshNowAsync();
        Assert.Equal(infoCalls, source.BoardInfoCalls.Count);
        Assert.Equal(columnCalls, source.ColumnPageCalls.Count);
        Assert.Equal(2, source.BoardPageCalls.Count);
    }

    [Fact]
    public async Task Board_live_task_change_refreshes_only_the_changed_column()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        source.EnableLive = true;
        var liveTasks = fixture.Board().Columns[0].Tasks
            .Select(task => task.Id == fixture.TaskA ? task with { Title = "Task A live" } : task)
            .ToArray();
        source.ColumnTasksHandler = (_, _, _, columnId, query, offset, limit, _) =>
        {
            var column = fixture.Board().Columns.Single(item => item.Id == columnId);
            var tasks = columnId == fixture.TodoColumn ? liveTasks : column.Tasks;
            return Task.FromResult(new TaskerBoardColumnPage(
                tasks.Skip(offset).Take(limit).ToArray(),
                tasks.Count,
                offset,
                limit));
        };
        var vm = CreateViewModel(source, liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            Assert.Single(source.BoardCalls);

            source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", fixture.ProjectId, fixture.TaskA, null)));
            await WaitUntilAsync(() => vm.BoardColumns[0].Cards.Any(card => card.Title == "Task A live"));

            Assert.Single(source.BoardCalls);
            Assert.Single(source.BoardInfoCalls);
            var pageCall = Assert.Single(source.ColumnPageCalls);
            Assert.Equal(fixture.TodoColumn, pageCall.ColumnId);
            Assert.Equal(0, pageCall.Offset);
            Assert.Equal(50, pageCall.Limit);
            Assert.Null(pageCall.Query);
            Assert.Equal(2, vm.BoardColumns[0].Cards.Count);

            // A task that is not on a visible card cannot be mapped to one column: every
            // column's first page is refreshed instead (still no full-board reload).
            source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", fixture.ProjectId, Guid.NewGuid(), null)));
            await WaitUntilAsync(() => source.ColumnPageCalls.Count == 4);
            Assert.Equal(2, source.BoardInfoCalls.Count);
            Assert.Single(source.BoardCalls);
            Assert.Equal(
                [fixture.TodoColumn, fixture.DoneColumn, fixture.OnlyAColumn],
                source.ColumnPageCalls.Skip(1).Select(call => call.ColumnId));
            Assert.True(vm.IsBoardReady);
            Assert.False(vm.IsBoardMoveInProgress);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Board_live_board_event_refreshes_only_the_current_board_without_snapshot_refresh()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        source.EnableLive = true;
        var vm = CreateViewModel(source, liveRefreshDebounce: TimeSpan.FromMilliseconds(20));
        try
        {
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => source.WatchCalls == 1);
            Assert.True(vm.IsBoardReady);
            var refreshes = source.RefreshCalls;
            var boardCalls = source.BoardCalls.Count;
            var infoCalls = source.BoardInfoCalls.Count;
            var pageCalls = source.ColumnPageCalls.Count;

            source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("board", fixture.ProjectId, fixture.BoardId, null)));
            await WaitUntilAsync(() =>
                source.BoardInfoCalls.Count > infoCalls &&
                source.ColumnPageCalls.Count > pageCalls);

            // Board event for the visible board: incremental board refresh only — the snapshot
            // was not reloaded and no list pages were re-read.
            Assert.Equal(refreshes, source.RefreshCalls);
            Assert.Equal(boardCalls, source.BoardCalls.Count);
            Assert.True(source.ColumnPageCalls.Count > pageCalls);
            Assert.True(vm.IsBoardReady);
            Assert.Equal(1, source.ProjectMetadataCalls);
            var infoAfterFirst = source.BoardInfoCalls.Count;
            var pagesAfterFirst = source.ColumnPageCalls.Count;

            // A board event for another board only refreshes the project metadata (board
            // choices) in two requests — neither the snapshot/list nor the visible board reload.
            source.LiveChannel.Writer.TryWrite(TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("board", fixture.ProjectId, Guid.NewGuid(), null)));
            await WaitUntilAsync(() => source.ProjectMetadataCalls == 2);
            await Task.Delay(60);
            Assert.Equal(refreshes, source.RefreshCalls);
            Assert.Equal(infoAfterFirst, source.BoardInfoCalls.Count);
            Assert.Equal(pagesAfterFirst, source.ColumnPageCalls.Count);
            Assert.True(vm.IsBoardReady);
        }
        finally
        {
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Board_query_bar_refetches_columns_with_query_and_hides_outside_count()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        source.TaskCountHandler = (_, _, _, _) => Task.FromResult(20);
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        Assert.Equal(18, vm.BoardOutsideCount);
        Assert.True(vm.HasBoardOutside);
        Assert.Equal("18 outside columns", vm.BoardOutsideText);
        Assert.Equal([fixture.TypeA, fixture.TypeB], Assert.Single(source.TaskCountCalls));

        vm.BoardQueryDraft = "  label:bug  ";
        Assert.True(vm.HasBoardQueryDraft);
        Assert.True(vm.CanApplyBoardQuery);
        await vm.ApplyBoardQueryCommand.ExecuteAsync(null);

        Assert.Equal("label:bug", vm.BoardQueryDraft);
        var filteredPage = source.BoardPageCalls[^1];
        Assert.Equal(("label:bug", 50), (filteredPage.Query, filteredPage.Limit));
        Assert.True(vm.HasBoardQuery);
        Assert.False(vm.CanApplyBoardQuery);
        Assert.False(vm.HasBoardOutside);
        Assert.Equal(0, vm.BoardOutsideCount);
        Assert.Single(source.TaskCountCalls);
        Assert.Equal(2, source.BoardPageCalls.Count);

        await vm.ClearBoardQueryCommand.ExecuteAsync(null);

        Assert.False(vm.HasBoardQueryDraft);
        Assert.False(vm.HasBoardQuery);
        Assert.Null(source.BoardPageCalls[^1].Query);
        Assert.Equal(2, source.TaskCountCalls.Count);
        Assert.Equal(18, vm.BoardOutsideCount);
        Assert.True(vm.HasBoardOutside);
    }

    [Fact]
    public async Task Board_outside_tasks_load_on_demand_and_exclude_tasks_shown_in_columns()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var board = fixture.Board();
        var inColumnTask = board.Columns[0].Tasks[0];
        Assert.Equal(fixture.TaskA, inColumnTask.Id);
        var createdAt = new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);
        var outsideOne = new TaskerTaskSummary(
            Guid.NewGuid(),
            "Outside one",
            fixture.ADone,
            fixture.TypeA,
            [new TaskerSeriesNumber(fixture.SeriesId, 12)],
            createdAt,
            Version: "v1",
            CreatedAt: createdAt);
        var outsideTwo = new TaskerTaskSummary(
            Guid.NewGuid(),
            "Outside two",
            fixture.BTodo,
            fixture.TypeB,
            [new TaskerSeriesNumber(fixture.SeriesId, 13)],
            createdAt,
            Version: "v1",
            CreatedAt: createdAt);
        source.TasksByTypesHandler = (_, _, _, offset, limit, _) =>
            Task.FromResult(new TaskerBoardColumnPage(
                [outsideOne, inColumnTask, outsideTwo],
                3,
                offset,
                limit));
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        Assert.False(vm.IsBoardOutsideOpen);
        Assert.Empty(vm.BoardOutsideTasks);

        await vm.ShowBoardOutsideCommand.ExecuteAsync(null);

        Assert.True(vm.IsBoardOutsideOpen);
        Assert.False(vm.IsBoardOutsideLoading);
        Assert.False(vm.HasBoardOutsideError);
        Assert.Equal(2, vm.BoardOutsideTasks.Count);
        Assert.True(vm.HasBoardOutsideTasks);
        Assert.False(vm.IsBoardOutsideEmpty);
        Assert.Equal("Outside one", vm.BoardOutsideTasks[0].Title);
        Assert.Equal("TSK-12", vm.BoardOutsideTasks[0].Reference);
        Assert.Equal("Done A", vm.BoardOutsideTasks[0].StatusText);
        Assert.Equal(outsideOne.Id, vm.BoardOutsideTasks[0].TaskId);
        Assert.Same(vm.OpenBoardTaskCommand, vm.BoardOutsideTasks[0].OpenCommand);
        Assert.Equal("Outside two", vm.BoardOutsideTasks[1].Title);
        Assert.Equal("Todo B", vm.BoardOutsideTasks[1].StatusText);
        Assert.Equal(3, source.ColumnPageCalls.Count);
        Assert.All(source.ColumnPageCalls, call =>
        {
            Assert.Null(call.Query);
            Assert.Equal(0, call.Offset);
            Assert.Equal(200, call.Limit);
        });
        var typesCall = Assert.Single(source.TasksByTypesCalls);
        Assert.Equal([fixture.TypeA, fixture.TypeB], typesCall.TypeIds);
        Assert.Equal((0, 200), (typesCall.Offset, typesCall.Limit));

        vm.CloseBoardOutsideCommand.Execute(null);
        Assert.False(vm.IsBoardOutsideOpen);
    }

    [Fact]
    public async Task Board_editor_validates_and_saves_columns_query_and_rules_with_version()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource(fixture.Board() with { Version = "v7" });
        var saved = new List<(Guid BoardId, TaskerBoardDraft Draft, string Version)>();
        source.UpdateBoardHandler = (_, _, boardId, draft, version, _) =>
        {
            saved.Add((boardId, draft, version));
            return Task.FromResult(new TaskerBoardSummary(boardId, draft.Name));
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        vm.OpenBoardEditorCommand.Execute(null);

        Assert.True(vm.IsBoardEditorOpen);
        Assert.False(vm.IsBoardEditorNew);
        Assert.Equal("Board editor", vm.BoardEditorTitle);
        Assert.Equal("Drag board", vm.BoardEditorName);
        Assert.Equal(2, vm.BoardEditorSets.Count);
        Assert.All(vm.BoardEditorSets, option => Assert.True(option.IsSelected));
        Assert.Equal(3, vm.BoardEditorColumns.Count);
        var todo = vm.BoardEditorColumns[0];
        Assert.Equal("Todo", todo.Name);
        Assert.True(todo.SelectedStatusIds.ToHashSet().SetEquals([fixture.ATodo, fixture.BTodo]));
        Assert.Equal(4, todo.StatusOptions.Count);
        Assert.Equal(2, todo.DropRules.Count);
        Assert.Equal("auto", todo.DropRules[0].Choices[0].Label);
        Assert.Equal([null, (Guid?)fixture.ATodo], todo.DropRules[0].Choices.Select(choice => choice.StatusId));
        Assert.Equal(2, todo.SelectedDropStatuses.Count);
        Assert.Equal(fixture.ATodo, todo.SelectedDropStatuses[fixture.SetA]);
        Assert.Equal(fixture.BTodo, todo.SelectedDropStatuses[fixture.SetB]);
        Assert.True(vm.CanSaveBoardEditor);

        vm.BoardEditorName = "   ";
        await vm.SaveBoardEditorCommand.ExecuteAsync(null);

        Assert.True(vm.HasBoardEditorError);
        Assert.Equal("Enter a board name", vm.BoardEditorError);
        Assert.Empty(saved);

        vm.BoardEditorName = "Renamed";
        Assert.False(vm.HasBoardEditorError);
        todo.Name = "Incoming";
        todo.Query = "  label:bug  ";
        todo.DropRules[0].SelectedChoice = todo.DropRules[0].Choices[1];
        vm.AddBoardEditorColumnCommand.Execute(null);
        var added = vm.BoardEditorColumns[^1];
        Assert.Equal("New column", added.Name);
        Assert.Null(added.ServerId);
        Assert.Empty(added.SelectedStatusIds);
        Assert.Empty(added.SelectedDropStatuses);
        Assert.Equal(2, added.DropRules.Count);
        added.Name = "Backlog";
        added.StatusOptions.Single(option => option.Id == fixture.ATodo).IsSelected = true;
        vm.MoveBoardEditorColumnUpCommand.Execute(added);
        vm.RemoveBoardEditorColumnCommand.Execute(
            vm.BoardEditorColumns.Single(column => column.ServerId == fixture.OnlyAColumn));
        Assert.Equal(["Incoming", "Done", "Backlog"], vm.BoardEditorColumns.Select(column => column.Name));
        Assert.False(vm.BoardEditorColumns[0].CanMoveUp);
        Assert.True(vm.BoardEditorColumns[0].CanMoveDown);
        Assert.True(vm.BoardEditorColumns[2].CanMoveUp);
        Assert.False(vm.BoardEditorColumns[2].CanMoveDown);

        await vm.SaveBoardEditorCommand.ExecuteAsync(null);

        var save = Assert.Single(saved);
        Assert.Equal(fixture.BoardId, save.BoardId);
        Assert.Equal("v7", save.Version);
        Assert.Equal("Renamed", save.Draft.Name);
        Assert.Equal([fixture.SetA, fixture.SetB], save.Draft.StatusSetIds);
        Assert.Equal(3, save.Draft.Columns.Count);
        var savedTodo = save.Draft.Columns[0];
        Assert.Equal(fixture.TodoColumn, savedTodo.Id);
        Assert.Equal("Incoming", savedTodo.Name);
        Assert.Equal("label:bug", savedTodo.Query);
        Assert.True(savedTodo.StatusIds.ToHashSet().SetEquals([fixture.ATodo, fixture.BTodo]));
        Assert.Equal(2, savedTodo.DropStatuses.Count);
        Assert.Equal(fixture.ATodo, savedTodo.DropStatuses[fixture.SetA]);
        Assert.Equal(fixture.BTodo, savedTodo.DropStatuses[fixture.SetB]);
        var savedDone = save.Draft.Columns[1];
        Assert.Equal(fixture.DoneColumn, savedDone.Id);
        Assert.Equal("Done", savedDone.Name);
        Assert.Null(savedDone.Query);
        var savedBacklog = save.Draft.Columns[2];
        Assert.Null(savedBacklog.Id);
        Assert.Equal("Backlog", savedBacklog.Name);
        Assert.Null(savedBacklog.Query);
        Assert.Equal([fixture.ATodo], savedBacklog.StatusIds);
        Assert.Empty(savedBacklog.DropStatuses);
        Assert.False(vm.IsBoardEditorOpen);
        Assert.Equal("Board saved", vm.BoardMoveMessage);
        Assert.False(vm.IsBoardMoveError);
        Assert.False(vm.IsBoardLoading);
    }

    [Fact]
    public async Task Board_editor_conflict_refreshes_version_and_retry_succeeds()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource(fixture.Board() with { Version = "v7" });
        var versions = new List<string>();
        var attempts = 0;
        source.UpdateBoardHandler = (_, _, boardId, draft, version, _) =>
        {
            attempts++;
            versions.Add(version);
            if (attempts == 1)
            {
                throw new TaskerApiException("The board was changed", "entity.modified", 409);
            }

            return Task.FromResult(new TaskerBoardSummary(boardId, draft.Name));
        };
        source.BoardInfoHandler = (_, _, _, _) =>
            Task.FromResult<TaskerBoardData?>(fixture.Board() with { Version = "v9" });
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        vm.OpenBoardEditorCommand.Execute(null);
        vm.BoardEditorName = "Retry";

        await vm.SaveBoardEditorCommand.ExecuteAsync(null);

        Assert.True(vm.IsBoardEditorOpen);
        Assert.True(vm.HasBoardEditorError);
        Assert.StartsWith("The board was changed", vm.BoardEditorError);
        Assert.Equal("Retry", vm.BoardEditorName);
        Assert.Equal(1, attempts);
        Assert.Single(source.BoardInfoCalls);
        Assert.True(vm.CanSaveBoardEditor);

        await vm.SaveBoardEditorCommand.ExecuteAsync(null);

        Assert.Equal(["v7", "v9"], versions);
        Assert.False(vm.IsBoardEditorOpen);
        Assert.False(vm.HasBoardEditorError);
        Assert.Equal("Board saved", vm.BoardMoveMessage);
    }

    [Fact]
    public async Task Board_editor_creates_board_from_first_status_set_and_selects_it()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource();
        var createdId = Guid.NewGuid();
        var createdColumnId = Guid.NewGuid();
        var createdBoard = new TaskerBoardData(
            createdId,
            fixture.ProjectId,
            "Boardier",
            [fixture.SetA],
            [new TaskerBoardColumnData(createdColumnId, "Todo A", [fixture.ATodo], null, [])],
            "v1");
        source.BoardHandler = (_, _, boardId, _) =>
            Task.FromResult<TaskerBoardData?>(boardId == createdId ? createdBoard : fixture.Board());
        var snapshot = fixture.Snapshot();
        var project = snapshot.SelectedProject!;
        source.RefreshHandler = (_, _) => snapshot with
        {
            SelectedProject = project with
            {
                Boards =
                [
                    new TaskerBoardSummary(fixture.BoardId, "Drag board"),
                    new TaskerBoardSummary(createdId, "Boardier"),
                ],
            },
        };
        TaskerBoardDraft? created = null;
        source.CreateBoardHandler = (_, _, draft, _) =>
        {
            created = draft;
            return Task.FromResult(new TaskerBoardSummary(createdId, draft.Name));
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();

        vm.OpenNewBoardEditorCommand.Execute(null);

        Assert.True(vm.IsBoardEditorOpen);
        Assert.True(vm.IsBoardEditorNew);
        Assert.Equal("New board", vm.BoardEditorTitle);
        Assert.Equal(string.Empty, vm.BoardEditorName);
        Assert.Equal([fixture.SetA], vm.BoardEditorSets.Where(option => option.IsSelected).Select(option => option.Id));
        Assert.Equal(2, vm.BoardEditorColumns.Count);
        Assert.Equal(["Todo A", "Done A"], vm.BoardEditorColumns.Select(column => column.Name));
        Assert.All(vm.BoardEditorColumns, column => Assert.Null(column.ServerId));
        Assert.Equal([fixture.ATodo], vm.BoardEditorColumns[0].SelectedStatusIds);
        Assert.Equal([fixture.ADone], vm.BoardEditorColumns[1].SelectedStatusIds);
        Assert.False(vm.CanDeleteBoardEditor);
        Assert.True(vm.CanSaveBoardEditor);

        vm.BoardEditorName = "Boardier";
        await vm.SaveBoardEditorCommand.ExecuteAsync(null);

        Assert.NotNull(created);
        Assert.Equal("Boardier", created!.Name);
        Assert.Equal([fixture.SetA], created.StatusSetIds);
        Assert.Equal(2, created.Columns.Count);
        Assert.All(created.Columns, column => Assert.Null(column.Id));
        Assert.Equal(["Todo A", "Done A"], created.Columns.Select(column => column.Name));
        Assert.Equal([fixture.ATodo], created.Columns[0].StatusIds);
        Assert.Equal([fixture.ADone], created.Columns[1].StatusIds);
        Assert.All(created.Columns, column =>
        {
            Assert.Null(column.Query);
            Assert.Empty(column.DropStatuses);
        });
        Assert.False(vm.IsBoardEditorOpen);
        Assert.Equal("Board “Boardier” created", vm.BoardMoveMessage);
        Assert.Equal(createdId, vm.BoardChoices.Single(choice => choice.IsSelected).Id);
        Assert.Equal("Boardier", vm.BoardName);
        Assert.Single(vm.BoardColumns);
        Assert.Equal("Todo A", vm.BoardColumns[0].Name);
    }

    [Fact]
    public async Task Board_editor_deletes_board_after_confirmation_and_resets_selection()
    {
        var fixture = new DragBoardFixture();
        var source = fixture.CreateSource(fixture.Board() with { Version = "v7" });
        var deleted = false;
        var snapshot = fixture.Snapshot();
        source.RefreshHandler = (_, _) =>
        {
            var project = snapshot.SelectedProject!;
            return deleted
                ? snapshot with { SelectedProject = project with { Boards = [] } }
                : snapshot;
        };
        source.DeleteBoardHandler = (_, _, _, _, _) =>
        {
            deleted = true;
            return Task.CompletedTask;
        };
        var vm = CreateViewModel(source);
        await vm.RefreshNowAsync();
        vm.OpenBoardEditorCommand.Execute(null);
        Assert.True(vm.CanDeleteBoardEditor);

        vm.RequestDeleteBoardCommand.Execute(null);

        Assert.True(vm.IsBoardDeleteConfirmOpen);
        Assert.Equal("Delete the board?", vm.BoardEditorDeleteTitle);
        Assert.Equal(
            "The board “Drag board” and its columns will be deleted. Tasks are not deleted.",
            vm.BoardEditorDeleteBody);
        Assert.True(vm.CanConfirmBoardDelete);
        Assert.False(vm.CanSaveBoardEditor);
        vm.CancelDeleteBoardCommand.Execute(null);
        Assert.False(vm.IsBoardDeleteConfirmOpen);
        Assert.True(vm.IsBoardEditorOpen);
        Assert.Empty(source.DeletedBoards);

        vm.RequestDeleteBoardCommand.Execute(null);
        await vm.ConfirmDeleteBoardCommand.ExecuteAsync(null);

        var delete = Assert.Single(source.DeletedBoards);
        Assert.Equal((fixture.BoardId, "v7"), (delete.BoardId, delete.Version));
        Assert.False(vm.IsBoardEditorOpen);
        Assert.False(vm.IsBoardDeleteConfirmOpen);
        Assert.Equal("Board “Drag board” deleted", vm.BoardMoveMessage);
        Assert.Empty(vm.BoardChoices);
        Assert.Empty(vm.BoardColumns);
        Assert.True(vm.IsBoardEmpty);
    }

    private static void BackdateBoardFetch(MainWindowViewModel vm, int seconds)
    {
        typeof(MainWindowViewModel)
            .GetField("_boardFetchedAt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(vm, DateTimeOffset.UtcNow.AddSeconds(-seconds));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private sealed class DragBoardFixture
    {
        public Guid ProjectId { get; } = Guid.NewGuid();
        public Guid BoardId { get; } = Guid.NewGuid();
        public Guid SeriesId { get; } = Guid.NewGuid();
        public Guid SetA { get; } = Guid.NewGuid();
        public Guid SetB { get; } = Guid.NewGuid();
        public Guid ATodo { get; } = Guid.NewGuid();
        public Guid ADone { get; } = Guid.NewGuid();
        public Guid BTodo { get; } = Guid.NewGuid();
        public Guid BDone { get; } = Guid.NewGuid();
        public Guid TodoColumn { get; } = Guid.NewGuid();
        public Guid DoneColumn { get; } = Guid.NewGuid();
        public Guid OnlyAColumn { get; } = Guid.NewGuid();
        public Guid TypeA { get; } = Guid.NewGuid();
        public Guid TypeB { get; } = Guid.NewGuid();
        public Guid TaskA { get; } = Guid.NewGuid();
        public Guid TaskB { get; } = Guid.NewGuid();

        public TaskerBoardData? CurrentBoard { get; set; }

        private static readonly DateTimeOffset CreatedA = new(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);
        private static readonly DateTimeOffset CreatedB = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

        public TaskerWorkspaceSnapshot Snapshot()
        {
            var statuses = new[]
            {
                new TaskerStatusSummary(ATodo, "Todo A", "#2684FF", ""),
                new TaskerStatusSummary(ADone, "Done A", "#36B37E", "done"),
                new TaskerStatusSummary(BTodo, "Todo B", "#FFAB00", ""),
                new TaskerStatusSummary(BDone, "Done B", "#6554C0", "done"),
            };
            return new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(ProjectId, "Tasker", "v1")],
                new TaskerProjectDetails(
                    ProjectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(2, 1, statuses.Length, 2, 2, 1, 6),
                    [new TaskerBoardSummary(BoardId, "Drag board")]),
                null,
                new TaskerTaskListData(
                    statuses,
                    [
                        new TaskerStatusSetSummary(SetA, "Set A", [ATodo, ADone]),
                        new TaskerStatusSetSummary(SetB, "Set B", [BTodo, BDone]),
                    ],
                    [new TaskerSeriesSummary(SeriesId, "Tasks", "TSK")],
                    []));
        }

        public TaskerTaskVocabulary Vocabulary()
        {
            return new TaskerTaskVocabulary(
                [
                    new TaskerTaskTypeSummary(TypeA, "Type A", SetA, []),
                    new TaskerTaskTypeSummary(TypeB, "Type B", SetB, []),
                ],
                [],
                []);
        }

        public TaskerBoardData Board(
            bool aInDone = false,
            string aVersion = "v7",
            string aDoneVersion = "v8")
        {
            TaskerTaskSummary TaskA(string version) => new(
                this.TaskA,
                "Task A",
                this.ATodo,
                TypeA,
                [new TaskerSeriesNumber(SeriesId, 7)],
                CreatedA,
                Version: version,
                CreatedAt: CreatedA);
            TaskerTaskSummary TaskADone(string version) => new(
                this.TaskA,
                "Task A",
                this.ADone,
                TypeA,
                [new TaskerSeriesNumber(SeriesId, 7)],
                CreatedA,
                Version: version,
                CreatedAt: CreatedA);
            var taskB = new TaskerTaskSummary(
                TaskB,
                "Task B",
                BTodo,
                TypeB,
                [new TaskerSeriesNumber(SeriesId, 8)],
                CreatedB,
                Version: "v3",
                CreatedAt: CreatedB);
            IReadOnlyList<TaskerTaskSummary> todoTasks = aInDone
                ? [taskB]
                : [TaskA(aVersion), taskB];
            IReadOnlyList<TaskerTaskSummary> doneTasks = aInDone
                ? [TaskADone(aDoneVersion)]
                : [];
            return new TaskerBoardData(
                BoardId,
                ProjectId,
                "Drag board",
                [SetA, SetB],
                [
                    new TaskerBoardColumnData(
                        TodoColumn,
                        "Todo",
                        [ATodo, BTodo],
                        null,
                        todoTasks,
                        [new TaskerBoardDropStatus(SetA, ATodo), new TaskerBoardDropStatus(SetB, BTodo)]),
                    new TaskerBoardColumnData(
                        DoneColumn,
                        "Done",
                        [ADone, BDone],
                        null,
                        doneTasks,
                        [new TaskerBoardDropStatus(SetA, ADone), new TaskerBoardDropStatus(SetB, BDone)]),
                    new TaskerBoardColumnData(
                        OnlyAColumn,
                        "Only A",
                        [ADone],
                        "label:only-a",
                        [],
                        [new TaskerBoardDropStatus(SetA, ADone)]),
                ]);
        }

        public BoardTestSource CreateSource(TaskerBoardData? board = null)
        {
            CurrentBoard = board ?? Board();
            var source = new BoardTestSource
            {
                BoardHandler = (_, _, _, _) => Task.FromResult<TaskerBoardData?>(CurrentBoard),
                VocabularyHandler = Vocabulary,
            };
            source.RefreshHandler = (_, _) => Snapshot();
            return source;
        }
    }

    private MainWindowViewModel CreateViewModel(
        BoardTestSource source,
        AppSection section = AppSection.Boards,
        TimeSpan? liveRefreshDebounce = null)
    {
        return new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = section },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            boardSource: source,
            pollInterval: TimeSpan.FromHours(1),
            liveRefreshDebounce: liveRefreshDebounce);
    }

    private static TaskerTaskDetails TaskDetails(
        Guid taskId,
        Guid projectId,
        Guid statusId,
        string title,
        string description = "Description",
        string version = "v1")
    {
        return new TaskerTaskDetails(
            taskId,
            projectId,
            title,
            description,
            Guid.NewGuid(),
            statusId,
            [],
            new DateTimeOffset(2026, 12, 17, 4, 33, 23, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 17, 4, 33, 32, TimeSpan.Zero),
            version,
            [],
            []);
    }

    private sealed class BoardIds
    {
        public Guid ProjectId { get; } = Guid.NewGuid();

        public Guid BoardA { get; } = Guid.NewGuid();

        public Guid BoardB { get; } = Guid.NewGuid();

        public Guid TodoStatus { get; } = Guid.NewGuid();

        public Guid DoneStatus { get; } = Guid.NewGuid();

        public Guid SeriesId { get; } = Guid.NewGuid();

        public Guid TodoColumn { get; } = Guid.NewGuid();

        public Guid DoneColumn { get; } = Guid.NewGuid();

        public Guid FirstTask { get; } = Guid.NewGuid();

        public Guid SecondTask { get; } = Guid.NewGuid();

        public TaskerWorkspaceSnapshot Snapshot(params Guid[] boards)
        {
            var summaries = boards.Select((id, index) => new TaskerBoardSummary(
                id,
                id == BoardB ? "Sprint" : index == 0 ? "Main" : "Board " + (index + 1))).ToArray();
            var statuses = new[]
            {
                new TaskerStatusSummary(TodoStatus, "Todo", "#2684FF", "dashed"),
                new TaskerStatusSummary(DoneStatus, "Done", "#36B37E", "done"),
            };
            var series = new[] { new TaskerSeriesSummary(SeriesId, "Tasks", "TSK") };
            return new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                "TaskerNew",
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(ProjectId, "Tasker", "v1")],
                new TaskerProjectDetails(
                    ProjectId,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(2, summaries.Length, statuses.Length, 1, 1, series.Length, 6),
                    summaries),
                null,
                new TaskerTaskListData(
                    statuses,
                    [new TaskerStatusSetSummary(Guid.NewGuid(), "Default", [TodoStatus, DoneStatus])],
                    series,
                    []));
        }

        public TaskerBoardData MainBoard()
        {
            return new TaskerBoardData(
                BoardA,
                ProjectId,
                "Main",
                [Guid.NewGuid()],
                [
                    new TaskerBoardColumnData(
                        TodoColumn,
                        "Todo",
                        [TodoStatus],
                        null,
                        [
                            BoardTask(FirstTask, TodoStatus, "First board task", 7, new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero)),
                            BoardTask(SecondTask, TodoStatus, "Second board task", 8, new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero)),
                        ]),
                    new TaskerBoardColumnData(DoneColumn, "Done", [DoneStatus], "label:done", []),
                ]);
        }

        public TaskerBoardData MainBoardMovedToDone()
        {
            return new TaskerBoardData(
                BoardA,
                ProjectId,
                "Main",
                [Guid.NewGuid()],
                [
                    new TaskerBoardColumnData(TodoColumn, "Todo", [TodoStatus], null, []),
                    new TaskerBoardColumnData(
                        DoneColumn,
                        "Done",
                        [DoneStatus],
                        "label:done",
                        [BoardTask(FirstTask, DoneStatus, "First board task", 7, new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero))]),
                ]);
        }

        public TaskerBoardData SprintBoard()
        {
            return new TaskerBoardData(
                BoardB,
                ProjectId,
                "Sprint",
                [Guid.NewGuid()],
                [
                    new TaskerBoardColumnData(
                        Guid.NewGuid(),
                        "Sprint column",
                        [TodoStatus],
                        null,
                        [BoardTask(Guid.NewGuid(), TodoStatus, "Sprint card", 11, new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero))]),
                ]);
        }

        private TaskerTaskSummary BoardTask(
            Guid taskId,
            Guid statusId,
            string title,
            int number,
            DateTimeOffset updatedAt)
        {
            return new TaskerTaskSummary(
                taskId,
                title,
                statusId,
                Guid.NewGuid(),
                [new TaskerSeriesNumber(SeriesId, number)],
                updatedAt);
        }
    }

    private sealed class BoardTestSource :
        ITaskerWorkspaceSource,
        ITaskerTaskDetailSource,
        ITaskerBoardSource,
        ITaskerLiveSource,
        ITaskerProjectMetadataSource,
        IAsyncDisposable
    {
        public Func<string?, Guid?, TaskerWorkspaceSnapshot> RefreshHandler { get; set; } =
            (_, _) => TaskerWorkspaceSnapshot.Stopped();

        public Func<string, Guid, Guid, CancellationToken, Task<TaskerBoardData?>> BoardHandler { get; set; } =
            (_, _, _, _) => Task.FromResult<TaskerBoardData?>(null);

        public Func<string, Guid, Guid, int, string?, CancellationToken, Task<TaskerBoardData?>>? BoardPageHandler
            { get; set; }

        public Func<string, Guid, Guid, CancellationToken, Task<TaskerBoardData?>>? BoardInfoHandler { get; set; }

        public Func<string, Guid, Guid, Guid, string?, int, int, CancellationToken, Task<TaskerBoardColumnPage>>?
            ColumnTasksHandler { get; set; }

        public Func<string, Guid, IReadOnlyList<Guid>, CancellationToken, Task<int>>? TaskCountHandler { get; set; }

        public Func<string, Guid, IReadOnlyList<Guid>, int, int, CancellationToken, Task<TaskerBoardColumnPage>>?
            TasksByTypesHandler { get; set; }

        public Func<string, Guid, TaskerBoardDraft, CancellationToken, Task<TaskerBoardSummary>>? CreateBoardHandler
            { get; set; }

        public Func<string, Guid, Guid, TaskerBoardDraft, string, CancellationToken, Task<TaskerBoardSummary>>?
            UpdateBoardHandler { get; set; }

        public Func<string, Guid, Guid, string, CancellationToken, Task>? DeleteBoardHandler { get; set; }

        public Func<Guid, Guid, Guid, string?, Task<TaskerBoardMoveResult>>? MoveHandler { get; set; }

        public Func<TaskerTaskVocabulary?>? VocabularyHandler { get; set; }

        public bool EnableLive { get; set; }

        private TaskerBoardData? _lastBoard;

        public Channel<TaskerLiveEvent> LiveChannel { get; } = Channel.CreateUnbounded<TaskerLiveEvent>();

        public int WatchCalls { get; private set; }

        public Func<string, Guid, Guid, TaskerTaskDetails?> TaskDetailsHandler { get; set; } =
            (_, _, _) => null;

        public Func<string, Guid, Guid, Guid, string, TaskerTaskDetails>? UpdateStatusHandler { get; set; }

        public List<(string WorkspaceKey, Guid ProjectId, Guid BoardId, CancellationToken CancellationToken)> BoardCalls { get; } = [];

        public List<Guid> TaskDetailIds { get; } = [];

        public List<(Guid TaskId, Guid StatusId, string Version)> StatusUpdates { get; } = [];

        public List<(Guid BoardId, Guid ColumnId, Guid TaskId, string? Version)> BoardMoves { get; } = [];

        public List<(Guid BoardId, int Limit, string? Query)> BoardPageCalls { get; } = [];

        public List<Guid> BoardInfoCalls { get; } = [];

        public List<(Guid BoardId, Guid ColumnId, string? Query, int Offset, int Limit)> ColumnPageCalls { get; } = [];

        public List<(IReadOnlyList<Guid> TypeIds, int Offset, int Limit)> TasksByTypesCalls { get; } = [];

        public List<IReadOnlyList<Guid>> TaskCountCalls { get; } = [];

        public List<TaskerBoardDraft> CreatedBoards { get; } = [];

        public List<(Guid BoardId, TaskerBoardDraft Draft, string Version)> UpdatedBoards { get; } = [];

        public List<(Guid BoardId, string Version)> DeletedBoards { get; } = [];

        public int RefreshCalls { get; private set; }

        public int ProjectMetadataCalls { get; private set; }

        public Task<TaskerProjectMetadata?> GetProjectMetadataAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            ProjectMetadataCalls++;
            var snapshot = RefreshHandler(null, projectId);
            return Task.FromResult(snapshot.SelectedProject is { } details
                ? new TaskerProjectMetadata(snapshot.Projects, details)
                : null);
        }

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            RefreshCalls++;
            return Task.FromResult(RefreshHandler(preferredWorkspacePath, preferredProjectId));
        }

        public async Task<TaskerBoardData?> GetBoardAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            CancellationToken cancellationToken = default)
        {
            BoardCalls.Add((workspaceKey, projectId, boardId, cancellationToken));
            var data = await BoardHandler(workspaceKey, projectId, boardId, cancellationToken);
            _lastBoard = data;
            return data;
        }

        public async Task<TaskerBoardData?> GetBoardPageAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            int columnLimit,
            string? query,
            CancellationToken cancellationToken = default)
        {
            BoardPageCalls.Add((boardId, columnLimit, query));
            if (BoardPageHandler is not null)
            {
                return await BoardPageHandler(workspaceKey, projectId, boardId, columnLimit, query, cancellationToken);
            }

            BoardCalls.Add((workspaceKey, projectId, boardId, cancellationToken));
            var data = await BoardHandler(workspaceKey, projectId, boardId, cancellationToken);
            _lastBoard = data;
            if (data is null)
            {
                return null;
            }

            return data with
            {
                Columns = data.Columns.Select(column =>
                {
                    var total = column.TotalCount > 0 ? column.TotalCount : column.Tasks.Count;
                    return column with
                    {
                        TotalCount = total,
                        Tasks = column.Tasks.Take(columnLimit).ToArray(),
                    };
                }).ToArray(),
            };
        }

        public async Task<TaskerBoardData?> GetBoardInfoAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            CancellationToken cancellationToken = default)
        {
            BoardInfoCalls.Add(boardId);
            if (BoardInfoHandler is not null)
            {
                return await BoardInfoHandler(workspaceKey, projectId, boardId, cancellationToken);
            }

            var data = _lastBoard ?? await BoardHandler(workspaceKey, projectId, boardId, cancellationToken);
            _lastBoard ??= data;
            if (data is null)
            {
                return null;
            }

            return data with
            {
                Columns = data.Columns.Select(column => column with
                {
                    TotalCount = column.TotalCount > 0 ? column.TotalCount : column.Tasks.Count,
                    Tasks = [],
                }).ToArray(),
            };
        }

        public async Task<TaskerBoardColumnPage> GetBoardColumnTasksAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            Guid columnId,
            string? query,
            int offset,
            int limit,
            CancellationToken cancellationToken = default)
        {
            ColumnPageCalls.Add((boardId, columnId, query, offset, limit));
            if (ColumnTasksHandler is not null)
            {
                return await ColumnTasksHandler(
                    workspaceKey,
                    projectId,
                    boardId,
                    columnId,
                    query,
                    offset,
                    limit,
                    cancellationToken);
            }

            var data = _lastBoard ?? await BoardHandler(workspaceKey, projectId, boardId, cancellationToken)
                ?? throw new TaskerApiException("The board was not found");
            var column = data.Columns.FirstOrDefault(item => item.Id == columnId)
                ?? throw new TaskerApiException("The column was not found");
            var tasks = column.Tasks.Skip(offset).Take(limit).ToArray();
            return new TaskerBoardColumnPage(
                tasks,
                column.TotalCount > 0 ? column.TotalCount : column.Tasks.Count,
                offset,
                limit);
        }

        public Task<int> GetProjectTaskCountAsync(
            string workspaceKey,
            Guid projectId,
            IReadOnlyList<Guid> typeIds,
            CancellationToken cancellationToken = default)
        {
            TaskCountCalls.Add(typeIds.ToArray());
            return TaskCountHandler is null
                ? Task.FromResult(0)
                : TaskCountHandler(workspaceKey, projectId, typeIds, cancellationToken);
        }

        public Task<TaskerBoardColumnPage> GetProjectTasksByTypesAsync(
            string workspaceKey,
            Guid projectId,
            IReadOnlyList<Guid> typeIds,
            int offset,
            int limit,
            CancellationToken cancellationToken = default)
        {
            TasksByTypesCalls.Add((typeIds.ToArray(), offset, limit));
            return TasksByTypesHandler is null
                ? Task.FromResult(new TaskerBoardColumnPage([], 0, offset, limit))
                : TasksByTypesHandler(workspaceKey, projectId, typeIds, offset, limit, cancellationToken);
        }

        public Task<TaskerBoardSummary> CreateBoardAsync(
            string workspaceKey,
            Guid projectId,
            TaskerBoardDraft draft,
            CancellationToken cancellationToken = default)
        {
            CreatedBoards.Add(draft);
            var handler = CreateBoardHandler ?? throw new TaskerApiException("No create board handler");
            return handler(workspaceKey, projectId, draft, cancellationToken);
        }

        public Task<TaskerBoardSummary> UpdateBoardAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            TaskerBoardDraft draft,
            string version,
            CancellationToken cancellationToken = default)
        {
            UpdatedBoards.Add((boardId, draft, version));
            var handler = UpdateBoardHandler ?? throw new TaskerApiException("No update board handler");
            return handler(workspaceKey, projectId, boardId, draft, version, cancellationToken);
        }

        public Task DeleteBoardAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            string version,
            CancellationToken cancellationToken = default)
        {
            DeletedBoards.Add((boardId, version));
            var handler = DeleteBoardHandler ?? throw new TaskerApiException("No delete board handler");
            return handler(workspaceKey, projectId, boardId, version, cancellationToken);
        }

        public Task<TaskerBoardMoveResult> MoveTaskToBoardColumnAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            Guid columnId,
            Guid taskId,
            string? version,
            CancellationToken cancellationToken = default)
        {
            BoardMoves.Add((boardId, columnId, taskId, version));
            var handler = MoveHandler ?? throw new TaskerApiException("No board move handler");
            return handler(boardId, columnId, taskId, version);
        }

        public Task<TaskerTaskDetails> CreateTaskAsync(
            string workspaceKey,
            Guid projectId,
            TaskerCreateTaskRequest request,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No create task handler");
        }

        public Task<TaskerTaskDetails?> GetTaskAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            CancellationToken cancellationToken = default)
        {
            TaskDetailIds.Add(taskId);
            return Task.FromResult(TaskDetailsHandler(workspaceKey, projectId, taskId));
        }

        public Task<TaskerTaskDetails> UpdateTaskStatusAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid statusId,
            string version,
            CancellationToken cancellationToken = default)
        {
            StatusUpdates.Add((taskId, statusId, version));
            var handler = UpdateStatusHandler ?? throw new TaskerApiException("No update handler");
            return Task.FromResult(handler(workspaceKey, projectId, taskId, statusId, version));
        }

        public Task<TaskerTaskDetails> UpdateTaskContentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            string title,
            string description,
            string version,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No content update handler");
        }

        public Task<TaskerTaskSummary?> ResolveTaskReferenceAsync(
            string workspaceKey,
            Guid projectId,
            string reference,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<TaskerTaskSummary?>(null);
        }

        public Task<TaskerTaskVocabulary?> GetTaskVocabularyAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(VocabularyHandler?.Invoke());
        }

        public Task<TaskerTaskDetails> UpdateTaskFieldsAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            IReadOnlyList<TaskerTaskFieldChange> changes,
            string version,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No fields update handler");
        }

        public Task<TaskerTaskDetails> UpdateTaskFieldChangesAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            TaskerTaskFieldChanges changes,
            string version,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No field changes handler");
        }

        public Task<TaskerTaskDetails> UpdateTaskTypeAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid typeId,
            Guid? statusId,
            string version,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No type update handler");
        }

        public Task DeleteTaskAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            string version,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No task delete handler");
        }

        public Task<IReadOnlyList<TaskerTaskComment>?> GetTaskCommentsAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<TaskerTaskComment>?>([]);
        }

        public Task<TaskerTaskComment> AddTaskCommentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            string body,
            Guid? parentId = null,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No add comment handler");
        }

        public Task<TaskerTaskComment> UpdateTaskCommentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid commentId,
            string body,
            string version,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No update comment handler");
        }

        public Task DeleteTaskCommentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid commentId,
            string version,
            CancellationToken cancellationToken = default)
        {
            throw new TaskerApiException("No delete comment handler");
        }

        public async IAsyncEnumerable<TaskerLiveEvent> WatchAsync(
            string workspaceKey,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            WatchCalls++;
            if (!EnableLive)
            {
                yield break;
            }

            await foreach (var liveEvent in LiveChannel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return liveEvent;
            }
        }

        public ValueTask DisposeAsync()
        {
            LiveChannel.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }
}
