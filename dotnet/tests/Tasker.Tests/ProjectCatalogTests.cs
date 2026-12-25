using System.Globalization;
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
using Tasker.Core.Projects;
using Tasker.Daemon;
using Tasker.Daemon.Host;
using Tasker.Global;
using Tasker.Storage.Files.Workspaces;
using Tasker.Web;
using Tasker.Web.Projects;
using Tasker.Web.Workspaces;
using Xunit;

namespace Tasker.Tests;

/// <summary><c>GET /api/project-catalog</c>: локальный демон (все открытые области) и сервер (проекты по участию).</summary>
public class ProjectCatalogTests
{
    private const string Password = "Passw0rd!123";

    private sealed class EmptyModule : Module;

    private static JsonNode[] Providers(JsonNode catalog) =>
        catalog["providers"]!.AsArray().Select(x => x!).ToArray();

    private static JsonNode[] Projects(JsonNode catalog) =>
        catalog["projects"]!.AsArray().Select(x => x!).ToArray();

    private static JsonNode Provider(JsonNode catalog, string id) =>
        Providers(catalog).Single(x => x["id"]!.GetValue<string>() == id);

    private static string[] Segments(JsonNode node) =>
        node["pathSegments"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray();

    private static string[] ExpectedSegments(string path)
    {
        var root = Path.GetPathRoot(path)!;
        var rest = path[root.Length..]
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        if (OperatingSystem.IsWindows() && root.TrimEnd('\\', '/') is { Length: > 0 } disk)
            return [disk, .. rest];
        return rest;
    }

    private static async Task<Project> AddProject(WorkspaceLease lease, string name)
    {
        var id = Guid.NewGuid();
        var storage = lease.Resolve<IProjectStorage>();
        await storage.Add(new Project
        {
            Id = id,
            Name = name,
            CreatedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
            Version = ""
        });
        return (await storage.GetById(id))!;
    }

    private static async Task<JsonNode> GetCatalog(HttpClient http, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/project-catalog");
        if (token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    [Fact]
    public async Task Local_catalog_lists_all_opened_workspaces_at_the_server_root()
    {
        using var home = new IsolatedHome();
        var parent = Path.Combine(Path.GetTempPath(), "tasker-catalog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(parent);
        try
        {
            var alphaPath = Directory.CreateDirectory(Path.Combine(parent, "Alpha")).FullName;
            var cyrillicPath = Directory.CreateDirectory(Path.Combine(parent, "Задачи")).FullName;

            var builder = TaskerWebApp.CreateBuilder<WebTestModule>([], TaskerMode.Local, localMcp: true);
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            await using var app = builder.Build();
            app.MapTaskerMcpHost();
            await app.StartAsync();
            try
            {
                var registry = app.Services.GetRequiredService<WorkspaceRegistry>();
                await using var alpha = await registry.Open(WorkspaceLocation.Files(alphaPath));
                await using var cyrillic = await registry.Open(WorkspaceLocation.Files(cyrillicPath));
                var alphaProject = await AddProject(alpha, "Alpha project");
                var cyrillicProject = await AddProject(cyrillic, "Задачи project");

                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
                using var http = new HttpClient { BaseAddress = new Uri(address) };

                var catalog = await GetCatalog(http);

                Assert.Equal(2, Providers(catalog).Length);
                var alphaProvider = Provider(catalog, alpha.Location.Id);
                Assert.Equal("Alpha", alphaProvider["name"]!.GetValue<string>());
                Assert.Equal("local-folder", alphaProvider["kind"]!.GetValue<string>());
                Assert.Equal(alpha.Location.Path, alphaProvider["path"]!.GetValue<string>());
                Assert.Equal(ExpectedSegments(alpha.Location.Path), Segments(alphaProvider));
                Assert.Equal($"/w/{Uri.EscapeDataString(alpha.Key)}", alphaProvider["basePath"]!.GetValue<string>());
                Assert.Equal("ready", alphaProvider["state"]!.GetValue<string>());
                Assert.Equal(alpha.Key, alphaProvider["key"]!.GetValue<string>());
                Assert.Null(alphaProvider["error"]);

                var cyrillicProvider = Provider(catalog, cyrillic.Location.Id);
                var encodedBase = $"/w/{Uri.EscapeDataString(cyrillic.Key)}";
                Assert.Equal(encodedBase, cyrillicProvider["basePath"]!.GetValue<string>());
                Assert.Contains("%", encodedBase);
                Assert.Equal(cyrillic.Key, cyrillicProvider["key"]!.GetValue<string>());

                var items = Projects(catalog);
                Assert.Equal(2, items.Length);
                var alphaItem = items.Single(x => x["id"]!.GetValue<string>() == alphaProject.Id.ToString());
                Assert.Equal("Alpha project", alphaItem["name"]!.GetValue<string>());
                Assert.Equal(alphaProject.Version, alphaItem["version"]!.GetValue<string>());
                Assert.Equal(alphaProject.CreatedAt, DateTimeOffset.Parse(
                    alphaItem["createdAt"]!.GetValue<string>(), CultureInfo.InvariantCulture));
                Assert.Equal(alpha.Location.Id, alphaItem["providerId"]!.GetValue<string>());
                var cyrillicItem = items.Single(x => x["id"]!.GetValue<string>() == cyrillicProject.Id.ToString());
                Assert.Equal(cyrillic.Location.Id, cyrillicItem["providerId"]!.GetValue<string>());

                // Корень без области по-прежнему закрыт для остального API: послабление только для каталога.
                using var blocked = await http.GetAsync("/api/projects");
                Assert.Equal(HttpStatusCode.NotFound, blocked.StatusCode);
                var blockedBody = JsonNode.Parse(await blocked.Content.ReadAsStringAsync())!;
                Assert.Equal("workspace.notInAddress", blockedBody["code"]!.GetValue<string>());
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public async Task Local_catalog_adds_opening_and_failed_daemon_workspaces_and_keeps_working()
    {
        using var home = new IsolatedHome();
        var parent = Path.Combine(Path.GetTempPath(), "tasker-catalog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(parent);
        try
        {
            var readyPath = Directory.CreateDirectory(Path.Combine(parent, "Ready")).FullName;
            var openingPath = Directory.CreateDirectory(Path.Combine(parent, "Opening")).FullName;
            var failedPath = Path.Combine(parent, "Gone");
            var ready = WorkspaceLocation.Files(readyPath);
            var opening = WorkspaceLocation.Files(openingPath);
            var failed = WorkspaceLocation.Files(failedPath);

            var state = new DaemonRuntimeState(0, 0);
            state.SetWorkspaces(
            [
                new WorkspaceStatus(WorkspaceKind.Files, opening.Path, WorkspaceState.Opening, null, null),
                new WorkspaceStatus(WorkspaceKind.Files, failed.Path, WorkspaceState.Failed, null, "The folder is gone"),
                // Реестр уже открыл область, поэтому состояние демона не должно продублировать провайдера.
                new WorkspaceStatus(WorkspaceKind.Files, ready.Path, WorkspaceState.Opening, null, null),
                new WorkspaceStatus(WorkspaceKind.Sqlite, Path.Combine(parent, "legacy.db"), WorkspaceState.Failed, null, "legacy"),
                new WorkspaceStatus(WorkspaceKind.Files, "\0broken", WorkspaceState.Opening, null, null),
            ]);

            var builder = TaskerWebApp.CreateBuilder<WebTestModule>([], TaskerMode.Local, localMcp: true);
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton<IProjectCatalogPendingProviders>(new DaemonProjectCatalogPendingProviders(state));
            await using var app = builder.Build();
            app.MapTaskerMcpHost();
            await app.StartAsync();
            try
            {
                var registry = app.Services.GetRequiredService<WorkspaceRegistry>();
                await using var lease = await registry.Open(ready);
                var project = await AddProject(lease, "Ready project");

                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
                using var http = new HttpClient { BaseAddress = new Uri(address) };
                var catalog = await GetCatalog(http);

                Assert.Equal(3, Providers(catalog).Length);
                var readyProvider = Provider(catalog, ready.Id);
                Assert.Equal("ready", readyProvider["state"]!.GetValue<string>());
                Assert.Equal($"/w/{Uri.EscapeDataString(lease.Key)}", readyProvider["basePath"]!.GetValue<string>());
                Assert.Equal(lease.Key, readyProvider["key"]!.GetValue<string>());

                var openingProvider = Provider(catalog, opening.Id);
                Assert.Equal("opening", openingProvider["state"]!.GetValue<string>());
                Assert.Null(openingProvider["error"]);
                Assert.Null(openingProvider["key"]);
                Assert.Equal("", openingProvider["basePath"]!.GetValue<string>());
                Assert.Equal(opening.Path, openingProvider["path"]!.GetValue<string>());
                Assert.Equal(ExpectedSegments(opening.Path), Segments(openingProvider));

                var failedProvider = Provider(catalog, failed.Id);
                Assert.Equal("error", failedProvider["state"]!.GetValue<string>());
                Assert.Equal("The folder is gone", failedProvider["error"]!.GetValue<string>());
                Assert.Null(failedProvider["key"]);
                Assert.Equal("", failedProvider["basePath"]!.GetValue<string>());

                var item = Assert.Single(Projects(catalog));
                Assert.Equal(project.Id.ToString(), item["id"]!.GetValue<string>());
                Assert.Equal(ready.Id, item["providerId"]!.GetValue<string>());
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public async Task Server_catalog_is_one_provider_and_respects_project_membership()
    {
        var builder = TaskerWebApp.CreateBuilder<EmptyModule>(
            ["--jwtkey=test-signing-key-012345678901234567890123456789"], TaskerMode.Server);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.MapTasker();
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var http = new HttpClient { BaseAddress = new Uri(address) };

            using (var anonymous = await http.GetAsync("/api/project-catalog"))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
                var body = JsonNode.Parse(await anonymous.Content.ReadAsStringAsync())!;
                Assert.Equal("auth.required", body["code"]!.GetValue<string>());
            }

            var owner = await Send(http, HttpMethod.Post, "/api/auth/register",
                body: new { username = "owner", email = "owner@example.com", password = Password });
            var ownerToken = owner["accessToken"]!.GetValue<string>();
            var project = await Send(http, HttpMethod.Post, "/api/projects", ownerToken, new { name = "Visible" });
            var projectId = project["id"]!.GetValue<string>();

            var guest = await Send(http, HttpMethod.Post, "/api/users", ownerToken,
                new { username = "guest", email = "guest@example.com", password = Password, isAdmin = false });
            var guestId = guest["id"]!.GetValue<string>();
            var login = await Send(http, HttpMethod.Post, "/api/auth/login",
                body: new { login = "guest", password = Password });
            var guestToken = login["accessToken"]!.GetValue<string>();

            var ownerCatalog = await GetCatalog(http, ownerToken);
            var server = Assert.Single(Providers(ownerCatalog));
            Assert.Equal("server", server["id"]!.GetValue<string>());
            Assert.Equal("Server", server["name"]!.GetValue<string>());
            Assert.Equal("server", server["kind"]!.GetValue<string>());
            Assert.Null(server["path"]);
            Assert.Empty(server["pathSegments"]!.AsArray());
            Assert.Equal("", server["basePath"]!.GetValue<string>());
            Assert.Equal("ready", server["state"]!.GetValue<string>());
            Assert.Null(server["error"]);
            Assert.Null(server["key"]);
            var ownerItem = Assert.Single(Projects(ownerCatalog));
            Assert.Equal(projectId, ownerItem["id"]!.GetValue<string>());
            Assert.Equal("Visible", ownerItem["name"]!.GetValue<string>());
            Assert.Equal(project["version"]!.GetValue<string>(), ownerItem["version"]!.GetValue<string>());
            Assert.Equal(project["createdAt"]!.GetValue<string>(), ownerItem["createdAt"]!.GetValue<string>());
            Assert.Equal("server", ownerItem["providerId"]!.GetValue<string>());

            // Гость — не участник: провайдер есть, проекта нет.
            var guestCatalog = await GetCatalog(http, guestToken);
            Assert.Single(Providers(guestCatalog));
            Assert.Empty(Projects(guestCatalog));

            await Send(http, HttpMethod.Post, $"/api/projects/{projectId}/members", ownerToken, new { userId = guestId });

            var withMembership = await GetCatalog(http, guestToken);
            var visible = Assert.Single(Projects(withMembership));
            Assert.Equal(projectId, visible["id"]!.GetValue<string>());
            Assert.Equal("server", visible["providerId"]!.GetValue<string>());
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public async Task Server_catalog_returns_every_page_of_accessible_projects()
    {
        var builder = TaskerWebApp.CreateBuilder<EmptyModule>(
            ["--jwtkey=test-signing-key-012345678901234567890123456789"], TaskerMode.Server);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.MapTasker();
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var http = new HttpClient { BaseAddress = new Uri(address) };
            var owner = await Send(http, HttpMethod.Post, "/api/auth/register",
                body: new { username = "owner", email = "owner@example.com", password = Password });
            var token = owner["accessToken"]!.GetValue<string>();

            await using (var scope = app.Services.CreateAsyncScope())
            {
                var storage = scope.ServiceProvider.GetRequiredService<IProjectStorage>();
                for (var i = 0; i < 205; i++)
                    await storage.Add(new Project
                    {
                        Id = Guid.NewGuid(), Name = $"Project {i:000}", CreatedAt = DateTimeOffset.UtcNow, Version = ""
                    });
            }

            var catalog = await GetCatalog(http, token);
            var items = Projects(catalog);
            Assert.Equal(205, items.Length);
            Assert.Equal(205, items.Select(x => x["id"]!.GetValue<string>()).Distinct().Count());
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static async Task<JsonNode> Send(HttpClient http, HttpMethod method, string path, string? token = null, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null)
            request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!;
    }
}
