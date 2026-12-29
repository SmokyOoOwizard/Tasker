using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop.Tests;

public sealed class ProfileTokensHeadlessTests
{
    private static string? TextOf(TextBlock text) => text.Text;

    private static void Click(Window window, Control control)
    {
        var point = control.TranslatePoint(
            new Point(control.Bounds.Width / 2, control.Bounds.Height / 2),
            window);
        Assert.NotNull(point);
        window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(condition());
    }

    [AvaloniaFact]
    public async Task Server_profile_screen_shows_me_and_saves_account_and_password_from_ui()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-profile-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var profile = new ServerProfile
            {
                Id = "s1",
                Name = "Work server",
                Url = "https://tasker.example.com",
            };
            var hub = new ServerHub(
                new InMemoryServerTokenStore(),
                (server, tokens) => new TaskerServerSession(server, tokens, () => new LoginHandler()));
            hub.Upsert(profile);
            Assert.Equal(ServerAuthOutcome.Success, (await hub.GetOrCreateSession("s1").SignInAsync("artem", "password123")).Outcome);
            var source = new UiProfileSource
            {
                SnapshotFor = _ => ServerSnapshot("s1"),
                MeHandler = (_, _) => Task.FromResult<TaskerAdminUser?>(Me()),
            };
            source.UpdateUserHandler = (_, _, username, email, version) => Task.FromResult(
                Me(username: username ?? "artem", email: email ?? "artem@example.com", version: "u2"));
            source.ChangePasswordHandler = (_, _, _, _) => Task.CompletedTask;
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Profile,
                    Servers = [profile],
                    SourceTabs =
                    [
                        new SourceTabState { Id = "tab-s1", Kind = SourceTabKind.Server, Title = "Work server", ServerId = "s1" },
                    ],
                    ActiveSourceTabId = "tab-s1",
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                administrationSource: source,
                pollInterval: TimeSpan.FromHours(1),
                serverHub: hub);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm, Width = 1200, Height = 800 };
            window.Show();
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => vm.IsProfileReady);

            var profileScreen = window.FindControl<Grid>("ProfileScreen")!;
            Assert.True(profileScreen.IsVisible);
            Assert.False(window.FindControl<Grid>("AdminScreen")!.IsVisible);
            Assert.False(window.FindControl<Border>("ProfileLocalPanel")!.IsVisible);
            Assert.False(window.FindControl<Border>("ServerGate")!.IsVisible);
            Assert.True(window.FindControl<StackPanel>("ProfileReadyContent")!.IsVisible);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Profile", texts);
            Assert.Contains("Account on the server “Work server” · tasker.example.com", texts);
            Assert.Contains("artem", texts);
            Assert.Contains("Administrator", texts);
            Assert.Contains("artem@example.com · on Tasker since December 14, 2026", texts);
            Assert.Contains("Change password", texts);
            Assert.True(window.FindControl<Border>("ProfileAdminChip")!.IsVisible);
            Assert.Equal("A", window.FindControl<TextBlock>("ProfileAvatarText")!.Text);
            Assert.Equal("artem", window.FindControl<TextBox>("ProfileUsernameTextBox")!.Text);
            Assert.Equal("artem@example.com", window.FindControl<TextBox>("ProfileEmailTextBox")!.Text);
            Assert.False(window.FindControl<Button>("SaveProfileButton")!.IsEnabled);

            var usernameBox = window.FindControl<TextBox>("ProfileUsernameTextBox")!;
            var emailBox = window.FindControl<TextBox>("ProfileEmailTextBox")!;
            usernameBox.Text = "Artem";
            emailBox.Text = "artem2@example.com";
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<Button>("SaveProfileButton")!.IsEnabled);
            Click(window, window.FindControl<Button>("SaveProfileButton")!);
            await WaitUntilAsync(() => source.UpdateUserCalls.Count == 1);
            Dispatcher.UIThread.RunJobs();

            var call = Assert.Single(source.UpdateUserCalls);
            Assert.Equal("srv://s1", call.WorkspaceKey);
            Assert.Equal("Artem", call.Username);
            Assert.Equal("artem2@example.com", call.Email);
            Assert.Equal("u1", call.Version);
            Assert.Equal("Artem", window.FindControl<TextBlock>("ProfileDisplayNameText")!.Text);
            Assert.Equal("Profile saved.", window.FindControl<TextBlock>("ProfileMessageText")!.Text);
            Assert.True(window.FindControl<TextBlock>("ProfileMessageText")!.IsVisible);

            var currentBox = window.FindControl<TextBox>("ProfileCurrentPasswordTextBox")!;
            var newBox = window.FindControl<TextBox>("ProfileNewPasswordTextBox")!;
            var repeatBox = window.FindControl<TextBox>("ProfileRepeatPasswordTextBox")!;
            currentBox.Text = "old-password";
            newBox.Text = "new-password";
            repeatBox.Text = "new-password";
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<Button>("ChangeProfilePasswordButton")!.IsEnabled);
            Click(window, window.FindControl<Button>("ChangeProfilePasswordButton")!);
            await WaitUntilAsync(() => source.ChangePasswordCalls.Count == 1);
            Dispatcher.UIThread.RunJobs();

            var password = Assert.Single(source.ChangePasswordCalls);
            Assert.Equal("old-password", password.CurrentPassword);
            Assert.Equal("new-password", password.NewPassword);
            Assert.Equal("Password changed. Other sessions have been ended.", window.FindControl<TextBlock>("ProfilePasswordMessageText")!.Text);
            Assert.Equal(string.Empty, newBox.Text);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Local_profile_screen_opens_from_the_sidebar_and_edits_the_local_name_only()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-profile-local-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var source = new UiProfileSource
            {
                SnapshotFor = _ => LocalSnapshot(Path.Combine(directory, "Local")),
            };
            var localProfile = new UiLocalProfileStore { SystemName = "sys-user" };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Tasks,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                administrationSource: source,
                pollInterval: TimeSpan.FromHours(1),
                localProfile: localProfile);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm, Width = 1000, Height = 700 };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.False(window.FindControl<Grid>("ProfileScreen")!.IsVisible);
            Click(window, window.FindControl<Button>("SidebarProfileButton")!);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<Grid>("ProfileScreen")!.IsVisible);
            Assert.True(vm.IsLocalProfileVisible);
            Assert.True(window.FindControl<Border>("ProfileLocalPanel")!.IsVisible);
            Assert.False(window.FindControl<StackPanel>("ProfileServerContent")!.IsVisible);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Profile", texts);
            Assert.Contains(
                "Local Tasker folder. There is no account — the name is set locally and shown in edit locks.",
                texts);
            Assert.Contains(
                "Account, email and password are available only on the server.",
                texts);
            var nameBox = window.FindControl<TextBox>("ProfileLocalNameTextBox")!;
            Assert.Equal("sys-user", nameBox.Text);
            nameBox.Text = "Ivan";
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<Button>("SaveProfileLocalNameButton")!.IsEnabled);
            Click(window, window.FindControl<Button>("SaveProfileLocalNameButton")!);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Ivan", localProfile.ConfiguredName);
            Assert.Equal("Ivan", nameBox.Text);
            Assert.Equal("Name: Ivan", window.FindControl<TextBlock>("ProfileLocalMessageText")!.Text);
            Assert.Empty(source.MeCalls);
            Assert.Empty(source.UpdateUserCalls);
            Assert.Empty(source.ChangePasswordCalls);

            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Server_tokens_section_issues_with_agent_selector_and_shows_the_secret_once()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-tokens-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var coderId = Guid.NewGuid();
            var reviewerId = Guid.NewGuid();
            var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
            var agents = new List<TaskerAdminAgent>
            {
                new(coderId, "Coder", createdAt, "a1", null, []),
                new(reviewerId, "Reviewer", createdAt, "a2", null, []),
            };
            var source = new UiProfileSource
            {
                SnapshotFor = _ => LocalSnapshot(Path.Combine(directory, "Server")),
                AdminDataHandler = _ => new TaskerAdminData(Me(), [], agents.ToArray(), TokensAvailable: true),
            };
            source.CreateTokenHandler = (_, agentId, name, expiresAt) =>
            {
                var info = new TaskerAgentToken(Guid.NewGuid(), agentId, name, "tsk_new", createdAt, expiresAt, null, null);
                var index = agents.FindIndex(agent => agent.Id == agentId);
                agents[index] = agents[index] with { Tokens = [.. agents[index].Tokens, info] };
                return Task.FromResult(new TaskerIssuedAgentToken("tsk_new_secret", info));
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Light,
                    Language = AppLanguage.En,
                    Section = AppSection.Admin,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                administrationSource: source,
                pollInterval: TimeSpan.FromHours(1));
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm, Width = 1200, Height = 800 };
            window.Show();
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => vm.IsAdminReady);

            Assert.True(window.FindControl<Grid>("AdminScreen")!.IsVisible);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Agent tokens", texts);
            Assert.Contains(
                "A token gives an agent access to the server over MCP. The agent sees only projects it is a member of.",
                texts);

            Button FindAction(string automationName) => window.GetVisualDescendants()
                .OfType<Button>()
                .Single(button => button.Classes.Contains("admin-row-action") &&
                                  AutomationProperties.GetName(button) == automationName);

            Click(window, FindAction("Issue token"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<StackPanel>("AdminTokenPanel")!.IsVisible);
            Assert.True(window.FindControl<ComboBox>("AdminTokenAgentComboBox")!.IsVisible);
            var nameBox = window.FindControl<TextBox>("AdminTokenNameTextBox")!;
            await WaitUntilAsync(() => nameBox.IsFocused);
            nameBox.Text = "Laptop";
            var agentCombo = window.FindControl<ComboBox>("AdminTokenAgentComboBox")!;
            agentCombo.SelectedItem = vm.AdminTokenAgents.Single(option => option.Id == reviewerId);
            var lifetimeCombo = window.FindControl<ComboBox>("AdminTokenLifetimeComboBox")!;
            lifetimeCombo.SelectedItem = vm.AdminTokenLifetimes.Single(option => option.Days == 90);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(reviewerId, vm.SelectedAdminTokenAgent!.Id);
            Assert.Equal(90, vm.SelectedAdminTokenLifetime!.Days);
            Click(window, window.FindControl<Button>("PrimaryAdminDialogButton")!);
            await WaitUntilAsync(() => !vm.IsAdminDialogOpen && vm.HasAdminIssuedToken);
            Dispatcher.UIThread.RunJobs();

            var call = Assert.Single(source.CreateTokenCalls);
            Assert.Equal(reviewerId, call.AgentId);
            Assert.Equal("Laptop", call.Name);
            Assert.NotNull(call.ExpiresAt);
            Assert.True(window.FindControl<Border>("AdminIssuedTokenPanel")!.IsVisible);
            Assert.Equal("tsk_new_secret", window.FindControl<TextBox>("AdminIssuedTokenValueTextBox")!.Text);
            string? copied = null;
            vm.CopyTextRequested += text => copied = text;
            Click(window, window.FindControl<Button>("CopyAdminIssuedTokenButton")!);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("tsk_new_secret", copied);
            Click(window, window.FindControl<Button>("DismissAdminIssuedTokenButton")!);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.HasAdminIssuedToken);
            Assert.False(window.FindControl<Border>("AdminIssuedTokenPanel")!.IsVisible);
            Assert.Contains(
                vm.AdminSections.Single(section => section.Title == "Agent tokens").Rows,
                row => row.Title == "Reviewer · Laptop");

            Click(window, FindAction("Revoke token: Laptop"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<StackPanel>("AdminRevokePanel")!.IsVisible);
            Assert.Equal(
                "Revoke token “Laptop”? An agent using it will lose access immediately.",
                window.FindControl<TextBlock>("AdminRevokeBody")!.Text);
            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Server_tokens_403_keeps_the_dialog_and_draft_visible_in_the_ui()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-tokens-403-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var coderId = Guid.NewGuid();
            var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
            var agents = new List<TaskerAdminAgent>
            {
                new(coderId, "Coder", createdAt, "a1", null, []),
            };
            var source = new UiProfileSource
            {
                SnapshotFor = _ => LocalSnapshot(Path.Combine(directory, "Server")),
                AdminDataHandler = _ => new TaskerAdminData(Me(), [], agents.ToArray(), TokensAvailable: true),
            };
            source.CreateTokenHandler = (_, _, _, _) => Task.FromException<TaskerIssuedAgentToken>(
                new TaskerApiException("Only an administrator can do this", "user.adminOnly", 403));
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Admin,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                administrationSource: source,
                pollInterval: TimeSpan.FromHours(1));
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm, Width = 1200, Height = 800 };
            window.Show();
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => vm.IsAdminReady);

            Button FindAction(string automationName) => window.GetVisualDescendants()
                .OfType<Button>()
                .Single(button => button.Classes.Contains("admin-row-action") &&
                                  AutomationProperties.GetName(button) == automationName);

            Click(window, FindAction("Issue token"));
            Dispatcher.UIThread.RunJobs();
            var nameBox = window.FindControl<TextBox>("AdminTokenNameTextBox")!;
            await WaitUntilAsync(() => nameBox.IsFocused);
            nameBox.Text = "Laptop";
            Dispatcher.UIThread.RunJobs();
            Click(window, window.FindControl<Button>("PrimaryAdminDialogButton")!);
            await WaitUntilAsync(() => vm.HasAdminDialogError);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.IsAdminTokenDialogOpen);
            Assert.True(window.FindControl<Border>("AdminDialogOverlay")!.IsVisible);
            Assert.True(window.FindControl<StackPanel>("AdminTokenPanel")!.IsVisible);
            Assert.Equal("Laptop", nameBox.Text);
            Assert.Equal(coderId, vm.SelectedAdminTokenAgent!.Id);
            var error = window.FindControl<TextBlock>("AdminDialogErrorText")!;
            Assert.True(error.IsVisible);
            Assert.Equal(
                "Could not issue the token: not enough rights. Only a server administrator can issue agent tokens.",
                error.Text);
            Assert.True(window.FindControl<Button>("PrimaryAdminDialogButton")!.IsEnabled);
            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [AvaloniaFact]
    public async Task Local_tokens_section_only_shows_the_server_only_hint()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-tokens-local-ui-" + Guid.NewGuid().ToString("N"));
        var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
        try
        {
            var source = new UiProfileSource
            {
                SnapshotFor = _ => LocalSnapshot(Path.Combine(directory, "Local")),
                AdminDataHandler = _ => new TaskerAdminData(
                    null,
                    [],
                    [new TaskerAdminAgent(Guid.NewGuid(), "Coder", DateTimeOffset.UtcNow, "a1", null, [])],
                    TokensAvailable: false),
            };
            var vm = new MainWindowViewModel(
                new DesktopSettings
                {
                    Theme = AppTheme.Dark,
                    Language = AppLanguage.En,
                    Section = AppSection.Admin,
                },
                store,
                systemCulture: "en-US",
                workspaceSource: source,
                administrationSource: source,
                pollInterval: TimeSpan.FromHours(1));
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm, Width = 1100, Height = 800 };
            window.Show();
            await vm.RefreshNowAsync();
            await WaitUntilAsync(() => vm.IsAdminReady);

            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(TextOf).ToArray();
            Assert.Contains("Agent tokens", texts);
            Assert.Contains("Tokens are available only on the server.", texts);
            Assert.DoesNotContain(
                window.GetVisualDescendants().OfType<Button>(),
                button => AutomationProperties.GetName(button) == "Issue token");
            Assert.Empty(source.CreateTokenCalls);
            Assert.Empty(source.MeCalls);
            window.Close();
            await vm.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static TaskerWorkspaceSnapshot LocalSnapshot(string path)
    {
        var projectId = Guid.NewGuid();
        return new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            null,
            null,
            "local-key",
            path,
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Local project", "v1")],
            new TaskerProjectDetails(
                projectId,
                "Local project",
                "v1",
                new TaskerProjectStats(0, 0, 0, 0, 0, 0, 0),
                []),
            null);
    }

    private static TaskerWorkspaceSnapshot ServerSnapshot(string serverId)
    {
        var key = ServerKeys.KeyFor(serverId);
        var projectId = Guid.NewGuid();
        return new TaskerWorkspaceSnapshot(
            TaskerDaemonState.Running,
            null,
            null,
            key,
            key,
            "open",
            null,
            [new TaskerProjectSummary(projectId, "Server project", "v1")],
            new TaskerProjectDetails(
                projectId,
                "Server project",
                "v1",
                new TaskerProjectStats(0, 0, 0, 0, 0, 0, 0),
                []),
            null);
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
            new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero),
            version,
            false,
            new TaskerUserRights(true, true, true, true));
    }

    private sealed class LoginHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (request.Method == HttpMethod.Post &&
                (path == "/api/auth/login" || path == "/api/auth/refresh"))
            {
                const string json = """
                    {
                      "accessToken": "access-1",
                      "accessTokenExpiresAt": "2099-01-01T00:00:00+00:00",
                      "refreshToken": "refresh-1",
                      "refreshTokenExpiresAt": "2099-01-01T00:00:00+00:00",
                      "user": {
                        "id": "11111111-1111-1111-1111-111111111111",
                        "username": "artem",
                        "kind": "human",
                        "email": "artem@example.com",
                        "isAdmin": true,
                        "createdAt": "2026-01-01T00:00:00+00:00",
                        "version": "u1"
                      }
                    }
                    """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class UiLocalProfileStore : ILocalProfileStore
    {
        private string? _configured;

        public string SystemName { get; init; } = "sys-user";

        public string? ConfiguredName => _configured;

        public string EffectiveName => _configured ?? SystemName;

        public void SetName(string? name)
        {
            _configured = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }
    }

    private sealed class UiProfileSource : ITaskerWorkspaceSource, ITaskerAdministrationSource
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

        public List<string> MeCalls { get; } = [];

        public List<(string WorkspaceKey, Guid UserId, string? Username, string? Email, string Version)> UpdateUserCalls { get; } = [];

        public List<(string WorkspaceKey, Guid UserId, string? CurrentPassword, string NewPassword)> ChangePasswordCalls { get; } = [];

        public List<(string WorkspaceKey, Guid AgentId, string Name, DateTimeOffset? ExpiresAt)> CreateTokenCalls { get; } = [];

        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(SnapshotFor(preferredWorkspacePath));

        public Task<TaskerProjectSettings?> GetProjectSettingsAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<TaskerProjectSettings?>(null);

        public Task<TaskerAdminData?> GetAdminDataAsync(
            string workspaceKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminDataHandler(workspaceKey));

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
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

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
