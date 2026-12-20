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
using Tasker.Web;
using Xunit;

namespace Tasker.Tests;

public class TaskAuthorPersonServerTests : IAsyncLifetime
{
    private sealed class EmptyModule : Module;

    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        var builder = TaskerWebApp.CreateBuilder<EmptyModule>([], TaskerMode.Server);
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

    private async Task<(HttpStatusCode Status, JsonNode? Body)> Send(HttpMethod method, string path, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null)
            request.Content = JsonContent.Create(body);
        using var response = await _http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text));
    }

    private static string Id(JsonNode node) => node["id"]!.GetValue<string>();

    private async Task<string> Me(string token) =>
        (await GraphReads.Query(_http, new Uri(_http.BaseAddress!, "/api").ToString(), "{ me { id } }", null, token)).Body!
        ["data"]!["me"]!["id"]!.GetValue<string>();

    private async Task<string> Register(string username)
    {
        var registered = await Send(HttpMethod.Post, "/api/auth/register", null,
            new { username, email = username + "@example.com", password = "Passw0rd!123" });
        Assert.Equal(HttpStatusCode.Created, registered.Status);
        return registered.Body!["accessToken"]!.GetValue<string>();
    }

    private async Task<string> Login(string username) =>
        (await Send(HttpMethod.Post, "/api/auth/login", null, new { login = username, password = "Passw0rd!123" })).Body!
        ["accessToken"]!.GetValue<string>();

    private async Task<(Guid ProjectId, string Path, string TypeId, string TypeVersion)> ProjectWithType(string token)
    {
        var project = (await Send(HttpMethod.Post, "/api/projects", token, new { name = "P" })).Body!;
        var projectId = Guid.Parse(Id(project));
        var p = $"/api/projects/{projectId}";
        var status = (await Send(HttpMethod.Post, p + "/statuses", token, new { name = "Todo", color = "#112233" })).Body!;
        var set = (await Send(HttpMethod.Post, p + "/status-sets", token, new { name = "Set", statusIds = new[] { Id(status) } })).Body!;
        var type = (await Send(HttpMethod.Post, p + "/task-types", token, new { name = "Task", statusSetId = Id(set) })).Body!;
        return (projectId, p, Id(type), type["version"]!.GetValue<string>());
    }

    private async Task<string> CreatePersonField(string token, string p, string typeId, string typeVersion, string name = "Reviewer")
    {
        var field = await Send(HttpMethod.Post, p + "/fields", token, new { name, type = "person" });
        Assert.Equal(HttpStatusCode.Created, field.Status);
        Assert.Equal("person", field.Body!["type"]!.GetValue<string>());
        var patched = await Send(HttpMethod.Patch, $"{p}/task-types/{typeId}", token,
            new { version = typeVersion, fields = new[] { new { fieldId = Id(field.Body), required = false } } });
        Assert.Equal(HttpStatusCode.OK, patched.Status);
        return Id(field.Body);
    }

    private async Task<(string Result, bool IsError)> Mcp(string token, string tool, object arguments)
    {
        var call = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(arguments)) }
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(call.ToJsonString(), Encoding.UTF8, new MediaTypeHeaderValue("application/json"))
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        var data = body.Split('\n').First(x => x.StartsWith("data:")).Substring("data:".Length).Trim();
        var result = JsonNode.Parse(data)!["result"]!;
        return (result["content"]![0]!["text"]!.GetValue<string>(), result["isError"]?.GetValue<bool>() ?? false);
    }

    [Fact]
    public async Task Server_created_by_and_person_field_validation_roundtrip()
    {
        var owner = await Register("owner");
        var ownerId = await Me(owner);
        var createdGuest = await Send(HttpMethod.Post, "/api/users", owner,
            new { username = "guest", email = "guest@example.com", password = "Passw0rd!123" });
        Assert.Equal(HttpStatusCode.Created, createdGuest.Status);
        var guest = await Login("guest");
        var guestId = await Me(guest);
        var (projectId, p, typeId, typeVersion) = await ProjectWithType(owner);
        var fieldId = await CreatePersonField(owner, p, typeId, typeVersion);

        var created = await Send(HttpMethod.Post, p + "/tasks", owner, new { title = "A", typeId });
        Assert.Equal(HttpStatusCode.Created, created.Status);
        Assert.Equal(ownerId, created.Body!["createdBy"]!.GetValue<string>());
        var taskId = Id(created.Body);
        var taskVersion = created.Body["version"]!.GetValue<string>();
        Assert.Equal("person", created.Body["fieldViews"]![0]!["type"]!.GetValue<string>());

        var nonMember = await Send(HttpMethod.Patch, $"{p}/tasks/{taskId}", owner,
            new { version = taskVersion, fields = new { values = new[] { new { fieldId, values = new[] { guestId } } } } });
        Assert.Equal(HttpStatusCode.BadRequest, nonMember.Status);
        Assert.Equal("fieldValue.personNotMember", nonMember.Body!["code"]!.GetValue<string>());

        var unknown = await Send(HttpMethod.Patch, $"{p}/tasks/{taskId}", owner,
            new { version = taskVersion, fields = new { values = new[] { new { fieldId, values = new[] { Guid.NewGuid().ToString() } } } } });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.Status);
        Assert.Equal("fieldValue.personNotFound", unknown.Body!["code"]!.GetValue<string>());

        var added = await Send(HttpMethod.Post, p + "/members", owner, new { userId = guestId });
        Assert.Equal(HttpStatusCode.Created, added.Status);
        var assigned = await Send(HttpMethod.Patch, $"{p}/tasks/{taskId}", owner,
            new { version = taskVersion, fields = new { values = new[] { new { fieldId, values = new[] { guestId } } } } });
        Assert.Equal(HttpStatusCode.OK, assigned.Status);
        Assert.Equal(ownerId, assigned.Body!["createdBy"]!.GetValue<string>());
        var view = assigned.Body["fieldViews"]!.AsArray().Single(x => x!["name"]!.GetValue<string>() == "Reviewer")!;
        Assert.Equal("person", view["type"]!.GetValue<string>());
        Assert.Equal(guestId, view["values"]![0]!.GetValue<string>());
        Assert.Equal("guest", view["texts"]![0]!.GetValue<string>());

        var filtered = await GraphReads.Query(_http, new Uri(_http.BaseAddress!, "/api").ToString(),
            "query($p: UUID!) { project(id: $p) { tasks(field: [\"Reviewer=guest\"]) { totalCount data { id } } } }",
            new { p = projectId.ToString() }, owner);
        Assert.Equal(1, filtered.Body!["data"]!["project"]!["tasks"]!["totalCount"]!.GetValue<int>());

        var removed = await Send(HttpMethod.Delete, $"{p}/members/{guestId}", owner);
        Assert.Equal(HttpStatusCode.NoContent, removed.Status);
        var after = await GraphReads.Query(_http, new Uri(_http.BaseAddress!, "/api").ToString(),
            "query($p: UUID!, $t: UUID!) { project(id: $p) { task(id: $t) { createdBy fieldViews { name values texts } } } }",
            new { p = projectId.ToString(), t = taskId }, owner);
        var afterTask = after.Body!["data"]!["project"]!["task"]!;
        Assert.Equal(ownerId, afterTask["createdBy"]!.GetValue<string>());
        var afterView = afterTask["fieldViews"]!.AsArray().Single(x => x!["name"]!.GetValue<string>() == "Reviewer")!;
        Assert.Empty(afterView["values"]!.AsArray());
    }

    [Fact]
    public async Task Server_mcp_uses_the_agent_as_creator_and_person_values_work()
    {
        var owner = await Register("owner");
        var ownerId = await Me(owner);
        var (projectId, p, typeId, typeVersion) = await ProjectWithType(owner);
        var fieldId = await CreatePersonField(owner, p, typeId, typeVersion);
        var agent = (await Send(HttpMethod.Post, "/api/agents", owner, new { username = "bot" })).Body!;
        var agentId = Id(agent);
        var agentToken = (await Send(HttpMethod.Post, $"/api/agents/{agentId}/tokens", owner, new { name = "test" })).Body!["token"]!.GetValue<string>();
        await Send(HttpMethod.Post, p + "/members", owner, new { userId = agentId });

        var (createdText, createdError) = await Mcp(agentToken, "create_task", new
        {
            projectId = projectId.ToString(), title = "By agent", typeId,
            fields = new { values = new[] { new { fieldId, values = new[] { ownerId } } } }
        });
        Assert.False(createdError, createdText);
        var created = JsonNode.Parse(createdText)!;
        Assert.Equal(agentId, created["createdBy"]!.GetValue<string>());
        var view = created["fieldViews"]!.AsArray().Single(x => x!["name"]!.GetValue<string>() == "Reviewer")!;
        Assert.Equal("person", view["type"]!.GetValue<string>());
        Assert.Equal(ownerId, view["values"]![0]!.GetValue<string>());
        Assert.Equal("owner", view["texts"]![0]!.GetValue<string>());

        var (listedText, listedError) = await Mcp(agentToken, "list_tasks",
            new { projectId = projectId.ToString(), field = new[] { "Reviewer=owner" } });
        Assert.False(listedError, listedText);
        Assert.Equal(1, JsonNode.Parse(listedText)!["totalCount"]!.GetValue<int>());
    }
}

