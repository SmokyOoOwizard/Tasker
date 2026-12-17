using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Tasker.Tests;

public sealed class TaskActivityMcpTests : IDisposable
{
    private readonly DaemonFixture daemon = new();
    public void Dispose() => daemon.Dispose();

    [Fact]
    public async Task Link_audit_respects_edit_rights_and_does_not_capture_rejected_content()
    {
        await daemon.Workspace("audit-rights", "Audit");
        var status = await daemon.Start();
        var key = status.Workspaces.Single().Key!;
        using var http = new HttpClient();
        var api = $"http://127.0.0.1:{status.Port}/w/{key}/api";
        using var created = await http.PostAsJsonAsync(api + "/agents", new { username = "reader" });
        created.EnsureSuccessStatusCode();
        var agent = JsonNode.Parse(await created.Content.ReadAsStringAsync())!;
        var agentId = agent["id"]!.GetValue<string>();
        using var limited = await http.PatchAsJsonAsync(api + "/agents/" + agentId, new {
            version = agent["version"]!.GetValue<string>(),
            rights = new { editTasks = false, deleteTasks = false, configureProject = false, manageSeries = false }
        });
        limited.EnsureSuccessStatusCode();
        async Task<JsonNode> Human(string tool, object args)
        {
            var result = await daemon.CallToolResult(key, tool, args);
            Assert.False(result.IsError, result.Text);
            return JsonNode.Parse(result.Text)!;
        }
        static string Id(JsonNode x) => x["id"]!.GetValue<string>();
        var todo = await Human("create_status", new { name = "Todo", color = "#112233" });
        var set = await Human("create_status_set", new { name = "Flow", statusIds = new[] { Id(todo) } });
        var type = await Human("create_task_type", new { name = "Task", statusSetId = Id(set) });
        var a = Id(await Human("create_task", new { title = "secret-one", typeId = Id(type) }));
        var b = Id(await Human("create_task", new { title = "secret-two", typeId = Id(type) }));
        var headers = new Dictionary<string, string> { ["X-Tasker-Agent"] = agentId };
        foreach (var tool in new[] { "link_tasks", "unlink_tasks" })
        {
            var result = await daemon.CallToolResult(key, tool, new { taskId = a[..8], link = "relates to", otherTaskId = b[..8] }, headers);
            Assert.True(result.IsError);
            Assert.StartsWith("[forbidden]", result.Text);
        }
        var activity = JsonNode.Parse(await http.GetStringAsync(api + "/agents/" + agentId + "/activity"))!.AsArray();
        Assert.Equal(2, activity.Count);
        Assert.DoesNotContain("secret-", activity.ToJsonString());
        Assert.All(activity, item => {
            var entry = item!["entry"]!;
            Assert.Equal("error", entry["outcome"]!.GetValue<string>());
            Assert.Null(entry["before"]); Assert.Null(entry["after"]);
        });
    }

