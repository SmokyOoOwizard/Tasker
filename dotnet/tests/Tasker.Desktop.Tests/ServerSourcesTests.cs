using System.Net;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;
using Tasker.Desktop.ViewModels;
using Tasker.Desktop.Views;

namespace Tasker.Desktop.Tests;

public sealed class ServerSourcesTests
{
    [Fact]
    public void Server_address_is_normalized_and_unsafe_addresses_are_rejected()
    {
        Assert.Equal("https://tasker.example.com", ServerAddress.Normalize(" tasker.example.com/ "));
        Assert.Equal("http://localhost:5719", ServerAddress.Normalize("http://localhost:5719/"));
        Assert.Equal("https://example.com/tasker", ServerAddress.Normalize("https://example.com/tasker/?x=1#f"));
        Assert.Null(ServerAddress.Normalize(""));
        Assert.Null(ServerAddress.Normalize("ftp://tasker.example.com"));
        Assert.Null(ServerAddress.Normalize("http://user:pass@tasker.example.com"));
        Assert.True(ServerKeys.TryParse("srv://abc", out var id));
        Assert.Equal("abc", id);
        Assert.False(ServerKeys.TryParse("https://abc", out _));
    }

    [Fact]
    public void Refresh_tokens_live_in_a_separate_protected_store_not_in_desktop_settings()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-server-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var tokensPath = Path.Combine(directory, "server-sessions.json");
            var settingsPath = Path.Combine(directory, "desktop.json");
            var store = new FileServerTokenStore(tokensPath);
            store.SaveRefreshToken("s1", "refresh-secret");
            Assert.Equal("refresh-secret", new FileServerTokenStore(tokensPath).LoadRefreshToken("s1"));
            if (!OperatingSystem.IsWindows())
            {
                var mode = File.GetUnixFileMode(tokensPath);
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, mode);
            }

            var settingsStore = new DesktopSettingsStore(settingsPath);
            Assert.True(settingsStore.TrySave(new DesktopSettings
            {
                Servers = [new ServerProfile { Id = "s1", Name = "Work", Url = "https://tasker.example.com" }],
                SourceTabs =
                [
                    new SourceTabState { Id = "t1", Kind = SourceTabKind.Server, Title = "Work", ServerId = "s1" },
                ],
                ActiveSourceTabId = "t1",
            }));
            var json = File.ReadAllText(settingsPath);
            Assert.Contains("https://tasker.example.com", json);
            Assert.DoesNotContain("refresh-secret", json);
            var loaded = settingsStore.Load();
            Assert.Single(loaded.Servers!);
            Assert.Equal("Work", Assert.Single(loaded.SourceTabs!).Title);
            Assert.Equal("t1", loaded.ActiveSourceTabId);

            store.RemoveRefreshToken("s1");
            Assert.Null(store.LoadRefreshToken("s1"));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Health_check_requires_a_tasker_server_in_server_mode()
    {
        var serverState = new HandlerState { Respond = (request, _) =>
            request.RequestUri!.AbsolutePath == "/api/health"
                ? Json("""{"status":"ok","mode":"Server"}""")
                : new HttpResponseMessage(HttpStatusCode.NotFound) };
        await using var server = NewSession(serverState);
        var ok = await server.ProbeHealthAsync();
        Assert.True(ok.IsReachable);
        Assert.True(ok.IsTaskerServer);
        Assert.Equal("Server", ok.Mode);
        Assert.Equal("/api/health", Assert.Single(serverState.Requests).Path);

        var localState = new HandlerState { Respond = (_, _) => Json("""{"status":"ok","mode":"Local"}""") };
        await using var local = NewSession(localState);
        var notServer = await local.ProbeHealthAsync();
        Assert.True(notServer.IsReachable);
        Assert.False(notServer.IsTaskerServer);

        var offlineState = new HandlerState
        {
            Respond = (_, _) => throw new HttpRequestException("connection refused"),
        };
        await using var offline = NewSession(offlineState);
        var unreachable = await offline.ProbeHealthAsync();
        Assert.False(unreachable.IsReachable);
        Assert.False(unreachable.IsTaskerServer);
    }

    [Fact]
    public async Task Sign_in_and_registration_use_the_auth_endpoints_and_persist_only_the_refresh_token()
    {
        var state = new HandlerState
        {
            Respond = (request, _) => request.RequestUri!.AbsolutePath switch
            {
                "/api/auth/login" => Json(SessionJson("access-1", "refresh-1")),
                "/api/auth/register" => Json(SessionJson("access-2", "refresh-2")),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            },
        };
        var tokens = new InMemoryServerTokenStore();
        await using var session = NewSession(state, tokens);
        var signedIn = await session.SignInAsync("artem@example.com", "password123");
        Assert.Equal(ServerAuthOutcome.Success, signedIn.Outcome);
        Assert.Equal(ServerSessionState.Ready, session.State);
        Assert.Equal("refresh-1", tokens.LoadRefreshToken("s1"));
        Assert.Equal("artem@example.com", signedIn.Profile!.Email);
        Assert.True(signedIn.Profile.IsAdmin);
        var login = state.Requests[0];
        Assert.Equal("/api/auth/login", login.Path);
        Assert.Contains("artem@example.com", login.Body);
        Assert.Contains("password123", login.Body);

        var registerState = new HandlerState
        {
            Respond = (request, _) => request.RequestUri!.AbsolutePath == "/api/auth/register"
                ? Json(SessionJson("access-2", "refresh-2"))
                : new HttpResponseMessage(HttpStatusCode.NotFound),
        };
        await using var register = NewSession(registerState, tokens);
        var created = await register.RegisterAsync("artem", "artem@example.com", "password123");
        Assert.Equal(ServerAuthOutcome.Success, created.Outcome);
        Assert.Equal("refresh-2", tokens.LoadRefreshToken("s1"));
        Assert.Equal("/api/auth/register", Assert.Single(registerState.Requests).Path);
        Assert.Contains("password123", registerState.Requests[0].Body);

        var rejectedState = new HandlerState
        {
            Respond = (_, _) => new HttpResponseMessage(HttpStatusCode.Unauthorized),
        };
        await using var rejected = NewSession(rejectedState, tokens);
        Assert.Equal(
            ServerAuthOutcome.InvalidCredentials,
            (await rejected.SignInAsync("artem", "wrong")).Outcome);
    }

    [Fact]
    public async Task Server_api_requests_drop_the_workspace_prefix_and_send_the_bearer_token()
    {
        var state = new HandlerState
        {
            Respond = (request, body) => request.RequestUri!.AbsolutePath switch
            {
                "/api/auth/login" => Json(SessionJson("access-1", "refresh-1")),
                "/api/graphql" when body?.Contains("projects(", StringComparison.Ordinal) == true =>
                    Json("""{"data":{"projects":{"totalCount":0,"offset":0,"limit":100,"data":[]}}}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            },
        };
        await using var session = NewSession(state);
        Assert.Equal(ServerAuthOutcome.Success, (await session.SignInAsync("artem", "password123")).Outcome);

        var client = session.CreateClient();
        var projects = await client.GetProjectsAsync("srv://s1");
        Assert.Empty(projects);
        var graphQl = Assert.Single(state.Requests, request => request.Path == "/api/graphql");
        Assert.DoesNotContain("/w/", graphQl.PathAndQuery, StringComparison.Ordinal);
        Assert.Equal("Bearer access-1", graphQl.Authorization);
        Assert.False(graphQl.HasControlHeader);
    }

    [Fact]
    public async Task Unauthorized_api_response_refreshes_once_and_retries_with_the_new_token()
    {
        var state = new HandlerState();
        state.Respond = (request, body) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/auth/login")
            {
                return Json(SessionJson("access-1", "refresh-1"));
            }

            if (path == "/api/auth/refresh")
            {
                Assert.Contains("refresh-1", body);
                return Json(SessionJson("access-2", "refresh-2"));
            }

            if (path == "/api/graphql")
            {
                return request.Headers.Authorization?.ToString() == "Bearer access-1"
                    ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
                    : Json("""{"data":{"projects":{"totalCount":0,"offset":0,"limit":100,"data":[]}}}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        };
        var tokens = new InMemoryServerTokenStore();
        await using var session = NewSession(state, tokens);
        Assert.Equal(ServerAuthOutcome.Success, (await session.SignInAsync("artem", "password123")).Outcome);

        var client = session.CreateClient();
        Assert.Empty(await client.GetProjectsAsync("srv://s1"));

        Assert.Equal(ServerSessionState.Ready, session.State);
        Assert.Equal("refresh-2", tokens.LoadRefreshToken("s1"));
        var refresh = Assert.Single(state.Requests, request => request.Path == "/api/auth/refresh");
        Assert.Contains("refresh-1", refresh.Body);
        var graphQl = state.Requests.Where(request => request.Path == "/api/graphql").ToArray();
        Assert.Equal(2, graphQl.Length);
        Assert.Equal("Bearer access-1", graphQl[0].Authorization);
        // The retried request carries the fresh access token.
        var retried = state.Requests.Last();
        Assert.Equal("Bearer access-2", retried.Authorization);
        Assert.DoesNotContain("/w/", retried.PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Failed_refresh_marks_the_session_expired_and_the_tab_gate_requires_sign_in()
    {
        var state = new HandlerState
        {
            Respond = (request, _) => request.RequestUri!.AbsolutePath switch
            {
                "/api/auth/login" => Json(SessionJson("access-1", "refresh-1")),
                "/api/auth/refresh" => new HttpResponseMessage(HttpStatusCode.Unauthorized),
                "/api/graphql" => new HttpResponseMessage(HttpStatusCode.Unauthorized),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            },
        };
        var tokens = new InMemoryServerTokenStore();
        await using var session = NewSession(state, tokens);
        Assert.Equal(ServerAuthOutcome.Success, (await session.SignInAsync("artem", "password123")).Outcome);
        var client = session.CreateClient();
        var exception = await Assert.ThrowsAsync<TaskerApiException>(() => client.GetProjectsAsync("srv://s1"));
        Assert.Equal(401, exception.StatusCode);
        Assert.Equal(ServerSessionState.Expired, session.State);
        Assert.Null(tokens.LoadRefreshToken("s1"));

        await using var connection = new TaskerWorkspaceConnection(session);
        var snapshot = await connection.RefreshAsync(null, null);
        Assert.Equal(TaskerServerGate.SessionExpired, snapshot.ServerGate);
        Assert.Equal(TaskerDaemonState.Running, snapshot.State);
        Assert.Equal("gate", snapshot.WorkspaceState);
        Assert.Equal("srv://s1", snapshot.WorkspaceKey);
    }

    [Fact]
    public async Task Server_tab_gate_reports_sign_in_required_offline_and_signed_in_states()
    {
        var emptyTokens = new InMemoryServerTokenStore();
        await using var signedOutSession = NewSession(new HandlerState(), emptyTokens);
        await using var signedOutConnection = new TaskerWorkspaceConnection(signedOutSession);
        var signedOut = await signedOutConnection.RefreshAsync(null, null);
        Assert.Equal(TaskerServerGate.LoginRequired, signedOut.ServerGate);
        Assert.Empty(signedOut.Projects);

        var tokens = new InMemoryServerTokenStore();
        tokens.SaveRefreshToken("s1", "refresh-1");
        var offlineState = new HandlerState
        {
            Respond = (request, _) => request.RequestUri!.AbsolutePath == "/api/auth/refresh"
                ? throw new HttpRequestException("Down")
                : throw new HttpRequestException("Down"),
        };
        await using var offlineSession = NewSession(offlineState, tokens);
        await using var offlineConnection = new TaskerWorkspaceConnection(offlineSession);
        var offline = await offlineConnection.RefreshAsync(null, null);
        Assert.Equal(TaskerServerGate.Unavailable, offline.ServerGate);
        Assert.Equal(ServerSessionState.Offline, offlineSession.State);
        Assert.Equal("refresh-1", tokens.LoadRefreshToken("s1"));

        var onlineState = new HandlerState
        {
            Respond = (request, body) => request.RequestUri!.AbsolutePath switch
            {
                "/api/auth/login" => Json(SessionJson("access-1", "refresh-1")),
                "/api/auth/refresh" => Json(SessionJson("access-2", "refresh-2")),
                "/api/graphql" when body?.Contains("projects(", StringComparison.Ordinal) == true =>
                    Json("""{"data":{"projects":{"totalCount":0,"offset":0,"limit":100,"data":[]}}}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            },
        };
        var onlineTokens = new InMemoryServerTokenStore();
        onlineTokens.SaveRefreshToken("s1", "refresh-1");
        await using var onlineSession = NewSession(onlineState, onlineTokens);
        await using var onlineConnection = new TaskerWorkspaceConnection(onlineSession);
        var online = await onlineConnection.RefreshAsync(null, null);
        Assert.Equal(TaskerServerGate.None, online.ServerGate);
        Assert.Equal("open", online.WorkspaceState);
        Assert.Equal(ServerSessionState.Ready, onlineSession.State);
        var graphQl = Assert.Single(onlineState.Requests, request => request.Path == "/api/graphql");
        Assert.Equal("Bearer access-2", graphQl.Authorization);
        Assert.DoesNotContain("/w/", graphQl.PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Server_task_board_settings_and_admin_mutations_use_workspace_free_api_paths()
    {
        var state = new HandlerState();
        state.Respond = (request, _) =>
            request.RequestUri!.AbsolutePath == "/api/auth/login"
                ? Json(SessionJson("access-1", "refresh-1"))
                : new HttpResponseMessage(HttpStatusCode.NoContent);
        await using var session = NewSession(state);
        Assert.Equal(ServerAuthOutcome.Success, (await session.SignInAsync("artem", "password123")).Outcome);

        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var boardId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var agentId = Guid.NewGuid();
        var tokenId = Guid.NewGuid();
        var client = session.CreateClient();
        await client.DeleteTaskAsync("srv://s1", projectId, taskId, "v1");
        await client.DeleteBoardAsync("srv://s1", projectId, boardId, "v2");
        await client.DeleteStatusAsync("srv://s1", projectId, statusId, "v3");
        await client.RevokeAgentTokenAsync("srv://s1", agentId, tokenId);

        var mutations = state.Requests.Where(request => request.Method == "DELETE").ToArray();
        Assert.Equal(4, mutations.Length);
        Assert.Equal($"/api/projects/{projectId}/tasks/{taskId}?version=v1", mutations[0].PathAndQuery);
        Assert.Equal($"/api/projects/{projectId}/boards/{boardId}?version=v2", mutations[1].PathAndQuery);
        Assert.Equal($"/api/projects/{projectId}/statuses/{statusId}?version=v3", mutations[2].PathAndQuery);
        Assert.Equal($"/api/agents/{agentId}/tokens/{tokenId}", mutations[3].PathAndQuery);
        Assert.All(mutations, request =>
        {
            Assert.DoesNotContain("/w/", request.PathAndQuery, StringComparison.Ordinal);
            Assert.Equal("Bearer access-1", request.Authorization);
        });
    }

    [Fact]
    public void Removing_a_server_from_the_hub_clears_its_session_token_and_changing_url_resets_it()
    {
        var tokens = new InMemoryServerTokenStore();
        var hub = new ServerHub(tokens);
        var profile = new ServerProfile { Id = "s1", Name = "Work", Url = "https://tasker.example.com" };
        hub.Upsert(profile);
        tokens.SaveRefreshToken("s1", "refresh-1");
        Assert.NotNull(hub.ConnectionForKey("srv://s1"));
        Assert.True(hub.Remove("s1"));
        Assert.False(hub.Contains("s1"));
        Assert.Null(hub.Find("s1"));
        Assert.Null(hub.ConnectionForKey("srv://s1"));
        Assert.Null(tokens.LoadRefreshToken("s1"));

        hub.Upsert(profile);
        tokens.SaveRefreshToken("s1", "refresh-2");
        hub.Upsert(profile with { Url = "https://other.example.com" });
        Assert.Null(tokens.LoadRefreshToken("s1"));
        Assert.Equal("https://other.example.com", hub.Find("s1")!.Url);
    }

    [Fact]
    public async Task Source_tabs_switch_between_local_folder_and_server_and_closing_keeps_the_server()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-source-tabs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
            var localPath = Path.Combine(directory, "LocalProject");
            Directory.CreateDirectory(localPath);
            var projectId = Guid.NewGuid();
            var localSnapshot = new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                null,
                null,
                "local-key",
                localPath,
                "open",
                null,
                [new TaskerProjectSummary(projectId, "Local", "v1")],
                new TaskerProjectDetails(
                    projectId,
                    "Local",
                    "v1",
                    new TaskerProjectStats(1, 0, 1, 1, 1, 0, 1),
                    []),
                null);
            var local = new FakeWorkspaceSource(localSnapshot);
            var hub = new ServerHub(new InMemoryServerTokenStore());
            var profile = new ServerProfile { Id = "s1", Name = "Work server", Url = "https://tasker.example.com" };
            hub.Upsert(profile);
            var router = new DesktopSourceRouter(local, hub);
            var settings = new DesktopSettings
            {
                Language = AppLanguage.En,
                Servers = [profile],
                SourceTabs =
                [
                    new SourceTabState { Id = "tab-local", Kind = SourceTabKind.Local, Title = "LocalProject", LocalPath = localPath },
                    new SourceTabState { Id = "tab-server", Kind = SourceTabKind.Server, Title = "Work server", ServerId = "s1" },
                ],
                ActiveSourceTabId = "tab-local",
            };
            var vm = new MainWindowViewModel(
                settings,
                store,
                systemCulture: "en-US",
                workspaceSource: router,
                taskDetailSource: router,
                pollInterval: TimeSpan.FromHours(1),
                serverHub: hub);
            await vm.RefreshNowAsync();

            Assert.Equal(2, vm.SourceTabs.Count);
            Assert.True(vm.SourceTabs[0].IsActive);
            Assert.False(vm.IsServerGateVisible);
            Assert.Equal("Local", vm.ProjectName);

            await ((IAsyncRelayCommand)vm.SourceTabs[1].ActivateCommand!).ExecuteAsync(null);
            Assert.True(vm.SourceTabs[1].IsActive);
            Assert.True(vm.SourceTabs[1].IsServer);
            Assert.True(vm.IsServerGateVisible);
            Assert.True(vm.ServerGateNeedsLogin);
            Assert.Equal("Sign in to the server", vm.ServerGateTitle);
            Assert.Equal("Work server", vm.WindowTitle);

            await ((IAsyncRelayCommand)vm.SourceTabs[0].ActivateCommand!).ExecuteAsync(null);
            Assert.False(vm.IsServerGateVisible);
            Assert.Equal("Local", vm.ProjectName);

            await ((IAsyncRelayCommand)vm.SourceTabs[1].CloseCommand!).ExecuteAsync(null);
            Assert.Single(vm.SourceTabs);
            Assert.True(hub.Contains("s1"));
            Assert.Contains(hub.Profiles, candidate => candidate.Id == "s1");
            var saved = store.Load();
            Assert.Single(saved.Servers!);
            Assert.Single(saved.SourceTabs!);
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

    [Fact]
    public async Task Server_wizard_checks_health_registers_or_signs_in_and_opens_the_server_tab()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-wizard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
            var localPath = Path.Combine(directory, "Local");
            Directory.CreateDirectory(localPath);
            var local = new FakeWorkspaceSource(new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                null,
                null,
                "local-key",
                localPath,
                "open",
                null,
                [],
                null,
                null));
            var tokens = new InMemoryServerTokenStore();
            var state = new HandlerState();
            state.Respond = (request, body) =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path == "/api/health")
                {
                    return Json("""{"status":"ok","mode":"Server"}""");
                }

                if (path == "/api/graphql" && body?.Contains("registration", StringComparison.Ordinal) == true)
                {
                    return Json("""{"data":{"registration":{"open":false}}}""");
                }

                if (path == "/api/auth/login")
                {
                    return Json(SessionJson("access-1", "refresh-1"));
                }

                if (path == "/api/auth/register")
                {
                    return Json(SessionJson("access-2", "refresh-2"));
                }

                if (path == "/api/graphql" && body?.Contains("projects(", StringComparison.Ordinal) == true)
                {
                    return Json("""{"data":{"projects":{"totalCount":0,"offset":0,"limit":100,"data":[]}}}""");
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            };
            var hub = new ServerHub(tokens, (profile, tokenStore) =>
                new TaskerServerSession(profile, tokenStore, () => new RecordingHandler(state)));
            var router = new DesktopSourceRouter(local, hub);
            var vm = new MainWindowViewModel(
                new DesktopSettings { Language = AppLanguage.En },
                store,
                systemCulture: "en-US",
                workspaceSource: router,
                taskDetailSource: router,
                pollInterval: TimeSpan.FromHours(1),
                serverHub: hub);
            await vm.RefreshNowAsync();

            vm.ConnectServerCommand.Execute(null);
            Assert.True(vm.IsServersOverlayOpen);
            Assert.True(vm.IsServerAddressMode);
            vm.ServerWizardName = "Work";
            vm.ServerWizardUrl = "tasker.example.com";
            await vm.SubmitServerAddressCommand.ExecuteAsync(null);

            Assert.Contains(state.Requests, request => request.Path == "/api/health");
            Assert.True(vm.IsServerLoginMode);
            var item = Assert.Single(vm.ServerItems);
            Assert.Equal("https://tasker.example.com", item.Url);
            Assert.Equal("Work", item.Name);

            vm.ServerWizardLogin = "artem@example.com";
            vm.ServerWizardPassword = "password123";
            await vm.SubmitServerLoginCommand.ExecuteAsync(null);

            Assert.False(vm.IsServersOverlayOpen);
            Assert.Equal("refresh-1", tokens.LoadRefreshToken(item.Id));
            var active = Assert.Single(vm.SourceTabs, tab => tab.IsActive);
            Assert.True(active.IsServer);
            Assert.Equal("Work", active.Title);
            Assert.False(vm.IsServerGateVisible);
            Assert.True(hub.Contains(item.Id));
            Assert.Single(store.Load().Servers!);

            await vm.LogoutServerCommand.ExecuteAsync(item.Id);
            Assert.True(vm.IsServerGateVisible);
            Assert.True(vm.ServerGateNeedsLogin);
            Assert.Null(tokens.LoadRefreshToken(item.Id));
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

    [Fact]
    public async Task Server_tabs_migration_creates_a_local_tab_from_old_workspace_settings()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-migration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
            var localPath = Path.Combine(directory, "OldProject");
            Directory.CreateDirectory(localPath);
            var hub = new ServerHub(new InMemoryServerTokenStore());
            var router = new DesktopSourceRouter(new FakeWorkspaceSource(new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                null,
                null,
                "old-key",
                localPath,
                "open",
                null,
                [],
                null,
                null)), hub);
            var vm = new MainWindowViewModel(
                new DesktopSettings { Language = AppLanguage.En, WorkspacePath = localPath },
                store,
                systemCulture: "en-US",
                workspaceSource: router,
                taskDetailSource: router,
                pollInterval: TimeSpan.FromHours(1),
                serverHub: hub);
            await vm.RefreshNowAsync();

            var tab = Assert.Single(vm.SourceTabs);
            Assert.False(tab.IsServer);
            Assert.True(tab.IsActive);
            Assert.Equal("OldProject", tab.Title);
            Assert.Equal("OldProject", vm.WorkspaceTabTitle);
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

    private static TaskerServerSession NewSession(
        HandlerState state,
        InMemoryServerTokenStore? tokens = null)
    {
        var profile = new ServerProfile
        {
            Id = "s1",
            Name = "Work",
            Url = "https://tasker.example.com",
        };
        return new TaskerServerSession(profile, tokens ?? new InMemoryServerTokenStore(), () => new RecordingHandler(state));
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private static string SessionJson(string accessToken, string refreshToken) =>
        $$"""
        {
          "accessToken": "{{accessToken}}",
          "accessTokenExpiresAt": "2099-01-01T00:00:00+00:00",
          "refreshToken": "{{refreshToken}}",
          "refreshTokenExpiresAt": "2099-01-01T00:00:00+00:00",
          "user": {
            "id": "11111111-1111-1111-1111-111111111111",
            "username": "artem",
            "kind": "human",
            "email": "artem@example.com",
            "isAdmin": true,
            "createdAt": "2026-01-01T00:00:00+00:00",
            "version": "v1"
          }
        }
        """;

    private sealed class FakeWorkspaceSource(TaskerWorkspaceSnapshot snapshot) : ITaskerWorkspaceSource
    {
        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default) => Task.FromResult(snapshot);
    }

    private sealed record RecordedRequest(
        string Method,
        string Path,
        string PathAndQuery,
        string? Authorization,
        string? Body,
        bool HasControlHeader);

    private sealed class HandlerState
    {
        public List<RecordedRequest> Requests { get; } = [];

        public Func<HttpRequestMessage, string?, HttpResponseMessage> Respond { get; set; } =
            (_, _) => new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private sealed class RecordingHandler(HandlerState state) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            state.Requests.Add(new RecordedRequest(
                request.Method.Method,
                request.RequestUri?.AbsolutePath ?? string.Empty,
                request.RequestUri?.PathAndQuery ?? string.Empty,
                request.Headers.Authorization?.ToString(),
                body,
                request.Headers.Contains(TaskerDaemonClient.ControlHeader)));
            return state.Respond(request, body);
        }
    }
}

public sealed class ServerSourcesHeadlessTests
{
    [AvaloniaFact]
    public async Task Source_tabs_plus_menu_servers_overlay_and_gate_are_bound_and_visible()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tasker-servers-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var store = new DesktopSettingsStore(Path.Combine(directory, "desktop.json"));
            var localPath = Path.Combine(directory, "Local");
            Directory.CreateDirectory(localPath);
            var hub = new ServerHub(new InMemoryServerTokenStore());
            var profile = new ServerProfile { Id = "s1", Name = "Work server", Url = "https://tasker.example.com" };
            hub.Upsert(profile);
            var local = new UiFakeWorkspaceSource(new TaskerWorkspaceSnapshot(
                TaskerDaemonState.Running,
                null,
                null,
                "local-key",
                localPath,
                "open",
                null,
                [],
                null,
                null));
            var router = new DesktopSourceRouter(local, hub);
            var settings = new DesktopSettings
            {
                Language = AppLanguage.En,
                Servers = [profile],
                SourceTabs =
                [
                    new SourceTabState { Id = "tab-local", Kind = SourceTabKind.Local, Title = "Local", LocalPath = localPath },
                    new SourceTabState { Id = "tab-server", Kind = SourceTabKind.Server, Title = "Work server", ServerId = "s1" },
                ],
                ActiveSourceTabId = "tab-server",
            };
            var vm = new MainWindowViewModel(
                settings,
                store,
                systemCulture: "en-US",
                workspaceSource: router,
                taskDetailSource: router,
                pollInterval: TimeSpan.FromHours(1),
                serverHub: hub);
            ThemeManager.Apply(vm.SelectedTheme);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            await vm.RefreshNowAsync();
            Dispatcher.UIThread.RunJobs();

            var tabs = window.FindControl<ItemsControl>("SourceTabsList")!;
            Assert.True(tabs.IsVisible);
            Assert.Equal(2, vm.SourceTabs.Count);
            Assert.True(window.FindControl<Border>("WorkspaceTab")!.IsVisible == false);

            var gate = window.FindControl<Border>("ServerGate")!;
            Assert.True(gate.IsVisible);
            Assert.Equal("Sign in to the server", window.FindControl<TextBlock>("ServerGateTitleText")!.Text);
            Assert.True(window.FindControl<Button>("ServerGateLoginButton")!.IsVisible);
            Assert.False(window.FindControl<Button>("ServerGateRetryButton")!.IsVisible);
            Assert.Same(vm.ServerGateLoginCommand, window.FindControl<Button>("ServerGateLoginButton")!.Command);

            vm.ToggleAddSourceMenuCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<Border>("AddSourceMenu")!.IsVisible);
            Assert.Same(vm.OpenFolderCommand, window.FindControl<Button>("OpenFolderButton")!.Command);
            Assert.Same(vm.ConnectServerCommand, window.FindControl<Button>("ConnectServerMenuItem")!.Command);
            Assert.Same(vm.OpenServersCommand, window.FindControl<Button>("ServersMenuItem")!.Command);
            Assert.Same(vm.ToggleAddSourceMenuCommand, window.FindControl<Button>("AddSourceButton")!.Command);

            vm.BeginAddServerCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<Border>("ServersOverlay")!.IsVisible);
            Assert.True(window.FindControl<TextBox>("ServerNameTextBox")!.IsVisible);
            Assert.True(window.FindControl<TextBox>("ServerUrlTextBox")!.IsVisible);
            Assert.Same(vm.SubmitServerAddressCommand, window.FindControl<Button>("WizardAddressSubmitButton")!.Command);

            vm.ServerWizardBackCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<ItemsControl>("ServersList")!.IsVisible);
            Assert.Single(vm.ServerItems);
            Assert.Same(vm.BeginAddServerCommand, window.FindControl<Button>("AddServerButton")!.Command);
            Assert.Same(vm.CloseServersOverlayCommand, window.FindControl<Button>("ServersDoneButton")!.Command);

            vm.CloseServersOverlayCommand.Execute(null);
            vm.ServerGateLoginCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsServerLoginMode);
            Assert.True(window.FindControl<TextBox>("ServerLoginTextBox")!.IsVisible);
            Assert.True(window.FindControl<TextBox>("ServerPasswordTextBox")!.IsVisible);
            Assert.Same(vm.SubmitServerLoginCommand, window.FindControl<Button>("WizardLoginSubmitButton")!.Command);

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

    private sealed class UiFakeWorkspaceSource(TaskerWorkspaceSnapshot snapshot) : ITaskerWorkspaceSource
    {
        public Task<TaskerWorkspaceSnapshot> RefreshAsync(
            string? preferredWorkspacePath,
            Guid? preferredProjectId,
            CancellationToken cancellationToken = default) => Task.FromResult(snapshot);
    }
}
