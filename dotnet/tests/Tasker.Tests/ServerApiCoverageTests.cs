using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Autofac;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Tasker.Web;
using Xunit;

namespace Tasker.Tests;

/// <summary>
/// Сквозные проверки серверного REST/GraphQL: ротация и отзыв сессий, пароли, пользователи,
/// видимость проектов, статистика и недоступные на сервере данные рабочей области.
/// </summary>
public class ServerApiCoverageTests : IAsyncLifetime
{
    private const string Password = "Passw0rd!123";
    private const string NewPassword = "NewPassw0rd!123";
    private const string ResetPassword = "ResetPassw0rd!123";

    private sealed class EmptyModule : Module;

    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        var builder = TaskerWebApp.CreateBuilder<EmptyModule>(
            ["--jwtkey=test-signing-key-012345678901234567890123456789"], TaskerMode.Server);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();
        _app.MapTasker();
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        _http = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private string ApiBase => new Uri(_http.BaseAddress!, "/api").ToString();

    private async Task<(HttpStatusCode Status, JsonNode? Body)> Send(HttpMethod method, string path, string? token = null, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) request.Content = JsonContent.Create(body);
        using var response = await _http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text));
    }

    private async Task<JsonNode> Ok(HttpMethod method, string path, string? token = null, object? body = null)
    {
        var (status, result) = await Send(method, path, token, body);
        Assert.True((int)status is >= 200 and < 300, $"{method} {path}: {status} {result}");
        return result ?? new JsonObject();
    }

    private static string Id(JsonNode node) => node["id"]!.GetValue<string>();
    private static string Version(JsonNode node) => node["version"]!.GetValue<string>();

    private async Task<JsonNode> Register(string username = "owner", string? email = null, string password = Password) =>
        await Ok(HttpMethod.Post, "/api/auth/register", body: new { username, email = email ?? username + "@example.com", password });

    private async Task<(HttpStatusCode Status, JsonNode? Body)> Login(string login, string password = Password) =>
        await Send(HttpMethod.Post, "/api/auth/login", body: new { login, password });

    private async Task<JsonNode> LoginOk(string login, string password = Password)
    {
        var (status, body) = await Login(login, password);
        Assert.True(status == HttpStatusCode.OK, $"login {login}: {status} {body}");
        return body!;
    }

    private async Task<JsonNode> CreateUser(string ownerToken, string username, bool isAdmin = false) =>
        await Ok(HttpMethod.Post, "/api/users", ownerToken,
            new { username, email = username + "@example.com", password = Password, isAdmin });

    private async Task<HttpStatusCode> GraphStatus(string accessToken)
    {
        var (status, _) = await GraphReads.Query(_http, ApiBase, "{ projects { totalCount } }", token: accessToken);
        return status;
    }

    private async Task<JsonNode> GraphData(string query, string token, object? variables = null)
    {
        var (status, body) = await GraphReads.Query(_http, ApiBase, query, variables, token);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Null(body!["errors"]);
        return body["data"]!;
    }

    [Fact]
    public async Task Refresh_rotates_tokens_and_reuse_of_an_old_refresh_token_revokes_the_session()
    {
        var first = await Register();
        var firstAccess = first["accessToken"]!.GetValue<string>();
        var firstRefresh = first["refreshToken"]!.GetValue<string>();

        var (refreshedStatus, refreshedBody) = await Send(HttpMethod.Post, "/api/auth/refresh", body: new { refreshToken = firstRefresh });
        Assert.Equal(HttpStatusCode.OK, refreshedStatus);
        var refreshed = refreshedBody!;
        var secondAccess = refreshed["accessToken"]!.GetValue<string>();
        var secondRefresh = refreshed["refreshToken"]!.GetValue<string>();
        Assert.NotEqual(firstAccess, secondAccess);
        Assert.NotEqual(firstRefresh, secondRefresh);
        Assert.Equal(first["user"]!["id"]!.GetValue<string>(), refreshed["user"]!["id"]!.GetValue<string>());

        // Rotation keeps the session alive: both access tokens belong to it until it is closed.
        Assert.Equal(HttpStatusCode.OK, await GraphStatus(firstAccess));
        Assert.Equal(HttpStatusCode.OK, await GraphStatus(secondAccess));

        var (reuseStatus, reuseBody) = await Send(HttpMethod.Post, "/api/auth/refresh", body: new { refreshToken = firstRefresh });
        Assert.Equal(HttpStatusCode.Unauthorized, reuseStatus);
        Assert.Equal("auth.sessionExpired", reuseBody!["code"]!.GetValue<string>());

        // Reuse is treated as theft: the whole family, including the newest pair, is revoked.
        Assert.Equal(HttpStatusCode.Unauthorized, await GraphStatus(firstAccess));
        Assert.Equal(HttpStatusCode.Unauthorized, await GraphStatus(secondAccess));
        var (newRefreshStatus, _) = await Send(HttpMethod.Post, "/api/auth/refresh", body: new { refreshToken = secondRefresh });
        Assert.Equal(HttpStatusCode.Unauthorized, newRefreshStatus);

        var (unknownStatus, unknownBody) = await Send(HttpMethod.Post, "/api/auth/refresh", body: new { refreshToken = "not-a-real-token" });
        Assert.Equal(HttpStatusCode.Unauthorized, unknownStatus);
        Assert.Equal("auth.sessionExpired", unknownBody!["code"]!.GetValue<string>());

        Assert.Equal(HttpStatusCode.OK, await GraphStatus((await LoginOk("owner"))["accessToken"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Password_change_revokes_all_sessions_and_admin_resets_another_user_without_current_password()
    {
        var owner = await Register();
        var ownerId = Id(owner["user"]!);
        var ownerAccess = owner["accessToken"]!.GetValue<string>();
        var ownerRefresh = owner["refreshToken"]!.GetValue<string>();
        var secondOwnerSession = await LoginOk("owner");
        var secondOwnerAccess = secondOwnerSession["accessToken"]!.GetValue<string>();

        var guest = await CreateUser(ownerAccess, "guest");
        var guestId = Id(guest);
        var guestSession = await LoginOk("guest");
        var guestAccess = guestSession["accessToken"]!.GetValue<string>();
        var guestRefresh = guestSession["refreshToken"]!.GetValue<string>();

        var refused = await Send(HttpMethod.Post, $"/api/users/{ownerId}/password", guestAccess, new { newPassword = "HackedPassw0rd!123" });
        Assert.Equal(HttpStatusCode.Forbidden, refused.Status);
        Assert.Equal("user.ownAccountOnly", refused.Body!["code"]!.GetValue<string>());

        var changed = await Send(HttpMethod.Post, $"/api/users/{ownerId}/password", ownerAccess,
            new { currentPassword = Password, newPassword = NewPassword });
        Assert.Equal(HttpStatusCode.NoContent, changed.Status);

        Assert.Equal(HttpStatusCode.Unauthorized, await GraphStatus(ownerAccess));
        Assert.Equal(HttpStatusCode.Unauthorized, await GraphStatus(secondOwnerAccess));
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Send(HttpMethod.Post, "/api/auth/refresh", body: new { refreshToken = ownerRefresh })).Status);
        Assert.Equal(HttpStatusCode.OK, await GraphStatus(guestAccess));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("owner", Password)).Status);
        var ownerAfter = await LoginOk("owner", NewPassword);
        var ownerAfterAccess = ownerAfter["accessToken"]!.GetValue<string>();

        // An administrator resets somebody else's password without knowing the current one.
        var reset = await Send(HttpMethod.Post, $"/api/users/{guestId}/password", ownerAfterAccess, new { newPassword = ResetPassword });
        Assert.Equal(HttpStatusCode.NoContent, reset.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, await GraphStatus(guestAccess));
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Send(HttpMethod.Post, "/api/auth/refresh", body: new { refreshToken = guestRefresh })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("guest", Password)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Login("guest", ResetPassword)).Status);
    }

    [Fact]
    public async Task Users_rest_actions_enforce_admin_and_self_permissions_versions_and_graphql_listing()
    {
        var unauthenticatedCreate = await Send(HttpMethod.Post, "/api/users", body: new { username = "x", email = "x@example.com", password = Password });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticatedCreate.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Patch, $"/api/users/{Guid.NewGuid()}", body: new { username = "x" })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Delete, $"/api/users/{Guid.NewGuid()}")).Status);

        var owner = await Register();
        var ownerToken = owner["accessToken"]!.GetValue<string>();
        var ownerId = Id(owner["user"]!);
        var ownerVersion = Version(owner["user"]!);
        var guest = await CreateUser(ownerToken, "guest");
        var guestId = Id(guest);
        var guestVersion = Version(guest);
        var guestToken = (await LoginOk("guest"))["accessToken"]!.GetValue<string>();
        Assert.False(guest["isAdmin"]!.GetValue<bool>());

        var deniedCreate = await Send(HttpMethod.Post, "/api/users", guestToken, new { username = "other", email = "other@example.com", password = Password });
        Assert.Equal(HttpStatusCode.Forbidden, deniedCreate.Status);
        Assert.Equal("user.adminOnly", deniedCreate.Body!["code"]!.GetValue<string>());
        var deniedOther = await Send(HttpMethod.Patch, $"/api/users/{ownerId}", guestToken, new { username = "changed", version = ownerVersion });
        Assert.Equal(HttpStatusCode.Forbidden, deniedOther.Status);
        Assert.Equal("user.ownAccountOnly", deniedOther.Body!["code"]!.GetValue<string>());
        var deniedDelete = await Send(HttpMethod.Delete, $"/api/users/{ownerId}?version={Uri.EscapeDataString(ownerVersion)}", guestToken);
        Assert.Equal(HttpStatusCode.Forbidden, deniedDelete.Status);
        Assert.Equal("user.adminOnly", deniedDelete.Body!["code"]!.GetValue<string>());

        var escalate = await Send(HttpMethod.Patch, $"/api/users/{guestId}", guestToken, new { isAdmin = true, version = guestVersion });
        Assert.Equal(HttpStatusCode.Forbidden, escalate.Status);
        Assert.Equal("user.adminRightsAdminOnly", escalate.Body!["code"]!.GetValue<string>());

        var renamed = await Ok(HttpMethod.Patch, $"/api/users/{guestId}", guestToken, new { username = "renamed", version = guestVersion });
        Assert.Equal("renamed", renamed["username"]!.GetValue<string>());
        Assert.NotEqual(guestVersion, Version(renamed));
        var stale = await Send(HttpMethod.Patch, $"/api/users/{guestId}", guestToken, new { email = "stale@example.com", version = guestVersion });
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);

        var promoted = await Ok(HttpMethod.Patch, $"/api/users/{guestId}", ownerToken,
            new { username = "renamed", email = "renamed@example.com", isAdmin = true, version = Version(renamed) });
        Assert.True(promoted["isAdmin"]!.GetValue<bool>());
        Assert.Equal("renamed@example.com", promoted["email"]!.GetValue<string>());

        var users = await GraphData("{ users { totalCount data { username isAdmin } } }", ownerToken);
        Assert.Equal(2, users["users"]!["totalCount"]!.GetValue<int>());
        var listed = users["users"]!["data"]!.AsArray().Single(x => x!["username"]!.GetValue<string>() == "renamed")!;
        Assert.True(listed["isAdmin"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.OK, await GraphStatus(guestToken));

        var selfDelete = await Send(HttpMethod.Delete, $"/api/users/{ownerId}?version={Uri.EscapeDataString(ownerVersion)}", ownerToken);
        Assert.Equal(HttpStatusCode.Conflict, selfDelete.Status);
        Assert.Equal("user.cannotDeleteSelf", selfDelete.Body!["code"]!.GetValue<string>());

        var deleted = await Send(HttpMethod.Delete, $"/api/users/{guestId}?version={Uri.EscapeDataString(Version(promoted))}", ownerToken);
        Assert.Equal(HttpStatusCode.NoContent, deleted.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("renamed", Password)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, await GraphStatus(guestToken));
        var updateMissing = await Send(HttpMethod.Patch, $"/api/users/{guestId}", ownerToken, new { username = "ghost", version = Version(promoted) });
        Assert.Equal(HttpStatusCode.NotFound, updateMissing.Status);
    }

    [Fact]
    public async Task Project_visibility_and_stats_are_scoped_to_membership()
    {
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Send(HttpMethod.Post, "/api/projects", body: new { name = "Unknown" })).Status);

        var owner = await Register("owner");
        var ownerToken = owner["accessToken"]!.GetValue<string>();
        var guest = await CreateUser(ownerToken, "guest");
        var guestId = Id(guest);
        var guestToken = (await LoginOk("guest"))["accessToken"]!.GetValue<string>();

        var project = await Ok(HttpMethod.Post, "/api/projects", ownerToken, new { name = "Private" });
        var projectId = Id(project);
        var p = $"/api/projects/{projectId}";
        var todo = Id(await Ok(HttpMethod.Post, p + "/statuses", ownerToken, new { name = "Todo", color = "#112233" }));
        var done = Id(await Ok(HttpMethod.Post, p + "/statuses", ownerToken, new { name = "Done", color = "#445566" }));
        var set = Id(await Ok(HttpMethod.Post, p + "/status-sets", ownerToken, new { name = "Flow", statusIds = new[] { todo, done } }));
        var type = Id(await Ok(HttpMethod.Post, p + "/task-types", ownerToken, new { name = "Task", statusSetId = set }));
        await Ok(HttpMethod.Post, p + "/series", ownerToken, new { name = "Tasks", prefix = "TSK" });
        await Ok(HttpMethod.Post, p + "/boards", ownerToken, new
        {
            name = "Main", statusSetIds = new[] { set },
            columns = new[]
            {
                new { name = "Todo", statusIds = new[] { todo }, dropStatuses = new Dictionary<Guid, Guid> { [Guid.Parse(set)] = Guid.Parse(todo) } },
                new { name = "Done", statusIds = new[] { done }, dropStatuses = new Dictionary<Guid, Guid> { [Guid.Parse(set)] = Guid.Parse(done) } }
            }
        });
        await Ok(HttpMethod.Post, p + "/tasks", ownerToken, new { title = "A", typeId = type });
        await Ok(HttpMethod.Post, p + "/tasks", ownerToken, new { title = "B", typeId = type });

        var (statsStatus, stats) = await GraphReads.Get(_http, ApiBase, $"/projects/{projectId}/stats", ownerToken);
        Assert.Equal(HttpStatusCode.OK, statsStatus);
        Assert.Equal(2, stats!["tasks"]!.GetValue<int>());
        Assert.Equal(1, stats["boards"]!.GetValue<int>());
        Assert.Equal(2, stats["statuses"]!.GetValue<int>());
        Assert.Equal(1, stats["statusSets"]!.GetValue<int>());
        Assert.Equal(1, stats["taskTypes"]!.GetValue<int>());
        Assert.Equal(1, stats["series"]!.GetValue<int>());
        Assert.NotNull(stats["linkTypes"]);

        var before = await GraphData("{ projects { totalCount data { id name } } }", guestToken);
        Assert.Equal(0, before["projects"]!["totalCount"]!.GetValue<int>());
        var (projectStatus, projectBody) = await GraphReads.Get(_http, ApiBase, $"/projects/{projectId}", guestToken);
        Assert.Equal(HttpStatusCode.NotFound, projectStatus);
        Assert.Null(projectBody);
        Assert.Equal(HttpStatusCode.NotFound,
            (await GraphReads.Get(_http, ApiBase, $"/projects/{projectId}/stats", guestToken)).Status);
        var deniedUpdate = await Send(HttpMethod.Patch, p, guestToken, new { name = "Stolen", version = Version(project) });
        Assert.Equal(HttpStatusCode.NotFound, deniedUpdate.Status);

        await Ok(HttpMethod.Post, p + "/members", ownerToken, new { userId = guestId });
        var after = await GraphData("{ projects { totalCount data { id name } } }", guestToken);
        Assert.Equal(1, after["projects"]!["totalCount"]!.GetValue<int>());
        var visible = Assert.Single(after["projects"]!["data"]!.AsArray());
        Assert.Equal(projectId, visible!["id"]!.GetValue<string>());
        Assert.Equal("Private", visible["name"]!.GetValue<string>());
        var (memberStatsStatus, memberStats) = await GraphReads.Get(_http, ApiBase, $"/projects/{projectId}/stats", guestToken);
        Assert.Equal(HttpStatusCode.OK, memberStatsStatus);
        Assert.Equal(2, memberStats!["tasks"]!.GetValue<int>());
    }

    [Fact]
    public async Task Workspace_problems_requires_sign_in_and_is_not_available_on_the_server()
    {
        var owner = await Register();
        var token = owner["accessToken"]!.GetValue<string>();

        var (anonymousStatus, anonymousBody) = await GraphReads.Get(_http, ApiBase, "/workspace/problems");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousStatus);
        Assert.Equal("auth.required", anonymousBody!["code"]!.GetValue<string>());

        var (signedInStatus, signedInBody) = await GraphReads.Get(_http, ApiBase, "/workspace/problems", token);
        Assert.Equal(HttpStatusCode.NotFound, signedInStatus);
        Assert.Equal("entity.notFound", signedInBody!["code"]!.GetValue<string>());
        Assert.Contains("only in a desktop workspace", signedInBody["error"]!.GetValue<string>());
    }
}
