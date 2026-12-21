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
using Microsoft.Extensions.Hosting;
using Tasker.Web;
using Xunit;

namespace Tasker.Tests;

public class LoginRateLimitApiTests
{
    private sealed class EmptyModule : Module;

    private sealed class FrozenTime(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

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

        public static async Task<Host> Start(string[] args, TimeProvider? time = null)
        {
            var builder = TaskerWebApp.CreateBuilder<EmptyModule>(
                ["--jwtkey=test-signing-key-012345678901234567890123456789", .. args], TaskerMode.Server);
            if (time != null)
                builder.Host.ConfigureContainer<ContainerBuilder>((_, container) => container.RegisterInstance(time).As<TimeProvider>());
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

    private static async Task<HttpResponseMessage> Login(Host host, string login, string password, string? forwardedFor = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { login, password })
        };
        if (forwardedFor != null) request.Headers.Add("X-Forwarded-For", forwardedFor);
        return await host.Http.SendAsync(request);
    }

    private static async Task<JsonNode> Register(Host host, string username, string email)
    {
        using var response = await host.Http.PostAsJsonAsync("/api/auth/register",
            new { username, email, password = "Passw0rd!123" });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    private static async Task<JsonNode> CreateUser(Host host, string ownerToken, string username, string email)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/users")
        {
            Content = JsonContent.Create(new { username, email, password = "Passw0rd!123" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        using var response = await host.Http.SendAsync(request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    private static async Task<HttpResponseMessage> ChangePassword(Host host, string token, string userId, string currentPassword, string newPassword)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/users/{userId}/password")
        {
            Content = JsonContent.Create(new { currentPassword, newPassword })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await host.Http.SendAsync(request);
    }

    private static int RetryAfterSeconds(HttpResponseMessage response) =>
        int.Parse(response.Headers.GetValues("Retry-After").Single());

    [Fact]
    public async Task Login_locks_one_account_then_allows_it_and_other_users_after_the_window()
    {
        var time = new FrozenTime(DateTimeOffset.UtcNow);
        await using var host = await Host.Start(
            ["--loginattempts=3", "--loginipattempts=50", "--loginwindow=00:00:01"], time);
        var owner = await Register(host, "owner", "owner@example.com");
        var ownerToken = owner["accessToken"]!.GetValue<string>();
        await CreateUser(host, ownerToken, "guest", "guest@example.com");

        for (var i = 0; i < 3; i++)
        {
            using var failed = await Login(host, "owner", "wrong");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
            Assert.Equal("auth.invalidCredentials", JsonNode.Parse(await failed.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
        }

        using var blocked = await Login(host, "owner", "Passw0rd!123");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal("auth.tooManyAttempts", JsonNode.Parse(await blocked.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
        Assert.InRange(RetryAfterSeconds(blocked), 1, 2);

        using var other = await Login(host, "guest", "Passw0rd!123");
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);

        time.Advance(TimeSpan.FromSeconds(1.1));
        using var afterWindow = await Login(host, "owner", "Passw0rd!123");
        Assert.Equal(HttpStatusCode.OK, afterWindow.StatusCode);
    }

    [Fact]
    public async Task Login_locks_a_noisy_ip_and_honours_the_forwarded_client_address()
    {
        var time = new FrozenTime(DateTimeOffset.UtcNow);
        await using var host = await Host.Start(
            ["--loginattempts=100", "--loginipattempts=2", "--loginwindow=00:00:01"], time);
        await Register(host, "owner", "owner@example.com");

        for (var i = 0; i < 2; i++)
        {
            using var failed = await Login(host, $"ghost{i}", "wrong");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        using var blocked = await Login(host, "owner", "Passw0rd!123");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.InRange(RetryAfterSeconds(blocked), 1, 2);

        // The same server behind a loopback proxy sees a different client address and stays usable.
        using var proxied = await Login(host, "owner", "Passw0rd!123", "203.0.113.17");
        Assert.Equal(HttpStatusCode.OK, proxied.StatusCode);

        time.Advance(TimeSpan.FromSeconds(1.1));
        using var afterWindow = await Login(host, "owner", "Passw0rd!123");
        Assert.Equal(HttpStatusCode.OK, afterWindow.StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_locks_wrong_current_password_checks()
    {
        var time = new FrozenTime(DateTimeOffset.UtcNow);
        await using var host = await Host.Start(
            ["--loginattempts=3", "--loginipattempts=50", "--loginwindow=00:00:01"], time);
        var owner = await Register(host, "owner", "owner@example.com");
        var token = owner["accessToken"]!.GetValue<string>();
        var id = owner["user"]!["id"]!.GetValue<string>();

        for (var i = 0; i < 3; i++)
        {
            using var failed = await ChangePassword(host, token, id, "wrong", "NewPassw0rd!123");
            Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
            Assert.Equal("user.currentPasswordIncorrect", JsonNode.Parse(await failed.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
        }

        using var blocked = await ChangePassword(host, token, id, "Passw0rd!123", "NewPassw0rd!123");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal("auth.tooManyAttempts", JsonNode.Parse(await blocked.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
        Assert.InRange(RetryAfterSeconds(blocked), 1, 2);

        time.Advance(TimeSpan.FromSeconds(1.1));
        using var changed = await ChangePassword(host, token, id, "Passw0rd!123", "NewPassw0rd!123");
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        using var login = await Login(host, "owner", "NewPassw0rd!123");
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }
}
