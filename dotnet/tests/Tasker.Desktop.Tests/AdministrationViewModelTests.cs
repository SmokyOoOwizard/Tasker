using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Tests;

public sealed class AdministrationViewModelTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-desktop-admin-vm-" + Guid.NewGuid().ToString("N"));

    private DesktopSettingsStore NewStore() => new(Path.Combine(_directory, "desktop.json"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Project_settings_load_and_build_all_catalog_sections()
    {
        var data = new AdministrationFixture();
        var source = new AdministrationTestSource
        {
            Snapshot = data.Snapshot(),
            ProjectSettingsHandler = (_, _, _) => Task.FromResult<TaskerProjectSettings?>(data.Settings()),
        };
        var vm = CreateViewModel(source, AppSection.Settings);

        await vm.RefreshNowAsync();

        var call = Assert.Single(source.SettingsCalls);
        Assert.Equal("TaskerNew", call.WorkspaceKey);
        Assert.Equal(data.ProjectId, call.ProjectId);
        Assert.True(vm.IsSettingsScreenVisible);
        Assert.True(vm.IsSettingsReady);
        Assert.False(vm.IsSettingsLoading);
        Assert.False(vm.IsSettingsError);
        Assert.False(vm.IsSettingsEmpty);
        Assert.True(vm.IsSettingsContentVisible);
        Assert.True(vm.CanRefreshSettings);
        Assert.Equal("Tasker", vm.SettingsProjectName);
        Assert.Equal("Settings", vm.SettingsScreenTitle);
        Assert.Equal("Refresh", vm.RefreshLabel);
        Assert.Equal("Catalog is read-only; project members can be managed below.", vm.SettingsReadOnlyHint);
        Assert.Equal("Loading settings…", vm.SettingsLoadingText);
        Assert.Equal("There is nothing to show in the project settings yet.", vm.SettingsEmptyText);

        Assert.Equal(
            ["Statuses", "Status sets", "Task types", "Series", "Fields", "Enums", "Link types"],
            vm.SettingsSections.Select(section => section.Title));
        Assert.Equal(
            ["2", "1", "1", "1", "1", "1", "1"],
            vm.SettingsSections.Select(section => section.CountText));
        var statuses = vm.SettingsSections[0].Rows;
        Assert.Equal(["Todo", "Done"], statuses.Select(row => row.Title));
        Assert.Equal("First status", statuses[0].Subtitle);
        Assert.Equal("#2684FF", statuses[0].Meta);
        Assert.Equal("#2684FF", statuses[0].ColorHex);
        Assert.Equal("dashed", statuses[0].Glyph!.NamedIcon);
        Assert.Equal("done", statuses[1].Glyph!.NamedIcon);

        var statusSet = Assert.Single(vm.SettingsSections[1].Rows);
        Assert.Equal("Default", statusSet.Title);
        Assert.Equal("Todo → Done", statusSet.Subtitle);

        var type = Assert.Single(vm.SettingsSections[2].Rows);
        Assert.Equal("Task", type.Title);
        Assert.Equal("set “Default” · Priority *", type.Subtitle);
        Assert.Equal("Task type description", type.Meta);

        var series = Assert.Single(vm.SettingsSections[3].Rows);
        Assert.Equal("TSK", series.Title);
        Assert.Equal("Tasks", series.Subtitle);

        var field = Assert.Single(vm.SettingsSections[4].Rows);
        Assert.Equal("Priority", field.Title);
        Assert.Equal("List · enum “Priority”", field.Subtitle);

        var enumeration = Assert.Single(vm.SettingsSections[5].Rows);
        Assert.Equal("Priority", enumeration.Title);
        Assert.Equal("High, Low", enumeration.Subtitle);
        Assert.Equal("Fields: Priority", enumeration.Meta);

        var linkType = Assert.Single(vm.SettingsSections[6].Rows);
        Assert.Equal("Blocks", linkType.Title);
        Assert.Equal("blocks → is blocked by", linkType.Subtitle);
    }

    [Fact]
    public async Task Settings_load_error_can_be_retried_and_refresh_reloads()
    {
        var data = new AdministrationFixture();
        var attempts = 0;
        var source = new AdministrationTestSource
        {
            Snapshot = data.Snapshot(),
            ProjectSettingsHandler = (_, _, _) =>
            {
                attempts++;
                if (attempts == 1)
                {
                    return Task.FromException<TaskerProjectSettings?>(new TaskerApiException("offline"));
                }

                return Task.FromResult<TaskerProjectSettings?>(
                    data.Settings(projectName: attempts == 2 ? "Tasker" : "Renamed"));
            },
        };
        var vm = CreateViewModel(source, AppSection.Settings);

        var exception = await Record.ExceptionAsync(() => vm.RefreshNowAsync());

        Assert.Null(exception);
        Assert.True(vm.IsSettingsError);
        Assert.False(vm.IsSettingsReady);
        Assert.False(vm.IsSettingsLoading);
        Assert.False(vm.IsSettingsContentVisible);
        Assert.False(vm.IsSettingsEmpty);
        Assert.True(vm.CanRefreshSettings);
        Assert.Empty(vm.SettingsSections);
        Assert.Equal("Could not load the settings: offline", vm.SettingsErrorText);

        await vm.RefreshSettingsCommand.ExecuteAsync(null);

        Assert.False(vm.IsSettingsError);
        Assert.True(vm.IsSettingsReady);
        Assert.Equal(string.Empty, vm.SettingsErrorText);
        Assert.Equal("Tasker", vm.SettingsProjectName);
        Assert.Equal(7, vm.SettingsSections.Count);
        Assert.Equal(2, attempts);

        await vm.RefreshSettingsCommand.ExecuteAsync(null);

        Assert.Equal(3, attempts);
        Assert.Equal("Renamed", vm.SettingsProjectName);
        Assert.Equal(7, vm.SettingsSections.Count);
    }

    [Fact]
    public async Task Empty_and_missing_project_settings_show_their_states()
    {
        var data = new AdministrationFixture();
        var source = new AdministrationTestSource
        {
            Snapshot = data.Snapshot(),
            ProjectSettingsHandler = (_, _, _) => Task.FromResult<TaskerProjectSettings?>(data.Settings(empty: true)),
        };
        var vm = CreateViewModel(source, AppSection.Settings);

        await vm.RefreshNowAsync();

        Assert.True(vm.IsSettingsReady);
        Assert.True(vm.IsSettingsEmpty);
        Assert.False(vm.IsSettingsContentVisible);
        Assert.Equal(7, vm.SettingsSections.Count);
        Assert.All(vm.SettingsSections, section => Assert.False(section.HasRows));
        Assert.False(vm.IsSettingsError);

        source.ProjectSettingsHandler = (_, _, _) => Task.FromResult<TaskerProjectSettings?>(null);
        await vm.RefreshSettingsCommand.ExecuteAsync(null);

        Assert.True(vm.IsSettingsError);
        Assert.False(vm.IsSettingsReady);
        Assert.False(vm.IsSettingsEmpty);
        Assert.Equal("Could not load the settings: The project was not found", vm.SettingsErrorText);
        Assert.Empty(vm.SettingsSections);
    }

    [Fact]
    public async Task Selecting_settings_section_loads_on_demand_and_reloads_on_reenter()
    {
        var data = new AdministrationFixture();
        var source = new AdministrationTestSource
        {
            Snapshot = data.Snapshot(),
            ProjectSettingsHandler = (_, _, _) => Task.FromResult<TaskerProjectSettings?>(data.Settings()),
        };
        var vm = CreateViewModel(source, AppSection.Tasks);
        await vm.RefreshNowAsync();
        Assert.Empty(source.SettingsCalls);
        Assert.False(vm.IsSettingsScreenVisible);

        vm.SelectSectionCommand.Execute(AppSection.Settings);
        await WaitUntilAsync(() => vm.IsSettingsReady);

        Assert.Equal(AppSection.Settings, vm.SelectedSection);
        Assert.True(vm.IsSettingsScreenVisible);
        Assert.Single(source.SettingsCalls);
        Assert.Equal("Tasker", vm.SettingsProjectName);

        vm.SelectSectionCommand.Execute(AppSection.Tasks);
        Assert.False(vm.IsSettingsScreenVisible);
        vm.SelectSectionCommand.Execute(AppSection.Settings);
        await WaitUntilAsync(() => vm.IsSettingsReady && source.SettingsCalls.Count == 2);

        Assert.Equal(2, source.SettingsCalls.Count);
    }

    [Fact]
    public async Task Admin_section_loads_and_builds_profile_users_agents_and_tokens()
    {
        var data = new AdministrationFixture();
        var source = new AdministrationTestSource
        {
            Snapshot = data.Snapshot(),
            ProjectSettingsHandler = (_, _, _) => Task.FromResult<TaskerProjectSettings?>(data.Settings()),
            AdminDataHandler = (_, _) => Task.FromResult<TaskerAdminData?>(data.Admin()),
        };
        var vm = CreateViewModel(source, AppSection.Tasks);
        await vm.RefreshNowAsync();
        Assert.Empty(source.AdminCalls);
        Assert.Empty(source.SettingsCalls);

        vm.SelectSectionCommand.Execute(AppSection.Admin);
        await WaitUntilAsync(() => vm.IsAdminReady);

        Assert.Equal("TaskerNew", Assert.Single(source.AdminCalls));
        Assert.True(vm.IsAdminScreenVisible);
        Assert.True(vm.IsAdminReady);
        Assert.False(vm.IsAdminLoading);
        Assert.False(vm.IsAdminError);
        Assert.True(vm.CanRefreshAdmin);
        Assert.Equal("Admin panel", vm.AdminScreenTitle);
        Assert.Equal("Loading the admin panel…", vm.AdminLoadingText);
        Assert.Equal("Read-only view of users, agents and tokens.", vm.AdminReadOnlyHint);
        Assert.Equal(
            ["Profile", "Users", "Agents", "Tokens"],
            vm.AdminSections.Select(section => section.Title));
        Assert.Equal(["1", "2", "2", "4"], vm.AdminSections.Select(section => section.CountText));

        var profile = Assert.Single(vm.AdminSections[0].Rows);
        Assert.Equal("Admin", profile.Title);
        Assert.Equal("User · Administrator · admin@example.test", profile.Subtitle);
        Assert.Contains("2026", profile.Meta);

        var users = vm.AdminSections[1].Rows;
        Assert.Equal(["Alice", "Bob"], users.Select(user => user.Title));
        Assert.Equal("User · alice@example.test", users[0].Subtitle);
        Assert.Equal("User · Administrator", users[1].Subtitle);
        Assert.Contains("2026", users[0].Meta);

        var agents = vm.AdminSections[2].Rows;
        Assert.Equal(["Coder", "Reviewer"], agents.Select(agent => agent.Title));
        Assert.Equal("rights: 2 of 4", agents[0].Subtitle);
        Assert.Equal("read only", agents[1].Subtitle);
        var tokens = vm.AdminSections[3].Rows;
        Assert.Equal(
            ["Coder · Claude", "Coder · Old token", "Reviewer · Review", "Reviewer · Expired"],
            tokens.Select(token => token.Title));
        Assert.Equal("tsk_abc · Active", tokens[0].Subtitle);
        Assert.Equal("tsk_old · Revoked", tokens[1].Subtitle);
        Assert.Equal("tsk_rev · Active", tokens[2].Subtitle);
        Assert.Equal("tsk_exp · Expired", tokens[3].Subtitle);
        Assert.Contains("2026", tokens[0].Meta);
    }

    [Fact]
    public async Task Admin_load_error_can_be_retried_and_workspace_change_reloads()
    {
        var data = new AdministrationFixture();
        var attempts = 0;
        var source = new AdministrationTestSource
        {
            Snapshot = data.Snapshot(),
            AdminDataHandler = (_, _) =>
            {
                attempts++;
                return attempts == 1
                    ? Task.FromException<TaskerAdminData?>(new TaskerApiException("offline"))
                    : Task.FromResult<TaskerAdminData?>(data.Admin());
            },
        };
        var vm = CreateViewModel(source, AppSection.Admin);

        await vm.RefreshNowAsync();

        Assert.True(vm.IsAdminError);
        Assert.False(vm.IsAdminReady);
        Assert.False(vm.IsAdminLoading);
        Assert.True(vm.CanRefreshAdmin);
        Assert.Empty(vm.AdminSections);
        Assert.Equal("Could not load the admin panel: offline", vm.AdminErrorText);

        await vm.RefreshAdminCommand.ExecuteAsync(null);

        Assert.False(vm.IsAdminError);
        Assert.True(vm.IsAdminReady);
        Assert.Equal(string.Empty, vm.AdminErrorText);
        Assert.Equal(4, vm.AdminSections.Count);
        Assert.Equal(2, attempts);

        source.Snapshot = data.Snapshot(workspaceKey: "OtherWorkspace");
        await vm.RefreshNowAsync();

        Assert.True(vm.IsAdminReady);
        Assert.Equal(["TaskerNew", "TaskerNew", "OtherWorkspace"], source.AdminCalls);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task Local_admin_panel_hides_profile_and_marks_server_only_tokens()
    {
        var data = new AdministrationFixture();
        var full = data.Admin();
        var local = new TaskerAdminData(
            null,
            full.Users,
            full.Agents
                .Select(agent => agent with { Tokens = [] })
                .ToArray(),
            TokensAvailable: false);
        var source = new AdministrationTestSource
        {
            Snapshot = data.Snapshot(),
            AdminDataHandler = (_, _) => Task.FromResult<TaskerAdminData?>(local),
        };
        var vm = CreateViewModel(source, AppSection.Admin);

        await vm.RefreshNowAsync();

        Assert.True(vm.IsAdminReady);
        Assert.Equal(["Users", "Agents", "Tokens"], vm.AdminSections.Select(section => section.Title));
        Assert.Equal(["2", "2", "0"], vm.AdminSections.Select(section => section.CountText));
        var tokens = vm.AdminSections[2];
        Assert.False(tokens.HasRows);
        Assert.Equal("Tokens are available only on the server.", tokens.EmptyText);
        Assert.Equal("read only", vm.AdminSections[1].Rows[1].Subtitle);
    }

    [Fact]
    public async Task Project_change_cancels_stale_settings_request_and_loads_new_project()
    {
        var data = new AdministrationFixture();
        var source = new AdministrationTestSource { Snapshot = data.Snapshot() };
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<TaskerProjectSettings?>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.ProjectSettingsHandler = async (_, projectId, token) =>
        {
            if (projectId == data.ProjectId)
            {
                firstStarted.TrySetResult();
                try
                {
                    return await gate.Task.WaitAsync(token);
                }
                catch (OperationCanceledException)
                {
                    firstCancelled.TrySetResult();
                    throw;
                }
            }

            return data.Settings(projectId: data.Project2Id, projectName: "Second project");
        };
        var vm = CreateViewModel(source, AppSection.Settings);

        var firstRefresh = vm.RefreshNowAsync();
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        source.Snapshot = data.Snapshot(projectId: data.Project2Id);
        var secondRefresh = vm.RefreshNowAsync();
        await secondRefresh.WaitAsync(TimeSpan.FromSeconds(5));
        await firstCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        gate.TrySetResult(data.Settings(projectName: "Stale project"));
        await firstRefresh.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([data.ProjectId, data.Project2Id], source.SettingsCalls.Select(call => call.ProjectId));
        Assert.Equal("Second project", vm.SettingsProjectName);
        Assert.True(vm.IsSettingsReady);
        Assert.False(vm.IsSettingsError);
        Assert.Equal(7, vm.SettingsSections.Count);
        Assert.True(source.SettingsCancelled[0].IsCancellationRequested);
        Assert.False(source.SettingsCancelled[1].IsCancellationRequested);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 100 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private MainWindowViewModel CreateViewModel(AdministrationTestSource source, AppSection section)
    {
        return new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = section },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            pollInterval: TimeSpan.FromHours(1),
            administrationSource: source);
    }

    private sealed class AdministrationFixture
    {
        public Guid ProjectId { get; } = Guid.NewGuid();

        public Guid Project2Id { get; } = Guid.NewGuid();

        public Guid StatusTodo { get; } = Guid.NewGuid();

        public Guid StatusDone { get; } = Guid.NewGuid();

        public Guid StatusSet { get; } = Guid.NewGuid();

        public Guid TypeTask { get; } = Guid.NewGuid();

        public Guid SeriesId { get; } = Guid.NewGuid();

        public Guid FieldPriority { get; } = Guid.NewGuid();

        public Guid EnumPriority { get; } = Guid.NewGuid();

        public Guid EnumHigh { get; } = Guid.NewGuid();

        public Guid EnumLow { get; } = Guid.NewGuid();

        public Guid LinkBlocks { get; } = Guid.NewGuid();

        public Guid MeId { get; } = Guid.NewGuid();

        public Guid AliceId { get; } = Guid.NewGuid();

        public Guid BobId { get; } = Guid.NewGuid();

        public Guid AgentCoderId { get; } = Guid.NewGuid();

        public Guid AgentReviewerId { get; } = Guid.NewGuid();

        public Guid TokenClaudeId { get; } = Guid.NewGuid();

        public Guid TokenOldId { get; } = Guid.NewGuid();

        public Guid TokenReviewId { get; } = Guid.NewGuid();

        public Guid TokenExpiredId { get; } = Guid.NewGuid();

        private static readonly DateTimeOffset CreatedAt =
            new(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);

        public TaskerProjectSettings Settings(
            Guid? projectId = null,
            string projectName = "Tasker",
            bool empty = false)
        {
            var project = new TaskerSettingsProject(
                projectId ?? ProjectId,
                projectName,
                CreatedAt,
                "p1");
            if (empty)
            {
                return new TaskerProjectSettings(project, [], [], [], [], [], [], []);
            }

            return new TaskerProjectSettings(
                project,
                [
                    new TaskerSettingsStatus(StatusTodo, "Todo", "#2684FF", "First status", "dashed", "st1"),
                    new TaskerSettingsStatus(StatusDone, "Done", "#36B37E", "Second status", "done", "st2"),
                ],
                [new TaskerSettingsStatusSet(StatusSet, "Default", [StatusTodo, StatusDone], "set1")],
                [
                    new TaskerSettingsTaskType(
                        TypeTask,
                        "Task",
                        "Task type description",
                        StatusSet,
                        [new TaskerTaskTypeField(FieldPriority, true)],
                        "t1"),
                ],
                [new TaskerSettingsSeries(SeriesId, "Tasks", "TSK", "se1")],
                [new TaskerSettingsField(FieldPriority, "Priority", "enum", false, EnumPriority, "f1")],
                [
                    new TaskerSettingsEnum(
                        EnumPriority,
                        "Priority",
                        [new TaskerFieldEnumValue(EnumHigh, "High"), new TaskerFieldEnumValue(EnumLow, "Low")],
                        "e1"),
                ],
                [new TaskerSettingsLinkType(LinkBlocks, "Blocks", "blocks", "is blocked by", false, false, false, "l1")]);
        }

        public TaskerAdminData Admin()
        {
            var me = new TaskerAdminUser(
                MeId,
                "Admin",
                "human",
                null,
                "admin@example.test",
                true,
                CreatedAt,
                "u1",
                false,
                new TaskerUserRights(true, true, true, true));
            var alice = new TaskerAdminUser(
                AliceId,
                "Alice",
                "human",
                null,
                "alice@example.test",
                false,
                CreatedAt,
                "u1",
                false);
            var bob = new TaskerAdminUser(
                BobId,
                "Bob",
                "human",
                null,
                null,
                true,
                CreatedAt,
                "u1",
                false);
            var coderAsUser = new TaskerAdminUser(
                AgentCoderId,
                "Coder",
                "agent",
                MeId,
                null,
                false,
                CreatedAt,
                "u1",
                true);
            var coder = new TaskerAdminAgent(
                AgentCoderId,
                "Coder",
                CreatedAt,
                "u1",
                new TaskerUserRights(true, false, false, true),
                [
                    new TaskerAgentToken(TokenClaudeId, AgentCoderId, "Claude", "tsk_abc", CreatedAt, null, null, null),
                    new TaskerAgentToken(TokenOldId, AgentCoderId, "Old token", "tsk_old", CreatedAt, null, null, CreatedAt),
                ]);
            var reviewer = new TaskerAdminAgent(
                AgentReviewerId,
                "Reviewer",
                CreatedAt,
                "u1",
                new TaskerUserRights(false, false, false, false),
                [
                    new TaskerAgentToken(TokenReviewId, AgentReviewerId, "Review", "tsk_rev", CreatedAt, null, CreatedAt, null),
                    new TaskerAgentToken(
                        TokenExpiredId,
                        AgentReviewerId,
                        "Expired",
                        "tsk_exp",
                        CreatedAt,
                        new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
                        null,
                        null),
                ]);
            return new TaskerAdminData(me, [alice, bob, coderAsUser], [coder, reviewer]);
        }

        public TaskerWorkspaceSnapshot Snapshot(
            Guid? projectId = null,
            string workspaceKey = "TaskerNew")
        {
            var pid = projectId ?? ProjectId;
            return new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                "0.1.0",
                "build",
                workspaceKey,
                @"D:\work\TaskerNew",
                "open",
                null,
                [new TaskerProjectSummary(pid, "Tasker", "v1")],
                new TaskerProjectDetails(
                    pid,
                    "Tasker",
                    "v1",
                    new TaskerProjectStats(0, 0, 2, 1, 1, 1, 1),
                    []),
                null,
                new TaskerTaskListData([], [], [], []));
        }
    }

    private sealed class AdministrationTestSource : ITaskerWorkspaceSource, ITaskerAdministrationSource
    {
        public TaskerWorkspaceSnapshot Snapshot { get; set; } = TaskerWorkspaceSnapshot.Stopped();

        public Func<string, Guid, CancellationToken, Task<TaskerProjectSettings?>> ProjectSettingsHandler { get; set; } =
            (_, _, _) => Task.FromResult<TaskerProjectSettings?>(null);

        public Func<string, CancellationToken, Task<TaskerAdminData?>> AdminDataHandler { get; set; } =
            (_, _) => Task.FromResult<TaskerAdminData?>(null);

        public List<(string WorkspaceKey, Guid ProjectId)> SettingsCalls { get; } = [];

        public List<string> AdminCalls { get; } = [];

        public List<CancellationToken> SettingsCancelled { get; } = [];

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Snapshot);
        }

        public Task<TaskerProjectSettings?> GetProjectSettingsAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            SettingsCalls.Add((workspaceKey, projectId));
            SettingsCancelled.Add(cancellationToken);
            return ProjectSettingsHandler(workspaceKey, projectId, cancellationToken);
        }

        public Task<TaskerAdminData?> GetAdminDataAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            AdminCalls.Add(workspaceKey);
            return AdminDataHandler(workspaceKey, cancellationToken);
        }
    }
}
