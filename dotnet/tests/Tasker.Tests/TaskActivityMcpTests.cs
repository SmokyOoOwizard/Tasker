using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Tasker.Tests;

public sealed class TaskActivityMcpTests : IDisposable
{
    private readonly DaemonFixture daemon = new();
    public void Dispose() => daemon.Dispose();

    [Fact]
    public async Task Basic_mutations_record_real_agent_project_outcome_and_canonical_task_id_but_reads_do_not()
    {
        await daemon.Workspace("audit", "Audit");
        var status = await daemon.Start();
        var key = status.Workspaces.Single().Key!;
        using var http = new HttpClient();
        var api = $"http://127.0.0.1:{status.Port}/w/{key}/api";
        using var created = await http.PostAsJsonAsync(api + "/agents", new { username = "auditbot" });
        created.EnsureSuccessStatusCode();
        var agentId = JsonNode.Parse(await created.Content.ReadAsStringAsync())!["id"]!.GetValue<string>();
        var headers = new Dictionary<string, string> { ["X-Tasker-Agent"] = agentId };
        async Task<JsonNode> Call(string tool, object args)
        {
            var result = await daemon.CallToolResult(key, tool, args, headers);
            Assert.False(result.IsError, result.Text);
            return JsonNode.Parse(result.Text)!;
        }
        static string Id(JsonNode x) => x["id"]!.GetValue<string>();
        var project = (await Call("list_projects", new { }))["data"]![0]!["id"]!.GetValue<string>();
        var todo = await Call("create_status", new { name = "Todo", color = "#112233" });
        var set = await Call("create_status_set", new { name = "Flow", statusIds = new[] { Id(todo) } });
        var type = await Call("create_task_type", new { name = "Task", statusSetId = Id(set) });
        var task = await Call("create_task", new { title = "secret title", typeId = Id(type) });
        var id = Id(task);
        var updated = await Call("update_task", new { taskId = id[..8], version = task["version"]!.GetValue<string>(), title = "updated" });
        var failed = await daemon.CallToolResult(key, "update_task", new { taskId = id[..8], version = "wrong", title = "bad" }, headers);
        Assert.True(failed.IsError);
        await Call("get_task", new { taskId = id });
        Assert.False((await daemon.CallToolResult(key, "delete_task", new { taskId = id[..8], version = updated["version"]!.GetValue<string>() }, headers)).IsError);
        var activity = JsonNode.Parse(await http.GetStringAsync(api + "/agents/" + agentId + "/activity"))!.AsArray();
        Assert.Equal(7, activity.Count);
        Assert.Equal(new[] { "create_task_type", "create_status_set", "create_status" }, activity.Skip(4).Select(x => x!["entry"]!["tool"]!.GetValue<string>()));
        Assert.All(activity, x => Assert.Equal(project, x!["entry"]!["projectId"]!.GetValue<string>()));
        Assert.All(activity, x => Assert.Equal(agentId, x!["entry"]!["agentId"]!.GetValue<string>()));
        var entries = activity.Take(4).Select(x => x!["entry"]!).ToArray();
        Assert.All(entries, x => { Assert.Equal(id, x["taskId"]!.GetValue<string>()); Assert.Equal("task", x["entityKind"]!.GetValue<string>()); Assert.Equal(id, x["entityId"]!.GetValue<string>()); });
        Assert.All(activity.Skip(4), x => Assert.NotNull(x!["entry"]!["entityId"]));
        Assert.Equal(new[] { "delete", "update", "update", "create" }, entries.Select(x => x["operation"]!.GetValue<string>()));
        Assert.Equal(new[] { "success", "error", "success", "success" }, entries.Select(x => x["outcome"]!.GetValue<string>()));
        Assert.Equal("updated", entries[0]["before"]!["title"]!.GetValue<string>());
        Assert.Null(entries[0]["after"]);
        Assert.Null(entries[1]["before"]);
        Assert.Null(entries[1]["after"]);
        Assert.Equal("secret title", entries[2]["before"]!["title"]!.GetValue<string>());
        Assert.Equal("updated", entries[2]["after"]!["title"]!.GetValue<string>());
        Assert.Null(entries[3]["before"]);
        Assert.Equal("secret title", entries[3]["after"]!["title"]!.GetValue<string>());
        Assert.DoesNotContain(task["version"]!.GetValue<string>(), activity.ToJsonString());
    }
}
