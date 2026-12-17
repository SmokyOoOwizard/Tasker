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
using Tasker.Core.AgentActivity;
using Tasker.Web;
using Xunit;

namespace Tasker.Tests;

public sealed class AgentActivityApiTests : IAsyncLifetime
{
    private sealed class EmptyModule : Module;
    private WebApplication app = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        var builder = TaskerWebApp.CreateBuilder<EmptyModule>([], TaskerMode.Server);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        app = builder.Build();
        app.MapTasker();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        http = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async Task DisposeAsync()
    {
        http.Dispose();
        await app.StopAsync();
        await app.DisposeAsync();
    }

    private async Task<(HttpStatusCode Status, JsonNode? Body)> Send(HttpMethod method, string path, string? token = null, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text));
    }

    [Fact]
    public async Task Server_read_checks_identity_visibility_and_cursor()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, $"/api/agents/{Guid.NewGuid()}/activity")).Status);
        var owner = (await Send(HttpMethod.Post, "/api/auth/register", body: new { username = "owner", email = "owner@example.com", password = "Passw0rd!123" })).Body!;
        var token = owner["accessToken"]!.GetValue<string>();
        await Send(HttpMethod.Post, "/api/users", token, new { username = "guest", email = "guest@example.com", password = "Passw0rd!123" });
        var guest = (await Send(HttpMethod.Post, "/api/auth/login", body: new { login = "guest", password = "Passw0rd!123" })).Body!["accessToken"]!.GetValue<string>();
        var agent = Guid.Parse((await Send(HttpMethod.Post, "/api/agents", token, new { username = "bot" })).Body!["id"]!.GetValue<string>());
        var project = Guid.Parse((await Send(HttpMethod.Post, "/api/projects", token, new { name = "Visible" })).Body!["id"]!.GetValue<string>());
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<IAgentActivityStorage>();
            foreach (var p in new Guid?[] { project, project, null, Guid.NewGuid() })
                await store.Append(new(agent, p, Guid.NewGuid(), TaskActivityOperation.Create, TaskActivityOutcome.Success, DateTimeOffset.UtcNow));
        }
        var path = $"/api/agents/{agent}/activity";
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, path, guest)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, $"/api/agents/{Guid.NewGuid()}/activity", token)).Status);
        foreach (var query in new[] { "?limit=0", "?limit=101", "?beforeSequence=0", "?limit=oops" })
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, path + query, token)).Status);
        var first = (await Send(HttpMethod.Get, path + "?limit=1", token)).Body!.AsArray();
        Assert.Single(first);
        var sequence = first[0]!["sequence"]!.GetValue<long>();
        var second = (await Send(HttpMethod.Get, path + $"?limit=1&beforeSequence={sequence}", token)).Body!.AsArray();
        Assert.Single(second);
        Assert.True(second[0]!["sequence"]!.GetValue<long>() < sequence);
        var end = (await Send(HttpMethod.Get, path + $"?beforeSequence={second[0]!["sequence"]!.GetValue<long>()}", token)).Body!.AsArray();
        Assert.Empty(end);
    }

    [Fact]
    public async Task Agent_owner_cannot_read_snapshots_from_a_project_they_cannot_see()
    {
        var admin = (await Send(HttpMethod.Post, "/api/auth/register", body: new { username = "admin", email = "admin@example.com", password = "Passw0rd!123" })).Body!;
        var adminToken = admin["accessToken"]!.GetValue<string>();
        await Send(HttpMethod.Post, "/api/users", adminToken, new { username = "owner", email = "owner@example.com", password = "Passw0rd!123" });
        var ownerToken = (await Send(HttpMethod.Post, "/api/auth/login", body: new { login = "owner", password = "Passw0rd!123" })).Body!["accessToken"]!.GetValue<string>();
        var agent = Guid.Parse((await Send(HttpMethod.Post, "/api/agents", ownerToken, new { username = "ownerbot" })).Body!["id"]!.GetValue<string>());
        var project = Guid.Parse((await Send(HttpMethod.Post, "/api/projects", adminToken, new { name = "Private" })).Body!["id"]!.GetValue<string>());
        var task = Guid.NewGuid();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<IAgentActivityStorage>();
            var secret = new TaskContentSnapshot(project, task, "confidential title", "confidential description", []);
            await store.Append(new(agent, project, task, TaskActivityOperation.Create, TaskActivityOutcome.Success, DateTimeOffset.UtcNow, After: secret, CommentAfter: "confidential comment"));
        }
        var ownerPage = await Send(HttpMethod.Get, $"/api/agents/{agent}/activity", ownerToken);
        Assert.Equal(HttpStatusCode.OK, ownerPage.Status);
        Assert.Empty(ownerPage.Body!.AsArray());
        var adminPage = await Send(HttpMethod.Get, $"/api/agents/{agent}/activity", adminToken);
        Assert.Single(adminPage.Body!.AsArray());
        Assert.Equal("Private", adminPage.Body![0]!["projectName"]!.GetValue<string>());
        Assert.Equal("confidential title", adminPage.Body![0]!["taskTitle"]!.GetValue<string>());
        Assert.Equal("confidential title", adminPage.Body![0]!["entry"]!["after"]!["title"]!.GetValue<string>());
        Assert.Equal("confidential comment", adminPage.Body![0]!["entry"]!["commentAfter"]!.GetValue<string>());
    }

    [Fact]
    public async Task Desktop_read_uses_local_human_and_returns_empty_history()
    {
        using var daemon = new DaemonFixture();
        await daemon.Workspace("activity", "Demo");
        var status = await daemon.Start();
        var api = $"http://127.0.0.1:{status.Port}/w/{status.Workspaces[0].Key}/api";
        using var client = new HttpClient();
        using var created = await client.PostAsJsonAsync(api + "/agents", new { username = "activitybot" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var agent = JsonNode.Parse(await created.Content.ReadAsStringAsync())!["id"]!.GetValue<string>();
        using var response = await client.GetAsync(api + $"/agents/{agent}/activity");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsArray());
        using var missing = await client.GetAsync(api + $"/agents/{Guid.NewGuid()}/activity");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
}
