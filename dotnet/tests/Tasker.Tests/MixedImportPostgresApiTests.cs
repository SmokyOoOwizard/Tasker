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

public class MixedImportPostgresApiTests
{
    private sealed class EmptyModule : Module;

    [Fact]
    public async Task Mixed_http_import_persists_links_in_both_declaration_directions()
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
                var link = await Setup(p + "/link-types", token, new { name = "Custom relation", outwardName = "relates", inwardName = "related by", allowCycles = true });
                foreach (var existingDeclares in new[] { true, false })
                {
                    var suffix2 = Guid.NewGuid().ToString("N");
                    var oldItems = new[] { new { @ref = "old", externalId = "old-" + suffix2, task = new { title = "Old", typeId = type["id"]!.ToString() } } };
                    var oldResult = await Setup(p + "/tasks/batch", token, new { items = oldItems, mode });
                    var oldTask = oldResult["items"]![0]!["task"]!;
                    var oldId = oldTask["id"]!.ToString();
                    var oldVersion = oldTask["version"]!.ToString();
                    var edge = new[] { new { typeId = link["id"]!.ToString(), @ref = existingDeclares ? "new" : "old" } };
                    var items = new[] {
                        new { @ref = "old", externalId = "old-" + suffix2, task = new { title = "Ignored", typeId = type["id"]!.ToString() }, links = existingDeclares ? edge : null },
                        new { @ref = "new", externalId = "new-" + suffix2, task = new { title = "New", typeId = type["id"]!.ToString() }, links = existingDeclares ? null : edge }
                    };
                    var preview = await Setup(p + "/tasks/batch", token, new { items, mode, dryRun = true });
                    Assert.Equal("validated", preview["items"]![1]!["status"]!.ToString());
                    var (beforeCode, before) = await GraphReads.Get(http, new Uri(http.BaseAddress!, "/api").ToString(), p[4..] + "/tasks/" + oldId + "/links", token);
                    Assert.Equal(HttpStatusCode.OK, beforeCode);
                    Assert.Empty(before!.AsArray());
                    var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var workers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () => { await gate.Task; return await Post(p + "/tasks/batch", token, new { items, mode }); })).ToArray();
                    gate.SetResult();
                    var results = await Task.WhenAll(workers);
                    Assert.All(results, r => Assert.True(r.Status == HttpStatusCode.OK, $"{r.Status}: {r.Body}"));
                    var entries = results.Select(r => r.Body["items"]![1]!).ToArray();
                    Assert.Single(entries, e => e["status"]!.ToString() == "created");
                    Assert.Single(entries.Select(e => e["task"]!["id"]!.ToString()).Distinct());
                    var newId = entries[0]["task"]!["id"]!.ToString();
                    var (linksCode, links) = await GraphReads.Get(http, new Uri(http.BaseAddress!, "/api").ToString(), p[4..] + "/tasks/" + oldId + "/links", token);
                    Assert.Equal(HttpStatusCode.OK, linksCode);
                    Assert.Single(links!.AsArray());
                    Assert.Contains(newId, links.ToJsonString());
                    if (!existingDeclares) continue;
                    using var patch = new HttpRequestMessage(HttpMethod.Patch, p + "/tasks/" + oldId) { Content = JsonContent.Create(new { title = "stale", version = oldVersion }) };
                    patch.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using var stale = await http.SendAsync(patch);
                    Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
                }
            }
        }
        finally { await app.StopAsync(); }
    }
}