public class TaskAuthorPersonCliTests
{
    private static async Task<CliResult> Ok(Task<CliResult> run)
    {
        var result = await run;
        Assert.True(result.Code == 0, $"exit {result.Code}: {result.Err}");
        return result;
    }

    [Fact]
    public async Task Console_returns_created_by_and_person_field_values_and_validates_them()
    {
        using var home = new IsolatedHome();
        using var ws = TestWorkspace.Create("files");
        await Ok(ws.Run("whoami", "Tester"));
        await Ok(ws.Run("project", "create", "Demo"));
        await Ok(ws.InProject("Demo", "status", "create", "Todo"));
        await Ok(ws.InProject("Demo", "status-set", "create", "Flow", "--status", "Todo"));
        await Ok(ws.InProject("Demo", "task-type", "create", "Task", "--status-set", "Flow"));
        await Ok(ws.InProject("Demo", "field", "create", "Reviewer", "--type", "person"));
        await Ok(ws.InProject("Demo", "task-type", "update", "Task", "--field", "Reviewer"));
        var alice = (await Ok(ws.Run("user", "create", "Alice"))).Id;

        var created = await Ok(ws.InProject("Demo", "task", "create", "Assigned", "--type", "Task",
            "--field", "Reviewer=Alice", "--json"));
        var taskId = created.Json["id"]!.GetValue<string>();
        var read = await Ok(ws.InProject("Demo", "task", "get", taskId, "--json"));
        var tester = (await Ok(ws.Run("user", "list", "--json"))).Json["data"]!.AsArray()
            .Single(x => x!["username"]!.GetValue<string>() == "Tester")!;
        Assert.Equal(tester["id"]!.GetValue<string>(), read.Json["createdBy"]!.GetValue<string>());
        var view = read.Json["fieldViews"]!.AsArray().Single(x => x!["name"]!.GetValue<string>() == "Reviewer")!;
        Assert.Equal("person", view["type"]!.GetValue<string>());
        Assert.Equal(alice.ToString(), view["values"]![0]!.GetValue<string>());
        Assert.Equal("Alice", view["texts"]![0]!.GetValue<string>());
        Assert.Contains("createdBy:", (await Ok(ws.InProject("Demo", "task", "get", taskId))).Out);
        Assert.Contains("Reviewer (person): Alice", (await Ok(ws.InProject("Demo", "task", "get", taskId))).Out);

        await Ok(ws.InProject("Demo", "task", "create", "Other", "--type", "Task"));
        var filtered = await Ok(ws.InProject("Demo", "task", "list", "--field", "Reviewer=Alice", "--json"));
        Assert.Equal(1, filtered.Json["totalCount"]!.GetValue<int>());
        Assert.Equal("Assigned", filtered.Json["data"]![0]!["title"]!.GetValue<string>());

        var bad = await ws.InProject("Demo", "task", "create", "Bad", "--type", "Task", "--field", "Reviewer=Nobody");
        Assert.Equal(1, bad.Code);
        Assert.Contains("User not found", bad.Err);

        await Ok(ws.Run("user", "delete", "Alice"));
        var after = await Ok(ws.InProject("Demo", "task", "get", taskId, "--json"));
        Assert.Empty(after.Json["fieldViews"]!.AsArray().Single(x => x!["name"]!.GetValue<string>() == "Reviewer")!["values"]!.AsArray());
    }
}

