using System.Runtime.CompilerServices;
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

    [Fact]
    public async Task Task_list_is_cached_for_active_project_and_reset_when_project_or_daemon_changes()
    {
        var infoA = new TaskerDaemonInfo(10, 5719, "a");
        var infoB = new TaskerDaemonInfo(20, 5720, "b");
        TaskerDaemonInfo? current = infoA;
        var firstProject = new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1");
        var secondProject = new TaskerProjectSummary(OtherProjectId, "Demo", "v2");
        var fake = new FakeDaemonClient
        {
            Status = () => current is null
                ? null
                : Status(current, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [firstProject, secondProject],
            Project = (_, id) => Details(id, id == firstProject.Id ? "Tasker" : "Demo", id == firstProject.Id ? 263 : 7),
            TaskList = (_, id) => new TaskerTaskListData(
                [new TaskerStatusSummary(Guid.NewGuid(), id == firstProject.Id ? "Todo" : "Done", "#2684FF", "")],
                [],
                [],
                [new TaskerTaskSummary(Guid.NewGuid(), "Task", Guid.Empty, Guid.Empty, [], DateTimeOffset.UtcNow)]),
        };
        await using var connection = new TaskerWorkspaceConnection(() => current, _ => fake);

        var initial = await connection.RefreshAsync(null, null);
        var polled = await connection.RefreshAsync(null, null);
        Assert.Equal(1, fake.TaskListCalls);
        Assert.Same(initial.TaskList, polled.TaskList);

        var switched = await connection.RefreshAsync(null, secondProject.Id);
        var switchedPolled = await connection.RefreshAsync(null, secondProject.Id);
        Assert.Equal(2, fake.TaskListCalls);
        Assert.Equal("Done", switched.TaskList!.Statuses[0].Name);
        Assert.Same(switched.TaskList, switchedPolled.TaskList);

        current = null;
        await connection.RefreshAsync(null, secondProject.Id);
        current = infoB;
        var recovered = await connection.RefreshAsync(null, secondProject.Id);

        Assert.Equal(3, fake.TaskListCalls);
        Assert.Equal("Done", recovered.TaskList!.Statuses[0].Name);
    }

    [Fact]
    public async Task Task_details_are_loaded_through_the_active_daemon_client()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var taskId = Guid.NewGuid();
        var details = new TaskerTaskDetails(
            taskId,
            TaskerProjectId,
            "Task",
            "Description",
            Guid.NewGuid(),
            Guid.NewGuid(),
            [],
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            "v1",
            [],
            []);
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            TaskDetails = (_, _, id) => id == taskId ? details : null,
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);
        await connection.RefreshAsync(null, null);

        var loaded = await connection.GetTaskAsync("TaskerNew", TaskerProjectId, taskId);
        var missing = await connection.GetTaskAsync("TaskerNew", TaskerProjectId, Guid.NewGuid());

        Assert.Same(details, loaded);
        Assert.Null(missing);
        Assert.Equal(2, fake.TaskDetailsCalls);
    }

    [Fact]
    public async Task Comment_methods_delegate_to_active_client_and_propagate_errors()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var taskId = Guid.NewGuid();
        var rootId = Guid.NewGuid();
        var author = new TaskerCommentAuthor(Guid.NewGuid(), "Alice", "human");
        var root = new TaskerTaskComment(
            rootId,
            taskId,
            null,
            0,
            author,
            "Root",
            DateTimeOffset.UtcNow,
            null,
            false,
            true,
            "c1");
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            Comments = (key, projectId, id) =>
                key == "TaskerNew" && projectId == TaskerProjectId && id == taskId ? [root] : null,
            AddComment = (key, projectId, id, body, parentId) =>
                root with { Id = Guid.NewGuid(), ParentId = parentId, Body = body, Version = "c2" },
            UpdateComment = (key, projectId, id, commentId, body, version) =>
                root with { Id = commentId, Body = body, Version = "c3", EditedAt = DateTimeOffset.UtcNow },
            DeleteComment = (key, projectId, id, commentId, version) => true,
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);
        await connection.RefreshAsync(null, null);

        var loaded = await connection.GetTaskCommentsAsync("TaskerNew", TaskerProjectId, taskId);
        var added = await connection.AddTaskCommentAsync("TaskerNew", TaskerProjectId, taskId, "Reply", rootId);
        var updated = await connection.UpdateTaskCommentAsync(
            "TaskerNew", TaskerProjectId, taskId, rootId, "Edited", "c2");
        await connection.DeleteTaskCommentAsync("TaskerNew", TaskerProjectId, taskId, rootId, "c3");

        Assert.Same(root, Assert.Single(loaded!));
        Assert.Equal(rootId, added.ParentId);
        Assert.Equal("Edited", updated.Body);
        Assert.Equal((TaskerProjectId, taskId, "Reply", rootId), (
            fake.CommentAdds[0].ProjectId,
            fake.CommentAdds[0].TaskId,
            fake.CommentAdds[0].Body,
            fake.CommentAdds[0].ParentId));
        Assert.Equal((rootId, "Edited", "c2"), (
            fake.CommentUpdates[0].CommentId,
            fake.CommentUpdates[0].Body,
            fake.CommentUpdates[0].Version));
        Assert.Equal((rootId, "c3"), (fake.CommentDeletes[0].CommentId, fake.CommentDeletes[0].Version));

        var failing = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            AddComment = (_, _, _, _, _) => throw new TaskerApiException("daemon offline", "network"),
        };
        await using var second = new TaskerWorkspaceConnection(() => info, _ => failing);
        await second.RefreshAsync(null, null);

        var exception = await Assert.ThrowsAsync<TaskerApiException>(() =>
            second.AddTaskCommentAsync("TaskerNew", TaskerProjectId, taskId, "Hello", null));

        Assert.Equal("daemon offline", exception.Message);
        Assert.Equal("network", exception.Code);
    }

    [Fact]
    public async Task Field_vocabulary_type_and_delete_methods_delegate_and_invalidate_task_list_cache()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var taskId = Guid.NewGuid();
        var taskTypeId = Guid.NewGuid();
        var fieldId = Guid.NewGuid();
        var details = new TaskerTaskDetails(
            taskId,
            TaskerProjectId,
            "Task",
            "Description",
            taskTypeId,
            Guid.NewGuid(),
            [],
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            "v1",
            [],
            []);
        var vocabulary = new TaskerTaskVocabulary(
            [new TaskerTaskTypeSummary(taskTypeId, "Bug", Guid.NewGuid(), [fieldId])],
            [new TaskerFieldDefinition(fieldId, "Note", "string", false, null)],
            []);
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            TaskDetails = (_, _, _) => details,
            Vocabulary = (_, _) => vocabulary,
            UpdateFields = (_, _, _, _, _) => details with { Version = "v2" },
            UpdateType = (_, _, _, typeId, statusId, _) =>
                details with { TypeId = typeId, StatusId = statusId ?? details.StatusId, Version = "v3" },
            DeleteTask = (_, _, _, _) => true,
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);
        await connection.RefreshAsync(null, null);
        Assert.Equal(1, fake.TaskListCalls);

        var loadedVocabulary = await connection.GetTaskVocabularyAsync("TaskerNew", TaskerProjectId);
        var fieldUpdate = await connection.UpdateTaskFieldsAsync(
            "TaskerNew",
            TaskerProjectId,
            taskId,
            [new TaskerTaskFieldChange(fieldId, ["value"])],
            "v1");
        await connection.RefreshAsync(null, null);
        var typeUpdate = await connection.UpdateTaskTypeAsync(
            "TaskerNew", TaskerProjectId, taskId, taskTypeId, null, "v2");
        await connection.RefreshAsync(null, null);
        await connection.DeleteTaskAsync("TaskerNew", TaskerProjectId, taskId, "v3");
        await connection.RefreshAsync(null, null);

        Assert.Same(vocabulary, loadedVocabulary);
        Assert.Equal("v2", fieldUpdate.Version);
        Assert.Equal(taskTypeId, typeUpdate.TypeId);
        Assert.Equal(4, fake.TaskListCalls);
        Assert.Equal((TaskerProjectId, taskId, "value", "v1"), (
            fake.FieldUpdates[0].ProjectId,
            fake.FieldUpdates[0].TaskId,
            Assert.Single(fake.FieldUpdates[0].Changes).Values.Single(),
            fake.FieldUpdates[0].Version));
        Assert.Equal((taskId, taskTypeId, "v2"), (
            fake.TypeUpdates[0].TaskId,
            fake.TypeUpdates[0].TypeId,
            fake.TypeUpdates[0].Version));
        Assert.Null(fake.TypeUpdates[0].StatusId);
        Assert.Equal((TaskerProjectId, taskId, "v3"), Assert.Single(fake.TaskDeletes));

        var failing = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            UpdateFields = (_, _, _, _, _) => throw new TaskerApiException("task changed", "entity.modified", 409),
        };
        await using var second = new TaskerWorkspaceConnection(() => info, _ => failing);
        await second.RefreshAsync(null, null);

        var exception = await Assert.ThrowsAsync<TaskerApiException>(() =>
            second.UpdateTaskFieldsAsync(
                "TaskerNew",
                TaskerProjectId,
                taskId,
                [new TaskerTaskFieldChange(fieldId, ["value"])],
                "v1"));

        Assert.Equal("task changed", exception.Message);
        Assert.Equal("entity.modified", exception.Code);
        Assert.Equal(409, exception.StatusCode);
    }

    [Fact]
    public async Task Create_task_delegates_and_invalidates_task_list_cache()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var projectId = TaskerProjectId;
        var typeId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var details = new TaskerTaskDetails(
            taskId,
            projectId,
            "Created task",
            null,
            typeId,
            Guid.NewGuid(),
            [],
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            "v1",
            [],
            []);
        TaskerCreateTaskRequest? captured = null;
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            Project = (_, _) => Details(projectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            CreateTask = (_, _, request) =>
            {
                captured = request;
                return details;
            },
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);
        await connection.RefreshAsync(null, null);
        Assert.Equal(1, fake.TaskListCalls);

        var request = new TaskerCreateTaskRequest("Created task", null, typeId);
        var created = await connection.CreateTaskAsync("TaskerNew", projectId, request);
        await connection.RefreshAsync(null, null);

        Assert.Same(details, created);
        Assert.Same(request, captured);
        Assert.Equal(1, fake.CreateTaskCalls);
        Assert.Equal(2, fake.TaskListCalls);
    }

    [Fact]
    public async Task Project_settings_and_admin_queries_delegate_through_connection()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var projectId = TaskerProjectId;
        var me = new TaskerAdminUser(
            Guid.NewGuid(),
            "Admin",
            "human",
            null,
            null,
            true,
            DateTimeOffset.UtcNow,
            "v1",
            false);
        var settings = new TaskerProjectSettings(
            new TaskerSettingsProject(projectId, "Tasker", DateTimeOffset.UtcNow, "v1"),
            [],
            [],
            [],
            [],
            [],
            [],
            []);
        var admin = new TaskerAdminData(me, [], []);
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            Project = (_, _) => Details(projectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            ProjectSettings = (_, _) => settings,
            AdminData = _ => admin,
            Me = _ => me,
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);
        await connection.RefreshAsync(null, null);

        var loadedSettings = await connection.GetProjectSettingsAsync("TaskerNew", projectId);
        var loadedAdmin = await connection.GetAdminDataAsync("TaskerNew");
        var loadedMe = await connection.GetMeAsync("TaskerNew");

        Assert.Same(settings, loadedSettings);
        Assert.Same(admin, loadedAdmin);
        Assert.Same(me, loadedMe);
    }

    [Fact]
    public async Task Project_member_source_delegates_all_operations()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var projectId = TaskerProjectId;
        var userId = Guid.NewGuid();
        var rights = new TaskerUserRights(true, false, true, false);
        var member = new TaskerAdminUser(
            userId, "Coder", "agent", Guid.NewGuid(), null, false, DateTimeOffset.UtcNow, "u1", true, rights);
        var candidate = new TaskerAdminUser(
            Guid.NewGuid(), "Alice", "human", null, "alice@example.test", false, DateTimeOffset.UtcNow, "u1", false);
        var addCalls = 0;
        var updateCalls = 0;
        var removeCalls = 0;
        IReadOnlyList<TaskerAdminUser> members = [member];
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            Project = (_, _) => Details(projectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            ProjectMembers = (_, _) => members,
            MemberCandidates = _ => [candidate],
            AddMember = (_, _, id, sentRights) =>
            {
                addCalls++;
                Assert.Equal(userId, id);
                Assert.Equal(rights, sentRights);
                return member;
            },
            UpdateMember = (_, _, id, sentRights) =>
            {
                updateCalls++;
                Assert.Equal(userId, id);
                Assert.Equal(rights, sentRights);
                return member;
            },
            RemoveMember = (_, _, id) =>
            {
                removeCalls++;
                Assert.Equal(userId, id);
                members = [];
                return true;
            },
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);
        await connection.RefreshAsync(null, null);

        Assert.Equal([member], await connection.GetProjectMembersAsync("TaskerNew", projectId));
        Assert.Equal([candidate], await connection.GetProjectMemberCandidatesAsync("TaskerNew"));
        Assert.Same(member, await connection.AddProjectMemberAsync("TaskerNew", projectId, userId, rights));
        Assert.Same(member, await connection.UpdateProjectMemberAsync("TaskerNew", projectId, userId, rights));
        await connection.RemoveProjectMemberAsync("TaskerNew", projectId, userId);
        Assert.Empty(await connection.GetProjectMembersAsync("TaskerNew", projectId));
        Assert.Equal(1, addCalls);
        Assert.Equal(1, updateCalls);
        Assert.Equal(1, removeCalls);
    }

    [Fact]
    public async Task Admin_mutations_delegate_through_connection()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
        var agentId = Guid.NewGuid();
        var tokenId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var agent = new TaskerAdminUser(
            agentId,
            "Agent",
            "agent",
            null,
            null,
            false,
            createdAt,
            "a2",
            true,
            new TaskerUserRights(true, false, false, false));
        var token = new TaskerAgentToken(tokenId, agentId, "Laptop", "tsk_secret", createdAt, null, null, null);
        var issued = new TaskerIssuedAgentToken("tsk_secret_value", token);
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            CreateAgent = (_, name) => agent with { Username = name },
            UpdateAgent = (_, _, name, rights, _) => agent with { Username = name ?? agent.Username, Rights = rights ?? agent.Rights },
            DeleteAgent = (_, _, _) => true,
            CreateAgentToken = (_, _, _, _) => issued,
            RevokeAgentToken = (_, _, _) => true,
            UpdateUser = (_, _, name, email, version) => new TaskerAdminUser(
                userId,
                name ?? "Admin",
                "human",
                null,
                email,
                true,
                createdAt,
                version,
                false),
            ChangeUserPassword = (_, _, _, _) => true,
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);
        await connection.RefreshAsync(null, null);

        var created = await connection.CreateAgentAsync("TaskerNew", "NewBot");
        Assert.Equal("NewBot", created.Username);
        var rights = new TaskerUserRights(true, false, true, false);
        var updated = await connection.UpdateAgentAsync("TaskerNew", agentId, null, rights, "a1");
        Assert.Same(rights, updated.Rights);
        await connection.DeleteAgentAsync("TaskerNew", agentId, "a2");
        var issuedToken = await connection.CreateAgentTokenAsync(
            "TaskerNew",
            agentId,
            "Laptop",
            createdAt.AddDays(30));
        Assert.Same(issued, issuedToken);
        await connection.RevokeAgentTokenAsync("TaskerNew", agentId, tokenId);
        var user = await connection.UpdateUserAsync("TaskerNew", userId, "Admin2", "admin@example.test", "u1");
        Assert.Equal("Admin2", user.Username);
        await connection.ChangeUserPasswordAsync("TaskerNew", userId, "old", "new-password");

        Assert.Equal(7, fake.AdminMutationCalls.Count);
        Assert.All(fake.AdminMutationCalls, call => Assert.Equal("TaskerNew", call.WorkspaceKey));
        Assert.Equal(("NewBot", (string?)null, (string?)null), (
            fake.AdminMutationCalls[0].First,
            fake.AdminMutationCalls[0].Second,
            fake.AdminMutationCalls[0].Third));
        Assert.Equal("a1", fake.AdminMutationCalls[1].Second);
        Assert.Equal("2", fake.AdminMutationCalls[1].Third);
        Assert.Equal("a2", fake.AdminMutationCalls[2].First);
        Assert.Equal("Laptop", fake.AdminMutationCalls[3].First);
        Assert.Equal(tokenId.ToString(), fake.AdminMutationCalls[4].First);
        Assert.Equal("Admin2", fake.AdminMutationCalls[5].First);
        Assert.Equal("admin@example.test", fake.AdminMutationCalls[5].Second);
        Assert.Equal("u1", fake.AdminMutationCalls[5].Third);
        Assert.Equal("old", fake.AdminMutationCalls[6].First);
        Assert.Equal("new-password", fake.AdminMutationCalls[6].Second);
    }


    [Fact]
    public async Task Board_page_column_info_and_editor_methods_delegate_through_connection()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var projectId = TaskerProjectId;
        var boardId = Guid.NewGuid();
        var columnId = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        var task = new TaskerTaskSummary(
            Guid.NewGuid(),
            "Task",
            Guid.NewGuid(),
            Guid.NewGuid(),
            [],
            createdAt,
            Version: "v1",
            CreatedAt: createdAt);
        var boardPage = new TaskerBoardData(
            boardId,
            projectId,
            "Board",
            [],
            [new TaskerBoardColumnData(columnId, "Todo", [], null, [task], [], 1)],
            "v2");
        var boardInfo = boardPage with
        {
            Columns = [new TaskerBoardColumnData(columnId, "Todo", [], null, [], [], 1)],
        };
        var page = new TaskerBoardColumnPage([task], 1, 0, 50);
        var summary = new TaskerBoardSummary(boardId, "Board");
        var draft = new TaskerBoardDraft("Board", [], []);
        var calls = new List<string>();
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            Project = (_, _) => Details(projectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            BoardPage = (_, _, _, limit, query) =>
            {
                calls.Add($"page:{limit}:{query}");
                return boardPage;
            },
            BoardInfo = (_, _, _) =>
            {
                calls.Add("info");
                return boardInfo;
            },
            ColumnTasks = (_, _, _, _, query, offset, limit) =>
            {
                calls.Add($"column:{query}:{offset}:{limit}");
                return page;
            },
            TaskCount = (_, _, typeIds) =>
            {
                calls.Add("count:" + string.Join(",", typeIds));
                return 5;
            },
            TasksByTypes = (_, _, _, offset, limit) =>
            {
                calls.Add($"types:{offset}:{limit}");
                return page;
            },
            CreateBoard = (_, _, _) => summary,
            UpdateBoard = (_, _, _, _, _) => summary,
            DeleteBoard = (_, _, _, _) => true,
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);
        await connection.RefreshAsync(null, null);
        var typeIds = new[] { Guid.NewGuid() };

        Assert.Same(boardPage, await connection.GetBoardPageAsync("TaskerNew", projectId, boardId, 50, "label:bug"));
        Assert.Same(boardInfo, await connection.GetBoardInfoAsync("TaskerNew", projectId, boardId));
        Assert.Same(page, await connection.GetBoardColumnTasksAsync(
            "TaskerNew", projectId, boardId, columnId, "label:bug", 50, 200));
        Assert.Equal(5, await connection.GetProjectTaskCountAsync("TaskerNew", projectId, typeIds));
        Assert.Same(page, await connection.GetProjectTasksByTypesAsync("TaskerNew", projectId, typeIds, 100, 100));
        Assert.Same(summary, await connection.CreateBoardAsync("TaskerNew", projectId, draft));
        Assert.Same(summary, await connection.UpdateBoardAsync("TaskerNew", projectId, boardId, draft, "v2"));
        await connection.DeleteBoardAsync("TaskerNew", projectId, boardId, "v2");

        Assert.Equal(
            [
                "page:50:label:bug",
                "info",
                "column:label:bug:50:200",
                "count:" + string.Join(",", typeIds),
                "types:100:100",
            ],
            calls);
    }

    [Fact]
    public async Task Board_move_delegates_and_invalidates_task_list_cache()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var projectId = TaskerProjectId;
        var boardId = Guid.NewGuid();
        var columnId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var moved = new TaskerBoardMoveResult(taskId, statusId, "v2", typeId);
        var taskListCalls = 0;
        var moveCalls = 0;
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(projectId, "Tasker", "v1")],
            Project = (_, _) => Details(projectId, "Tasker", 1),
            TaskList = (_, _) =>
            {
                taskListCalls++;
                return new TaskerTaskListData([], [], [], []);
            },
            MoveTask = (workspaceKey, project, board, column, task, version) =>
            {
                moveCalls++;
                Assert.Equal("TaskerNew", workspaceKey);
                Assert.Equal(projectId, project);
                Assert.Equal(boardId, board);
                Assert.Equal(columnId, column);
                Assert.Equal(taskId, task);
                Assert.Equal("v1", version);
                return moved;
            },
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);
        await connection.RefreshAsync(null, null);
        Assert.Equal(1, taskListCalls);

        var result = await connection.MoveTaskToBoardColumnAsync(
            "TaskerNew",
            projectId,
            boardId,
            columnId,
            taskId,
            "v1");
        await connection.RefreshAsync(null, null);

        Assert.Same(moved, result);
        Assert.Equal(1, moveCalls);
        Assert.Equal(2, taskListCalls);
    }

    [Fact]
    public async Task Task_list_loads_first_page_lazily_and_load_more_merges_next_page()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var statusId = Guid.NewGuid();
        var first = new TaskerTaskSummary(
            Guid.NewGuid(), "First", statusId, Guid.NewGuid(), [], DateTimeOffset.UtcNow);
        var second = new TaskerTaskSummary(
            Guid.NewGuid(), "Second", statusId, Guid.NewGuid(), [], DateTimeOffset.UtcNow);
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 2),
            TaskList = (_, _) => new TaskerTaskListData(
                [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
                [],
                [],
                [first],
                2),
            TaskListPage = (_, _) => new TaskerTaskListPage([second], 2, 1, 100),
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);

        var snapshot = await connection.RefreshAsync(null, null);

        Assert.Equal(1, fake.TaskListCalls);
        var firstPage = snapshot.TaskList!;
        Assert.Single(firstPage.Tasks);
        Assert.Equal(2, firstPage.TotalTasks);
        Assert.True(firstPage.HasMoreTasks);

        var merged = await connection.LoadMoreTasksAsync("TaskerNew", TaskerProjectId);

        Assert.NotNull(merged);
        Assert.Equal([first.Id, second.Id], merged!.Tasks.Select(task => task.Id));
        Assert.Equal(2, merged.TotalTasks);
        Assert.False(merged.HasMoreTasks);
        Assert.Equal(1, fake.TaskListCalls);
        var pageCall = Assert.Single(fake.TaskPageCalls);
        Assert.Equal((TaskerProjectId, 1, 100), (pageCall.ProjectId, pageCall.Offset, pageCall.Limit));

        var again = await connection.LoadMoreTasksAsync("TaskerNew", TaskerProjectId);
        Assert.Same(merged, again);
        Assert.Single(fake.TaskPageCalls);

        var polled = await connection.RefreshAsync(null, null);
        Assert.Same(merged, polled.TaskList);
        Assert.Equal(2, polled.TaskList!.Tasks.Count);
        Assert.Equal(1, fake.TaskListCalls);
    }

    [Fact]
    public async Task Synced_loaded_pages_continue_from_the_patched_list_on_load_more()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var statusId = Guid.NewGuid();
        var all = Enumerable.Range(0, 300)
            .Select(index => new TaskerTaskSummary(
                Guid.NewGuid(), $"Task {index:D3}", statusId, Guid.NewGuid(), [], DateTimeOffset.UtcNow))
            .ToArray();
        var taskList = new TaskerTaskListData(
            [new TaskerStatusSummary(statusId, "Todo", "#2684FF", "")],
            [],
            [],
            all.Take(100).ToArray(),
            300);
        var pageCalls = 0;
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 300),
            TaskList = (_, _) => taskList,
            TaskListPage = (_, _) =>
            {
                pageCalls++;
                var offset = pageCalls == 1 ? 100 : 200;
                return new TaskerTaskListPage(all.Skip(offset).Take(100).ToArray(), 300, offset, 100);
            },
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);
        await connection.RefreshAsync(null, null);
        var afterFirstMore = await connection.LoadMoreTasksAsync("TaskerNew", TaskerProjectId);
        Assert.Equal(200, afterFirstMore!.Tasks.Count);
        Assert.Equal(1, fake.TaskListCalls);

        // A targeted live patch updates the loaded list; the live subscription invalidates the
        // connection cache, so the view model hands the patched pages back to the pager.
        var patchedTasks = afterFirstMore.Tasks.ToArray();
        patchedTasks[0] = patchedTasks[0] with { Title = "Patched live title" };
        var patched = afterFirstMore with { Tasks = patchedTasks };
        connection.SyncLoadedTaskList("TaskerNew", TaskerProjectId, patched);

        var afterSyncMore = await connection.LoadMoreTasksAsync("TaskerNew", TaskerProjectId);
        Assert.NotNull(afterSyncMore);
        Assert.Equal(300, afterSyncMore!.Tasks.Count);
        Assert.Equal("Patched live title", afterSyncMore.Tasks[0].Title);
        Assert.Equal([100, 200], fake.TaskPageCalls.Select(call => call.Offset));
        // Both next pages came from TaskListPage, never from a first-page refetch.
        Assert.Equal(1, fake.TaskListCalls);

        var polled = await connection.RefreshAsync(null, null);
        Assert.Same(afterSyncMore, polled.TaskList);
        Assert.Equal(1, fake.TaskListCalls);
    }

    [Fact]
    public async Task Live_watch_delegates_reconnects_with_backoff_and_invalidates_task_list_cache()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var liveAttempts = 0;
        async IAsyncEnumerable<TaskerLiveEvent> LiveScript([EnumeratorCancellation] CancellationToken _)
        {
            liveAttempts++;
            await Task.Yield();
            yield return TaskerLiveEvent.Connected();
        }

        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            Live = (_, _) => LiveScript(CancellationToken.None),
        };
        await using var connection = new TaskerWorkspaceConnection(
            () => info,
            _ => fake,
            new TaskerLiveReconnectPolicy(TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), 1));
        await connection.RefreshAsync(null, null);
        Assert.Equal(1, fake.TaskListCalls);

        var events = new List<TaskerLiveEvent>();
        await foreach (var liveEvent in connection.WatchAsync("TaskerNew"))
        {
            events.Add(liveEvent);
        }

        Assert.Equal(2, liveAttempts);
        Assert.Equal(
            [TaskerLiveEventKind.Connected, TaskerLiveEventKind.Disconnected, TaskerLiveEventKind.Connected, TaskerLiveEventKind.Disconnected],
            events.Select(item => item.Kind));
        Assert.False(events[0].Reconnected);
        Assert.True(events[2].Reconnected);

        await connection.RefreshAsync(null, null);
        Assert.Equal(2, fake.TaskListCalls);
    }

    [Fact]
    public async Task Live_change_invalidates_cached_task_list_only_for_the_changed_project()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var otherProjectId = Guid.NewGuid();
        var changedProjectId = TaskerProjectId;
        async IAsyncEnumerable<TaskerLiveEvent> LiveScript([EnumeratorCancellation] CancellationToken _)
        {
            await Task.Yield();
            yield return TaskerLiveEvent.Connected();
            yield return TaskerLiveEvent.ForChange(
                new TaskerWorkspaceChange("task", changedProjectId, Guid.NewGuid(), null));
        }

        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            Live = (_, _) => LiveScript(CancellationToken.None),
        };
        await using var connection = new TaskerWorkspaceConnection(
            () => info,
            _ => fake,
            TaskerLiveReconnectPolicy.Never);
        await connection.RefreshAsync(null, null);
        Assert.Equal(1, fake.TaskListCalls);

        var currentEvents = new List<TaskerLiveEvent>();
        await foreach (var liveEvent in connection.WatchAsync("TaskerNew"))
        {
            currentEvents.Add(liveEvent);
        }

        Assert.Equal(
            [TaskerLiveEventKind.Connected, TaskerLiveEventKind.Change, TaskerLiveEventKind.Disconnected],
            currentEvents.Select(item => item.Kind));
        await connection.RefreshAsync(null, null);
        Assert.Equal(2, fake.TaskListCalls);

        changedProjectId = otherProjectId;
        await foreach (var _ in connection.WatchAsync("TaskerNew"))
        {
        }

        await connection.RefreshAsync(null, null);
        Assert.Equal(2, fake.TaskListCalls);
    }

    [Fact]
    public async Task Task_field_changes_delegate_and_invalidate_task_list_cache()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var taskId = Guid.NewGuid();
        var fieldId = Guid.NewGuid();
        var details = new TaskerTaskDetails(
            taskId,
            TaskerProjectId,
            "Task",
            null,
            Guid.NewGuid(),
            Guid.NewGuid(),
            [],
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            "v2",
            [],
            []);
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            UpdateFieldChanges = (_, _, _, _, _) => details,
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);
        await connection.RefreshAsync(null, null);
        Assert.Equal(1, fake.TaskListCalls);

        var result = await connection.UpdateTaskFieldChangesAsync(
            "TaskerNew",
            TaskerProjectId,
            taskId,
            new TaskerTaskFieldChanges(AddFields: [fieldId]),
            "v1");

        Assert.Equal("v2", result.Version);
        var update = Assert.Single(fake.FieldChangesUpdates);
        Assert.Equal((TaskerProjectId, taskId, "v1"), (update.ProjectId, update.TaskId, update.Version));
        Assert.Equal([fieldId], update.Changes.AddFields!);
        await connection.RefreshAsync(null, null);
        Assert.Equal(2, fake.TaskListCalls);
    }

    [Fact]
    public async Task Settings_catalog_mutations_delegate_and_invalidate_task_list_cache()
    {
        var info = new TaskerDaemonInfo(10, 5719, "token");
        var createdId = Guid.NewGuid();
        var input = new TaskerSettingsStatusEdit("Review", "#E0A23B", "Review step", "review");
        var createArgs = default((string Workspace, Guid Project, TaskerSettingsStatusEdit Input));
        var deleteArgs = default((string Workspace, Guid Project, Guid Id, string Version));
        var fake = new FakeDaemonClient
        {
            Status = () => Status(info, new TaskerDaemonWorkspace(@"D:\work\TaskerNew", "open", "TaskerNew")),
            Projects = _ => [new TaskerProjectSummary(TaskerProjectId, "Tasker", "v1")],
            Project = (_, _) => Details(TaskerProjectId, "Tasker", 1),
            TaskList = (_, _) => new TaskerTaskListData([], [], [], []),
            CreateStatus = (workspace, project, value) =>
            {
                createArgs = (workspace, project, value);
                return new TaskerSettingsStatus(createdId, value.Name, value.Color, value.Description, value.Icon, "v2");
            },
            DeleteStatus = (workspace, project, id, version) =>
            {
                deleteArgs = (workspace, project, id, version);
                return true;
            },
        };
        await using var connection = new TaskerWorkspaceConnection(() => info, _ => fake);
        await connection.RefreshAsync(null, null);
        Assert.Equal(1, fake.TaskListCalls);

        var created = await connection.CreateStatusAsync("TaskerNew", TaskerProjectId, input);

        Assert.Equal((createdId, "v2"), (created.Id, created.Version));
        Assert.Equal(("TaskerNew", TaskerProjectId, input), createArgs);
        await connection.DeleteStatusAsync("TaskerNew", TaskerProjectId, createdId, "v2");
        Assert.Equal(("TaskerNew", TaskerProjectId, createdId, "v2"), deleteArgs);
        await connection.RefreshAsync(null, null);
        Assert.Equal(2, fake.TaskListCalls);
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

        public Func<string, Guid, TaskerTaskListData> TaskList { get; init; } = (_, _) =>
            new TaskerTaskListData([], [], [], []);

        public Func<string, Guid, TaskerTaskListQuery, int, TaskerTaskListData> TaskListQuery { get; init; } =
            (_, _, _, _) => new TaskerTaskListData([], [], [], []);

        public Func<string, Guid, TaskerTaskListQuery, int, int, TaskerTaskListPage> TaskListQueryPage { get; init; } =
            (_, _, _, _, _) => new TaskerTaskListPage([], 0, 0, 100);

        public Func<string, Guid, TaskerTaskListQuery, int, int, TaskerTaskTreePage?> TaskTree { get; init; } =
            (_, _, _, _, _) => null;

        public Func<string, Guid, string, int?, TaskerTaskQueryAnalysis?> TaskQueryAnalysis { get; init; } =
            (_, _, _, _) => null;

        public Func<string, Guid, Guid, TaskerTaskDetails?> TaskDetails { get; init; } = (_, _, _) => null;

        public Func<string, Guid, Guid, TaskerBoardData?> Board { get; init; } = (_, _, _) => null;

        public Func<string, Guid, Guid, int, string?, TaskerBoardData?> BoardPage { get; init; } =
            (_, _, _, _, _) => null;

        public Func<string, Guid, Guid, TaskerBoardData?> BoardInfo { get; init; } = (_, _, _) => null;

        public Func<string, Guid, Guid, Guid, string?, int, int, TaskerBoardColumnPage> ColumnTasks { get; init; } =
            (_, _, _, _, _, _, _) => new TaskerBoardColumnPage([], 0, 0, 100);

        public Func<string, Guid, IReadOnlyList<Guid>, int> TaskCount { get; init; } = (_, _, _) => 0;

        public Func<string, Guid, IReadOnlyList<Guid>, int, int, TaskerBoardColumnPage> TasksByTypes { get; init; } =
            (_, _, _, _, _) => new TaskerBoardColumnPage([], 0, 0, 100);

        public Func<string, Guid, TaskerBoardDraft, TaskerBoardSummary> CreateBoard { get; init; } =
            (_, _, _) => throw new TaskerApiException("No create board handler");

        public Func<string, Guid, Guid, TaskerBoardDraft, string, TaskerBoardSummary> UpdateBoard { get; init; } =
            (_, _, _, _, _) => throw new TaskerApiException("No update board handler");

        public Func<string, Guid, Guid, string, bool> DeleteBoard { get; init; } =
            (_, _, _, _) => throw new TaskerApiException("No delete board handler");

        public Func<string, Guid, Guid, Guid, Guid, string?, TaskerBoardMoveResult> MoveTask { get; init; } =
            (_, _, _, _, _, _) => throw new TaskerApiException("No board move handler");

        public Func<string, Guid, TaskerCreateTaskRequest, TaskerTaskDetails> CreateTask { get; init; } =
            (_, _, _) => throw new TaskerApiException("No create task handler");

        public Func<string, Guid, Guid, Guid, string, TaskerTaskDetails> UpdateStatus { get; init; } =
            (_, _, _, _, _) => throw new TaskerApiException("No update handler");

        public Func<string, Guid, Guid, string, string, string, TaskerTaskDetails> UpdateContent { get; init; } =
            (_, _, _, _, _, _) => throw new TaskerApiException("No content update handler");

        public Func<string, Guid, string, TaskerTaskSummary?> ResolveReference { get; init; } = (_, _, _) => null;

        public Func<string, Guid, Guid, IReadOnlyList<TaskerTaskComment>?> Comments { get; init; } =
            (_, _, _) => [];

        public Func<string, Guid, Guid, string, Guid?, TaskerTaskComment> AddComment { get; init; } =
            (_, _, _, _, _) => throw new TaskerApiException("No add comment handler");

        public Func<string, Guid, Guid, Guid, string, string, TaskerTaskComment> UpdateComment { get; init; } =
            (_, _, _, _, _, _) => throw new TaskerApiException("No update comment handler");

        public Func<string, Guid, Guid, Guid, string, bool> DeleteComment { get; init; } =
            (_, _, _, _, _) => throw new TaskerApiException("No delete comment handler");

        public Func<string, Guid, TaskerTaskVocabulary?> Vocabulary { get; init; } = (_, _) => null;

        public Func<string, Guid, TaskerProjectSettings?> ProjectSettings { get; init; } = (_, _) => null;

        public Func<string, TaskerAdminData?> AdminData { get; init; } = _ => null;

        public Func<string, TaskerAdminUser?> Me { get; init; } = _ => null;

        public Func<string, Guid, IReadOnlyList<TaskerAdminUser>> ProjectMembers { get; init; } = (_, _) => [];

        public Func<string, IReadOnlyList<TaskerAdminUser>> MemberCandidates { get; init; } = _ => [];

        public Func<string, Guid, Guid, TaskerUserRights?, TaskerAdminUser> AddMember { get; init; } =
            (_, _, _, _) => throw new TaskerApiException("No member add handler");

        public Func<string, Guid, Guid, TaskerUserRights, TaskerAdminUser> UpdateMember { get; init; } =
            (_, _, _, _) => throw new TaskerApiException("No member update handler");

        public Func<string, Guid, Guid, bool> RemoveMember { get; init; } =
            (_, _, _) => throw new TaskerApiException("No member remove handler");

        public Func<string, string, TaskerAdminUser> CreateAgent { get; init; } =
            (_, _) => throw new TaskerApiException("No create agent handler");

        public Func<string, Guid, string?, TaskerUserRights?, string, TaskerAdminUser> UpdateAgent { get; init; } =
            (_, _, _, _, _) => throw new TaskerApiException("No update agent handler");

        public Func<string, Guid, string, bool> DeleteAgent { get; init; } =
            (_, _, _) => throw new TaskerApiException("No delete agent handler");

        public Func<string, Guid, string, DateTimeOffset?, TaskerIssuedAgentToken> CreateAgentToken { get; init; } =
            (_, _, _, _) => throw new TaskerApiException("No create token handler");

        public Func<string, Guid, Guid, bool> RevokeAgentToken { get; init; } =
            (_, _, _) => throw new TaskerApiException("No revoke token handler");

        public Func<string, Guid, string?, string?, string, TaskerAdminUser> UpdateUser { get; init; } =
            (_, _, _, _, _) => throw new TaskerApiException("No update user handler");

        public Func<string, Guid, string?, string, bool> ChangeUserPassword { get; init; } =
            (_, _, _, _) => throw new TaskerApiException("No change password handler");

        public List<(string WorkspaceKey, Guid Id, string? First, string? Second, string? Third)> AdminMutationCalls
            { get; } = [];

        public Func<string, Guid, Guid, IReadOnlyList<TaskerTaskFieldChange>, string, TaskerTaskDetails> UpdateFields { get; init; } =
            (_, _, _, _, _) => throw new TaskerApiException("No field update handler");

        public Func<string, Guid, Guid, TaskerTaskFieldChanges, string, TaskerTaskDetails> UpdateFieldChanges { get; init; } =
            (_, _, _, _, _) => throw new TaskerApiException("No field changes handler");

        public Func<string, Guid, Guid, Guid, Guid?, string, TaskerTaskDetails> UpdateType { get; init; } =
            (_, _, _, _, _, _) => throw new TaskerApiException("No type update handler");

        public Func<string, Guid, Guid, string, bool> DeleteTask { get; init; } =
            (_, _, _, _) => throw new TaskerApiException("No delete task handler");

        public Func<string, Guid, TaskerTaskListPage> TaskListPage { get; init; } =
            (_, _) => new TaskerTaskListPage([], 0, 0, 100);

        public Func<string, CancellationToken, IAsyncEnumerable<TaskerLiveEvent>> Live { get; init; } =
            (_, _) => NoLiveEvents();

        public List<(string WorkspaceKey, Guid ProjectId, Guid TaskId, string Body, Guid? ParentId)> CommentAdds { get; } = [];

        public List<(Guid ProjectId, Guid TaskId, Guid CommentId, string Body, string Version)> CommentUpdates { get; } = [];

        public List<(Guid ProjectId, Guid TaskId, Guid CommentId, string Version)> CommentDeletes { get; } = [];

        public List<(Guid ProjectId, Guid TaskId, IReadOnlyList<TaskerTaskFieldChange> Changes, string Version)> FieldUpdates { get; } = [];

        public List<(Guid ProjectId, Guid TaskId, TaskerTaskFieldChanges Changes, string Version)> FieldChangesUpdates { get; } = [];

        public List<(Guid ProjectId, Guid TaskId, Guid TypeId, Guid? StatusId, string Version)> TypeUpdates { get; } = [];

        public List<(Guid ProjectId, Guid TaskId, string Version)> TaskDeletes { get; } = [];

        public int CreateTaskCalls { get; private set; }

        public int ProjectsCalls { get; private set; }

        public int TaskListCalls { get; private set; }

        public List<(string WorkspaceKey, Guid ProjectId, int Offset, int Limit)> TaskPageCalls { get; } = [];

        public int TaskDetailsCalls { get; private set; }

        public int UpdateStatusCalls { get; private set; }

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

        public Task<TaskerTaskListData> GetTaskListAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            TaskListCalls++;
            return Task.FromResult(TaskList(workspaceKey, projectId));
        }

        public Task<TaskerTaskListData> GetTaskListFirstPageAsync(
            string workspaceKey,
            Guid projectId,
            int limit,
            CancellationToken cancellationToken = default)
        {
            TaskListCalls++;
            return Task.FromResult(TaskList(workspaceKey, projectId));
        }

        public Task<TaskerTaskListPage> GetTaskListPageAsync(
            string workspaceKey,
            Guid projectId,
            int offset,
            int limit,
            CancellationToken cancellationToken = default)
        {
            TaskPageCalls.Add((workspaceKey, projectId, offset, limit));
            return Task.FromResult(TaskListPage(workspaceKey, projectId));
        }

        public Task<TaskerTaskListData> QueryTaskListFirstPageAsync(
            string workspaceKey,
            Guid projectId,
            TaskerTaskListQuery query,
            int limit,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(TaskListQuery(workspaceKey, projectId, query, limit));

        public Task<TaskerTaskListPage> QueryTaskListPageAsync(
            string workspaceKey,
            Guid projectId,
            TaskerTaskListQuery query,
            int offset,
            int limit,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(TaskListQueryPage(workspaceKey, projectId, query, offset, limit));

        public Task<TaskerTaskTreePage?> GetTaskTreeAsync(
            string workspaceKey,
            Guid projectId,
            TaskerTaskListQuery query,
            int offset,
            int limit,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(TaskTree(workspaceKey, projectId, query, offset, limit));

        public Task<TaskerTaskQueryAnalysis?> AnalyzeTaskQueryAsync(
            string workspaceKey,
            Guid projectId,
            string text,
            int? cursor = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(TaskQueryAnalysis(workspaceKey, projectId, text, cursor));

        public IAsyncEnumerable<TaskerLiveEvent> WatchWorkspaceChangesAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            return Live(workspaceKey, cancellationToken);
        }

        private static async IAsyncEnumerable<TaskerLiveEvent> NoLiveEvents()
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task<TaskerTaskDetails?> GetTaskAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            CancellationToken cancellationToken = default)
        {
            TaskDetailsCalls++;
            return Task.FromResult(TaskDetails(workspaceKey, projectId, taskId));
        }

        public Task<TaskerBoardData?> GetBoardAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Board(workspaceKey, projectId, boardId));
        }

        public Task<TaskerBoardData?> GetBoardPageAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            int columnLimit,
            string? query,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(BoardPage(workspaceKey, projectId, boardId, columnLimit, query));
        }

        public Task<TaskerBoardData?> GetBoardInfoAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(BoardInfo(workspaceKey, projectId, boardId));
        }

        public Task<TaskerBoardColumnPage> GetBoardColumnTasksAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            Guid columnId,
            string? query,
            int offset,
            int limit,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ColumnTasks(workspaceKey, projectId, boardId, columnId, query, offset, limit));
        }

        public Task<int> GetProjectTaskCountAsync(
            string workspaceKey,
            Guid projectId,
            IReadOnlyList<Guid> typeIds,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(TaskCount(workspaceKey, projectId, typeIds));
        }

        public Task<TaskerBoardColumnPage> GetProjectTasksByTypesAsync(
            string workspaceKey,
            Guid projectId,
            IReadOnlyList<Guid> typeIds,
            int offset,
            int limit,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(TasksByTypes(workspaceKey, projectId, typeIds, offset, limit));
        }

        public Task<TaskerBoardSummary> CreateBoardAsync(
            string workspaceKey,
            Guid projectId,
            TaskerBoardDraft draft,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(CreateBoard(workspaceKey, projectId, draft));
        }

        public Task<TaskerBoardSummary> UpdateBoardAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            TaskerBoardDraft draft,
            string version,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(UpdateBoard(workspaceKey, projectId, boardId, draft, version));
        }

        public Task DeleteBoardAsync(
            string workspaceKey,
            Guid projectId,
            Guid boardId,
            string version,
            CancellationToken cancellationToken = default)
        {
            DeleteBoard(workspaceKey, projectId, boardId, version);
            return Task.CompletedTask;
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
            return Task.FromResult(MoveTask(workspaceKey, projectId, boardId, columnId, taskId, version));
        }

        public Task<TaskerTaskDetails> CreateTaskAsync(
            string workspaceKey,
            Guid projectId,
            TaskerCreateTaskRequest request,
            CancellationToken cancellationToken = default)
        {
            CreateTaskCalls++;
            return Task.FromResult(CreateTask(workspaceKey, projectId, request));
        }

        public Task<TaskerTaskDetails> UpdateTaskStatusAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid statusId,
            string version,
            CancellationToken cancellationToken = default)
        {
            UpdateStatusCalls++;
            return Task.FromResult(UpdateStatus(workspaceKey, projectId, taskId, statusId, version));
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
            return Task.FromResult(UpdateContent(workspaceKey, projectId, taskId, title, description, version));
        }

        public Task<TaskerTaskSummary?> ResolveTaskReferenceAsync(
            string workspaceKey,
            Guid projectId,
            string reference,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ResolveReference(workspaceKey, projectId, reference));
        }

        public Task<IReadOnlyList<TaskerTaskComment>?> GetTaskCommentsAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Comments(workspaceKey, projectId, taskId));
        }

        public Task<TaskerTaskComment> AddTaskCommentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            string body,
            Guid? parentId = null,
            CancellationToken cancellationToken = default)
        {
            CommentAdds.Add((workspaceKey, projectId, taskId, body, parentId));
            return Task.FromResult(AddComment(workspaceKey, projectId, taskId, body, parentId));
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
            CommentUpdates.Add((projectId, taskId, commentId, body, version));
            return Task.FromResult(UpdateComment(workspaceKey, projectId, taskId, commentId, body, version));
        }

        public Task DeleteTaskCommentAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            Guid commentId,
            string version,
            CancellationToken cancellationToken = default)
        {
            CommentDeletes.Add((projectId, taskId, commentId, version));
            DeleteComment(workspaceKey, projectId, taskId, commentId, version);
            return Task.CompletedTask;
        }

        public Task<TaskerTaskVocabulary?> GetTaskVocabularyAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Vocabulary(workspaceKey, projectId));
        }

        public Task<TaskerProjectSettings?> GetProjectSettingsAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ProjectSettings(workspaceKey, projectId));
        }

        public Task<TaskerAdminData?> GetAdminDataAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(AdminData(workspaceKey));
        }

        public Task<TaskerAdminUser?> GetMeAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Me(workspaceKey));
        }

        public Task<IReadOnlyList<TaskerAdminUser>> GetProjectMembersAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ProjectMembers(workspaceKey, projectId));
        }

        public Task<IReadOnlyList<TaskerAdminUser>> GetProjectMemberCandidatesAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(MemberCandidates(workspaceKey));
        }

        public Task<TaskerAdminUser> AddProjectMemberAsync(
            string workspaceKey,
            Guid projectId,
            Guid userId,
            TaskerUserRights? rights,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(AddMember(workspaceKey, projectId, userId, rights));
        }

        public Task<TaskerAdminUser> UpdateProjectMemberAsync(
            string workspaceKey,
            Guid projectId,
            Guid userId,
            TaskerUserRights rights,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(UpdateMember(workspaceKey, projectId, userId, rights));
        }

        public Task RemoveProjectMemberAsync(
            string workspaceKey,
            Guid projectId,
            Guid userId,
            CancellationToken cancellationToken = default)
        {
            RemoveMember(workspaceKey, projectId, userId);
            return Task.CompletedTask;
        }

        public Task<TaskerAdminUser> CreateAgentAsync(
            string workspaceKey,
            string username,
            CancellationToken cancellationToken = default)
        {
            AdminMutationCalls.Add((workspaceKey, Guid.Empty, username, null, null));
            return Task.FromResult(CreateAgent(workspaceKey, username));
        }

        public Task<TaskerAdminUser> UpdateAgentAsync(
            string workspaceKey,
            Guid agentId,
            string? username,
            TaskerUserRights? rights,
            string version,
            CancellationToken cancellationToken = default)
        {
            AdminMutationCalls.Add((workspaceKey, agentId, username, version, rights?.Count.ToString()));
            return Task.FromResult(UpdateAgent(workspaceKey, agentId, username, rights, version));
        }

        public Task DeleteAgentAsync(
            string workspaceKey,
            Guid agentId,
            string version,
            CancellationToken cancellationToken = default)
        {
            AdminMutationCalls.Add((workspaceKey, agentId, version, null, null));
            DeleteAgent(workspaceKey, agentId, version);
            return Task.CompletedTask;
        }

        public Task<TaskerIssuedAgentToken> CreateAgentTokenAsync(
            string workspaceKey,
            Guid agentId,
            string name,
            DateTimeOffset? expiresAt,
            CancellationToken cancellationToken = default)
        {
            AdminMutationCalls.Add((workspaceKey, agentId, name, null, null));
            return Task.FromResult(CreateAgentToken(workspaceKey, agentId, name, expiresAt));
        }

        public Task RevokeAgentTokenAsync(
            string workspaceKey,
            Guid agentId,
            Guid tokenId,
            CancellationToken cancellationToken = default)
        {
            AdminMutationCalls.Add((workspaceKey, agentId, tokenId.ToString(), null, null));
            RevokeAgentToken(workspaceKey, agentId, tokenId);
            return Task.CompletedTask;
        }

        public Task<TaskerAdminUser> UpdateUserAsync(
            string workspaceKey,
            Guid userId,
            string? username,
            string? email,
            string version,
            CancellationToken cancellationToken = default)
        {
            AdminMutationCalls.Add((workspaceKey, userId, username, email, version));
            return Task.FromResult(UpdateUser(workspaceKey, userId, username, email, version));
        }

        public Task ChangeUserPasswordAsync(
            string workspaceKey,
            Guid userId,
            string? currentPassword,
            string newPassword,
            CancellationToken cancellationToken = default)
        {
            AdminMutationCalls.Add((workspaceKey, userId, currentPassword, newPassword, null));
            ChangeUserPassword(workspaceKey, userId, currentPassword, newPassword);
            return Task.CompletedTask;
        }

        public Task<TaskerTaskDetails> UpdateTaskFieldsAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            IReadOnlyList<TaskerTaskFieldChange> changes,
            string version,
            CancellationToken cancellationToken = default)
        {
            FieldUpdates.Add((projectId, taskId, changes, version));
            return Task.FromResult(UpdateFields(workspaceKey, projectId, taskId, changes, version));
        }

        public Task<TaskerTaskDetails> UpdateTaskFieldChangesAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            TaskerTaskFieldChanges changes,
            string version,
            CancellationToken cancellationToken = default)
        {
            FieldChangesUpdates.Add((projectId, taskId, changes, version));
            return Task.FromResult(UpdateFieldChanges(workspaceKey, projectId, taskId, changes, version));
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
            TypeUpdates.Add((projectId, taskId, typeId, statusId, version));
            return Task.FromResult(UpdateType(workspaceKey, projectId, taskId, typeId, statusId, version));
        }

        public Task DeleteTaskAsync(
            string workspaceKey,
            Guid projectId,
            Guid taskId,
            string version,
            CancellationToken cancellationToken = default)
        {
            TaskDeletes.Add((projectId, taskId, version));
            DeleteTask(workspaceKey, projectId, taskId, version);
            return Task.CompletedTask;
        }

        public Func<string, Guid, TaskerSettingsStatusEdit, TaskerSettingsStatus> CreateStatus { get; init; } =
            (_, _, _) => throw new TaskerApiException("No settings create status handler");

        public Func<string, Guid, Guid, string, bool> DeleteStatus { get; init; } =
            (_, _, _, _) => throw new TaskerApiException("No settings delete status handler");

        public Task<TaskerSettingsStatus> CreateStatusAsync(
            string workspaceKey, Guid projectId, TaskerSettingsStatusEdit input, CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateStatus(workspaceKey, projectId, input));

        public Task<TaskerSettingsStatus> UpdateStatusAsync(
            string workspaceKey, Guid projectId, Guid id, TaskerSettingsStatusEdit input, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings update status handler");

        public Task DeleteStatusAsync(
            string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default)
        {
            DeleteStatus(workspaceKey, projectId, id, version);
            return Task.CompletedTask;
        }

        public Task<TaskerSettingsStatusSet> CreateStatusSetAsync(
            string workspaceKey, Guid projectId, TaskerSettingsStatusSetEdit input, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings status set handler");

        public Task<TaskerSettingsStatusSet> UpdateStatusSetAsync(
            string workspaceKey, Guid projectId, Guid id, TaskerSettingsStatusSetEdit input, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings status set handler");

        public Task DeleteStatusSetAsync(
            string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings status set handler");

        public Task<TaskerSettingsTaskType> CreateTaskTypeAsync(
            string workspaceKey, Guid projectId, TaskerSettingsTaskTypeEdit input, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings task type handler");

        public Task<TaskerSettingsTaskType> UpdateTaskTypeAsync(
            string workspaceKey, Guid projectId, Guid id, TaskerSettingsTaskTypeEdit input, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings task type handler");

        public Task DeleteTaskTypeAsync(
            string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings task type handler");

        public Task<TaskerSettingsSeries> CreateSeriesAsync(
            string workspaceKey, Guid projectId, TaskerSettingsSeriesEdit input, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings series handler");

        public Task<TaskerSettingsSeries> UpdateSeriesAsync(
            string workspaceKey, Guid projectId, Guid id, TaskerSettingsSeriesEdit input, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings series handler");

        public Task DeleteSeriesAsync(
            string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings series handler");

        public Task<TaskerSettingsField> CreateFieldAsync(
            string workspaceKey, Guid projectId, TaskerSettingsFieldEdit input, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings field handler");

        public Task<TaskerSettingsField> UpdateFieldAsync(
            string workspaceKey, Guid projectId, Guid id, TaskerSettingsFieldEdit input, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings field handler");

        public Task DeleteFieldAsync(
            string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings field handler");

        public Task<TaskerSettingsEnum> CreateEnumAsync(
            string workspaceKey, Guid projectId, TaskerSettingsEnumEdit input, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings enum handler");

        public Task<TaskerSettingsEnum> UpdateEnumAsync(
            string workspaceKey, Guid projectId, Guid id, TaskerSettingsEnumEdit input, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings enum handler");

        public Task DeleteEnumAsync(
            string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings enum handler");

        public Task<TaskerSettingsLinkType> CreateLinkTypeAsync(
            string workspaceKey, Guid projectId, TaskerSettingsLinkTypeEdit input, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings link type handler");

        public Task<TaskerSettingsLinkType> UpdateLinkTypeAsync(
            string workspaceKey, Guid projectId, Guid id, TaskerSettingsLinkTypeEdit input, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings link type handler");

        public Task DeleteLinkTypeAsync(
            string workspaceKey, Guid projectId, Guid id, string version, CancellationToken cancellationToken = default) =>
            throw new TaskerApiException("No settings link type handler");

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
