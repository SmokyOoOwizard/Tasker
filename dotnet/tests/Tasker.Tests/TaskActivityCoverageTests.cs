using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Tasker.Tests;

public sealed class TaskActivityCoverageTests : IDisposable
{
    private readonly DaemonFixture daemon = new();
    public void Dispose() => daemon.Dispose();

    [Theory]
    [InlineData("field")]
    [InlineData("enum")]
    [InlineData("series")]
    [InlineData("link_type")]
    [InlineData("status_set")]
    [InlineData("task_type")]
    [InlineData("board")]
    public async Task Entity_lifecycle_captures_only_the_correct_versions(string kind)
    {
        await daemon.Workspace("audit-entity-" + kind, "Audit");
        var status = await daemon.Start();
        var key = status.Workspaces.Single().Key!;
        using var http = new HttpClient();
        var api = $"http://127.0.0.1:{status.Port}/w/{key}/api";
        using var response = await http.PostAsJsonAsync(api + "/agents", new { username = "entitybot" });
        response.EnsureSuccessStatusCode();
        var agent = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["id"]!.GetValue<string>();
        var headers = new Dictionary<string, string> { ["X-Tasker-Agent"] = agent };
        async Task<JsonNode> Call(string name, object args)
        {
            var result = await daemon.CallToolResult(key, name, args, headers);
            Assert.False(result.IsError, result.Text);
            return JsonNode.Parse(result.Text)!;
        }
        async Task<JsonNode> Setup(string name, object args)
        {
            var result = await daemon.CallToolResult(key, name, args);
            Assert.False(result.IsError, result.Text);
            return JsonNode.Parse(result.Text)!;
        }
        string? statusId = null, setId = null;
        if (kind is "status_set" or "task_type" or "board")
        {
            statusId = (await Setup("create_status", new { name = "Todo", color = "#112233" }))["id"]!.GetValue<string>();
            if (kind != "status_set")
                setId = (await Setup("create_status_set", new { name = "Flow", statusIds = new[] { statusId } }))["id"]!.GetValue<string>();
        }
        object create = kind switch {
            "field" => new { name = "old", type = "int" },
            "enum" => new { name = "old", values = new[] { "one" } },
            "series" => new { name = "old", prefix = "AUD" },
            "status_set" => new { name = "old", statusIds = new[] { statusId } },
            "task_type" => new { name = "old", statusSetId = setId },
            "board" => new { name = "old", statusSetIds = new[] { setId }, columns = new[] { new { name = "Todo", statusIds = new[] { statusId } } } },
            _ => new { name = "old", outwardName = "outward", inwardName = "inward" }
        };
        var item = await Call("create_" + kind, create);
        var id = item["id"]!.GetValue<string>();
        var keyName = kind switch { "link_type" => "linkTypeId", "status_set" => "statusSetId", "task_type" => "taskTypeId", _ => kind + "Id" };
        var args = new Dictionary<string, object> { [keyName] = id, ["version"] = item["version"]!.GetValue<string>(), ["name"] = "new" };
        var updated = await Call("update_" + kind, args);
        var updatedValue = updated["value"] ?? updated;
        var version = updatedValue["version"]!.GetValue<string>();
        args["version"] = "wrong"; args["name"] = "rejected secret";
        Assert.True((await daemon.CallToolResult(key, "update_" + kind, args, headers)).IsError);
        var deleteArgs = new Dictionary<string, object> { [keyName] = id, ["version"] = version };
        var deleted = await daemon.CallToolResult(key, "delete_" + kind, deleteArgs, headers);
        Assert.False(deleted.IsError, deleted.Text);
        var entries = JsonNode.Parse(await http.GetStringAsync(api + "/agents/" + agent + "/activity"))!.AsArray().Select(x => x!["entry"]!).ToArray();
        Assert.Equal(4, entries.Length);
        Assert.All(entries, e => Assert.Equal(id, e["entityId"]!.GetValue<string>()));
        Assert.Equal("new", entries[0]["entityBefore"]!["name"]!.GetValue<string>());
        Assert.Null(entries[0]["entityAfter"]);
        Assert.Null(entries[1]["entityBefore"]); Assert.Null(entries[1]["entityAfter"]);
        Assert.Equal("old", entries[2]["entityBefore"]!["name"]!.GetValue<string>());
        Assert.Equal("new", entries[2]["entityAfter"]!["name"]!.GetValue<string>());
        Assert.Null(entries[3]["entityBefore"]);
        Assert.Equal(id, entries[3]["entityAfter"]!["id"]!.GetValue<string>());
        Assert.DoesNotContain("rejected secret", string.Join(" ", entries.Select(e => e.ToJsonString())));
    }

