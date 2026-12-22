using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Autofac;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tasker.Core;
using Tasker.Core.Users;
using Tasker.Storage.Db;
using Tasker.Storage.Db.Configs.Tasker;
using Tasker.Web;
using Xunit;

namespace Tasker.Tests;

public class FirstAdminRegistrationTests
{
    private const string SigningKey = "test-signing-key-012345678901234567890123456789";
    private const string Password = "Passw0rd!123";

    private sealed class EmptyModule : Module;

    private sealed class Host : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private Host(WebApplication app, HttpClient http)
        {
            _app = app;
            Http = http;
        }

        public HttpClient Http { get; }

        public static async Task<Host> StartAsync(Action<DbConfigs> configure)
        {
            var builder = TaskerWebApp.CreateBuilder<EmptyModule>(
                ["--jwtkey=" + SigningKey], TaskerMode.Server,
                configs => configure(configs.OfType<DbConfigs>().Single()));
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            app.MapTasker();
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            return new Host(app, new HttpClient { BaseAddress = new Uri(address) });
        }

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private static async Task AssertSingleRegistrationAsync(IReadOnlyList<Host> hosts)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = hosts.Select((host, index) => Task.Run(async () =>
        {
            await gate.Task;
            using var response = await host.Http.PostAsJsonAsync("/api/auth/register",
                new { username = $"user{index}", email = $"user{index}@example.com", password = Password });
            var text = await response.Content.ReadAsStringAsync();
            return (Host: host, Status: response.StatusCode, Body: text.Length == 0 ? null : JsonNode.Parse(text));
        })).ToArray();
        gate.SetResult();

        var results = await Task.WhenAll(attempts);
        var winner = Assert.Single(results, x => x.Status == HttpStatusCode.Created);
        foreach (var loser in results.Where(x => x.Status != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.Forbidden, loser.Status);
            Assert.Equal("user.registrationClosed", loser.Body!["code"]!.GetValue<string>());
        }
        Assert.True(winner.Body!["user"]!["isAdmin"]!.GetValue<bool>());

        var token = winner.Body["accessToken"]!.GetValue<string>();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/graphql")
        {
            Content = JsonContent.Create(new { query = "{ users { totalCount data { username isAdmin } } }" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await winner.Host.Http.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var graph = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Null(graph["errors"]);
        var users = graph["data"]!["users"]!;
        Assert.Equal(1, users["totalCount"]!.GetValue<int>());
        var only = Assert.Single(users["data"]!.AsArray());
        Assert.True(only!["isAdmin"]!.GetValue<bool>());

        // Метка закрывает только первую регистрацию: действующий админ по-прежнему создаёт других админов.
        using var createAdmin = new HttpRequestMessage(HttpMethod.Post, "/api/users")
        {
            Content = JsonContent.Create(new
            {
                username = "second-admin", email = "second-admin@example.com", password = Password, isAdmin = true
            })
        };
        createAdmin.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var created = await winner.Host.Http.SendAsync(createAdmin);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True(JsonNode.Parse(await created.Content.ReadAsStringAsync())!["isAdmin"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Parallel_registrations_on_shared_sqlite_create_exactly_one_admin()
    {
        var file = Path.Combine(Path.GetTempPath(), $"tasker-first-admin-{Guid.NewGuid():N}.db");
        var hosts = new List<Host>();
        try
        {
            for (var i = 0; i < 4; i++)
                hosts.Add(await Host.StartAsync(db => db.SqliteFile = file));
            await AssertSingleRegistrationAsync(hosts);
        }
        finally
        {
            foreach (var host in hosts) await host.DisposeAsync();
            SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Parallel_registrations_on_shared_postgres_create_exactly_one_admin()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        if (database is null) return;
        var hosts = new List<Host>();
        try
        {
            for (var i = 0; i < 4; i++)
                hosts.Add(await Host.StartAsync(db => db.PostgresConnectionString = database.ConnectionString));
            await AssertSingleRegistrationAsync(hosts);
        }
        finally
        {
            foreach (var host in hosts) await host.DisposeAsync();
        }
    }

    [Fact]
    public async Task Existing_users_without_a_claim_row_still_close_registration()
    {
        var file = Path.Combine(Path.GetTempPath(), $"tasker-legacy-admin-{Guid.NewGuid():N}.db");
        try
        {
            var containerBuilder = new ContainerBuilder();
            containerBuilder.RegisterModule(new DbStorageModule(new DbConfigs { SqliteFile = file }));
            await using (var container = containerBuilder.Build())
            {
                await container.Resolve<IStorageLifecycle>().Start(default);
                await using var scope = container.BeginLifetimeScope();
                await scope.Resolve<IUserStorage>().Add(new User
                {
                    Id = Guid.NewGuid(),
                    Username = "legacy",
                    Email = "legacy@example.com",
                    IsAdmin = true,
                    CreatedAt = DateTimeOffset.UtcNow,
                    Version = ""
                }, new UserCredentials("hash", Guid.NewGuid()));
            }

            await using var host = await Host.StartAsync(db => db.SqliteFile = file);
            using var response = await host.Http.PostAsJsonAsync("/api/auth/register",
                new { username = "new", email = "new@example.com", password = Password });
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("user.registrationClosed", JsonNode.Parse(await response.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());

            var auditBuilder = new ContainerBuilder();
            auditBuilder.RegisterModule(new DbStorageModule(new DbConfigs { SqliteFile = file }));
            await using var audit = auditBuilder.Build();
            await using var auditScope = audit.BeginLifetimeScope();
            Assert.Equal(0, await auditScope.Resolve<AppDbContext>().RegistrationClaims.CountAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }
}