    [Fact]
    public async Task Symmetric_unlink_partial_failure_records_only_the_changed_side()
    {
        var root = await daemon.Workspace("audit-partial", "Audit");
        var status = await daemon.Start();
        var key = status.Workspaces.Single().Key!;
        using var http = new HttpClient();
        var api = $"http://127.0.0.1:{status.Port}/w/{key}/api";
        using var created = await http.PostAsJsonAsync(api + "/agents", new { username = "writer" });
        created.EnsureSuccessStatusCode();
        var agent = JsonNode.Parse(await created.Content.ReadAsStringAsync())!["id"]!.GetValue<string>();
        var headers = new Dictionary<string, string> { ["X-Tasker-Agent"] = agent };
        async Task<JsonNode> Call(string tool, object args, bool asAgent = true)
        {
            var result = await daemon.CallToolResult(key, tool, args, asAgent ? headers : null);
            Assert.False(result.IsError, result.Text);
            return JsonNode.Parse(result.Text)!;
        }
        static string Id(JsonNode x) => x["id"]!.GetValue<string>();
        var todo = await Call("create_status", new { name = "Todo", color = "#112233" });
        var set = await Call("create_status_set", new { name = "Flow", statusIds = new[] { Id(todo) } });
        var type = await Call("create_task_type", new { name = "Task", statusSetId = Id(set) });
        var a = Id(await Call("create_task", new { title = "first", typeId = Id(type) }));
        var b = Id(await Call("create_task", new { title = "second", typeId = Id(type) }));
        var linked = await Call("link_tasks", new { taskId = a, link = "relates to", otherTaskId = b });
        var linkType = linked["links"]![0]!["typeId"]!.GetValue<string>();
        // A merge can leave symmetric links stored in both directions. Prepare that valid legacy state.
        var bFile = FileFinder.Find(root, "tasks", Guid.Parse(b));
        await File.AppendAllTextAsync(bFile, $"\nlinks:\n- typeId: {linkType}\n  taskId: {a}\n");
        await Call("lock_entity", new { entity = "task", entityId = b }, false);
        var failed = await daemon.CallToolResult(key, "unlink_tasks", new { taskId = a, link = "relates to", otherTaskId = b }, headers);
        Assert.True(failed.IsError, failed.Text);
        Assert.StartsWith("[locked]", failed.Text);
        var activity = JsonNode.Parse(await http.GetStringAsync(api + "/agents/" + agent + "/activity"))!.AsArray();
        var errors = activity.Select(x => x!["entry"]!).Where(x => x["tool"]!.GetValue<string>() == "unlink_tasks").ToArray();
        var entry = Assert.Single(errors);
        Assert.Equal("error", entry["outcome"]!.GetValue<string>());
        Assert.Equal(a, entry["taskId"]!.GetValue<string>());
        Assert.Single(entry["before"]!["links"]!.AsArray());
        Assert.Empty(entry["after"]!["links"]!.AsArray());
        var afterB = await File.ReadAllTextAsync(bFile);
        Assert.Contains(a, afterB);
    }

