using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Autofac;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Tasker.Storage.Db.Configs.Tasker;
using Tasker.Web;
using Xunit;

namespace Tasker.Tests;

public class BatchPostgresApiTests
{
    private sealed class EmptyModule : Module;

    [Fact]
    public async Task Concurrent_http_imports_reuse_external_id()
    {
        var connection = Environment.GetEnvironmentVariable("TASKER_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connection)) return;
        var builder = TaskerWebApp.CreateBuilder<EmptyModule>([], TaskerMode.Server,
            configs => configs.OfType<DbConfigs>().Single().PostgresConnectionString = connection);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.MapTasker();
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var http = new HttpClient { BaseAddress = new Uri(address) };
            async Task<(HttpStatusCode Status, JsonNode Body)> Post(string path, string? token, object body)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
                if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var response = await http.SendAsync(request);
                return (response.StatusCode, JsonNode.Parse(await response.Content.ReadAsStringAsync())!);
            }
            async Task<JsonNode> Setup(string path, string? token, object body)
            {
                var (code, result) = await Post(path, token, body);
                Assert.True((int)code is >= 200 and < 300, $"{path}: {code} {result}");
                return result;
            }
            var suffix = Guid.NewGuid().ToString("N");
            var token = (await Setup("/api/auth/register", null, new { username = "u" + suffix, email = suffix + "@example.com", password = "Passw0rd!123" }))["accessToken"]!.ToString();
            foreach (var mode in new[] { "Atomic", "Continue" })
            {
                var project = await Setup("/api/projects", token, new { name = "Concurrent " + suffix });
                var p = "/api/projects/" + project["id"];
                var status = await Setup(p + "/statuses", token, new { name = "Todo", color = "#112233" });
                var set = await Setup(p + "/status-sets", token, new { name = "Set", statusIds = new[] { status["id"]!.ToString() } });
                var type = await Setup(p + "/task-types", token, new { name = "Task", statusSetId = set["id"]!.ToString() });
                var items = new[] { new { externalId = "same-id", task = new { title = "Imported", typeId = type["id"]!.ToString() } } };
                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var workers = Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
                {
                    await gate.Task;
                    return await Post(p + "/tasks/batch", token, new { items, mode });
                })).ToArray();
                gate.SetResult();
                var results = await Task.WhenAll(workers);
                Assert.All(results, r => Assert.True(r.Status == HttpStatusCode.OK, $"{r.Status}: {r.Body}"));
                var entries = results.Select(r => r.Body["items"]![0]!).ToArray();
                Assert.All(entries, e => Assert.True(e["status"]!.ToString() is "created" or "existing", e.ToJsonString()));
                Assert.Single(entries, e => e["status"]!.ToString() == "created");
                Assert.Single(entries.Select(e => e["task"]!["id"]!.ToString()).Distinct());
                var (code, list) = await GraphReads.Get(http, new Uri(http.BaseAddress!, "/api").ToString(), p[4..] + "/tasks", token);
                Assert.Equal(HttpStatusCode.OK, code);
                Assert.Equal(1, list!["totalCount"]!.GetValue<int>());
            }
        }
        finally { await app.StopAsync(); }
    }
}