public class TaskAuthorPersonMcpTests
{
    [Fact]
    public async Task Daemon_mcp_creates_as_the_agent_and_uses_person_field_values()
    {
        using var daemon = new DaemonFixture();
        var folder = await daemon.Workspace("a", "Alpha");
        var status = await daemon.Start();
        var key = status.Workspaces.Single().Key!;
        var projectId = JsonNode.Parse(await daemon.CallTool(key, "list_projects"))!["data"]![0]!["id"]!.GetValue<string>();

        var alice = await TaskerProcess.Run("user", "create", "Alice", "--json", "-w", folder, "-p", projectId);
        Assert.Equal(0, alice.Code);
        var statusId = JsonNode.Parse(await daemon.CallTool(key, "create_status", new { projectId, name = "Todo", color = "#112233" }))!["id"]!.GetValue<string>();
        var setId = JsonNode.Parse(await daemon.CallTool(key, "create_status_set", new { projectId, name = "Set", statusIds = new[] { statusId } }))!["id"]!.GetValue<string>();
        var typeId = JsonNode.Parse(await daemon.CallTool(key, "create_task_type", new { projectId, name = "Task", statusSetId = setId }))!["id"]!.GetValue<string>();
        var fieldId = JsonNode.Parse(await daemon.CallTool(key, "create_field", new { projectId, name = "Reviewer", type = "person" }))!["id"]!.GetValue<string>();
        var updateType = await TaskerProcess.Run("task-type", "update", "Task", "--field", "Reviewer", "-w", folder, "-p", projectId);
        Assert.True(updateType.Code == 0, updateType.Err);

        var agentId = JsonNode.Parse(await daemon.CallTool(key, "whoami"))!["id"]!.GetValue<string>();
        var created = JsonNode.Parse(await daemon.CallTool(key, "create_task", new
        {
            projectId, title = "A", typeId,
            fields = new { values = new[] { new { fieldId, values = new[] { "Alice" } } } }
        }))!;
        Assert.Equal(agentId, created["createdBy"]!.GetValue<string>());
        var view = created["fieldViews"]!.AsArray().Single(x => x!["name"]!.GetValue<string>() == "Reviewer")!;
        Assert.Equal("person", view["type"]!.GetValue<string>());
        Assert.Equal("Alice", view["texts"]![0]!.GetValue<string>());

        var listed = JsonNode.Parse(await daemon.CallTool(key, "list_tasks",
            new { projectId, field = new[] { "Reviewer=Alice" } }))!;
        Assert.Equal(1, listed["totalCount"]!.GetValue<int>());

        var (refused, error) = await daemon.CallToolResult(key, "create_task",
            new { projectId, title = "Bad", typeId, fields = new { values = new[] { new { fieldId, values = new[] { "Nobody" } } } } });
        Assert.True(refused);
        Assert.Contains("User not found", error);
    }
}