    [Fact]
    public async Task Link_mutations_capture_both_tasks_and_rejected_calls_do_not_capture_content()
    {
        await daemon.Workspace("audit-links", "Audit");
        var status = await daemon.Start();
        var key = status.Workspaces.Single().Key!;
        using var http = new HttpClient();
        var api = $"http://127.0.0.1:{status.Port}/w/{key}/api";
        using var created = await http.PostAsJsonAsync(api + "/agents", new { username = "linkbot" });
        created.EnsureSuccessStatusCode();
        var agent = JsonNode.Parse(await created.Content.ReadAsStringAsync())!["id"]!.GetValue<string>();
        var headers = new Dictionary<string, string> { ["X-Tasker-Agent"] = agent };
        async Task<JsonNode> Call(string tool, object args)
        {
            var result = await daemon.CallToolResult(key, tool, args, headers);
            Assert.False(result.IsError, result.Text);
            return JsonNode.Parse(result.Text)!;
        }
        static string Id(JsonNode x) => x["id"]!.GetValue<string>();
        var todo = await Call("create_status", new { name = "Todo", color = "#112233" });
        var set = await Call("create_status_set", new { name = "Flow", statusIds = new[] { Id(todo) } });
        var type = await Call("create_task_type", new { name = "Task", statusSetId = Id(set) });
        var a = Id(await Call("create_task", new { title = "A", typeId = Id(type) }));
        var b = Id(await Call("create_task", new { title = "B", typeId = Id(type) }));
        await Call("link_tasks", new { taskId = a[..8], link = "is blocked by", otherTaskId = b[..8] });
        await Call("unlink_tasks", new { taskId = a[..8], link = "is blocked by", otherTaskId = b[..8] });
        await Call("link_tasks", new { taskId = b[..8], link = "relates to", otherTaskId = a[..8] });
        await Call("unlink_tasks", new { taskId = a[..8], link = "relates to", otherTaskId = b[..8] });
        Assert.True((await daemon.CallToolResult(key, "link_tasks", new { taskId = a, link = "invalid", otherTaskId = b }, headers)).IsError);
        var activity = JsonNode.Parse(await http.GetStringAsync(api + "/agents/" + agent + "/activity"))!.AsArray();
        var entries = activity.Select(x => x!["entry"]!).Where(x => x["tool"]!.GetValue<string>() is "link_tasks" or "unlink_tasks").ToArray();
        Assert.Equal(9, entries.Length);
        Assert.Equal("error", entries[0]["outcome"]!.GetValue<string>());
        Assert.Null(entries[0]["before"]); Assert.Null(entries[0]["after"]);
        foreach (var entry in entries.Skip(1))
        {
            Assert.Equal("update", entry["operation"]!.GetValue<string>());
            Assert.Equal(entry["taskId"]!.GetValue<string>(), entry["before"]!["taskId"]!.GetValue<string>());
            Assert.Equal(entry["taskId"]!.GetValue<string>(), entry["after"]!["taskId"]!.GetValue<string>());
        }
        Assert.Equal(4, entries.Skip(1).Count(x => x["taskId"]!.GetValue<string>() == a));
        Assert.Equal(4, entries.Skip(1).Count(x => x["taskId"]!.GetValue<string>() == b));
        var changes = entries.Skip(1).Where(x => x["before"]!["links"]!.AsArray().Count != x["after"]!["links"]!.AsArray().Count).ToArray();
        Assert.Equal(4, changes.Length);
        Assert.All(changes, x => Assert.Equal(b, x["taskId"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Series_mutations_capture_full_task_snapshots_and_rejected_version_has_none()
    {
        await daemon.Workspace("audit-series", "Audit");
        var status = await daemon.Start();
        var key = status.Workspaces.Single().Key!;
        using var http = new HttpClient();
        var api = $"http://127.0.0.1:{status.Port}/w/{key}/api";
        using var created = await http.PostAsJsonAsync(api + "/agents", new { username = "seriesbot" });
        created.EnsureSuccessStatusCode();
        var agent = JsonNode.Parse(await created.Content.ReadAsStringAsync())!["id"]!.GetValue<string>();
        var headers = new Dictionary<string, string> { ["X-Tasker-Agent"] = agent };
        async Task<JsonNode> Call(string tool, object args)
        {
            var result = await daemon.CallToolResult(key, tool, args, headers);
            Assert.False(result.IsError, result.Text);
            return JsonNode.Parse(result.Text)!;
        }
        static string Id(JsonNode node) => node["id"]!.GetValue<string>();
        var todo = await Call("create_status", new { name = "Todo", color = "#112233" });
        var set = await Call("create_status_set", new { name = "Flow", statusIds = new[] { Id(todo) } });
        var type = await Call("create_task_type", new { name = "Task", statusSetId = Id(set) });
        var series = await Call("create_series", new { name = "Series", prefix = "AUD" });
        var task = await Call("create_task", new { title = "test", typeId = Id(type) });
        var added = await Call("add_task_to_series", new { series = "AUD", taskId = Id(task)[..8], version = task["version"]!.GetValue<string>() });
        var failed = await daemon.CallToolResult(key, "remove_task_from_series", new { series = "AUD", taskId = Id(task)[..8], version = "wrong" }, headers);
        Assert.True(failed.IsError);
        await Call("remove_task_from_series", new { series = "AUD", taskId = Id(task)[..8], version = added["version"]!.GetValue<string>() });
        var activity = JsonNode.Parse(await http.GetStringAsync(api + "/agents/" + agent + "/activity"))!.AsArray();
        Assert.All(activity.Where(x => x!["entry"]!["taskId"]?.GetValue<string>() == Id(task)), x => {
            Assert.Equal("Audit", x!["projectName"]!.GetValue<string>());
            Assert.Equal(x["entry"]!["outcome"]!.GetValue<string>() == "success" ? "test" : null, x["taskTitle"]?.GetValue<string>());
        });
        var entries = activity.Select(x => x!["entry"]!).Where(x => x["tool"]!.GetValue<string>() is "add_task_to_series" or "remove_task_from_series").ToArray();
        Assert.Equal(3, entries.Length);
        Assert.Equal(Id(series), entries[0]["before"]!["seriesNumbers"]![0]!["seriesId"]!.GetValue<string>());
        Assert.Empty(entries[0]["after"]!["seriesNumbers"]!.AsArray());
        Assert.Null(entries[1]["before"]); Assert.Null(entries[1]["after"]);
        Assert.Empty(entries[2]["before"]!["seriesNumbers"]!.AsArray());
        Assert.Equal(Id(series), entries[2]["after"]!["seriesNumbers"]![0]!["seriesId"]!.GetValue<string>());
        Assert.Equal(Id(type), entries[2]["after"]!["typeId"]!.GetValue<string>());
        Assert.Equal(Id(todo), entries[2]["after"]!["statusId"]!.GetValue<string>());
    }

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
        using (var response = await http.PostAsJsonAsync(api + "/graphql", new {
            query = "query($projectId: UUID!, $taskId: UUID!) { project(id: $projectId) { task(id: $taskId) { id projectId title description typeId statusId createdAt updatedAt version } } }",
            variables = new { projectId = project, taskId = id }
        }))
        {
            response.EnsureSuccessStatusCode();
            var graph = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
            Assert.Null(graph["errors"]);
            Assert.Equal("updated", graph["data"]!["project"]!["task"]!["title"]!.GetValue<string>());
        }
        var comment = await Call("add_task_comment", new { taskId = id[..8], body = "private comment text" });
        var commentId = Id(comment);
        var failedComment = await daemon.CallToolResult(key, "update_task_comment", new { taskId = id[..8], commentId = commentId[..8], body = "rejected secret", version = "wrong" }, headers);
        Assert.True(failedComment.IsError);
        var changedComment = await Call("update_task_comment", new { taskId = id[..8], commentId = commentId[..8], body = "changed comment text", version = comment["version"]!.GetValue<string>() });
        Assert.False((await daemon.CallToolResult(key, "delete_task_comment", new { taskId = id[..8], commentId = commentId[..8], version = changedComment["version"]!.GetValue<string>() }, headers)).IsError);
        var failed = await daemon.CallToolResult(key, "update_task", new { taskId = id[..8], version = "wrong", title = "bad" }, headers);
        Assert.True(failed.IsError);
        await Call("get_task", new { taskId = id });
        Assert.False((await daemon.CallToolResult(key, "delete_task", new { taskId = id[..8], version = updated["version"]!.GetValue<string>() }, headers)).IsError);
        var activity = JsonNode.Parse(await http.GetStringAsync(api + "/agents/" + agentId + "/activity"))!.AsArray();
        Assert.Equal(11, activity.Count);
        var commentEntries = activity.Where(x => x!["entry"]!["entityKind"]!.GetValue<string>() == "comment").Select(x => x!["entry"]!).ToArray();
        Assert.Equal(4, commentEntries.Length);
        Assert.All(commentEntries, x => { Assert.Equal(commentId, x["entityId"]!.GetValue<string>()); Assert.Equal(id, x["taskId"]!.GetValue<string>()); });
        Assert.Equal("changed comment text", commentEntries[0]["commentBefore"]!.GetValue<string>());
        Assert.Null(commentEntries[0]["commentAfter"]);
        Assert.Equal("private comment text", commentEntries[1]["commentBefore"]!.GetValue<string>());
        Assert.Equal("changed comment text", commentEntries[1]["commentAfter"]!.GetValue<string>());
        Assert.Equal("error", commentEntries[2]["outcome"]!.GetValue<string>());
        Assert.Null(commentEntries[2]["commentBefore"]);
        Assert.Null(commentEntries[2]["commentAfter"]);
        Assert.Null(commentEntries[3]["commentBefore"]);
        Assert.Equal("private comment text", commentEntries[3]["commentAfter"]!.GetValue<string>());
        Assert.DoesNotContain("rejected secret", activity.ToJsonString());
        Assert.All(activity, x => Assert.Equal(project, x!["entry"]!["projectId"]!.GetValue<string>()));
        Assert.All(activity, x => Assert.Equal(agentId, x!["entry"]!["agentId"]!.GetValue<string>()));
        var entries = activity.Select(x => x!["entry"]!).Where(x => x["entityKind"]!.GetValue<string>() == "task").ToArray();
        Assert.All(entries, x => { Assert.Equal(id, x["taskId"]!.GetValue<string>()); Assert.Equal("task", x["entityKind"]!.GetValue<string>()); Assert.Equal(id, x["entityId"]!.GetValue<string>()); });
        Assert.All(activity, x => Assert.NotNull(x!["entry"]!["entityId"]));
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
