using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Tasker.Daemon;
using Tasker.Storage.Files.Workspaces;
using Xunit;

namespace Tasker.Tests;

/// <summary>
/// Провайдер (рабочая область) и проект — адресация вызовов локального MCP: <c>projectId</c> без <c>workspace</c> находит
/// провайдера среди открытых, <c>provider</c> (id или ключ) и прежний <c>workspace</c> выбирают его явно,
/// <c>list_project_providers</c> и агрегированный <c>list_projects</c> — точка входа. Через настоящий демон MCP.
/// </summary>
public class ProviderArgumentMcpTests : IDisposable
{
    private readonly DaemonFixture _daemon = new();

    public void Dispose() => _daemon.Dispose();

    private async Task<DaemonStatus> StartWithTwo()
    {
        await _daemon.Workspace("a", "Alpha");
        await _daemon.Workspace("b", "Beta");
        return await _daemon.Start();
    }

    private static string KeyOf(DaemonStatus status, string folder) =>
        status.Workspaces.Single(x => Path.GetFileName(x.Path) == folder).Key!;

    private static string PathOf(DaemonStatus status, string key) =>
        status.Workspaces.Single(x => x.Key == key).Path;

    private async Task<JsonNode> Call(string? workspace, string tool, object? args = null,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        var (isError, text) = await _daemon.CallToolResult(workspace, tool, args, headers);
        Assert.False(isError, $"{tool}: {text}");
        return JsonNode.Parse(text)!;
    }

    private async Task<string> Fail(string? workspace, string tool, object? args = null,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        var (isError, text) = await _daemon.CallToolResult(workspace, tool, args, headers);
        Assert.True(isError, $"{tool} unexpectedly succeeded: {text}");
        return text;
    }

    private static JsonNode[] Data(JsonNode list) => list["data"]!.AsArray().Select(x => x!).ToArray();

