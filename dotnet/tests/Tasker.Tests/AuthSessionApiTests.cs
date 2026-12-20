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

public class AuthSessionApiTests : IAsyncLifetime
{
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

    private async Task<HttpStatusCode> GraphStatus(string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/graphql")
        {
            Content = JsonContent.Create(new { query = "{ projects { totalCount } }" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await _http.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task Logout_revokes_the_current_session_access_token_only()
    {
        var registered = await _http.PostAsJsonAsync("/api/auth/register",
            new { username = "owner", email = "owner@example.com", password = "Passw0rd!123" });
        Assert.True(registered.IsSuccessStatusCode);
        var first = JsonNode.Parse(await registered.Content.ReadAsStringAsync())!;
        var firstAccess = first["accessToken"]!.GetValue<string>();
        var firstRefresh = first["refreshToken"]!.GetValue<string>();

        var loggedIn = await _http.PostAsJsonAsync("/api/auth/login", new { login = "owner", password = "Passw0rd!123" });
        Assert.Equal(HttpStatusCode.OK, loggedIn.StatusCode);
        var second = JsonNode.Parse(await loggedIn.Content.ReadAsStringAsync())!;
        var secondAccess = second["accessToken"]!.GetValue<string>();

        Assert.Equal(HttpStatusCode.OK, await GraphStatus(firstAccess));
        Assert.Equal(HttpStatusCode.OK, await GraphStatus(secondAccess));

        using var logout = await _http.PostAsJsonAsync("/api/auth/logout", new { refreshToken = firstRefresh });
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await GraphStatus(firstAccess));
        Assert.Equal(HttpStatusCode.OK, await GraphStatus(secondAccess));

        using var refresh = await _http.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = firstRefresh });
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }
}
