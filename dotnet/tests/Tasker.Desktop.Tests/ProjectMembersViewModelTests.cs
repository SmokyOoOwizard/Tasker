using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Tests;

public sealed class ProjectMembersViewModelTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-desktop-members-vm-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Members_load_maps_people_agents_and_project_rights()
    {
        var fixture = new MembersFixture();
        var source = fixture.CreateSource();
        var vm = fixture.CreateViewModel(source);

        await vm.RefreshNowAsync();

        Assert.True(vm.IsSettingsReady);
        Assert.True(vm.IsMembersReady);
        Assert.False(vm.IsMembersLoading);
        Assert.False(vm.IsMembersError);
        Assert.False(vm.IsMembersServerOnly);
        Assert.True(vm.HasSettingsMembers);
        Assert.False(vm.IsMembersEmpty);
        Assert.True(vm.CanAddProjectMember);
        Assert.Equal("Members", vm.SettingsMembersTitle);
        Assert.Equal("3", vm.SettingsMembersCountText);
        Assert.Equal(["Alice", "Coder", "Bob"], vm.SettingsMembers.Select(member => member.Name));
        var alice = vm.SettingsMembers[0];
        Assert.False(alice.IsAgent);
        Assert.True(alice.IsAdmin);
        Assert.Equal("Administrator", alice.RoleText);
        Assert.Equal("alice@example.test · admin", alice.DetailText);
        Assert.False(alice.CanEditRights);
        Assert.False(alice.ShowsRights);
        Assert.Same(vm.RequestRemoveProjectMemberCommand, alice.RemoveCommand);

        var coder = vm.SettingsMembers[1];
        Assert.True(coder.IsAgent);
        Assert.False(coder.IsAdmin);
        Assert.Equal("Agent", coder.RoleText);
        Assert.Equal("agent · owner Alice", coder.DetailText);
        Assert.Equal("rights: 2 of 4", coder.RightsText);
        Assert.True(coder.ShowsRights);
        Assert.True(coder.CanEditRights);
        Assert.Same(vm.EditProjectMemberRightsCommand, coder.EditRightsCommand);
        Assert.Equal("C", coder.Initial);

        var bob = vm.SettingsMembers[2];
        Assert.Equal("User", bob.RoleText);
        Assert.Equal("bob@example.test", bob.DetailText);
        Assert.False(bob.IsAgent);
        Assert.Equal(1, source.MembersCalls);
        Assert.Empty(source.Added);
        Assert.Empty(source.Updated);
        Assert.Empty(source.Removed);
    }

    [Fact]
    public async Task Members_server_only_empty_and_error_states_are_distinct()
    {
        var fixture = new MembersFixture();
        var source = fixture.CreateSource();
        var vm = fixture.CreateViewModel(source);
        source.MembersHandler = (_, _, _) =>
            Task.FromException<IReadOnlyList<TaskerAdminUser>>(
                new TaskerApiException("members is available only on the server"));

        await vm.RefreshNowAsync();

        Assert.True(vm.IsMembersServerOnly);
        Assert.False(vm.IsMembersReady);
        Assert.False(vm.IsMembersError);
        Assert.False(vm.IsMembersLoading);
        Assert.Empty(vm.SettingsMembers);
        Assert.False(vm.HasSettingsMembers);
        Assert.False(vm.CanAddProjectMember);
        Assert.Contains("only on the server", vm.SettingsMembersServerOnlyText);

        source.MembersHandler = (_, _, _) =>
            Task.FromException<IReadOnlyList<TaskerAdminUser>>(new TaskerApiException("offline"));
        await vm.RefreshMembersCommand.ExecuteAsync(null);

        Assert.True(vm.IsMembersError);
        Assert.False(vm.IsMembersServerOnly);
        Assert.False(vm.IsMembersLoading);
        Assert.Empty(vm.SettingsMembers);
        Assert.True(vm.HasSettingsMembersError);
        Assert.Equal("Could not load the members: offline", vm.SettingsMembersErrorText);
        Assert.True(vm.CanRefreshMembers);

        source.MembersHandler = (_, _, _) => Task.FromResult<IReadOnlyList<TaskerAdminUser>>([]);
        await vm.RefreshMembersCommand.ExecuteAsync(null);

        Assert.True(vm.IsMembersReady);
        Assert.True(vm.IsMembersEmpty);
        Assert.False(vm.HasSettingsMembers);
        Assert.False(vm.IsMembersError);
        Assert.Equal("The project has no members yet.", vm.SettingsMembersEmptyText);
        Assert.True(vm.CanAddProjectMember);
        Assert.Equal(3, source.MembersCalls);
    }

    [Fact]
    public async Task Members_refresh_reloads_and_preserves_success_message()
    {
        var fixture = new MembersFixture();
        var source = fixture.CreateSource();
        var vm = fixture.CreateViewModel(source);
        await vm.RefreshNowAsync();
        Assert.Equal(3, vm.SettingsMembers.Count);

        source.Members.Add(fixture.Member(Guid.NewGuid(), "Dora", "dora@example.test", false, false));
        await vm.RefreshMembersCommand.ExecuteAsync(null);

        Assert.True(vm.IsMembersReady);
        Assert.Equal(4, vm.SettingsMembers.Count);
        Assert.Equal("Dora", vm.SettingsMembers[^1].Name);
        Assert.True(vm.CanRefreshMembers);
        Assert.False(vm.HasSettingsMembersMessage);
    }

    [Fact]
    public async Task Members_add_panel_filters_candidates_and_adds_human_and_agent()
    {
        var fixture = new MembersFixture();
        var source = fixture.CreateSource();
        var vm = fixture.CreateViewModel(source);
        var bob = fixture.Member(Guid.NewGuid(), "Bob", "bob@example.test", false, false);
        var coderAgent = fixture.Member(Guid.NewGuid(), "Coder", null, true, false, fixture.AliceId,
            new TaskerUserRights(true, false, true, false));
        source.Candidates = [fixture.Member(fixture.AliceId, "Alice", "alice@example.test", false, true), bob, coderAgent];
        source.Members = [source.Members[0]];
        source.AddHandler = (userId, rights) =>
        {
            var sourceUser = source.Candidates.Single(candidate => candidate.Id == userId);
            var added = new TaskerAdminUser(
                sourceUser.Id, sourceUser.Username, sourceUser.Kind, sourceUser.OwnerId, sourceUser.Email,
                sourceUser.IsAdmin, sourceUser.CreatedAt, sourceUser.Version, sourceUser.IsAgent,
                sourceUser.IsAgent ? rights : null);
            source.Members.Add(added);
            return Task.FromResult(added);
        };
        await vm.RefreshNowAsync();

        await vm.OpenAddProjectMemberCommand.ExecuteAsync(null);

        Assert.True(vm.IsMembersAddOpen);
        Assert.False(vm.IsMemberCandidatesLoading);
        Assert.Equal(["Bob", "Coder"], vm.VisibleMemberCandidates.Select(candidate => candidate.Name));
        Assert.True(vm.HasVisibleMemberCandidates);
        Assert.False(vm.ShowNoMemberCandidates);
        Assert.Equal("bob@example.test", vm.VisibleMemberCandidates[0].DetailText);
        Assert.Equal("Agent", vm.VisibleMemberCandidates[1].DetailText);
        Assert.Same(vm.AddProjectMemberCommand, vm.VisibleMemberCandidates[0].AddCommand);

        vm.MemberSearchQuery = "bob";
        Assert.Equal(["Bob"], vm.VisibleMemberCandidates.Select(candidate => candidate.Name));
        vm.MemberSearchQuery = "coder";
        Assert.Equal(["Coder"], vm.VisibleMemberCandidates.Select(candidate => candidate.Name));
        vm.MemberSearchQuery = "v@example";
        Assert.Empty(vm.VisibleMemberCandidates);
        Assert.True(vm.ShowNoMemberCandidates);
        vm.MemberSearchQuery = string.Empty;
        Assert.Equal(2, vm.VisibleMemberCandidates.Count);

        await vm.AddProjectMemberCommand.ExecuteAsync(vm.VisibleMemberCandidates[0]);

        var addBob = Assert.Single(source.Added);
        Assert.Equal(bob.Id, addBob.UserId);
        Assert.Null(addBob.Rights);
        Assert.False(vm.IsMembersAddOpen);
        Assert.False(vm.IsMembersBusy);
        Assert.True(vm.HasSettingsMembersMessage);
        Assert.False(vm.IsMembersMessageError);
        Assert.Equal("Member added", vm.SettingsMembersMessage);
        Assert.Equal(2, vm.SettingsMembers.Count);
        Assert.Contains(vm.SettingsMembers, member => member.Name == "Bob");

        await vm.OpenAddProjectMemberCommand.ExecuteAsync(null);
        Assert.Equal(["Coder"], vm.VisibleMemberCandidates.Select(candidate => candidate.Name));
        await vm.AddProjectMemberCommand.ExecuteAsync(vm.VisibleMemberCandidates[0]);

        Assert.Equal(2, source.Added.Count);
        var addCoder = source.Added[1];
        Assert.Equal(coderAgent.Id, addCoder.UserId);
        Assert.Equal(new TaskerUserRights(true, true, true, true), addCoder.Rights);
        Assert.Equal(3, vm.SettingsMembers.Count);
        var addedAgent = vm.SettingsMembers.Single(member => member.Name == "Coder");
        Assert.True(addedAgent.IsAgent);
        Assert.Equal("full access", addedAgent.RightsText);
        Assert.False(vm.IsMembersMessageError);
        Assert.Equal("Member added", vm.SettingsMembersMessage);
        Assert.Equal(2, source.CandidatesCalls);
    }

    [Fact]
    public async Task Members_add_and_candidate_errors_keep_panel_and_show_messages()
    {
        var fixture = new MembersFixture();
        var source = fixture.CreateSource();
        var vm = fixture.CreateViewModel(source);
        var bob = fixture.Member(Guid.NewGuid(), "Bob", "bob@example.test", false, false);
        source.Candidates = [bob, fixture.Member(Guid.NewGuid(), "Coder", null, true, false)];
        source.CandidatesHandler = (_, _) =>
            Task.FromException<IReadOnlyList<TaskerAdminUser>>(new TaskerApiException("offline"));
        await vm.RefreshNowAsync();

        await vm.OpenAddProjectMemberCommand.ExecuteAsync(null);

        Assert.True(vm.IsMembersAddOpen);
        Assert.False(vm.IsMemberCandidatesLoading);
        Assert.True(vm.HasMemberCandidatesError);
        Assert.Equal("Could not load users: offline", vm.MemberCandidatesErrorText);
        Assert.Empty(vm.VisibleMemberCandidates);
        Assert.False(vm.ShowNoMemberCandidates);

        source.CandidatesHandler = (_, _) => Task.FromResult<IReadOnlyList<TaskerAdminUser>>(source.Candidates);
        await vm.OpenAddProjectMemberCommand.ExecuteAsync(null);

        Assert.False(vm.HasMemberCandidatesError);
        Assert.Equal(2, vm.VisibleMemberCandidates.Count);
        var calls = 0;
        source.AddHandler = (_, _) =>
        {
            calls++;
            if (calls == 1)
            {
                throw new TaskerApiException("The task was changed", "entity.modified", 409);
            }

            var added = fixture.Member(bob.Id, "Bob", "bob@example.test", false, false);
            source.Members.Add(added);
            return Task.FromResult(added);
        };

        await vm.AddProjectMemberCommand.ExecuteAsync(vm.VisibleMemberCandidates[0]);

        Assert.True(vm.IsMembersAddOpen);
        Assert.False(vm.IsMembersBusy);
        Assert.True(vm.HasSettingsMembersMessage);
        Assert.True(vm.IsMembersMessageError);
        Assert.Contains("Someone else changed", vm.SettingsMembersMessage);
        Assert.Equal(3, vm.SettingsMembers.Count);
        Assert.Equal(1, calls);

        await vm.AddProjectMemberCommand.ExecuteAsync(vm.VisibleMemberCandidates[0]);

        Assert.False(vm.IsMembersMessageError);
        Assert.Equal("Member added", vm.SettingsMembersMessage);
        Assert.False(vm.IsMembersAddOpen);
        Assert.Equal(4, vm.SettingsMembers.Count);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Members_edit_agent_rights_busy_draft_cancel_and_save_refresh()
    {
        var fixture = new MembersFixture();
        var source = fixture.CreateSource();
        var vm = fixture.CreateViewModel(source);
        var coderId = fixture.CoderId;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<TaskerAdminUser>(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskerUserRights? sent = null;
        source.UpdateHandler = (userId, rights) =>
        {
            sent = rights;
            started.TrySetResult();
            return gate.Task.WaitAsync(TimeSpan.FromSeconds(5));
        };
        await vm.RefreshNowAsync();
        var coder = vm.SettingsMembers.Single(member => member.Name == "Coder");

        vm.EditProjectMemberRightsCommand.Execute(coder);

        Assert.True(vm.IsMemberRightsOpen);
        Assert.Equal("Rights of the agent “Coder”", vm.MemberRightsTitle);
        Assert.True(vm.MemberRightsEditTasks);
        Assert.False(vm.MemberRightsDeleteTasks);
        Assert.True(vm.MemberRightsConfigureProject);
        Assert.False(vm.MemberRightsManageSeries);

        vm.MemberRightsDeleteTasks = true;
        vm.MemberRightsManageSeries = true;
        vm.CancelMemberRightsCommand.Execute(null);
        Assert.False(vm.IsMemberRightsOpen);

        vm.EditProjectMemberRightsCommand.Execute(coder);
        Assert.False(vm.MemberRightsDeleteTasks);
        Assert.False(vm.MemberRightsManageSeries);
        vm.MemberRightsDeleteTasks = true;
        vm.MemberRightsManageSeries = true;
        var save = vm.SaveMemberRightsCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(vm.IsMembersBusy);
        Assert.False(vm.CanModifyMembers);
        Assert.False(vm.CanSaveMemberRights);
        Assert.True(vm.IsMemberRightsOpen);

        source.Members = source.Members
            .Select(member => member.Id == coderId
                ? member with { Rights = new TaskerUserRights(true, true, true, true) }
                : member)
            .ToList();
        gate.SetResult(new TaskerAdminUser(
            coderId, "Coder", "agent", fixture.AliceId, null, false,
            new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero), "u1", true,
            new TaskerUserRights(true, true, true, true)));
        await save.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(new TaskerUserRights(true, true, true, true), sent);
        Assert.False(vm.IsMemberRightsOpen);
        Assert.False(vm.IsMembersBusy);
        Assert.True(vm.CanModifyMembers);
        Assert.False(vm.IsMembersMessageError);
        Assert.Equal("Agent rights in the project changed", vm.SettingsMembersMessage);
        var updated = vm.SettingsMembers.Single(member => member.Name == "Coder");
        Assert.Equal("full access", updated.RightsText);
        Assert.Equal(new TaskerUserRights(true, true, true, true), updated.Rights);
        var call = Assert.Single(source.Updated);
        Assert.Equal(coderId, call.UserId);
        Assert.Equal(new TaskerUserRights(true, true, true, true), call.Rights);
    }

    [Fact]
    public async Task Members_rights_conflict_keeps_draft_and_retry_succeeds()
    {
        var fixture = new MembersFixture();
        var source = fixture.CreateSource();
        var vm = fixture.CreateViewModel(source);
        var attempts = 0;
        source.UpdateHandler = (_, rights) =>
        {
            attempts++;
            if (attempts == 1)
            {
                throw new TaskerApiException("Task was changed", "entity.modified", 409);
            }

            source.Members = source.Members
                .Select(member => member.Id == fixture.CoderId ? member with { Rights = rights } : member)
                .ToList();
            return Task.FromResult(fixture.Member(fixture.CoderId, "Coder", null, true, false, fixture.AliceId, rights));
        };
        await vm.RefreshNowAsync();
        var coder = vm.SettingsMembers.Single(member => member.Name == "Coder");
        vm.EditProjectMemberRightsCommand.Execute(coder);
        vm.MemberRightsDeleteTasks = true;

        await vm.SaveMemberRightsCommand.ExecuteAsync(null);

        Assert.Equal(1, attempts);
        Assert.True(vm.IsMemberRightsOpen);
        Assert.True(vm.MemberRightsDeleteTasks);
        Assert.True(vm.HasSettingsMembersMessage);
        Assert.True(vm.IsMembersMessageError);
        Assert.Contains("Someone else changed", vm.SettingsMembersMessage);
        Assert.False(vm.IsMembersBusy);

        await vm.SaveMemberRightsCommand.ExecuteAsync(null);

        Assert.Equal(2, attempts);
        Assert.False(vm.IsMemberRightsOpen);
        Assert.False(vm.IsMembersMessageError);
        Assert.Equal("Agent rights in the project changed", vm.SettingsMembersMessage);
        Assert.Equal("rights: 3 of 4", vm.SettingsMembers.Single(member => member.Name == "Coder").RightsText);
    }

    [Fact]
    public async Task Members_remove_confirmation_handles_last_person_conflict_and_success()
    {
        var fixture = new MembersFixture();
        var source = fixture.CreateSource();
        var vm = fixture.CreateViewModel(source);
        source.RemoveHandler = userId =>
        {
            if (userId == fixture.AliceId)
            {
                throw new TaskerApiException(
                    "The last person cannot be removed from the project",
                    "project.lastPerson",
                    409);
            }

            source.Members.RemoveAll(member => member.Id == userId);
            return Task.CompletedTask;
        };
        await vm.RefreshNowAsync();
        var alice = vm.SettingsMembers.Single(member => member.Name == "Alice");
        var coder = vm.SettingsMembers.Single(member => member.Name == "Coder");

        vm.RequestRemoveProjectMemberCommand.Execute(alice);

        Assert.True(vm.IsMemberRemoveConfirmOpen);
        Assert.Equal("Remove from project?", vm.MemberRemoveConfirmTitle);
        Assert.Equal("Alice will lose access to the project.", vm.MemberRemoveConfirmText);
        vm.CancelRemoveProjectMemberCommand.Execute(null);
        Assert.False(vm.IsMemberRemoveConfirmOpen);
        Assert.Empty(source.Removed);

        vm.RequestRemoveProjectMemberCommand.Execute(alice);
        await vm.ConfirmRemoveProjectMemberCommand.ExecuteAsync(null);

        Assert.Equal([alice.UserId], source.Removed);
        Assert.False(vm.IsMemberRemoveConfirmOpen);
        Assert.False(vm.IsMembersBusy);
        Assert.True(vm.HasSettingsMembersMessage);
        Assert.True(vm.IsMembersMessageError);
        Assert.Equal("Cannot remove the last human of the project", vm.SettingsMembersMessage);
        Assert.Equal(3, vm.SettingsMembers.Count);
        Assert.Contains(vm.SettingsMembers, member => member.Name == "Alice");

        vm.RequestRemoveProjectMemberCommand.Execute(vm.SettingsMembers.Single(member => member.Name == "Coder"));
        await vm.ConfirmRemoveProjectMemberCommand.ExecuteAsync(null);

        Assert.Equal([alice.UserId, coder.UserId], source.Removed);
        Assert.False(vm.IsMemberRemoveConfirmOpen);
        Assert.False(vm.IsMembersBusy);
        Assert.False(vm.IsMembersMessageError);
        Assert.Equal("Member removed", vm.SettingsMembersMessage);
        Assert.Equal(["Alice", "Bob"], vm.SettingsMembers.Select(member => member.Name));
        Assert.False(vm.IsMembersError);
        Assert.True(vm.IsMembersReady);
    }

    private sealed class MembersFixture
    {
        public Guid ProjectId { get; } = Guid.NewGuid();
        public Guid AliceId { get; } = Guid.NewGuid();
        public Guid CoderId { get; } = Guid.NewGuid();
        public Guid BobId { get; } = Guid.NewGuid();

        public List<TaskerAdminUser> Members { get; set; } = [];
        public List<TaskerAdminUser> Candidates { get; set; } = [];
        public int MembersCalls { get; set; }
        public int CandidatesCalls { get; set; }
        public List<(Guid UserId, TaskerUserRights? Rights)> Added { get; } = [];
        public List<(Guid UserId, TaskerUserRights Rights)> Updated { get; } = [];
        public List<Guid> Removed { get; } = [];

        public TaskerAdminUser Member(
            Guid id,
            string name,
            string? email,
            bool agent,
            bool admin,
            Guid? ownerId = null,
            TaskerUserRights? rights = null)
        {
            return new TaskerAdminUser(
                id,
                name,
                agent ? "agent" : "human",
                ownerId,
                email,
                admin,
                new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero),
                "u1",
                agent,
                agent ? rights ?? new TaskerUserRights(true, false, true, false) : null);
        }

        public MembersTestSource CreateSource()
        {
            Members =
            [
                Member(AliceId, "Alice", "alice@example.test", false, true),
                Member(CoderId, "Coder", null, true, false, AliceId, new TaskerUserRights(true, false, true, false)),
                Member(BobId, "Bob", "bob@example.test", false, false),
            ];
            return new MembersTestSource(this);
        }

        public MainWindowViewModel CreateViewModel(MembersTestSource source)
        {
            return new MainWindowViewModel(
                new DesktopSettings { Language = AppLanguage.En, Section = AppSection.Settings },
                new DesktopSettingsStore(Path.Combine(
                    Path.GetTempPath(), "tasker-desktop-members-" + Guid.NewGuid().ToString("N"), "desktop.json")),
                systemCulture: "en-US",
                workspaceSource: source,
                administrationSource: source,
                pollInterval: TimeSpan.FromHours(1),
                projectMembersSource: source);
        }

        public TaskerWorkspaceSnapshot Snapshot()
        {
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
                    new TaskerProjectStats(0, 0, 0, 0, 0, 0, 0),
                    []),
                null,
                new TaskerTaskListData([], [], [], []));
        }
    }

    private sealed class MembersTestSource : ITaskerWorkspaceSource, ITaskerAdministrationSource, ITaskerProjectMembersSource
    {
        private readonly MembersFixture _fixture;

        public MembersTestSource(MembersFixture fixture)
        {
            _fixture = fixture;
        }

        public List<TaskerAdminUser> Members
        {
            get => _fixture.Members;
            set => _fixture.Members = value;
        }

        public List<TaskerAdminUser> Candidates
        {
            get => _fixture.Candidates;
            set => _fixture.Candidates = value;
        }

        public int MembersCalls => _fixture.MembersCalls;
        public int CandidatesCalls => _fixture.CandidatesCalls;
        public List<(Guid UserId, TaskerUserRights? Rights)> Added => _fixture.Added;
        public List<(Guid UserId, TaskerUserRights Rights)> Updated => _fixture.Updated;
        public List<Guid> Removed => _fixture.Removed;

        public Func<string, Guid, CancellationToken, Task<IReadOnlyList<TaskerAdminUser>>>? MembersHandler { get; set; }
        public Func<string, CancellationToken, Task<IReadOnlyList<TaskerAdminUser>>>? CandidatesHandler { get; set; }
        public Func<Guid, TaskerUserRights?, Task<TaskerAdminUser>>? AddHandler { get; set; }
        public Func<Guid, TaskerUserRights, Task<TaskerAdminUser>>? UpdateHandler { get; set; }
        public Func<Guid, Task>? RemoveHandler { get; set; }

        public TaskerWorkspaceSnapshot Snapshot
        {
            get => _fixture.Snapshot();
            set { }
        }

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_fixture.Snapshot());
        }

        public Task<TaskerProjectSettings?> GetProjectSettingsAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<TaskerProjectSettings?>(new TaskerProjectSettings(
                new TaskerSettingsProject(projectId, "Tasker", DateTimeOffset.UtcNow, "p1"),
                [], [], [], [], [], [], []));
        }

        public Task<TaskerAdminData?> GetAdminDataAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<TaskerAdminData?>(new TaskerAdminData(null, [], []));
        }


        public Task<TaskerAdminUser> CreateAgentAsync(string workspaceKey, string username, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<TaskerAdminUser> UpdateAgentAsync(string workspaceKey, Guid agentId, string? username, TaskerUserRights? rights, string version, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DeleteAgentAsync(string workspaceKey, Guid agentId, string version, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<TaskerIssuedAgentToken> CreateAgentTokenAsync(string workspaceKey, Guid agentId, string name, DateTimeOffset? expiresAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task RevokeAgentTokenAsync(string workspaceKey, Guid agentId, Guid tokenId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<TaskerAdminUser> UpdateUserAsync(string workspaceKey, Guid userId, string? username, string? email, string version, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task ChangeUserPasswordAsync(string workspaceKey, Guid userId, string? currentPassword, string newPassword, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<TaskerAdminUser>> GetProjectMembersAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            _fixture.MembersCalls++;
            if (MembersHandler is not null)
            {
                return MembersHandler(workspaceKey, projectId, cancellationToken);
            }

            return Task.FromResult<IReadOnlyList<TaskerAdminUser>>(_fixture.Members.ToArray());
        }

        public Task<IReadOnlyList<TaskerAdminUser>> GetProjectMemberCandidatesAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            _fixture.CandidatesCalls++;
            if (CandidatesHandler is not null)
            {
                return CandidatesHandler(workspaceKey, cancellationToken);
            }

            return Task.FromResult<IReadOnlyList<TaskerAdminUser>>(_fixture.Candidates.ToArray());
        }

        public Task<TaskerAdminUser> AddProjectMemberAsync(
            string workspaceKey,
            Guid projectId,
            Guid userId,
            TaskerUserRights? rights,
            CancellationToken cancellationToken = default)
        {
            _fixture.Added.Add((userId, rights));
            if (AddHandler is not null)
            {
                return AddHandler(userId, rights);
            }

            var sourceUser = _fixture.Candidates.Single(candidate => candidate.Id == userId);
            var added = new TaskerAdminUser(
                sourceUser.Id, sourceUser.Username, sourceUser.Kind, sourceUser.OwnerId,
                sourceUser.Email, sourceUser.IsAdmin, sourceUser.CreatedAt, sourceUser.Version,
                sourceUser.IsAgent, sourceUser.IsAgent ? rights : null);
            _fixture.Members.Add(added);
            return Task.FromResult(added);
        }

        public Task<TaskerAdminUser> UpdateProjectMemberAsync(
            string workspaceKey,
            Guid projectId,
            Guid userId,
            TaskerUserRights rights,
            CancellationToken cancellationToken = default)
        {
            _fixture.Updated.Add((userId, rights));
            if (UpdateHandler is not null)
            {
                return UpdateHandler(userId, rights);
            }

            _fixture.Members = _fixture.Members
                .Select(member => member.Id == userId ? member with { Rights = rights } : member)
                .ToList();
            return Task.FromResult(_fixture.Member(userId, "Coder", null, true, false, _fixture.AliceId, rights));
        }

        public Task RemoveProjectMemberAsync(
            string workspaceKey,
            Guid projectId,
            Guid userId,
            CancellationToken cancellationToken = default)
        {
            _fixture.Removed.Add(userId);
            if (RemoveHandler is not null)
            {
                return RemoveHandler(userId);
            }

            _fixture.Members.RemoveAll(member => member.Id == userId);
            return Task.CompletedTask;
        }
    }
}