    [Fact]
    public async Task Missing_manage_series_right_rejects_mutation_without_snapshot()
    {
        await daemon.Workspace("audit-series-right", "Audit");
        var status = await daemon.Start();
        var key = status.Workspaces.Single().Key!;
        using var http = new HttpClient();
        var api = $"http://127.0.0.1:{status.Port}/w/{key}/api";
        using var response = await http.PostAsJsonAsync(api + "/agents", new { username = "limited" });
        response.EnsureSuccessStatusCode();
        var agent = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        var id = agent["id"]!.GetValue<string>();
        using var patched = await http.PatchAsJsonAsync(api + "/agents/" + id, new {
            version = agent["version"]!.GetValue<string>(),
            rights = new { editTasks = true, deleteTasks = true, configureProject = true, manageSeries = false }
        });
        patched.EnsureSuccessStatusCode();
        var created = await daemon.CallToolResult(key, "create_series", new { name = "private series", prefix = "PRIV" });
        Assert.False(created.IsError, created.Text);
        var series = JsonNode.Parse(created.Text)!;
        var rejected = await daemon.CallToolResult(key, "update_series", new { seriesId = series["id"]!.GetValue<string>(), version = series["version"]!.GetValue<string>(), name = "rejected" }, new Dictionary<string, string> { ["X-Tasker-Agent"] = id });
        Assert.True(rejected.IsError);
        Assert.StartsWith("[forbidden]", rejected.Text);
        var entries = JsonNode.Parse(await http.GetStringAsync(api + "/agents/" + id + "/activity"))!.AsArray();
        var entry = Assert.Single(entries)!["entry"]!;
        Assert.Equal("error", entry["outcome"]!.GetValue<string>());
        Assert.Null(entry["entityBefore"]); Assert.Null(entry["entityAfter"]);
        Assert.DoesNotContain("private series", entry.ToJsonString());
        Assert.DoesNotContain("rejected", entry.ToJsonString());
    }

    [Fact]
    public async Task Foreign_lock_failure_and_unlock_do_not_record_foreign_lock()
    {
        await daemon.Workspace("audit-foreign-lock", "Audit");
        var status = await daemon.Start();
        var key = status.Workspaces.Single().Key!;
        using var http = new HttpClient();
        var api = $"http://127.0.0.1:{status.Port}/w/{key}/api";
        using var response = await http.PostAsJsonAsync(api + "/agents", new { username = "other" });
        response.EnsureSuccessStatusCode();
        var agent = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["id"]!.GetValue<string>();
        var held = await daemon.CallToolResult(key, "lock_entity", new { entity = "project" });
        Assert.False(held.IsError, held.Text);
        var headers = new Dictionary<string, string> { ["X-Tasker-Agent"] = agent };
        var rejected = await daemon.CallToolResult(key, "lock_entity", new { entity = "project" }, headers);
        Assert.True(rejected.IsError);
        Assert.StartsWith("[locked]", rejected.Text);
        var unlock = await daemon.CallToolResult(key, "unlock_entity", new { entity = "project" }, headers);
        Assert.False(unlock.IsError, unlock.Text);
        var entries = JsonNode.Parse(await http.GetStringAsync(api + "/agents/" + agent + "/activity"))!.AsArray();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, item => {
            var entry = item!["entry"]!;
            Assert.Null(entry["entityBefore"]); Assert.Null(entry["entityAfter"]);
        });
        Assert.Equal("error", entries[1]!["entry"]!["outcome"]!.GetValue<string>());
    }

    [Fact]
    public async Task Lock_and_idempotent_unlock_capture_only_owned_state()
    {
        await daemon.Workspace("audit-locks", "Audit");
        var status = await daemon.Start();
        var key = status.Workspaces.Single().Key!;
        using var http = new HttpClient();
        var api = $"http://127.0.0.1:{status.Port}/w/{key}/api";
        using var response = await http.PostAsJsonAsync(api + "/agents", new { username = "lockbot" });
        response.EnsureSuccessStatusCode();
        var agent = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["id"]!.GetValue<string>();
        var headers = new Dictionary<string, string> { ["X-Tasker-Agent"] = agent };
        foreach (var tool in new[] { "lock_entity", "unlock_entity", "unlock_entity" })
        {
            var result = await daemon.CallToolResult(key, tool, new { entity = "project" }, headers);
            Assert.False(result.IsError, result.Text);
        }
        var entries = JsonNode.Parse(await http.GetStringAsync(api + "/agents/" + agent + "/activity"))!.AsArray().Select(x => x!["entry"]!).ToArray();
        Assert.Equal(3, entries.Length);
        Assert.Null(entries[0]["entityBefore"]); Assert.Null(entries[0]["entityAfter"]);
        Assert.NotNull(entries[1]["entityBefore"]); Assert.Null(entries[1]["entityAfter"]);
        Assert.Null(entries[2]["entityBefore"]); Assert.NotNull(entries[2]["entityAfter"]);
        Assert.Equal(entries[2]["entityId"]!.GetValue<string>(), entries[2]["entityAfter"]!["id"]!.GetValue<string>());
        Assert.Equal(entries[1]["entityId"]!.GetValue<string>(), entries[1]["entityBefore"]!["id"]!.GetValue<string>());
    }
}
