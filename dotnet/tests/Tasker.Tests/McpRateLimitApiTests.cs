using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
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

public class McpRateLimitApiTests
{
    private sealed class EmptyModule : Module;

    private sealed class Host : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _http;

        private Host(WebApplication app, HttpClient http)
        {
            _app = app;
            _http = http;
        }

        public HttpClient Http => _http;

        public static async Task<Host> Start(string[] args)
        {
            var builder = TaskerWebApp.CreateBuilder<EmptyModule>(
                ["--jwtkey=test-signing-key-012345678901234567890123456789", .. args], TaskerMode.Server);
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            app.MapTasker();
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            return new Host(app, new HttpClient { BaseAddress = new Uri(address) });
        }

        public async ValueTask DisposeAsync()
        {
            _http.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private static async Task<string> LoginOwner(Host host)
    {
        using var response = await host.Http.PostAsJsonAsync("/api/auth/register",
            new { username = "owner", email = "owner@example.com", password = "Passw0rd!123" });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        return body["accessToken"]!.GetValue<string>();
    }

    private static async Task<string> AgentToken(Host host, string ownerToken, string username)
    {
        using var create = new HttpRequestMessage(HttpMethod.Post, "/api/agents")
        {
            Content = JsonContent.Create(new { username })
        };
        create.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        using var created = await host.Http.SendAsync(create);
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        var agentId = JsonNode.Parse(await created.Content.ReadAsStringAsync())!["id"]!.GetValue<string>();

        using var issue = new HttpRequestMessage(HttpMethod.Post, $"/api/agents/{agentId}/tokens")
        {
            Content = JsonContent.Create(new { name = "rate-limit-test" })
        };
        issue.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        using var issued = await host.Http.SendAsync(issue);
        Assert.True(issued.IsSuccessStatusCode, await issued.Content.ReadAsStringAsync());
        return JsonNode.Parse(await issued.Content.ReadAsStringAsync())!["token"]!.GetValue<string>();
    }

    private static async Task<HttpResponseMessage> ListTools(Host host, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""",
                Encoding.UTF8, new MediaTypeHeaderValue("application/json"))
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await host.Http.SendAsync(request);
    }

    [Fact]
    public async Task Mcp_calls_are_limited_per_agent_and_reset_after_the_window()
    {
        // 1 second was shorter than three sequential MCP requests on a busy CI
        // runner, so the window could reset before the limited call.
        await using var host = await Host.Start(["--mcpratelimit=2", "--mcpratewindow=00:00:10"]);
        var ownerToken = await LoginOwner(host);
        var firstAgent = await AgentToken(host, ownerToken, "bot-one");
        var secondAgent = await AgentToken(host, ownerToken, "bot-two");

        using (var first = await ListTools(host, firstAgent)) Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using (var second = await ListTools(host, firstAgent)) Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using (var limited = await ListTools(host, firstAgent))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.Equal("mcp.rateLimited", JsonNode.Parse(await limited.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
            Assert.InRange(int.Parse(limited.Headers.GetValues("Retry-After").Single()), 1, 10);
        }

        using (var other = await ListTools(host, secondAgent)) Assert.Equal(HttpStatusCode.OK, other.StatusCode);

        await Task.Delay(10300);
        using (var afterWindow = await ListTools(host, firstAgent)) Assert.Equal(HttpStatusCode.OK, afterWindow.StatusCode);
    }
}
