using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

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

    private MainWindowViewModel CreateViewModel(BoardTestSource source, AppSection section = AppSection.Boards)
    {
        return new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = section },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            taskDetailSource: source,
            boardSource: source,
            pollInterval: TimeSpan.FromHours(1));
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
        IAsyncDisposable
    {
        public Func<string?, Guid?, TaskerWorkspaceSnapshot> RefreshHandler { get; set; } =
            (_, _) => TaskerWorkspaceSnapshot.Stopped();

        public Func<string, Guid, Guid, CancellationToken, Task<TaskerBoardData?>> BoardHandler { get; set; } =
            (_, _, _, _) => Task.FromResult<TaskerBoardData?>(null);

        public Func<string, Guid, Guid, TaskerTaskDetails?> TaskDetailsHandler { get; set; } =
            (_, _, _) => null;

        public Func<string, Guid, Guid, Guid, string, TaskerTaskDetails>? UpdateStatusHandler { get; set; }

        public List<(string WorkspaceKey, Guid ProjectId, Guid BoardId, CancellationToken CancellationToken)> BoardCalls { get; } = [];

        public List<Guid> TaskDetailIds { get; } = [];

        public List<(Guid TaskId, Guid StatusId, string Version)> StatusUpdates { get; } = [];

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(RefreshHandler(preferredWorkspacePath, preferredProjectId));
        }

        public Task<TaskerBoardData?> GetBoardAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            CancellationToken cancellationToken = default)
        {
            BoardCalls.Add((workspaceKey, projectId, boardId, cancellationToken));
            return BoardHandler(workspaceKey, projectId, boardId, cancellationToken);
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
            return Task.FromResult<TaskerTaskVocabulary?>(null);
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

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
