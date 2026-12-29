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
        Assert.Equal("Agents, rights and tokens.", vm.AdminHint);
        Assert.Equal(
            ["Users", "Agents", "Agent tokens"],
            vm.AdminSections.Select(section => section.Title));
        Assert.Equal(["2", "2", "4"], vm.AdminSections.Select(section => section.CountText));

        var users = vm.AdminSections[0].Rows;
        Assert.Equal(["Alice", "Bob"], users.Select(user => user.Title));
        Assert.Equal("User · alice@example.test", users[0].Subtitle);
        Assert.Equal("User · Administrator", users[1].Subtitle);
        Assert.Contains("2026", users[0].Meta);

        var agents = vm.AdminSections[1].Rows;
        Assert.Equal(["Coder", "Reviewer"], agents.Select(agent => agent.Title));
        Assert.Equal("rights: 2 of 4", agents[0].Subtitle);
        Assert.Equal("read only", agents[1].Subtitle);
        Assert.DoesNotContain(agents.SelectMany(agent => agent.Actions), action => action.Label == "Issue token");
        var tokensSection = vm.AdminSections[2];
        Assert.Equal("Agent tokens", tokensSection.Title);
        Assert.Equal(
            "A token gives an agent access to the server over MCP. The agent sees only projects it is a member of.",
            tokensSection.Hint);
        Assert.Contains(tokensSection.Actions, action => action.Label == "Issue token");
        var tokens = tokensSection.Rows;
        Assert.Equal(
            ["Coder · Claude", "Coder · Old token", "Reviewer · Review", "Reviewer · Expired"],
            tokens.Select(token => token.Title));
        Assert.Equal("tsk_abc… · Active · no expiry", tokens[0].Subtitle);
        Assert.Equal("tsk_old… · Revoked", tokens[1].Subtitle);
        Assert.Equal("tsk_rev… · Active · no expiry", tokens[2].Subtitle);
        Assert.Equal("tsk_exp… · Expired", tokens[3].Subtitle);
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
        Assert.Equal(3, vm.AdminSections.Count);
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
        Assert.Equal(["Users", "Agents", "Agent tokens"], vm.AdminSections.Select(section => section.Title));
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

    [Fact]
    public async Task Admin_agent_create_rename_rights_and_delete_roundtrip()
    {
        var fixture = new AdministrationFixture();
        var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
        var agents = new List<TaskerAdminAgent>
        {
            new(fixture.AgentCoderId, "Coder", createdAt, "v1", new TaskerUserRights(true, false, false, true), []),
            new(fixture.AgentReviewerId, "Reviewer", createdAt, "v1", new TaskerUserRights(false, false, false, false), []),
        };
        var newAgentId = Guid.NewGuid();
        var source = new AdministrationTestSource
        {
            Snapshot = fixture.Snapshot(),
            AdminDataHandler = (_, _) => Task.FromResult<TaskerAdminData?>(
                new TaskerAdminData(null, fixture.Admin().Users, agents.ToArray(), TokensAvailable: false)),
            CreateAgentHandler = (_, username) =>
            {
                var created = new TaskerAdminAgent(newAgentId, username, createdAt, "v1", null, []);
                agents.Add(created);
                return Task.FromResult(new TaskerAdminUser(
                    newAgentId, username, "agent", null, null, false, createdAt, "v1", true));
            },
            UpdateAgentHandler = (_, id, username, rights, version) =>
            {
                var index = agents.FindIndex(agent => agent.Id == id);
                var current = agents[index];
                var updated = current with
                {
                    Username = username ?? current.Username,
                    Rights = rights ?? current.Rights,
                    Version = version + "-next",
                };
                agents[index] = updated;
                return Task.FromResult(new TaskerAdminUser(
                    updated.Id,
                    updated.Username,
                    "agent",
                    null,
                    null,
                    false,
                    updated.CreatedAt,
                    updated.Version,
                    true,
                    updated.Rights));
            },
            DeleteAgentHandler = (_, id, _) =>
            {
                agents.RemoveAll(agent => agent.Id == id);
                return Task.CompletedTask;
            },
        };
        var profile = new FakeLocalProfileStore { SystemName = "sys-user" };
        var vm = CreateViewModel(source, AppSection.Admin, profile);
        await vm.RefreshNowAsync();

        Assert.True(vm.IsAdminReady);
        Assert.Equal("Agents, rights and tokens.", vm.AdminHint);
        Assert.False(vm.IsAdminBusy);
        Assert.False(vm.IsAdminDialogOpen);
        var agentsSection = vm.AdminSections.Single(section => section.Title == "Agents");
        var createAgent = Assert.Single(agentsSection.Actions);
        Assert.Equal("Create agent", createAgent.Label);
        Assert.True(createAgent.IsEnabled);
        Assert.Same(vm.BeginCreateAdminAgentCommand, createAgent.Command);
        var coderRow = agentsSection.Rows.Single(row => row.Title == "Coder");
        Assert.Equal(["Rights", "Rename", "Delete"], coderRow.Actions.Select(action => action.Label));
        Assert.Equal("Rights: Coder", coderRow.Actions[0].AutomationName);
        Assert.True(coderRow.Actions[2].IsDestructive);

        // Create: empty and unchanged names cannot be submitted.
        vm.BeginCreateAdminAgentCommand.Execute(null);
        Assert.True(vm.IsAdminDialogOpen);
        Assert.True(vm.IsAdminAgentEditorOpen);
        Assert.Equal("Create agent", vm.AdminDialogTitle);
        Assert.Equal("Create agent", vm.AdminDialogSubmitLabel);
        Assert.False(vm.CanSubmitAdminDialog);
        vm.AdminAgentNameDraft = "   ";
        Assert.False(vm.CanSubmitAdminDialog);
        vm.AdminAgentNameDraft = "NewBot";
        Assert.True(vm.CanSubmitAdminDialog);
        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.False(vm.IsAdminDialogOpen);
        Assert.Equal(("TaskerNew", "NewBot"), Assert.Single(source.CreateAgentCalls));
        Assert.Equal("Agent created: NewBot", vm.AdminActionMessage);
        Assert.False(vm.IsAdminActionError);
        Assert.Equal(2, source.AdminCalls.Count);
        Assert.Contains(
            vm.AdminSections.Single(section => section.Title == "Agents").Rows,
            row => row.Title == "NewBot");

        // Rename: the original name disables Save until something changes.
        vm.BeginRenameAdminAgentCommand.Execute(newAgentId);
        Assert.Equal("Rename", vm.AdminDialogTitle);
        Assert.Equal("Save", vm.AdminDialogSubmitLabel);
        Assert.Equal("NewBot", vm.AdminAgentNameDraft);
        Assert.False(vm.CanSubmitAdminDialog);
        vm.AdminAgentNameDraft = "RenamedBot";
        Assert.True(vm.CanSubmitAdminDialog);
        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.False(vm.IsAdminDialogOpen);
        var renameCall = source.UpdateAgentCalls[^1];
        Assert.Equal(("TaskerNew", newAgentId, "RenamedBot", "v1"), (
            renameCall.WorkspaceKey,
            renameCall.AgentId,
            renameCall.Username,
            renameCall.Version));
        Assert.Null(renameCall.Rights);
        Assert.Equal("Agent renamed: RenamedBot", vm.AdminActionMessage);
        Assert.Contains(
            vm.AdminSections.Single(section => section.Title == "Agents").Rows,
            row => row.Title == "RenamedBot");

        // Rights: local folder-wide rights, quick "allow all"/"deny all" and a fresh version.
        vm.BeginAdminRightsCommand.Execute(fixture.AgentCoderId);
        Assert.True(vm.IsAdminRightsDialogOpen);
        Assert.Equal("Rights of the agent “Coder”", vm.AdminDialogTitle);
        Assert.Equal(
            "The rights apply to all projects of the folder and are stored in the agent file in .tasker.",
            vm.AdminRightsScope);
        Assert.True(vm.AdminRightsEditTasksDraft);
        Assert.False(vm.AdminRightsDeleteTasksDraft);
        Assert.False(vm.AdminRightsConfigureProjectDraft);
        Assert.True(vm.AdminRightsManageSeriesDraft);
        vm.DenyAllAdminRightsCommand.Execute(null);
        Assert.False(vm.AdminRightsEditTasksDraft);
        Assert.False(vm.AdminRightsManageSeriesDraft);
        vm.AllowAllAdminRightsCommand.Execute(null);
        Assert.True(vm.AdminRightsEditTasksDraft);
        Assert.True(vm.AdminRightsDeleteTasksDraft);
        Assert.True(vm.AdminRightsConfigureProjectDraft);
        Assert.True(vm.AdminRightsManageSeriesDraft);
        vm.AllowAllAdminRightsCommand.Execute(null);
        vm.AllowAllAdminRightsCommand.Execute(null);
        Assert.True(vm.AdminRightsDeleteTasksDraft);
        vm.AdminRightsConfigureProjectDraft = false;
        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.False(vm.IsAdminRightsDialogOpen);
        var rightsCall = source.UpdateAgentCalls[^1];
        Assert.Equal(fixture.AgentCoderId, rightsCall.AgentId);
        Assert.Null(rightsCall.Username);
        Assert.Equal("v1", rightsCall.Version);
        Assert.Equal(new TaskerUserRights(true, true, false, true), rightsCall.Rights);
        Assert.Equal("Agent rights changed: Coder", vm.AdminActionMessage);
        var updatedCoder = vm.AdminSections.Single(section => section.Title == "Agents")
            .Rows.Single(row => row.Title == "Coder");
        Assert.Contains("rights: 3 of 4", updatedCoder.Subtitle);

        // Delete: confirmation shows the agent name and uses the refreshed version.
        vm.BeginDeleteAdminAgentCommand.Execute(fixture.AgentCoderId);
        Assert.True(vm.IsAdminDeleteDialogOpen);
        Assert.Equal("Delete the agent?", vm.AdminDialogTitle);
        Assert.Equal(
            "The agent “Coder” will be deleted along with its project memberships. A Claude connected as this agent will stop working.",
            vm.AdminDeleteBody);
        Assert.Equal("Delete", vm.AdminDialogSubmitLabel);
        Assert.True(vm.IsAdminDialogDestructive);
        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.False(vm.IsAdminDialogOpen);
        var deleteCall = Assert.Single(source.DeleteAgentCalls);
        Assert.Equal(("TaskerNew", fixture.AgentCoderId, "v1-next"), deleteCall);
        Assert.Equal("Agent deleted: Coder", vm.AdminActionMessage);
        Assert.DoesNotContain(
            vm.AdminSections.Single(section => section.Title == "Agents").Rows,
            row => row.Title == "Coder");
        Assert.Equal(5, source.AdminCalls.Count);
    }

    [Fact]
    public async Task Admin_mutations_block_on_busy_and_reload_after_409_before_retry()
    {
        var fixture = new AdministrationFixture();
        var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
        var agents = new List<TaskerAdminAgent>
        {
            new(fixture.AgentCoderId, "Coder", createdAt, "v1", new TaskerUserRights(true, false, false, true), []),
        };
        var source = new AdministrationTestSource
        {
            Snapshot = fixture.Snapshot(),
            AdminDataHandler = (_, _) => Task.FromResult<TaskerAdminData?>(
                new TaskerAdminData(null, fixture.Admin().Users, agents.ToArray(), TokensAvailable: false)),
        };
        var vm = CreateViewModel(source, AppSection.Admin);
        await vm.RefreshNowAsync();

        // Busy: dialog cannot be submitted or cancelled and every row action is disabled.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<TaskerAdminUser>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.CreateAgentHandler = (_, username) =>
        {
            started.TrySetResult();
            return gate.Task;
        };
        vm.BeginCreateAdminAgentCommand.Execute(null);
        vm.AdminAgentNameDraft = "SlowBot";
        var submit = vm.SubmitAdminDialogCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(vm.IsAdminBusy);
        Assert.True(vm.IsAdminDialogOpen);
        Assert.False(vm.CanSubmitAdminDialog);
        Assert.False(vm.CanCancelAdminDialog);
        Assert.False(vm.CanRefreshAdmin);
        var busyAgents = vm.AdminSections.Single(section => section.Title == "Agents");
        Assert.All(busyAgents.Actions, action => Assert.False(action.IsEnabled));
        Assert.All(busyAgents.Rows.SelectMany(row => row.Actions), action => Assert.False(action.IsEnabled));
        vm.CloseAdminDialogCommand.Execute(null);
        Assert.True(vm.IsAdminDialogOpen);
        gate.SetResult(new TaskerAdminUser(
            Guid.NewGuid(), "SlowBot", "agent", null, null, false, createdAt, "v1", true));
        await submit.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(vm.IsAdminBusy);
        Assert.False(vm.IsAdminDialogOpen);

        // 409: reload the agent (new version), keep the dialog and allow a retry.
        var attempts = 0;
        source.UpdateAgentHandler = (_, id, username, _, version) =>
        {
            attempts++;
            if (attempts == 1)
            {
                agents[0] = agents[0] with { Version = "v2" };
                return Task.FromException<TaskerAdminUser>(
                    new TaskerApiException("The agent was changed", "entity.modified", 409));
            }

            var updated = agents[0] with { Username = username ?? agents[0].Username };
            agents[0] = updated;
            return Task.FromResult(new TaskerAdminUser(
                updated.Id,
                updated.Username,
                "agent",
                null,
                null,
                false,
                updated.CreatedAt,
                version + "-next",
                true,
                updated.Rights));
        };
        vm.BeginRenameAdminAgentCommand.Execute(fixture.AgentCoderId);
        vm.AdminAgentNameDraft = "Coder 2";
        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.Equal(1, attempts);
        Assert.True(vm.IsAdminDialogOpen);
        Assert.True(vm.HasAdminDialogError);
        Assert.Equal("The agent was changed", vm.AdminDialogError);
        Assert.False(vm.IsAdminBusy);
        Assert.True(vm.CanSubmitAdminDialog);
        Assert.Equal(3, source.AdminCalls.Count);

        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.Equal(2, attempts);
        Assert.False(vm.IsAdminDialogOpen);
        Assert.False(vm.HasAdminDialogError);
        Assert.Equal(["v1", "v2"], source.UpdateAgentCalls.Select(call => call.Version));
        Assert.Equal("Coder 2", agents[0].Username);
        Assert.Equal("Agent renamed: Coder 2", vm.AdminActionMessage);
        Assert.False(vm.IsAdminActionError);
    }

    [Fact]
    public async Task Local_admin_enables_agents_and_profile_but_marks_tokens_and_account_server_only()
    {
        var fixture = new AdministrationFixture();
        var localSource = new AdministrationTestSource
        {
            Snapshot = fixture.Snapshot(),
            AdminDataHandler = (_, _) => Task.FromResult<TaskerAdminData?>(fixture.LocalAdmin()),
        };
        var vm = CreateViewModel(localSource, AppSection.Admin);
        await vm.RefreshNowAsync();

        Assert.True(vm.IsAdminReady);
        var agents = vm.AdminSections.Single(section => section.Title == "Agents");
        Assert.Contains(agents.Rows[0].Actions, action => action.Label == "Rights");
        Assert.DoesNotContain(agents.Rows.SelectMany(row => row.Actions), action => action.Label == "Issue token");
        var tokens = vm.AdminSections.Single(section => section.Title == "Agent tokens");
        Assert.Equal("Tokens are available only on the server.", tokens.EmptyText);
        Assert.Empty(tokens.Actions);
        Assert.Equal(string.Empty, tokens.Hint);
        vm.BeginIssueAdminTokenCommand.Execute(null);
        Assert.False(vm.IsAdminDialogOpen);
        await vm.DisposeAsync();

        // Server-shaped data (me is present): tokens are listed and manageable, rights are
        // not edited on the agent record (they belong to project memberships there).
        var serverSource = new AdministrationTestSource
        {
            Snapshot = fixture.Snapshot(),
            AdminDataHandler = (_, _) => Task.FromResult<TaskerAdminData?>(fixture.Admin()),
        };
        var serverVm = CreateViewModel(serverSource, AppSection.Admin);
        await serverVm.RefreshNowAsync();

        Assert.Equal(
            ["Users", "Agents", "Agent tokens"],
            serverVm.AdminSections.Select(section => section.Title));
        var serverAgents = serverVm.AdminSections.Single(section => section.Title == "Agents");
        Assert.DoesNotContain(serverAgents.Rows.SelectMany(row => row.Actions), action => action.Label == "Rights");
        Assert.DoesNotContain(serverAgents.Rows.SelectMany(row => row.Actions), action => action.Label == "Issue token");
        var serverTokens = serverVm.AdminSections.Single(section => section.Title == "Agent tokens");
        Assert.Contains(serverTokens.Actions, action => action.Label == "Issue token");
        Assert.Contains(
            serverTokens.Rows.Single(row => row.Title == "Coder · Claude").Actions,
            action => action.Label == "Revoke token");
        Assert.Empty(serverTokens.Rows.Single(row => row.Title == "Coder · Old token").Actions);
        Assert.Empty(serverTokens.Rows.Single(row => row.Title == "Reviewer · Expired").Actions);
    }

    [Fact]
    public async Task Admin_token_issue_shows_secret_once_and_revoke_confirms()
    {
        var fixture = new AdministrationFixture();
        var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
        var agents = fixture.Admin().Agents.ToList();
        var source = new AdministrationTestSource
        {
            Snapshot = fixture.Snapshot(),
            AdminDataHandler = (_, _) => Task.FromResult<TaskerAdminData?>(
                fixture.Admin() with { Agents = agents.ToArray() }),
            CreateAgentTokenHandler = (_, agentId, name, expiresAt) =>
            {
                var info = new TaskerAgentToken(
                    Guid.NewGuid(), agentId, name, "tsk_new", createdAt, expiresAt, null, null);
                var index = agents.FindIndex(agent => agent.Id == agentId);
                agents[index] = agents[index] with { Tokens = [.. agents[index].Tokens, info] };
                return Task.FromResult(new TaskerIssuedAgentToken("tsk_new_secret_value", info));
            },
            RevokeAgentTokenHandler = (_, agentId, tokenId) =>
            {
                var index = agents.FindIndex(agent => agent.Id == agentId);
                agents[index] = agents[index] with
                {
                    Tokens = agents[index].Tokens
                        .Select(token => token.Id == tokenId ? token with { RevokedAt = createdAt } : token)
                        .ToArray(),
                };
                return Task.CompletedTask;
            },
        };
        var vm = CreateViewModel(source, AppSection.Admin);
        await vm.RefreshNowAsync();

        vm.BeginIssueAdminTokenCommand.Execute(null);
        Assert.True(vm.IsAdminTokenDialogOpen);
        Assert.Equal("Issue token", vm.AdminDialogTitle);
        Assert.Equal("Issue token", vm.AdminDialogSubmitLabel);
        Assert.Equal("Agent", vm.AdminTokenAgentLabel);
        Assert.Equal(2, vm.AdminTokenAgents.Count);
        Assert.Equal(fixture.AgentCoderId, vm.SelectedAdminTokenAgent!.Id);
        Assert.Equal(4, vm.AdminTokenLifetimes.Count);
        Assert.Equal("No expiry", vm.SelectedAdminTokenLifetime!.Label);
        Assert.False(vm.CanSubmitAdminDialog);
        vm.AdminTokenNameDraft = "   ";
        Assert.False(vm.CanSubmitAdminDialog);
        vm.AdminTokenNameDraft = "Laptop";
        Assert.True(vm.CanSubmitAdminDialog);
        vm.SelectedAdminTokenLifetime = vm.AdminTokenLifetimes.Single(option => option.Days == 30);
        var before = DateTimeOffset.UtcNow;
        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.False(vm.IsAdminDialogOpen);
        var tokenCall = Assert.Single(source.CreateTokenCalls);
        Assert.Equal(("TaskerNew", fixture.AgentCoderId, "Laptop"), (
            tokenCall.WorkspaceKey,
            tokenCall.AgentId,
            tokenCall.Name));
        Assert.NotNull(tokenCall.ExpiresAt);
        Assert.InRange(
            tokenCall.ExpiresAt!.Value - before,
            TimeSpan.FromDays(30) - TimeSpan.FromMinutes(1),
            TimeSpan.FromDays(30) + TimeSpan.FromMinutes(1));
        Assert.Equal(2, source.AdminCalls.Count);
        Assert.True(vm.HasAdminIssuedToken);
        Assert.Equal("tsk_new_secret_value", vm.AdminIssuedTokenValue);
        Assert.Equal("Token “Laptop” issued.", vm.AdminIssuedTokenTitle);
        Assert.Equal("Copy it now: it will not be shown again.", vm.AdminIssuedTokenCopyNowHint);
        Assert.Contains(
            vm.AdminSections.Single(section => section.Title == "Agent tokens").Rows,
            row => row.Title == "Coder · Laptop");
        string? copied = null;
        vm.CopyTextRequested += text => copied = text;
        vm.CopyAdminIssuedTokenCommand.Execute(null);
        Assert.Equal("tsk_new_secret_value", copied);
        vm.DismissAdminIssuedTokenCommand.Execute(null);
        Assert.False(vm.HasAdminIssuedToken);
        Assert.Equal(string.Empty, vm.AdminIssuedTokenValue);

        // Inactive tokens cannot be revoked again; active ones ask for confirmation.
        vm.BeginRevokeAdminTokenCommand.Execute(fixture.TokenOldId);
        Assert.False(vm.IsAdminDialogOpen);
        vm.BeginRevokeAdminTokenCommand.Execute(fixture.TokenClaudeId);
        Assert.True(vm.IsAdminRevokeDialogOpen);
        Assert.Equal("Revoke token", vm.AdminDialogTitle);
        Assert.Equal(
            "Revoke token “Claude”? An agent using it will lose access immediately.",
            vm.AdminRevokeBody);
        Assert.True(vm.IsAdminDialogDestructive);
        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.False(vm.IsAdminDialogOpen);
        Assert.Equal(
            ("TaskerNew", fixture.AgentCoderId, fixture.TokenClaudeId),
            Assert.Single(source.RevokeTokenCalls));
        Assert.Equal("Token “Claude” revoked", vm.AdminActionMessage);
        Assert.Empty(
            vm.AdminSections.Single(section => section.Title == "Agent tokens")
                .Rows.Single(row => row.Title == "Coder · Claude")
                .Actions);
        Assert.True(vm.HasAdminIssuedToken == false);
    }

    [Fact]
    public async Task Local_profile_saves_resets_and_validates_local_name()
    {
        var fixture = new AdministrationFixture();
        var profile = new FakeLocalProfileStore { SystemName = "sys-user" };
        var source = new AdministrationTestSource
        {
            Snapshot = fixture.Snapshot(),
            AdminDataHandler = (_, _) => Task.FromResult<TaskerAdminData?>(fixture.LocalAdmin()),
        };
        var vm = CreateViewModel(source, AppSection.Profile, profile);
        await vm.RefreshNowAsync();

        Assert.True(vm.IsProfileScreenVisible);
        Assert.True(vm.IsLocalProfileVisible);
        Assert.False(vm.IsServerProfileVisible);
        Assert.Empty(source.AdminCalls);
        Assert.Equal("Profile", vm.ProfileLocalTitle);
        Assert.Equal("Name", vm.ProfileLocalNameLabel);
        Assert.Equal("sys-user", vm.ProfileLocalName);
        Assert.Equal("Empty means the system user name: sys-user.", vm.ProfileLocalNameHint);
        Assert.Equal("Account, email and password are available only on the server.", vm.ProfileLocalServerOnlyNote);
        Assert.False(vm.CanSaveLocalProfile);
        Assert.False(vm.CanResetLocalProfile);
        Assert.False(vm.HasProfileLocalMessage);

        vm.ProfileLocalName = "  Ivan  ";
        Assert.True(vm.CanSaveLocalProfile);
        vm.SaveLocalProfileCommand.Execute(null);
        Assert.Equal("Ivan", profile.ConfiguredName);
        Assert.Equal("Ivan", vm.ProfileLocalName);
        Assert.Equal("Name: Ivan", vm.ProfileLocalMessage);
        Assert.False(vm.IsProfileLocalMessageError);
        Assert.True(vm.CanResetLocalProfile);
        Assert.False(vm.CanSaveLocalProfile);

        vm.ResetLocalProfileCommand.Execute(null);
        Assert.Null(profile.ConfiguredName);
        Assert.Equal("sys-user", vm.ProfileLocalName);
        Assert.Equal("Name: sys-user", vm.ProfileLocalMessage);
        Assert.False(vm.IsProfileLocalMessageError);
        Assert.False(vm.CanResetLocalProfile);

        vm.ProfileLocalName = new string('x', 101);
        vm.SaveLocalProfileCommand.Execute(null);
        Assert.True(vm.IsProfileLocalMessageError);
        Assert.Equal("The name must be at most 100 characters.", vm.ProfileLocalMessage);
        Assert.Null(profile.ConfiguredName);

        profile.SaveFailure = new IOException("disk full");
        vm.ProfileLocalName = "Bob";
        vm.SaveLocalProfileCommand.Execute(null);
        Assert.True(vm.IsProfileLocalMessageError);
        Assert.Equal("Could not save the name: disk full", vm.ProfileLocalMessage);
        Assert.Equal("Bob", vm.ProfileLocalName);
        Assert.Equal("Empty means the system user name: sys-user.", vm.ProfileLocalNameHint);
        Assert.True(vm.CanSaveLocalProfile);
        Assert.Null(profile.ConfiguredName);
        await vm.DisposeAsync();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 100 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private MainWindowViewModel CreateViewModel(
        AdministrationTestSource source,
        AppSection section,
        ILocalProfileStore? localProfile = null)
    {
        return new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = section },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            pollInterval: TimeSpan.FromHours(1),
            administrationSource: source,
            localProfile: localProfile ?? new FakeLocalProfileStore());
    }

    private sealed class FakeLocalProfileStore : ILocalProfileStore
    {
        private string? _configured;

        public string SystemName { get; init; } = "sys-user";

        public string? ConfiguredName => _configured;

        public string EffectiveName => _configured ?? SystemName;

        public Exception? SaveFailure { get; set; }

        public List<string?> SavedNames { get; } = [];

        public void SetName(string? name)
        {
            if (SaveFailure is not null)
            {
                throw SaveFailure;
            }

            SavedNames.Add(name);
            var value = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            if (value is { Length: > LocalProfileStore.MaxNameLength })
            {
                throw new ArgumentException("The name is too long");
            }

            _configured = value;
        }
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

        public TaskerAdminData LocalAdmin(IReadOnlyList<TaskerAdminAgent>? agents = null)
        {
            var full = Admin();
            return new TaskerAdminData(
                null,
                full.Users,
                agents ?? full.Agents.Select(agent => agent with { Tokens = [] }).ToArray(),
                TokensAvailable: false);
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

        public Func<string, string, Task<TaskerAdminUser>> CreateAgentHandler { get; set; } =
            (_, _) => throw new TaskerApiException("No create agent handler");

        public Func<string, Guid, string?, TaskerUserRights?, string, Task<TaskerAdminUser>> UpdateAgentHandler
            { get; set; } =
            (_, _, _, _, _) => throw new TaskerApiException("No update agent handler");

        public Func<string, Guid, string, Task> DeleteAgentHandler { get; set; } =
            (_, _, _) => throw new TaskerApiException("No delete agent handler");

        public Func<string, Guid, string, DateTimeOffset?, Task<TaskerIssuedAgentToken>> CreateAgentTokenHandler
            { get; set; } =
            (_, _, _, _) => throw new TaskerApiException("No create token handler");

        public Func<string, Guid, Guid, Task> RevokeAgentTokenHandler { get; set; } =
            (_, _, _) => throw new TaskerApiException("No revoke token handler");

        public Func<string, Guid, string?, string?, string, Task<TaskerAdminUser>> UpdateUserHandler { get; set; } =
            (_, _, _, _, _) => throw new TaskerApiException("No update user handler");

        public Func<string, Guid, string?, string, Task> ChangeUserPasswordHandler { get; set; } =
            (_, _, _, _) => throw new TaskerApiException("No change password handler");

        public List<(string WorkspaceKey, Guid ProjectId)> SettingsCalls { get; } = [];

        public List<string> AdminCalls { get; } = [];

        public List<(string WorkspaceKey, string Username)> CreateAgentCalls { get; } = [];

        public List<(string WorkspaceKey, Guid AgentId, string? Username, TaskerUserRights? Rights, string Version)>
            UpdateAgentCalls { get; } = [];

        public List<(string WorkspaceKey, Guid AgentId, string Version)> DeleteAgentCalls { get; } = [];

        public List<(string WorkspaceKey, Guid AgentId, string Name, DateTimeOffset? ExpiresAt)> CreateTokenCalls
            { get; } = [];

        public List<(string WorkspaceKey, Guid AgentId, Guid TokenId)> RevokeTokenCalls { get; } = [];

        public List<(string WorkspaceKey, Guid UserId, string? Username, string? Email, string Version)> UpdateUserCalls
            { get; } = [];

        public List<(string WorkspaceKey, Guid UserId, string? CurrentPassword, string NewPassword)>
            ChangePasswordCalls { get; } = [];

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

        public Task<TaskerAdminUser> CreateAgentAsync(
            string workspaceKey,
            string username,
            CancellationToken cancellationToken = default)
        {
            CreateAgentCalls.Add((workspaceKey, username));
            return CreateAgentHandler(workspaceKey, username);
        }

        public Task<TaskerAdminUser> UpdateAgentAsync(
            string workspaceKey,
            Guid agentId,
            string? username,
            TaskerUserRights? rights,
            string version,
            CancellationToken cancellationToken = default)
        {
            UpdateAgentCalls.Add((workspaceKey, agentId, username, rights, version));
            return UpdateAgentHandler(workspaceKey, agentId, username, rights, version);
        }

        public Task DeleteAgentAsync(
            string workspaceKey,
            Guid agentId,
            string version,
            CancellationToken cancellationToken = default)
        {
            DeleteAgentCalls.Add((workspaceKey, agentId, version));
            return DeleteAgentHandler(workspaceKey, agentId, version);
        }

        public Task<TaskerIssuedAgentToken> CreateAgentTokenAsync(
            string workspaceKey,
            Guid agentId,
            string name,
            DateTimeOffset? expiresAt,
            CancellationToken cancellationToken = default)
        {
            CreateTokenCalls.Add((workspaceKey, agentId, name, expiresAt));
            return CreateAgentTokenHandler(workspaceKey, agentId, name, expiresAt);
        }

        public Task RevokeAgentTokenAsync(
            string workspaceKey,
            Guid agentId,
            Guid tokenId,
            CancellationToken cancellationToken = default)
        {
            RevokeTokenCalls.Add((workspaceKey, agentId, tokenId));
            return RevokeAgentTokenHandler(workspaceKey, agentId, tokenId);
        }

        public Task<TaskerAdminUser> UpdateUserAsync(
            string workspaceKey,
            Guid userId,
            string? username,
            string? email,
            string version,
            CancellationToken cancellationToken = default)
        {
            UpdateUserCalls.Add((workspaceKey, userId, username, email, version));
            return UpdateUserHandler(workspaceKey, userId, username, email, version);
        }

        public Task ChangeUserPasswordAsync(
            string workspaceKey,
            Guid userId,
            string? currentPassword,
            string newPassword,
            CancellationToken cancellationToken = default)
        {
            ChangePasswordCalls.Add((workspaceKey, userId, currentPassword, newPassword));
            return ChangeUserPasswordHandler(workspaceKey, userId, currentPassword, newPassword);
        }
    }
}