    private static JsonNode[] Providers(JsonNode list) => list["providers"]!.AsArray().Select(x => x!).ToArray();

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        foreach (var directory in Directory.GetDirectories(from))
            CopyDirectory(directory, Path.Combine(to, Path.GetFileName(directory)));
    }

    private static void CopyProject(string fromWorkspace, string toWorkspace, string projectId)
    {
        var projects = Path.Combine(fromWorkspace, ".tasker", "projects");
        var folder = Directory.GetDirectories(projects)
            .Single(x => Path.GetFileName(x).EndsWith(projectId[..8], StringComparison.Ordinal) || Path.GetFileName(x) == projectId);
        CopyDirectory(folder, Path.Combine(toWorkspace, ".tasker", "projects", Path.GetFileName(folder)));
    }

    // ---- список провайдеров ----

    [Fact]
    public async Task List_project_providers_gives_ids_keys_paths_states_and_project_counts()
    {
        var status = await StartWithTwo();
        var a = KeyOf(status, "a");
        var b = KeyOf(status, "b");
        await _daemon.CreateProject(a, "Alpha2");

        var providers = Providers(await Call(null, "list_project_providers"));
        Assert.Equal(2, providers.Length);

        var pathA = PathOf(status, a);
        var pa = providers.Single(x => x["key"]!.GetValue<string>() == a);
        Assert.Equal(WorkspaceLocation.Files(pathA).Id, pa["id"]!.GetValue<string>());
        Assert.Equal("a", pa["name"]!.GetValue<string>());
        Assert.Equal(pathA, pa["path"]!.GetValue<string>());
        Assert.Equal("ready", pa["state"]!.GetValue<string>());
        Assert.Equal(2, pa["projectCount"]!.GetValue<int>());
        Assert.Null(pa["error"]);

        var pb = providers.Single(x => x["key"]!.GetValue<string>() == b);
        Assert.Equal(1, pb["projectCount"]!.GetValue<int>());

        // Провайдер — тот же, что в корневом /api/project-catalog: id и key совпадают.
        using var http = new HttpClient();
        var catalog = JsonNode.Parse(await http.GetStringAsync($"http://127.0.0.1:{_daemon.Port}/api/project-catalog"))!;
        var catalogProviders = catalog["providers"]!.AsArray().Select(x => x!).ToArray();
        Assert.Equal(
            catalogProviders.Select(x => x["id"]!.GetValue<string>()).Order(StringComparer.Ordinal).ToArray(),
            providers.Select(x => x["id"]!.GetValue<string>()).Order(StringComparer.Ordinal).ToArray());
        foreach (var provider in providers)
        {
            var expected = catalogProviders.Single(x => x["id"]!.GetValue<string>() == provider["id"]!.GetValue<string>());
            Assert.Equal(expected["key"]!.GetValue<string>(), provider["key"]!.GetValue<string>());
        }

        // Старый list_workspaces — прежний вид того же списка.
        var legacy = (await Call(null, "list_workspaces"))["workspaces"]!.AsArray().Select(x => x!).ToArray();
        Assert.Equal(["a", "b"], legacy.Select(x => x["name"]!.GetValue<string>()).ToArray());
        Assert.Equal(2, legacy.Single(x => x["name"]!.GetValue<string>() == "a")["projects"]!.GetValue<int>());
    }

    [Fact]
    public async Task List_project_providers_reports_an_error_provider_without_its_projects()
    {
        var gone = await _daemon.Workspace("gone", "Gone");
        await _daemon.Workspace("kept", "Kept");
        Directory.Delete(gone, recursive: true);
        await _daemon.Start();

        var providers = Providers(await Call(null, "list_project_providers"));
        var failed = providers.Single(x => x["name"]!.GetValue<string>() == "gone");
        Assert.Equal(WorkspaceLocation.Files(gone).Id, failed["id"]!.GetValue<string>());
        Assert.Null(failed["key"]);
        Assert.Equal("error", failed["state"]!.GetValue<string>());
        Assert.Null(failed["projectCount"]);
        Assert.Contains("does not exist", failed["error"]!.GetValue<string>());

        var kept = providers.Single(x => x["name"]!.GetValue<string>() == "kept");
        Assert.Equal("ready", kept["state"]!.GetValue<string>());
        Assert.Equal("kept", kept["key"]!.GetValue<string>());

        // Агрегированный list_projects открытых провайдеров не включает проекты неоткрывшегося.
        Assert.Equal(["Kept"], DaemonFixture.ProjectNames((await Call(null, "list_projects")).ToJsonString()));
    }

    // ---- projectId без workspace ----

    [Fact]
    public async Task Project_id_alone_selects_the_provider_and_writes_to_it()
    {
        var status = await StartWithTwo();
        var a = KeyOf(status, "a");
        var b = KeyOf(status, "b");

        var projects = Data(await Call(null, "list_projects"));
        var alpha = projects.Single(x => x["name"]!.GetValue<string>() == "Alpha")["id"]!.GetValue<string>();
        var beta = projects.Single(x => x["name"]!.GetValue<string>() == "Beta")["id"]!.GetValue<string>();

        await Call(null, "create_status", new { projectId = alpha, name = "Todo", color = "#112233" });

        Assert.Equal(1, (await Call(null, "list_statuses", new { projectId = alpha }))["totalCount"]!.GetValue<int>());
        Assert.Equal(0, (await Call(null, "list_statuses", new { projectId = beta }))["totalCount"]!.GetValue<int>());
        Assert.Equal("Todo", (await Call(a, "list_statuses"))["data"]![0]!["name"]!.GetValue<string>());

        // Инструменты с projectId — без workspace: get_project, update_project.
        Assert.Equal("Alpha", (await Call(null, "get_project", new { projectId = alpha }))["name"]!.GetValue<string>());
        var project = await Call(null, "get_project", new { projectId = beta });
        var renamed = await Call(null, "update_project", new { projectId = beta, name = "Beta2", version = project["version"]!.GetValue<string>() });
        Assert.Equal("Beta2", renamed["name"]!.GetValue<string>());

        // Запись легла в файлы нужного провайдера, а не в соседний.
        var pathA = PathOf(status, a);
        var pathB = PathOf(status, b);
        Assert.Contains("Todo", (await TaskerProcess.Run("status", "list", "-w", pathA, "-p", alpha)).Out);
        Assert.DoesNotContain("Todo", (await TaskerProcess.Run("status", "list", "-w", pathB, "-p", beta)).Out);

        var missing = await Fail(null, "list_statuses", new { projectId = Guid.NewGuid() });
        Assert.StartsWith("[not_found] projectId '", missing);
    }

    // ---- provider и прежний workspace ----

    [Fact]
    public async Task Provider_locator_accepts_id_or_key_and_the_workspace_alias_must_agree_with_it()
    {
        var status = await StartWithTwo();
        var a = KeyOf(status, "a");
        var b = KeyOf(status, "b");
        var idA = Providers(await Call(null, "list_project_providers")).Single(x => x["key"]!.GetValue<string>() == a)["id"]!.GetValue<string>();
        var idB = Providers(await Call(null, "list_project_providers")).Single(x => x["key"]!.GetValue<string>() == b)["id"]!.GetValue<string>();

        var legacy = await Call(a, "list_statuses");
        Assert.Equal(legacy.ToJsonString(), (await Call(null, "list_statuses", new { provider = a })).ToJsonString());
        Assert.Equal(legacy.ToJsonString(), (await Call(null, "list_statuses", new { provider = idA })).ToJsonString());
        Assert.Equal(legacy.ToJsonString(), (await Call(null, "list_statuses", new { workspace = a, provider = idA })).ToJsonString());

        // Оба аргумента указывают на одного провайдера (ключ и id) — можно; на разных — ошибка.
        Assert.Equal(0, (await Call(null, "list_statuses", new { workspace = a, provider = idA }))["totalCount"]!.GetValue<int>());
        var conflict = await Fail(null, "list_statuses", new { workspace = a, provider = b });
        Assert.StartsWith($"[invalid] workspace '{a}' and provider '{b}' point to different providers", conflict);
        Assert.StartsWith("[not_found] Provider 'nope' not found", await Fail(null, "list_statuses", new { provider = "nope" }));
        Assert.StartsWith("[not_found] Provider '", await Fail(null, "list_statuses", new { provider = Guid.NewGuid().ToString() }));

        // provider без projectId выбирает контекст для whoami/list_users (у каждой области свои пользователи).
        var whoA = await Call(null, "whoami", new { provider = a });
        var whoB = await Call(null, "whoami", new { provider = idB });
        Assert.Equal((await Call(a, "whoami"))["id"]!.GetValue<string>(), whoA["id"]!.GetValue<string>());
        Assert.NotEqual(whoA["id"]!.GetValue<string>(), whoB["id"]!.GetValue<string>());
        Assert.True((await Call(null, "list_users", new { provider = a }))["totalCount"]!.GetValue<int>() > 0);
    }

    // ---- агрегированный list_projects ----

    [Fact]
    public async Task List_projects_without_a_locator_aggregates_all_open_providers_with_provider_labels()
    {
        var status = await StartWithTwo();
        var a = KeyOf(status, "a");
        var b = KeyOf(status, "b");
        var pathA = PathOf(status, a);
        var pathB = PathOf(status, b);

        var all = await Call(null, "list_projects");
        Assert.Equal(2, all["totalCount"]!.GetValue<int>());
        Assert.Equal(["Alpha", "Beta"], DaemonFixture.ProjectNames(all.ToJsonString()));
        var alpha = Data(all).Single(x => x["name"]!.GetValue<string>() == "Alpha");
        var beta = Data(all).Single(x => x["name"]!.GetValue<string>() == "Beta");
        Assert.Equal(WorkspaceLocation.Files(pathA).Id, alpha["providerId"]!.GetValue<string>());
        Assert.Equal(a, alpha["providerKey"]!.GetValue<string>());
        Assert.Equal("a", alpha["providerName"]!.GetValue<string>());
        Assert.Equal(WorkspaceLocation.Files(pathB).Id, beta["providerId"]!.GetValue<string>());
        Assert.Equal(b, beta["providerKey"]!.GetValue<string>());

        // provider/workspace сужают список до одного провайдера.
        var onlyB = await Call(null, "list_projects", new { provider = b });
        Assert.Equal(["Beta"], DaemonFixture.ProjectNames(onlyB.ToJsonString()));
        Assert.Equal(onlyB.ToJsonString(), (await Call(null, "list_projects", new { provider = beta["providerId"]!.GetValue<string>() })).ToJsonString());
        Assert.Equal(["Alpha"], DaemonFixture.ProjectNames((await Call(a, "list_projects")).ToJsonString()));

        // Постранично по объединённому списку.
        var first = await Call(null, "list_projects", new { limit = 1 });
        var second = await Call(null, "list_projects", new { offset = 1, limit = 1 });
        Assert.Equal(2, first["totalCount"]!.GetValue<int>());
        Assert.Single(Data(first));
        Assert.Single(Data(second));
        Assert.NotEqual(Data(first)[0]["id"]!.GetValue<string>(), Data(second)[0]["id"]!.GetValue<string>());
    }

    // ---- одинаковый projectId в двух провайдерах ----

    [Fact]
    public async Task Duplicate_project_ids_across_providers_need_a_provider_locator()
    {
        var status = await StartWithTwo();
        var a = KeyOf(status, "a");
        var b = KeyOf(status, "b");
        var pathA = PathOf(status, a);
        var pathB = PathOf(status, b);
        var providerA = Providers(await Call(null, "list_project_providers")).Single(x => x["key"]!.GetValue<string>() == a)["id"]!.GetValue<string>();
        var providerB = Providers(await Call(null, "list_project_providers")).Single(x => x["key"]!.GetValue<string>() == b)["id"]!.GetValue<string>();
        var alpha = Data(await Call(null, "list_projects")).Single(x => x["name"]!.GetValue<string>() == "Alpha")["id"]!.GetValue<string>();

        CopyProject(pathA, pathB, alpha);
        Assert.Equal(0, (await TaskerProcess.Run("sync", "-w", pathB)).Code);
        for (var i = 0; i < 100; i++)
        {
            if (DaemonFixture.ProjectIds((await Call(null, "list_projects", new { provider = b })).ToJsonString()).Contains(alpha))
                break;
            await Task.Delay(100);
            Assert.True(i < 99, "the copied project did not appear in the second provider");
        }

        var error = await Fail(null, "list_statuses", new { projectId = alpha });
        Assert.StartsWith($"[invalid] projectId '{alpha}' exists in 2 providers", error);
        Assert.Contains(a, error);
        Assert.Contains(b, error);
        Assert.Contains("provider", error);
        Assert.Contains("workspace", error);

        // Любой явный локатор (id/ключ provider или прежний workspace) снимает неоднозначность.
        Assert.Equal(0, (await Call(null, "list_statuses", new { projectId = alpha, provider = a }))["totalCount"]!.GetValue<int>());
        Assert.Equal(0, (await Call(null, "list_statuses", new { projectId = alpha, provider = providerA }))["totalCount"]!.GetValue<int>());
        Assert.Equal(0, (await Call(null, "list_statuses", new { projectId = alpha, provider = providerB }))["totalCount"]!.GetValue<int>());
        Assert.Equal(0, (await Call(null, "list_statuses", new { projectId = alpha, workspace = b }))["totalCount"]!.GetValue<int>());

        var other = await Fail(null, "get_project", new { projectId = alpha });
        Assert.StartsWith("[invalid] projectId", other);
    }

    // ---- агент и права ----

    [Fact]
    public async Task Agent_header_and_rights_are_checked_in_the_provider_found_by_project_id()
    {
        var status = await StartWithTwo();
        var a = KeyOf(status, "a");
        var b = KeyOf(status, "b");
        var projects = Data(await Call(null, "list_projects"));
        var alpha = projects.Single(x => x["name"]!.GetValue<string>() == "Alpha")["id"]!.GetValue<string>();
        var beta = projects.Single(x => x["name"]!.GetValue<string>() == "Beta")["id"]!.GetValue<string>();

        // Локальный агент области a действует в её проекте и неизвестен в пользователях области b.
        var agentA = (await Call(a, "whoami"))["id"]!.GetValue<string>();
        var headers = new Dictionary<string, string> { ["X-Tasker-Agent"] = agentA };
        var (isError, text) = await _daemon.CallToolResult(null, "list_statuses", new { projectId = alpha }, headers);
        Assert.False(isError, text);

        (isError, text) = await _daemon.CallToolResult(null, "list_statuses", new { projectId = beta }, headers);
        Assert.True(isError);
        Assert.StartsWith("[forbidden] X-Tasker-Agent", text);
        Assert.Contains($"provider '{b}'", text);

        // Права ограниченного агента те же: configureProject запрещён в его провайдере.
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var api = $"http://127.0.0.1:{status.Port}/w/{a}/api";
        using var created = await http.PostAsJsonAsync($"{api}/agents", new { username = "reader" });
        created.EnsureSuccessStatusCode();
        var agent = JsonNode.Parse(await created.Content.ReadAsStringAsync())!;
        var agentId = agent["id"]!.GetValue<string>();
        using var limited = await http.PatchAsJsonAsync($"{api}/agents/{agentId}", new
        {
            version = agent["version"]!.GetValue<string>(),
            rights = new { editTasks = true, deleteTasks = false, configureProject = false, manageSeries = false }
        });
        limited.EnsureSuccessStatusCode();

        (isError, text) = await _daemon.CallToolResult(null, "create_status",
            new { projectId = alpha, name = "Nope", color = "#112233" },
            new Dictionary<string, string> { ["X-Tasker-Agent"] = agentId });
        Assert.True(isError);
        Assert.StartsWith("[forbidden] Agent 'reader' has no right 'configureProject'", text);
    }

    [Fact]
    public async Task A_change_made_by_project_id_names_the_same_agent_author()
    {
        var status = await StartWithTwo();
        var a = KeyOf(status, "a");
        var alpha = Data(await Call(null, "list_projects")).Single(x => x["name"]!.GetValue<string>() == "Alpha")["id"]!.GetValue<string>();
        var project = await Call(null, "get_project", new { projectId = alpha });
        var agentId = (await Call(a, "whoami"))["id"]!.GetValue<string>();

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var api = $"http://127.0.0.1:{status.Port}/w/{a}/api";
        using var subscription = await GraphReads.Subscribe(http, api, "entity projectId id author { key name }");
        using var reader = new StreamReader(await subscription.Content.ReadAsStreamAsync());
        Assert.Equal(": connected", await reader.ReadLineAsync());

        var renamed = await Call(null, "update_project", new
        {
            projectId = alpha, name = "Alpha renamed", version = project["version"]!.GetValue<string>()
        });
        Assert.Equal("Alpha renamed", renamed["name"]!.GetValue<string>());

        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        JsonNode? change = null;
        while (change == null && await reader.ReadLineAsync(wait.Token) is { } line)
        {
            if (GraphReads.Change(line) is { } next && next["entity"]!.GetValue<string>() == "project"
                && next["id"]!.GetValue<string>() == alpha && next["author"] != null)
                change = next;
        }

        Assert.NotNull(change);
        Assert.Equal($"user:{agentId}", change!["author"]!["key"]!.GetValue<string>());
        Assert.Equal("agent", change["author"]!["name"]!.GetValue<string>());
    }
}
