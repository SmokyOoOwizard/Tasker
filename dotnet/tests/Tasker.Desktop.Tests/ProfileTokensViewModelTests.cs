using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;

namespace Tasker.Desktop.Tests;

public sealed class ProfileTokensViewModelTests : IDisposable
{
    private static readonly DateTimeOffset CreatedAt = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "tasker-desktop-profile-vm-" + Guid.NewGuid().ToString("N"));
    private readonly Guid _projectId = Guid.NewGuid();

    private DesktopSettingsStore NewStore() => new(Path.Combine(_directory, "desktop.json"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Local_profile_saves_the_local_name_and_never_requests_me_or_password()
    {
        var source = new ProfileTestSource
        {
            SnapshotFor = _ => LocalSnapshot(),
            AdminDataHandler = _ => LocalAdminData(),
        };
        var store = new LocalProfileTestStore { SystemName = "sys-user" };
        var vm = CreateLocalVm(source, AppSection.Tasks, store);
        await vm.RefreshNowAsync();

        vm.OpenProfileCommand.Execute(null);

        Assert.True(vm.IsProfileScreenVisible);
        Assert.True(vm.IsProfileSelected);
        Assert.True(vm.IsLocalProfileVisible);
        Assert.False(vm.IsServerProfileVisible);
        Assert.False(vm.IsAdminScreenVisible);
        Assert.Equal("Profile", vm.ProfileTitle);
        Assert.Equal(
            "Local Tasker folder. There is no account — the name is set locally and shown in edit locks.",
            vm.ProfileLead);
        Assert.Equal("Profile", vm.ProfileLocalTitle);
        Assert.Equal("Name", vm.ProfileLocalNameLabel);
        Assert.Equal("sys-user", vm.ProfileLocalName);
        Assert.Equal("Empty means the system user name: sys-user.", vm.ProfileLocalNameHint);
        Assert.Equal(
            "Account, email and password are available only on the server.",
            vm.ProfileLocalServerOnlyNote);
        Assert.False(vm.CanSaveLocalProfile);
        Assert.False(vm.CanResetLocalProfile);
        Assert.Empty(source.MeCalls);
        Assert.Empty(source.UpdateUserCalls);
        Assert.Empty(source.ChangePasswordCalls);
        Assert.Empty(source.AdminCalls);

        vm.ProfileLocalName = "  Ivan  ";
        Assert.True(vm.CanSaveLocalProfile);
        vm.SaveLocalProfileCommand.Execute(null);

        Assert.Equal("Ivan", store.ConfiguredName);
        Assert.Equal("Ivan", vm.ProfileLocalName);
        Assert.Equal("Name: Ivan", vm.ProfileLocalMessage);
        Assert.False(vm.IsProfileLocalMessageError);
        Assert.True(vm.CanResetLocalProfile);
        Assert.False(vm.CanSaveLocalProfile);

        vm.ResetLocalProfileCommand.Execute(null);

        Assert.Null(store.ConfiguredName);
        Assert.Equal("sys-user", vm.ProfileLocalName);
        Assert.Equal("Name: sys-user", vm.ProfileLocalMessage);
        Assert.False(vm.IsProfileLocalMessageError);
        Assert.False(vm.CanResetLocalProfile);

        vm.ProfileLocalName = new string('x', 101);
        vm.SaveLocalProfileCommand.Execute(null);
        Assert.True(vm.IsProfileLocalMessageError);
        Assert.Equal("The name must be at most 100 characters.", vm.ProfileLocalMessage);
        Assert.Null(store.ConfiguredName);

        store.SaveFailure = new IOException("disk full");
        vm.ProfileLocalName = "Bob";
        vm.SaveLocalProfileCommand.Execute(null);
        Assert.True(vm.IsProfileLocalMessageError);
        Assert.Equal("Could not save the name: disk full", vm.ProfileLocalMessage);
        Assert.Equal("Bob", vm.ProfileLocalName);
        Assert.True(vm.CanSaveLocalProfile);

        Assert.Empty(source.MeCalls);
        Assert.Empty(source.UpdateUserCalls);
        Assert.Empty(source.ChangePasswordCalls);
        Assert.Empty(source.AdminCalls);
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Server_profile_loads_me_and_saves_name_and_email_with_the_version_from_me()
    {
        var source = new ProfileTestSource
        {
            SnapshotFor = _ => ServerSnapshot("s1"),
            MeHandler = (_, _) => Task.FromResult<TaskerAdminUser?>(Me()),
        };
        var versions = new List<string>();
        source.UpdateUserHandler = (_, _, username, email, version) =>
        {
            versions.Add(version);
            return Task.FromResult(Me(username: username ?? "artem", email: email ?? "artem@example.com", version: "u2"));
        };
        var vm = CreateServerVm(source, ["s1"], AppSection.Tasks);
        await vm.RefreshNowAsync();

        vm.OpenProfileCommand.Execute(null);
        await WaitUntilAsync(() => vm.IsProfileReady);
        await vm.RefreshProfileCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => vm.IsProfileReady);

        Assert.True(vm.IsProfileScreenVisible);
        Assert.True(vm.IsServerProfileVisible);
        Assert.False(vm.IsLocalProfileVisible);
        Assert.Equal(["srv://s1", "srv://s1"], source.MeCalls);
        Assert.Empty(source.UpdateUserCalls);
        Assert.Equal("Account on the server “Work server” · tasker.example.com", vm.ProfileLead);
        Assert.Equal("artem", vm.ProfileDisplayName);
        Assert.Equal("A", vm.ProfileAvatarLetter);
        Assert.Equal("Administrator", vm.ProfileAdminLabel);
        Assert.True(vm.ProfileIsAdmin);
        Assert.Equal("artem@example.com · on Tasker since December 14, 2026", vm.ProfileSinceText);
        Assert.Equal("artem", vm.ProfileUsernameDraft);
        Assert.Equal("artem@example.com", vm.ProfileEmailDraft);
        Assert.False(vm.CanSaveProfile);
        Assert.Equal("Save", vm.ProfileSaveLabel);
        Assert.Equal("Change password", vm.ProfilePasswordTitle);
        Assert.Equal("At least 8 characters. After the password changes, other devices will be signed out of Tasker.", vm.ProfilePasswordHint);

        vm.ProfileUsernameDraft = "  Artem  ";
        vm.ProfileEmailDraft = "  artem2@example.com  ";
        Assert.True(vm.CanSaveProfile);
        await vm.SaveProfileCommand.ExecuteAsync(null);

        Assert.False(vm.IsProfileBusy);
        Assert.Equal(["u1"], versions);
        var call = Assert.Single(source.UpdateUserCalls);
        Assert.Equal("srv://s1", call.WorkspaceKey);
        Assert.Equal(Me().Id, call.UserId);
        Assert.Equal("Artem", call.Username);
        Assert.Equal("artem2@example.com", call.Email);
        Assert.Equal("u1", call.Version);
        Assert.Equal("Profile saved.", vm.ProfileMessage);
        Assert.True(vm.HasProfileMessage);
        Assert.False(vm.IsProfileMessageError);
        Assert.Equal("Artem", vm.ProfileDisplayName);
        Assert.Equal("Artem", vm.ProfileUsernameDraft);
        Assert.Equal("artem2@example.com", vm.ProfileEmailDraft);
        Assert.False(vm.CanSaveProfile);

        source.UpdateUserHandler = (_, _, username, email, version) =>
        {
            versions.Add(version);
            return Task.FromResult(Me(username: username ?? "Artem", email: email ?? "artem2@example.com", version: "u3"));
        };
        vm.ProfileEmailDraft = "artem3@example.com";
        await vm.SaveProfileCommand.ExecuteAsync(null);

        Assert.Equal(["u1", "u2"], versions);
        Assert.Contains("artem3@example.com", vm.ProfileSinceText);
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Server_profile_409_refreshes_me_and_keeps_the_draft_for_a_retry()
    {
        var currentMe = Me();
        var attempts = 0;
        var versions = new List<string>();
        var source = new ProfileTestSource
        {
            SnapshotFor = _ => ServerSnapshot("s1"),
            MeHandler = (_, _) => Task.FromResult<TaskerAdminUser?>(currentMe),
        };
        source.UpdateUserHandler = (_, _, username, email, version) =>
        {
            attempts++;
            versions.Add(version);
            if (attempts == 1)
            {
                currentMe = currentMe with { Email = "other@example.com", Version = "u2" };
                return Task.FromException<TaskerAdminUser>(
                    new TaskerApiException("The user was changed", "entity.modified", 409));
            }

            return Task.FromResult(currentMe with
            {
                Username = username ?? currentMe.Username,
                Email = email ?? currentMe.Email,
                Version = "u3",
            });
        };
        var vm = CreateServerVm(source, ["s1"], AppSection.Profile);
        await vm.RefreshNowAsync();
        await WaitUntilAsync(() => vm.IsProfileReady);

        vm.ProfileUsernameDraft = "Artem";
        vm.ProfileEmailDraft = "new@example.com";
        await vm.SaveProfileCommand.ExecuteAsync(null);

        Assert.Equal(1, attempts);
        Assert.True(vm.IsProfileMessageError);
        Assert.Equal(
            "Someone else changed this item. Fresh data loaded — check the draft and try again.",
            vm.ProfileMessage);
        Assert.Equal("Artem", vm.ProfileUsernameDraft);
        Assert.Equal("new@example.com", vm.ProfileEmailDraft);
        Assert.True(vm.CanSaveProfile);
        Assert.Equal(2, source.MeCalls.Count);
        Assert.Contains("other@example.com", vm.ProfileSinceText);
        Assert.False(vm.IsProfileBusy);

        await vm.SaveProfileCommand.ExecuteAsync(null);

        Assert.Equal(2, attempts);
        Assert.Equal(["u1", "u2"], versions);
        Assert.False(vm.IsProfileMessageError);
        Assert.Equal("Profile saved.", vm.ProfileMessage);
        Assert.Equal("Artem", vm.ProfileDisplayName);
        Assert.Equal("new@example.com", vm.ProfileEmailDraft);
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Server_profile_maps_401_403_and_429_to_localized_messages_and_preserves_the_draft()
    {
        var cases = new (int Status, string Code, string Expected)[]
        {
            (401, "auth.required", "The session has expired. Sign in again."),
            (403, "user.adminOnly", "You do not have permission to do this."),
            (429, "auth.tooManyAttempts", "Too many sign-in attempts. Try again later."),
        };
        foreach (var item in cases)
        {
            var source = new ProfileTestSource
            {
                SnapshotFor = _ => ServerSnapshot("s1"),
                MeHandler = (_, _) => Task.FromResult<TaskerAdminUser?>(Me()),
            };
            source.UpdateUserHandler = (_, _, _, _, _) => Task.FromException<TaskerAdminUser>(
                new TaskerApiException("Server error", item.Code, item.Status));
            var vm = CreateServerVm(source, ["s1"], AppSection.Profile);
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => vm.IsProfileReady);

            vm.ProfileUsernameDraft = "Artem";
            vm.ProfileEmailDraft = "new@example.com";
            await vm.SaveProfileCommand.ExecuteAsync(null);

            Assert.True(vm.IsProfileMessageError);
            Assert.Equal(item.Expected, vm.ProfileMessage);
            Assert.Equal("Artem", vm.ProfileUsernameDraft);
            Assert.Equal("new@example.com", vm.ProfileEmailDraft);
            Assert.True(vm.CanSaveProfile);
            Assert.False(vm.IsProfileBusy);
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_profile_password_validates_and_changes_the_password()
    {
        var source = new ProfileTestSource
        {
            SnapshotFor = _ => ServerSnapshot("s1"),
            MeHandler = (_, _) => Task.FromResult<TaskerAdminUser?>(Me()),
            ChangePasswordHandler = (_, _, _, _) => Task.CompletedTask,
        };
        var vm = CreateServerVm(source, ["s1"], AppSection.Profile);
        await vm.RefreshNowAsync();
        await WaitUntilAsync(() => vm.IsProfileReady);

        Assert.False(vm.CanChangePassword);
        vm.ProfilePasswordCurrent = "old-password";
        vm.ProfilePasswordNew = "new-password";
        vm.ProfilePasswordRepeat = "different-password";
        Assert.True(vm.CanChangePassword);
        await vm.ChangeProfilePasswordCommand.ExecuteAsync(null);

        Assert.Empty(source.ChangePasswordCalls);
        Assert.True(vm.IsProfilePasswordMessageError);
        Assert.Equal("The new passwords do not match", vm.ProfilePasswordMessage);
        Assert.Equal("old-password", vm.ProfilePasswordCurrent);
        Assert.Equal("new-password", vm.ProfilePasswordNew);
        Assert.Equal("different-password", vm.ProfilePasswordRepeat);

        vm.ProfilePasswordNew = "short";
        vm.ProfilePasswordRepeat = "short";
        await vm.ChangeProfilePasswordCommand.ExecuteAsync(null);

        Assert.Empty(source.ChangePasswordCalls);
        Assert.True(vm.IsProfilePasswordMessageError);
        Assert.Equal("At least 8 characters", vm.ProfilePasswordMessage);
        Assert.Equal("short", vm.ProfilePasswordNew);

        vm.ProfilePasswordNew = "new-password";
        vm.ProfilePasswordRepeat = "new-password";
        await vm.ChangeProfilePasswordCommand.ExecuteAsync(null);

        var call = Assert.Single(source.ChangePasswordCalls);
        Assert.Equal("srv://s1", call.WorkspaceKey);
        Assert.Equal(Me().Id, call.UserId);
        Assert.Equal("old-password", call.CurrentPassword);
        Assert.Equal("new-password", call.NewPassword);
        Assert.False(vm.IsProfilePasswordMessageError);
        Assert.Equal("Password changed. Other sessions have been ended.", vm.ProfilePasswordMessage);
        Assert.True(vm.HasProfilePasswordMessage);
        Assert.Equal(string.Empty, vm.ProfilePasswordCurrent);
        Assert.Equal(string.Empty, vm.ProfilePasswordNew);
        Assert.Equal(string.Empty, vm.ProfilePasswordRepeat);
        Assert.False(vm.CanChangePassword);
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Server_profile_password_maps_server_errors_and_preserves_the_fields()
    {
        var cases = new (int Status, string Code, string Expected)[]
        {
            (400, "user.currentPasswordIncorrect", "The current password is incorrect."),
            (429, "auth.tooManyAttempts", "Too many sign-in attempts. Try again later."),
            (401, "auth.required", "The session has expired. Sign in again."),
            (403, "user.adminOnly", "You do not have permission to do this."),
        };
        foreach (var item in cases)
        {
            var source = new ProfileTestSource
            {
                SnapshotFor = _ => ServerSnapshot("s1"),
                MeHandler = (_, _) => Task.FromResult<TaskerAdminUser?>(Me()),
            };
            source.ChangePasswordHandler = (_, _, _, _) => Task.FromException(
                new TaskerApiException("Server error", item.Code, item.Status));
            var vm = CreateServerVm(source, ["s1"], AppSection.Profile);
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => vm.IsProfileReady);
            vm.ProfilePasswordCurrent = "old-password";
            vm.ProfilePasswordNew = "new-password";
            vm.ProfilePasswordRepeat = "new-password";

            await vm.ChangeProfilePasswordCommand.ExecuteAsync(null);

            Assert.True(vm.IsProfilePasswordMessageError);
            Assert.Equal(item.Expected, vm.ProfilePasswordMessage);
            Assert.Equal("old-password", vm.ProfilePasswordCurrent);
            Assert.Equal("new-password", vm.ProfilePasswordNew);
            Assert.Equal("new-password", vm.ProfilePasswordRepeat);
            Assert.Single(source.ChangePasswordCalls);
            await vm.DisposeAsync();
        }
    }

    [Fact]
    public async Task Server_profile_without_login_shows_the_tsk303_gate_and_does_not_request_me()
    {
        var source = new ProfileTestSource
        {
            SnapshotFor = _ => ServerGateSnapshot("s1"),
            MeHandler = (_, _) => throw new InvalidOperationException("me must not be requested behind the gate"),
        };
        var vm = CreateServerVm(source, ["s1"], AppSection.Profile);
        await vm.RefreshNowAsync();

        Assert.True(vm.IsServerGateVisible);
        Assert.True(vm.ServerGateNeedsLogin);
        Assert.Equal("Sign in to the server", vm.ServerGateTitle);
        Assert.Empty(source.MeCalls);
        Assert.False(vm.IsProfileReady);
        Assert.False(vm.IsProfileError);
        Assert.False(vm.IsProfileLoading);

        vm.ServerGateLoginCommand.Execute(null);
        Assert.True(vm.IsServerLoginMode);
        Assert.True(vm.IsServersOverlayOpen);
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Server_profile_reloads_when_the_server_tab_changes()
    {
        var source = new ProfileTestSource
        {
            SnapshotFor = path => ServerSnapshot(ServerIdOf(path)),
            MeHandler = (workspaceKey, _) => Task.FromResult<TaskerAdminUser?>(
                Me(
                    username: workspaceKey == "srv://s2" ? "second-user" : "first-user",
                    email: workspaceKey == "srv://s2" ? "second@example.com" : "first@example.com")),
        };
        var vm = CreateServerVm(source, ["s1", "s2"], AppSection.Profile);
        await vm.RefreshNowAsync();
        await WaitUntilAsync(() => vm.IsProfileReady && vm.ProfileDisplayName == "first-user");

        Assert.Equal(["srv://s1"], source.MeCalls);
        Assert.Equal("Account on the server “Work server” · tasker.example.com", vm.ProfileLead);

        await ((IAsyncRelayCommand)vm.SourceTabs[1].ActivateCommand!).ExecuteAsync(null);
        await WaitUntilAsync(() => vm.IsProfileReady && vm.ProfileDisplayName == "second-user");

        Assert.Equal(["srv://s1", "srv://s2"], source.MeCalls);
        Assert.Equal("second-user", vm.ProfileUsernameDraft);
        Assert.Equal("second@example.com", vm.ProfileEmailDraft);
        Assert.Equal("Account on the server “Second server” · second.example.com", vm.ProfileLead);
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Server_admin_tokens_lists_agents_and_issues_with_agent_name_and_expiry_choice()
    {
        var coderId = Guid.NewGuid();
        var reviewerId = Guid.NewGuid();
        var agents = new List<TaskerAdminAgent>
        {
            new(coderId, "Coder", CreatedAt, "a1", null, []),
            new(reviewerId, "Reviewer", CreatedAt, "a2", null, []),
        };
        var source = new ProfileTestSource
        {
            SnapshotFor = _ => ServerSnapshot("s1"),
            AdminDataHandler = _ => new TaskerAdminData(Me(), [], agents.ToArray(), TokensAvailable: true),
        };
        source.CreateTokenHandler = (_, agentId, name, expiresAt) =>
        {
            var info = new TaskerAgentToken(
                Guid.NewGuid(),
                agentId,
                name,
                "tsk_new",
                new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero),
                expiresAt,
                null,
                null);
            var index = agents.FindIndex(agent => agent.Id == agentId);
            agents[index] = agents[index] with { Tokens = [.. agents[index].Tokens, info] };
            return Task.FromResult(new TaskerIssuedAgentToken("tsk_new_secret_value", info));
        };
        var vm = CreateServerVm(source, ["s1"], AppSection.Admin);
        await vm.RefreshNowAsync();
        await WaitUntilAsync(() => vm.IsAdminReady);

        Assert.Equal(["Users", "Agents", "Agent tokens"], vm.AdminSections.Select(section => section.Title));
        var section = vm.AdminSections[2];
        Assert.Equal("Agent tokens", section.Title);
        Assert.Equal(
            "A token gives an agent access to the server over MCP. The agent sees only projects it is a member of.",
            section.Hint);
        Assert.Empty(section.Rows);
        var action = Assert.Single(section.Actions);
        Assert.Equal("Issue token", action.Label);
        Assert.Equal("Issue token", action.AutomationName);
        Assert.True(action.IsPrimary);
        Assert.True(action.IsEnabled);
        Assert.Same(vm.BeginIssueAdminTokenCommand, action.Command);
        Assert.Empty(source.CreateTokenCalls);

        vm.BeginIssueAdminTokenCommand.Execute(null);

        Assert.True(vm.IsAdminTokenDialogOpen);
        Assert.Equal("Issue token", vm.AdminDialogTitle);
        Assert.Equal("Agent", vm.AdminTokenAgentLabel);
        Assert.Equal(["Coder", "Reviewer"], vm.AdminTokenAgents.Select(option => option.Label));
        Assert.Equal(coderId, vm.SelectedAdminTokenAgent!.Id);
        Assert.Equal(["No expiry", "30 days", "90 days", "1 year"], vm.AdminTokenLifetimes.Select(option => option.Label));
        Assert.Equal(new int?[] { null, 30, 90, 365 }, vm.AdminTokenLifetimes.Select(option => option.Days));
        Assert.False(vm.CanSubmitAdminDialog);

        vm.AdminTokenNameDraft = "Laptop";
        vm.SelectedAdminTokenAgent = vm.AdminTokenAgents.Single(option => option.Id == reviewerId);
        vm.SelectedAdminTokenLifetime = vm.AdminTokenLifetimes.Single(option => option.Days == 90);
        Assert.True(vm.CanSubmitAdminDialog);
        var before = DateTimeOffset.UtcNow;
        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.False(vm.IsAdminDialogOpen);
        var call = Assert.Single(source.CreateTokenCalls);
        Assert.Equal("srv://s1", call.WorkspaceKey);
        Assert.Equal(reviewerId, call.AgentId);
        Assert.Equal("Laptop", call.Name);
        Assert.NotNull(call.ExpiresAt);
        Assert.InRange(
            call.ExpiresAt!.Value - before,
            TimeSpan.FromDays(90) - TimeSpan.FromMinutes(1),
            TimeSpan.FromDays(90) + TimeSpan.FromMinutes(1));
        Assert.Equal(2, source.AdminCalls.Count);
        Assert.True(vm.HasAdminIssuedToken);
        Assert.Equal("tsk_new_secret_value", vm.AdminIssuedTokenValue);
        Assert.Equal("Token “Laptop” issued.", vm.AdminIssuedTokenTitle);
        Assert.Equal("Copy it now: it will not be shown again.", vm.AdminIssuedTokenCopyNowHint);
        string? copied = null;
        vm.CopyTextRequested += text => copied = text;
        vm.CopyAdminIssuedTokenCommand.Execute(null);
        Assert.Equal("tsk_new_secret_value", copied);
        vm.DismissAdminIssuedTokenCommand.Execute(null);
        Assert.False(vm.HasAdminIssuedToken);
        Assert.Equal(string.Empty, vm.AdminIssuedTokenValue);
        var issuedRow = vm.AdminSections[2].Rows.Single(row => row.Title == "Reviewer · Laptop");
        Assert.Contains("tsk_new… · Active · valid until ", issuedRow.Subtitle);
        Assert.Contains("2027", issuedRow.Subtitle);
        Assert.Contains("2026", issuedRow.Meta);

        // The second dialog starts from the first agent and the indefinite lifetime.
        vm.BeginIssueAdminTokenCommand.Execute(null);
        Assert.Equal("No expiry", vm.SelectedAdminTokenLifetime!.Label);
        Assert.Equal("Coder", vm.SelectedAdminTokenAgent!.Label);
        vm.AdminTokenNameDraft = "CI";
        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        var second = source.CreateTokenCalls[1];
        Assert.Equal(coderId, second.AgentId);
        Assert.Equal("CI", second.Name);
        Assert.Null(second.ExpiresAt);
        Assert.Contains(" · no expiry", vm.AdminSections[2].Rows.Single(row => row.Title == "Coder · CI").Subtitle);
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Server_admin_token_403_keeps_the_dialog_and_draft_and_allows_a_retry()
    {
        var coderId = Guid.NewGuid();
        var agents = new List<TaskerAdminAgent>
        {
            new(coderId, "Coder", CreatedAt, "a1", null, []),
        };
        var source = new ProfileTestSource
        {
            SnapshotFor = _ => ServerSnapshot("s1"),
            AdminDataHandler = _ => new TaskerAdminData(Me(), [], agents.ToArray(), TokensAvailable: true),
        };
        var attempts = 0;
        source.CreateTokenHandler = (_, agentId, name, expiresAt) =>
        {
            attempts++;
            if (attempts == 1)
            {
                return Task.FromException<TaskerIssuedAgentToken>(
                    new TaskerApiException("Only an administrator can do this", "user.adminOnly", 403));
            }

            var info = new TaskerAgentToken(
                Guid.NewGuid(),
                agentId,
                name,
                "tsk_new",
                new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero),
                expiresAt,
                null,
                null);
            agents[0] = agents[0] with { Tokens = [info] };
            return Task.FromResult(new TaskerIssuedAgentToken("tsk_secret", info));
        };
        var vm = CreateServerVm(source, ["s1"], AppSection.Admin);
        await vm.RefreshNowAsync();
        await WaitUntilAsync(() => vm.IsAdminReady);
        vm.BeginIssueAdminTokenCommand.Execute(null);
        vm.AdminTokenNameDraft = "Laptop";
        vm.SelectedAdminTokenLifetime = vm.AdminTokenLifetimes.Single(option => option.Days == 30);

        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.True(vm.IsAdminTokenDialogOpen);
        Assert.True(vm.HasAdminDialogError);
        Assert.Equal(
            "Could not issue the token: not enough rights. Only a server administrator can issue agent tokens.",
            vm.AdminDialogError);
        Assert.Equal("Laptop", vm.AdminTokenNameDraft);
        Assert.Equal(30, vm.SelectedAdminTokenLifetime!.Days);
        Assert.Equal(coderId, vm.SelectedAdminTokenAgent!.Id);
        Assert.True(vm.CanSubmitAdminDialog);
        Assert.False(vm.IsAdminBusy);
        Assert.False(vm.HasAdminIssuedToken);
        Assert.Single(source.CreateTokenCalls);
        Assert.Single(source.AdminCalls);

        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.False(vm.IsAdminDialogOpen);
        Assert.False(vm.HasAdminDialogError);
        Assert.True(vm.HasAdminIssuedToken);
        Assert.Equal("tsk_secret", vm.AdminIssuedTokenValue);
        Assert.Equal(2, source.CreateTokenCalls.Count);
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Server_admin_token_409_refreshes_the_list_and_keeps_the_dialog_and_draft()
    {
        var coderId = Guid.NewGuid();
        var reviewerId = Guid.NewGuid();
        var agents = new List<TaskerAdminAgent>
        {
            new(coderId, "Coder", CreatedAt, "a1", null, []),
            new(reviewerId, "Reviewer", CreatedAt, "a2", null, []),
        };
        var source = new ProfileTestSource
        {
            SnapshotFor = _ => ServerSnapshot("s1"),
            AdminDataHandler = _ => new TaskerAdminData(Me(), [], agents.ToArray(), TokensAvailable: true),
        };
        var attempts = 0;
        source.CreateTokenHandler = (_, agentId, name, expiresAt) =>
        {
            attempts++;
            if (attempts == 1)
            {
                agents.RemoveAll(agent => agent.Id == agentId);
                return Task.FromException<TaskerIssuedAgentToken>(
                    new TaskerApiException("The agent was changed", "entity.modified", 409));
            }

            var info = new TaskerAgentToken(
                Guid.NewGuid(),
                agentId,
                name,
                "tsk_new",
                new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero),
                expiresAt,
                null,
                null);
            var index = agents.FindIndex(agent => agent.Id == agentId);
            agents[index] = agents[index] with { Tokens = [info] };
            return Task.FromResult(new TaskerIssuedAgentToken("tsk_secret", info));
        };
        var vm = CreateServerVm(source, ["s1"], AppSection.Admin);
        await vm.RefreshNowAsync();
        await WaitUntilAsync(() => vm.IsAdminReady);
        vm.BeginIssueAdminTokenCommand.Execute(null);
        vm.AdminTokenNameDraft = "Laptop";
        vm.SelectedAdminTokenLifetime = vm.AdminTokenLifetimes.Single(option => option.Days == 30);

        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.True(vm.IsAdminTokenDialogOpen);
        Assert.True(vm.HasAdminDialogError);
        Assert.Equal(
            "The agent was changed or deleted. The list has been refreshed — choose the agent again.",
            vm.AdminDialogError);
        Assert.Equal("Laptop", vm.AdminTokenNameDraft);
        Assert.Equal(30, vm.SelectedAdminTokenLifetime!.Days);
        Assert.Equal(2, source.AdminCalls.Count);
        Assert.Equal(["Reviewer"], vm.AdminTokenAgents.Select(option => option.Label));
        Assert.Null(vm.SelectedAdminTokenAgent);
        Assert.False(vm.CanSubmitAdminDialog);
        Assert.True(vm.IsAdminTokenDialogOpen);

        vm.SelectedAdminTokenAgent = vm.AdminTokenAgents.Single();
        Assert.True(vm.CanSubmitAdminDialog);
        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.False(vm.IsAdminDialogOpen);
        Assert.False(vm.HasAdminDialogError);
        Assert.Equal(2, attempts);
        Assert.Equal(reviewerId, source.CreateTokenCalls[1].AgentId);
        Assert.Equal("Laptop", source.CreateTokenCalls[1].Name);
        Assert.True(vm.HasAdminIssuedToken);
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Server_admin_token_revoke_403_stays_in_the_confirmation_dialog()
    {
        var coderId = Guid.NewGuid();
        var tokenId = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
        var agents = new List<TaskerAdminAgent>
        {
            new(
                coderId,
                "Coder",
                createdAt,
                "a1",
                null,
                [new TaskerAgentToken(tokenId, coderId, "Claude", "tsk_abc", createdAt, null, null, null)]),
        };
        var source = new ProfileTestSource
        {
            SnapshotFor = _ => ServerSnapshot("s1"),
            AdminDataHandler = _ => new TaskerAdminData(Me(), [], agents.ToArray(), TokensAvailable: true),
        };
        var attempts = 0;
        source.RevokeTokenHandler = (_, agentId, id) =>
        {
            attempts++;
            if (attempts == 1)
            {
                return Task.FromException(
                    new TaskerApiException("Only an administrator can do this", "user.adminOnly", 403));
            }

            var index = agents.FindIndex(agent => agent.Id == agentId);
            agents[index] = agents[index] with
            {
                Tokens = agents[index].Tokens.Select(token => token.Id == id ? token with { RevokedAt = createdAt } : token).ToArray(),
            };
            return Task.CompletedTask;
        };
        var vm = CreateServerVm(source, ["s1"], AppSection.Admin);
        await vm.RefreshNowAsync();
        await WaitUntilAsync(() => vm.IsAdminReady);

        vm.BeginRevokeAdminTokenCommand.Execute(tokenId);
        Assert.True(vm.IsAdminRevokeDialogOpen);
        Assert.Equal(
            "Revoke token “Claude”? An agent using it will lose access immediately.",
            vm.AdminRevokeBody);
        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.True(vm.IsAdminRevokeDialogOpen);
        Assert.True(vm.HasAdminDialogError);
        Assert.Equal("Could not revoke the token: not enough rights.", vm.AdminDialogError);
        Assert.True(vm.CanSubmitAdminDialog);
        Assert.Single(source.RevokeTokenCalls);

        await vm.SubmitAdminDialogCommand.ExecuteAsync(null);

        Assert.False(vm.IsAdminDialogOpen);
        Assert.False(vm.HasAdminDialogError);
        Assert.Equal("Token “Claude” revoked", vm.AdminActionMessage);
        Assert.Equal(2, source.RevokeTokenCalls.Count);
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Server_admin_tokens_reload_when_the_server_tab_changes()
    {
        var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var source = new ProfileTestSource
        {
            SnapshotFor = path => ServerSnapshot(ServerIdOf(path)),
            AdminDataHandler = workspaceKey =>
            {
                var agentId = workspaceKey == "srv://s2" ? secondId : firstId;
                var agentName = workspaceKey == "srv://s2" ? "Second agent" : "First agent";
                var token = new TaskerAgentToken(
                    Guid.NewGuid(),
                    agentId,
                    workspaceKey == "srv://s2" ? "Second token" : "First token",
                    "tsk_" + (workspaceKey == "srv://s2" ? "second" : "first"),
                    createdAt,
                    null,
                    null,
                    null);
                return new TaskerAdminData(
                    Me(),
                    [],
                    [new TaskerAdminAgent(agentId, agentName, createdAt, "a1", null, [token])],
                    TokensAvailable: true);
            },
        };
        var vm = CreateServerVm(source, ["s1", "s2"], AppSection.Admin);
        await vm.RefreshNowAsync();
        await WaitUntilAsync(() => vm.IsAdminReady &&
            vm.AdminSections.Any(section => section.Rows.Any(row => row.Title == "First agent · First token")));

        Assert.Equal(["srv://s1"], source.AdminCalls);

        await ((IAsyncRelayCommand)vm.SourceTabs[1].ActivateCommand!).ExecuteAsync(null);
        await WaitUntilAsync(() => vm.IsAdminReady &&
            vm.AdminSections.Any(section => section.Rows.Any(row => row.Title == "Second agent · Second token")));

        Assert.Equal(["srv://s1", "srv://s2"], source.AdminCalls);
        Assert.DoesNotContain(
            vm.AdminSections.SelectMany(section => section.Rows),
            row => row.Title == "First agent · First token");
        await vm.DisposeAsync();
    }

    [Fact]
    public async Task Local_admin_panel_shows_the_tokens_server_only_hint_without_token_requests()
    {
        var source = new ProfileTestSource
        {
            SnapshotFor = _ => LocalSnapshot(),
            AdminDataHandler = _ => LocalAdminData(),
        };
        var vm = CreateLocalVm(source, AppSection.Admin, new LocalProfileTestStore());
        await vm.RefreshNowAsync();
        await WaitUntilAsync(() => vm.IsAdminReady);

        Assert.Equal(["Users", "Agents", "Agent tokens"], vm.AdminSections.Select(section => section.Title));
        var tokens = vm.AdminSections[2];
        Assert.Equal("Agent tokens", tokens.Title);
        Assert.Equal("Tokens are available only on the server.", tokens.EmptyText);
        Assert.Equal(string.Empty, tokens.Hint);
        Assert.Empty(tokens.Actions);
        Assert.Empty(tokens.Rows);
        Assert.Empty(source.CreateTokenCalls);
        Assert.Empty(source.RevokeTokenCalls);
        Assert.Empty(source.MeCalls);
        Assert.Empty(source.UpdateUserCalls);
        Assert.Empty(source.ChangePasswordCalls);
        Assert.Single(source.AdminCalls);
        await vm.DisposeAsync();
    }

    private MainWindowViewModel CreateLocalVm(
        ProfileTestSource source,
        AppSection section,
        ILocalProfileStore localProfile)
    {
        return new MainWindowViewModel(
            new DesktopSettings { Language = AppLanguage.En, Section = section },
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            pollInterval: TimeSpan.FromHours(1),
            administrationSource: source,
            localProfile: localProfile);
    }

    private MainWindowViewModel CreateServerVm(
        ProfileTestSource source,
        string[] serverIds,
        AppSection section)
    {
        var profiles = serverIds.Select(id => new ServerProfile
        {
            Id = id,
            Name = id == "s1" ? "Work server" : "Second server",
            Url = id == "s1" ? "https://tasker.example.com" : "https://second.example.com",
        }).ToArray();
        var hub = new ServerHub(new InMemoryServerTokenStore());
        foreach (var profile in profiles)
        {
            hub.Upsert(profile);
        }

        var settings = new DesktopSettings
        {
            Language = AppLanguage.En,
            Section = section,
            Servers = profiles,
            SourceTabs = serverIds
                .Select(id => new SourceTabState
                {
                    Id = "tab-" + id,
                    Kind = SourceTabKind.Server,
                    Title = id == "s1" ? "Work server" : "Second server",
                    ServerId = id,
                })
                .ToArray(),
            ActiveSourceTabId = "tab-" + serverIds[0],
        };
        return new MainWindowViewModel(
            settings,
            NewStore(),
            systemCulture: "en-US",
            workspaceSource: source,
            pollInterval: TimeSpan.FromHours(1),
            administrationSource: source,
            serverHub: hub);
    }

    private TaskerWorkspaceSnapshot LocalSnapshot()
    {
        return new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            null,
            null,
            "local-key",
            Path.Combine(_directory, "Local"),
            "open",
            null,
            [new TaskerProjectSummary(_projectId, "Local project", "v1")],
            new TaskerProjectDetails(
                _projectId,
                "Local project",
                "v1",
                new TaskerProjectStats(0, 0, 0, 0, 0, 0, 0),
                []),
            null);
    }

    private TaskerWorkspaceSnapshot ServerSnapshot(string serverId)
    {
        var key = ServerKeys.KeyFor(serverId);
        var project = new TaskerProjectSummary(_projectId, "Server project", "v1");
        return new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            null,
            null,
            key,
            key,
            "open",
            null,
            [project],
            new TaskerProjectDetails(
                _projectId,
                "Server project",
                "v1",
                new TaskerProjectStats(0, 0, 0, 0, 0, 0, 0),
                []),
            null);
    }

    private TaskerWorkspaceSnapshot ServerGateSnapshot(string serverId)
    {
        var key = ServerKeys.KeyFor(serverId);
        return new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            null,
            null,
            key,
            key,
            "gate",
            null,
            [],
            null,
            null,
            null,
            TaskerServerGate.LoginRequired);
    }

    private static string ServerIdOf(string? path)
    {
        return ServerKeys.TryParse(path, out var serverId) ? serverId : "s1";
    }

    private static TaskerAdminUser Me(
        string username = "artem",
        string email = "artem@example.com",
        string version = "u1")
    {
        return new TaskerAdminUser(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            username,
            "human",
            null,
            email,
            true,
            CreatedAt,
            version,
            false,
            new TaskerUserRights(true, true, true, true));
    }

    private TaskerAdminData LocalAdminData()
    {
        var agentId = Guid.NewGuid();
        return new TaskerAdminData(
            null,
            [],
            [new TaskerAdminAgent(agentId, "Coder", CreatedAt, "a1", new TaskerUserRights(true, false, false, true), [])],
            TokensAvailable: false);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private sealed class LocalProfileTestStore : ILocalProfileStore
    {
        private string? _configured;

        public string SystemName { get; init; } = "sys-user";

        public Exception? SaveFailure { get; set; }

        public string? ConfiguredName => _configured;

        public string EffectiveName => _configured ?? SystemName;

        public void SetName(string? name)
        {
            if (SaveFailure is not null)
            {
                throw SaveFailure;
            }

            _configured = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }
    }

    private sealed class ProfileTestSource : ITaskerWorkspaceSource, ITaskerAdministrationSource
    {
        public Func<string?, TaskerWorkspaceSnapshot> SnapshotFor { get; set; } =
            _ => TaskerWorkspaceSnapshot.Stopped();

        public Func<string, TaskerAdminData?> AdminDataHandler { get; set; } = _ => null;

        public Func<string, CancellationToken, Task<TaskerAdminUser?>> MeHandler { get; set; } =
            (_, _) => Task.FromResult<TaskerAdminUser?>(null);

        public Func<string, Guid, string?, string?, string, Task<TaskerAdminUser>> UpdateUserHandler { get; set; } =
            (_, _, _, _, _) => throw new TaskerApiException("No update user handler");

        public Func<string, Guid, string?, string, Task> ChangePasswordHandler { get; set; } =
            (_, _, _, _) => throw new TaskerApiException("No change password handler");

        public Func<string, Guid, string, DateTimeOffset?, Task<TaskerIssuedAgentToken>> CreateTokenHandler
        {
            get;
            set;
        } = (_, _, _, _) => throw new TaskerApiException("No create token handler");

        public Func<string, Guid, Guid, Task> RevokeTokenHandler { get; set; } =
            (_, _, _) => throw new TaskerApiException("No revoke token handler");

        public List<string> RefreshCalls { get; } = [];

        public List<string> AdminCalls { get; } = [];

        public List<string> MeCalls { get; } = [];

        public List<(string WorkspaceKey, Guid UserId, string? Username, string? Email, string Version)>
            UpdateUserCalls { get; } = [];

        public List<(string WorkspaceKey, Guid UserId, string? CurrentPassword, string NewPassword)>
            ChangePasswordCalls { get; } = [];

        public List<(string WorkspaceKey, Guid AgentId, string Name, DateTimeOffset? ExpiresAt)> CreateTokenCalls
        {
            get;
        } = [];

        public List<(string WorkspaceKey, Guid AgentId, Guid TokenId)> RevokeTokenCalls { get; } = [];

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default)
        {
            RefreshCalls.Add(preferredWorkspacePath ?? string.Empty);
            return Task.FromResult(SnapshotFor(preferredWorkspacePath));
        }

        public Task<TaskerProjectSettings?> GetProjectSettingsAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<TaskerProjectSettings?>(null);
        }

        public Task<TaskerAdminData?> GetAdminDataAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            AdminCalls.Add(workspaceKey);
            return Task.FromResult(AdminDataHandler(workspaceKey));
        }

        public Task<TaskerAdminUser?> GetMeAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default)
        {
            MeCalls.Add(workspaceKey);
            return MeHandler(workspaceKey, cancellationToken);
        }

        public Task<TaskerAdminUser> CreateAgentAsync(
            string workspaceKey,
            string username,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<TaskerAdminUser> UpdateAgentAsync(
            string workspaceKey,
            Guid agentId,
            string? username,
            TaskerUserRights? rights,
            string version,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAgentAsync(
            string workspaceKey,
            Guid agentId,
            string version,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<TaskerIssuedAgentToken> CreateAgentTokenAsync(
            string workspaceKey,
            Guid agentId,
            string name,
            DateTimeOffset? expiresAt,
            CancellationToken cancellationToken = default)
        {
            CreateTokenCalls.Add((workspaceKey, agentId, name, expiresAt));
            return CreateTokenHandler(workspaceKey, agentId, name, expiresAt);
        }

        public Task RevokeAgentTokenAsync(
            string workspaceKey,
            Guid agentId,
            Guid tokenId,
            CancellationToken cancellationToken = default)
        {
            RevokeTokenCalls.Add((workspaceKey, agentId, tokenId));
            return RevokeTokenHandler(workspaceKey, agentId, tokenId);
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
            return ChangePasswordHandler(workspaceKey, userId, currentPassword, newPassword);
        }
    }
}
