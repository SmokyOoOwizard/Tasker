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
using Tasker.Storage.Db.Configs.Tasker;
using Tasker.Web;
using Xunit;

namespace Tasker.Tests;

public class PostgresServerTests
{
    private sealed class EmptyModule : Module;

    private sealed class Server : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private Server(WebApplication app, string address)
        {
            _app = app;
            Address = address;
            Http = new HttpClient { BaseAddress = new Uri(address) };
        }

        public string Address { get; }
        public string ApiBase => Address + "/api";
        public HttpClient Http { get; }

        public static async Task<Server> StartAsync(string connection)
        {
            var builder = TaskerWebApp.CreateBuilder<EmptyModule>(
                ["--jwtkey=test-signing-key-012345678901234567890123456789"], TaskerMode.Server,
                configs => configs.OfType<DbConfigs>().Single().PostgresConnectionString = connection);
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            app.MapTasker();
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            return new Server(app, address);
        }

        public async Task<(HttpStatusCode Status, JsonNode? Body)> SendAsync(HttpMethod method, string path, string? token = null, object? body = null)
        {
            using var request = new HttpRequestMessage(method, path);
            if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body != null) request.Content = JsonContent.Create(body);
            using var response = await Http.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            return (response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text));
        }

        public async Task<JsonNode> OkAsync(HttpMethod method, string path, string? token = null, object? body = null)
        {
            var (status, result) = await SendAsync(method, path, token, body);
            Assert.True((int)status is >= 200 and < 300, $"{method} {path}: {status} {result}");
            return result ?? new JsonObject();
        }

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private static string Id(JsonNode node) => node["id"]!.GetValue<string>();

    [Fact]
    public async Task Server_uses_postgres_for_core_rest_crud_mcp_and_restarts_on_the_same_database()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        if (database is null) return;
        var projectId = "";
        var taskId = "";
        var seriesId = "";
        string secondTitle;

        await using (var server = await Server.StartAsync(database.ConnectionString))
        {
            var registered = await server.OkAsync(HttpMethod.Post, "/api/auth/register",
                body: new { username = "owner", email = "owner@example.com", password = "Passw0rd!123" });
            var token = registered["accessToken"]!.GetValue<string>();

            var project = await server.OkAsync(HttpMethod.Post, "/api/projects", token, new { name = "Postgres E2E" });
            projectId = Id(project);
            var p = $"/api/projects/{projectId}";

            var todo = Id(await server.OkAsync(HttpMethod.Post, p + "/statuses", token, new { name = "Todo", color = "#112233" }));
            var done = Id(await server.OkAsync(HttpMethod.Post, p + "/statuses", token, new { name = "Done", color = "#445566" }));
            var set = Id(await server.OkAsync(HttpMethod.Post, p + "/status-sets", token, new { name = "Flow", statusIds = new[] { todo, done } }));
            var type = await server.OkAsync(HttpMethod.Post, p + "/task-types", token, new { name = "Task", statusSetId = set });
            var typeId = Id(type);
            var typeVersion = type["version"]!.GetValue<string>();

            var level = Id(await server.OkAsync(HttpMethod.Post, p + "/enums", token, new { name = "Level", values = new[] { "Low", "High" } }));
            var estimate = Id(await server.OkAsync(HttpMethod.Post, p + "/fields", token, new { name = "Estimate", type = "int" }));
            var levelField = Id(await server.OkAsync(HttpMethod.Post, p + "/fields", token, new { name = "Level", type = "enum", enumId = level }));
            var labels = Id(await server.OkAsync(HttpMethod.Post, p + "/fields", token, new { name = "Labels", type = "string", multiple = true }));
            await server.OkAsync(HttpMethod.Patch, p + $"/task-types/{typeId}", token, new
            {
                version = typeVersion,
                fields = new[] { new { fieldId = estimate, required = false }, new { fieldId = levelField, required = false }, new { fieldId = labels, required = false } }
            });

            var series = await server.OkAsync(HttpMethod.Post, p + "/series", token, new { name = "Tasks", prefix = "PG" });
            seriesId = Id(series);
            var first = await server.OkAsync(HttpMethod.Post, p + "/tasks", token, new
            {
                title = "First", typeId, statusId = todo, seriesIds = new[] { seriesId },
                fields = new
                {
                    values = new[]
                    {
                        new { fieldId = estimate, values = new[] { "5" } },
                        new { fieldId = levelField, values = new[] { "High" } },
                        new { fieldId = labels, values = new[] { "backend", "postgres" } }
                    }
                }
            });
            taskId = Id(first);
            var second = await server.OkAsync(HttpMethod.Post, p + "/tasks", token, new { title = "Second", typeId, statusId = todo, seriesIds = new[] { seriesId } });
            secondTitle = second["title"]!.GetValue<string>();

            var linkType = await server.OkAsync(HttpMethod.Post, p + "/link-types", token,
                new { name = "Related", outwardName = "relates", inwardName = "related by", allowCycles = true });
            await server.OkAsync(HttpMethod.Post, p + $"/tasks/{taskId}/links", token, new { typeId = Id(linkType), targetId = Id(second) });

            var board = await server.OkAsync(HttpMethod.Post, p + "/boards", token, new
            {
                name = "Main", statusSetIds = new[] { set },
                columns = new[]
                {
                    new { name = "Todo", statusIds = new[] { todo }, dropStatuses = new Dictionary<Guid, Guid> { [Guid.Parse(set)] = Guid.Parse(todo) } },
                    new { name = "Done", statusIds = new[] { done }, dropStatuses = new Dictionary<Guid, Guid> { [Guid.Parse(set)] = Guid.Parse(done) } }
                }
            });
            Assert.Equal("Main", board["name"]!.GetValue<string>());

            var held = await server.OkAsync(HttpMethod.Post, p + $"/tasks/{taskId}/lock", token);
            Assert.NotNull(held["holder"]);
            var released = await server.SendAsync(HttpMethod.Delete, p + $"/tasks/{taskId}/lock", token);
            Assert.Equal(HttpStatusCode.NoContent, released.Status);

            var agent = await server.OkAsync(HttpMethod.Post, "/api/agents", token, new { username = "postgres-bot" });
            var issued = await server.OkAsync(HttpMethod.Post, $"/api/agents/{Id(agent)}/tokens", token, new { name = "ci" });
            var agentToken = issued["token"]!.GetValue<string>();
            using var mcp = new HttpRequestMessage(HttpMethod.Post, "/mcp")
            {
                Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""", Encoding.UTF8,
                    new MediaTypeHeaderValue("application/json"))
            };
            mcp.Headers.Accept.ParseAdd("application/json");
            mcp.Headers.Accept.ParseAdd("text/event-stream");
            mcp.Headers.Authorization = new AuthenticationHeaderValue("Bearer", agentToken);
            using var mcpResponse = await server.Http.SendAsync(mcp);
            Assert.Equal(HttpStatusCode.OK, mcpResponse.StatusCode);
        }

        // The same database and process-independent data are reused after a fresh server start.
        await using (var restarted = await Server.StartAsync(database.ConnectionString))
        {
            var login = await restarted.OkAsync(HttpMethod.Post, "/api/auth/login",
                body: new { login = "owner", password = "Passw0rd!123" });
            var token = login["accessToken"]!.GetValue<string>();
            var (projectStatus, projectBody) = await GraphReads.Get(restarted.Http, restarted.ApiBase, $"/projects/{projectId}", token);
            Assert.Equal(HttpStatusCode.OK, projectStatus);
            Assert.Equal("Postgres E2E", projectBody!["name"]!.GetValue<string>());

            var (tasksStatus, tasksBody) = await GraphReads.Get(restarted.Http, restarted.ApiBase, $"/projects/{projectId}/tasks?limit=50", token);
            Assert.Equal(HttpStatusCode.OK, tasksStatus);
            Assert.Equal(2, tasksBody!["totalCount"]!.GetValue<int>());
            Assert.Contains("First", tasksBody.ToJsonString());
            Assert.Contains(secondTitle, tasksBody.ToJsonString());

            var (taskStatus, taskBody) = await GraphReads.Get(restarted.Http, restarted.ApiBase, $"/projects/{projectId}/tasks/{taskId}", token);
            Assert.Equal(HttpStatusCode.OK, taskStatus);
            Assert.Contains("High", taskBody!.ToJsonString());
            Assert.Contains("backend", taskBody.ToJsonString());
            Assert.Equal(seriesId, taskBody["seriesNumbers"]![0]!["seriesId"]!.GetValue<string>());
            Assert.Equal(1, taskBody["seriesNumbers"]![0]!["number"]!.GetValue<int>());

            var (boardsStatus, boardsBody) = await GraphReads.Get(restarted.Http, restarted.ApiBase, $"/projects/{projectId}/boards", token);
            Assert.Equal(HttpStatusCode.OK, boardsStatus);
            Assert.Equal(1, boardsBody!["totalCount"]!.GetValue<int>());
        }
    }
}
