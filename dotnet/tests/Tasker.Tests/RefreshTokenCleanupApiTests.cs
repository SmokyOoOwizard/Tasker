using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Autofac;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tasker.Core.Auth;
using Tasker.Web;
using Xunit;

namespace Tasker.Tests;

public class RefreshTokenCleanupApiTests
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

        private Host(WebApplication app)
        {
            _app = app;
            Http = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!.Addresses.First()) };
        }

        public HttpClient Http { get; }

        public static async Task<Host> Start(TimeProvider time)
        {
            var builder = TaskerWebApp.CreateBuilder<EmptyModule>(
                ["--jwtkey=test-signing-key-012345678901234567890123456789"], TaskerMode.Server);
            builder.Host.ConfigureContainer<ContainerBuilder>((_, container) => container.RegisterInstance(time).As<TimeProvider>());
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            app.MapTasker();
            await app.StartAsync();
            return new Host(app);
        }

        public async Task<T> InScope<T>(Func<IServiceProvider, Task<T>> action)
        {
            using var scope = _app.Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
            return await action(scope.ServiceProvider);
        }

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    [Fact]
    public async Task Refresh_and_logout_work_after_expired_tokens_are_deleted()
    {
        var time = new FrozenTime(DateTimeOffset.UtcNow);
        await using var host = await Host.Start(time);
        var registered = await host.Http.PostAsJsonAsync("/api/auth/register",
            new { username = "owner", email = "owner@example.com", password = "Passw0rd!123" });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        var firstRefresh = JsonNode.Parse(await registered.Content.ReadAsStringAsync())!["refreshToken"]!.GetValue<string>();

        time.Advance(TimeSpan.FromDays(31));
        var loggedIn = await host.Http.PostAsJsonAsync("/api/auth/login",
            new { login = "owner", password = "Passw0rd!123" });
        Assert.Equal(HttpStatusCode.OK, loggedIn.StatusCode);
        var liveRefresh = JsonNode.Parse(await loggedIn.Content.ReadAsStringAsync())!["refreshToken"]!.GetValue<string>();

        var deleted = await host.InScope(async services =>
            await services.GetRequiredService<IRefreshTokenStorage>().DeleteExpired(time.GetUtcNow()));
        Assert.Equal(1, deleted);

        var refreshed = await host.Http.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = liveRefresh });
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var rotatedRefresh = JsonNode.Parse(await refreshed.Content.ReadAsStringAsync())!["refreshToken"]!.GetValue<string>();

        var logout = await host.Http.PostAsJsonAsync("/api/auth/logout", new { refreshToken = rotatedRefresh });
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        var afterLogout = await host.Http.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = rotatedRefresh });
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
        Assert.Equal("auth.sessionExpired", JsonNode.Parse(await afterLogout.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());

        // Revoked but unexpired tokens stay: they are still needed to detect refresh-token reuse.
        Assert.Equal(0, await host.InScope(async services =>
            await services.GetRequiredService<IRefreshTokenStorage>().DeleteExpired(time.GetUtcNow())));
    }
}
