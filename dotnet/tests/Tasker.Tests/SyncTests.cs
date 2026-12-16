using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Tasker.Daemon;
using Tasker.Storage.Files.Storages;
using Xunit;

namespace Tasker.Tests;

/// <summary>Команда <c>tasker sync</c> и <c>/daemon/sync</c>. Консоль запускается отдельным процессом (годится для <c>TASKER_BIN</c>).</summary>
public class SyncTests : IDisposable
{
    private readonly DaemonFixture _daemon = new();

    public void Dispose() => _daemon.Dispose();

    private static Task<CliResult> Cli(params string[] args) => TaskerProcess.Run(args);

    private static async Task<string> BrokenFile(string workspace)
    {
        var project = Directory.GetDirectories(Path.Combine(workspace, ".tasker", "projects")).First();
        var file = Path.Combine(project, "tasks", Guid.NewGuid() + ".yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "<<<<<<< HEAD\ntitle: a\n=======\ntitle: b\n>>>>>>> branch\n");
        return file;
    }

    private static string ProjectFile(string workspace) => Path.Combine(Directory.GetDirectories(Path.Combine(workspace, ".tasker", "projects")).Single(), "project.yaml");

    private static async Task SetFormatVersion(string file, int version)
    {
        var text = await File.ReadAllTextAsync(file);
        await File.WriteAllTextAsync(file, text.Replace($"formatVersion: {FormatVersions.Current}", $"formatVersion: {version}"));
    }

    private string LogText()
    {
        var directory = Path.Combine(_daemon.Home.Path, "logs");
        if (!Directory.Exists(directory))
            return "";
        return string.Join('\n', Directory.GetFiles(directory, "mcp-*.log").Select(file =>
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }));
    }

    private async Task<string> WaitForLog(string text)
    {
        for (var i = 0; i < 100; i++)
        {
            if (LogText() is var log && log.Contains(text))
                return log;
            await Task.Delay(100);
        }
        throw new Xunit.Sdk.XunitException($"The daemon log has no '{text}':\n{LogText()}");
    }

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    [Fact]
    public async Task Sync_without_a_daemon_syncs_the_folder_itself()
    {
        var folder = await _daemon.Workspace("a", "Alpha", allow: false);

        var result = await Cli("sync", "-w", folder);

        Assert.Equal(0, result.Code);
        Assert.Contains($"Synced {Tasker.Storage.Files.Workspaces.WorkspaceLocation.Files(folder).Path} (via direct)", result.Out);
        Assert.Equal("direct", (await Cli("sync", "-w", folder, "--json")).Json["via"]!.GetValue<string>());
    }

    [Fact]
    public async Task Quiet_sync_prints_nothing_when_all_is_well()
    {
        var folder = await _daemon.Workspace("a", "Alpha", allow: false);

        var result = await Cli("sync", "--quiet", "-w", folder);

        Assert.Equal(0, result.Code);
        Assert.Empty(result.Out);
        Assert.Empty(result.Err);
    }

    [Fact]
    public async Task Sync_warns_about_old_format_in_normal_quiet_and_json_output_until_migrated()
    {
        var folder = await _daemon.Workspace("old-format", "Alpha", allow: false);
        await SetFormatVersion(ProjectFile(folder), FormatVersions.Current - 1);

        var normal = await Cli("sync", "-w", folder);
        Assert.Equal(0, normal.Code);
        Assert.Contains("1 file(s) are in an old format: run 'tasker migrate'", normal.Out);

        var quiet = await Cli("sync", "--quiet", "-w", folder);
        Assert.Equal(0, quiet.Code);
        Assert.DoesNotContain("Synced", quiet.Out);
        Assert.Contains("1 file(s) are in an old format: run 'tasker migrate'", quiet.Out);

        var json = (await Cli("sync", "--json", "-w", folder)).Json;
        Assert.Equal(1, json["oldFormatCount"]!.GetValue<int>());
        Assert.Equal(0, json["newerFormatCount"]!.GetValue<int>());

        Assert.Equal(0, (await Cli("migrate", "-w", folder)).Code);
        var clean = await Cli("sync", "--quiet", "-w", folder);
        Assert.Equal(0, clean.Code);
        Assert.Empty(clean.Out);
        Assert.Equal(0, (await Cli("sync", "--json", "-w", folder)).Json["oldFormatCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task Sync_warns_that_a_newer_format_requires_an_update()
    {
        var folder = await _daemon.Workspace("newer-format", "Alpha", allow: false);
        Assert.Equal(0, (await TaskerProcess.Run("status", "create", "Open", "-w", folder)).Code);
        var status = Directory.GetFiles(Directory.GetDirectories(Path.Combine(folder, ".tasker", "projects")).Single(), "*.yaml", SearchOption.AllDirectories)
            .Single(x => x.Contains($"{Path.DirectorySeparatorChar}statuses{Path.DirectorySeparatorChar}"));
        await SetFormatVersion(status, FormatVersions.Current + 1);

        var normal = await Cli("sync", "-w", folder);
        Assert.Equal(0, normal.Code);
        Assert.Contains("1 file(s) use a newer format: update Tasker", normal.Out);
        var json = (await Cli("sync", "--json", "-w", folder)).Json;
        Assert.Equal(1, json["newerFormatCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task Daemon_logs_old_format_warning_when_opening_and_returns_it_from_sync()
    {
        var folder = await _daemon.Workspace("daemon-old-format", "Alpha");
        await SetFormatVersion(ProjectFile(folder), FormatVersions.Current - 1);

        await _daemon.Start();
        var log = await WaitForLog("file(s) are in an old format: run 'tasker migrate'");
        Assert.Contains("[WRN]", log);
        Assert.Contains(folder, log);

        var sync = (await Cli("sync", "--json", "-w", folder)).Json;
        Assert.Equal("daemon", sync["via"]!.GetValue<string>());
        Assert.Equal(1, sync["oldFormatCount"]!.GetValue<int>());
        await Cli("sync", "--quiet", "-w", folder);
        Assert.Equal(1, Count(LogText(), "file(s) are in an old format: run 'tasker migrate'"));
    }

    [Fact]
    public async Task Sync_lists_files_that_cannot_be_read_even_when_quiet()
    {
        var folder = await _daemon.Workspace("a", "Alpha", allow: false);
        await BrokenFile(folder);

        var loud = await Cli("sync", "-w", folder);
        Assert.Equal(0, loud.Code);
        Assert.Contains("1 file(s) cannot be read", loud.Out);
        Assert.Contains("Unresolved git merge conflict (line 1)", loud.Out);

        var quiet = await Cli("sync", "--quiet", "-w", folder);
        Assert.Equal(0, quiet.Code);
        Assert.DoesNotContain("Synced", quiet.Out);
        Assert.Contains("1 file(s) cannot be read", quiet.Out);

        var json = (await Cli("sync", "-w", folder, "--json")).Json;
        Assert.Equal(1, json["problemCount"]!.GetValue<int>());
        Assert.EndsWith(".yaml", json["problems"]![0]!["path"]!.GetValue<string>());
    }

    [Fact]
    public async Task Many_problems_are_cut_with_a_count()
    {
        var folder = await _daemon.Workspace("a", "Alpha", allow: false);
        for (var i = 0; i < 12; i++)
            await BrokenFile(folder);

        var result = await Cli("sync", "-w", folder);

        Assert.Contains("12 file(s) cannot be read", result.Out);
        Assert.Contains("… and 2 more", result.Out);
        Assert.Equal(10, result.Out.Split('\n').Count(x => x.StartsWith("  projects/")));
    }

    [Fact]
    public async Task A_folder_without_a_workspace_is_an_error_but_silent_when_quiet()
    {
        var empty = Directory.CreateDirectory(Path.Combine(_daemon.Root, "empty")).FullName;

        var loud = await Cli("sync", "-w", empty);
        Assert.Equal(1, loud.Code);
        Assert.Contains("is not a Tasker workspace", loud.Err);
        Assert.False(Directory.Exists(Path.Combine(empty, ".tasker")), "sync must not create a workspace");

        var quiet = await Cli("sync", "--quiet", "-w", empty);
        Assert.Equal(0, quiet.Code);
        Assert.Empty(quiet.Out + quiet.Err);
        Assert.False(Directory.Exists(Path.Combine(empty, ".tasker")));
    }

    [Fact]
    public async Task A_missing_folder_is_an_error_but_silent_when_quiet()
    {
        var missing = Path.Combine(_daemon.Root, "nope");

        var loud = await Cli("sync", "-w", missing);
        Assert.Equal(1, loud.Code);
        Assert.Contains("Folder not found", loud.Err);

        var quiet = await Cli("sync", "--quiet", "-w", missing);
        Assert.Equal(0, quiet.Code);
        Assert.Empty(quiet.Out + quiet.Err);
    }

    // ---- через демон ----

    /// <summary>Копирует проект из другой папки в эту — как если бы <c>git pull</c> принёс новый проект.</summary>
    private static async Task PullProjectFrom(string source, string target)
    {
        var project = Directory.GetDirectories(Path.Combine(source, ".tasker", "projects")).Single();
        var destination = Path.Combine(target, ".tasker", "projects", Path.GetFileName(project));
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(project))
            await File.WriteAllBytesAsync(Path.Combine(destination, Path.GetFileName(file)), await File.ReadAllBytesAsync(file));
    }

    [Fact]
    public async Task Sync_asks_the_daemon_and_returns_when_the_cache_is_up_to_date()
    {
        var folder = await _daemon.Workspace("a", "Alpha");
        var other = await _daemon.Workspace("other", "Pulled", allow: false);
        var status = await _daemon.Start();
        var key = status.Workspaces.Single().Key!;

        await PullProjectFrom(other, folder);
        // Слежение за файлами ждёт около 300 мс тишины; sync — не ждёт: возвращается, когда кэш уже готов.
        var result = await Cli("sync", "-w", folder, "--json");

        Assert.Equal(0, result.Code);
        Assert.Equal("daemon", result.Json["via"]!.GetValue<string>());
        Assert.Equal(["Alpha", "Pulled"], DaemonFixture.ProjectNames(await _daemon.CallTool(key, "list_projects")));
    }

    [Fact]
    public async Task Daemon_reports_the_problems_it_found()
    {
        var folder = await _daemon.Workspace("a", "Alpha");
        await _daemon.Start();
        await BrokenFile(folder);

        var result = await Cli("sync", "-w", folder, "--json");

        Assert.Equal("daemon", result.Json["via"]!.GetValue<string>());
        Assert.Equal(1, result.Json["problemCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_folder_the_daemon_does_not_serve_is_synced_directly()
    {
        await _daemon.Workspace("served", "Served");
        var notServed = await _daemon.Workspace("other", "Other", allow: false);
        await _daemon.Start();

        var result = await Cli("sync", "-w", notServed, "--json");

        Assert.Equal(0, result.Code);
        Assert.Equal("direct", result.Json["via"]!.GetValue<string>());
    }

    [Fact]
    public async Task If_the_daemon_stops_sync_falls_back_to_the_folder()
    {
        var folder = await _daemon.Workspace("a", "Alpha");
        await _daemon.Start();
        Assert.Equal("daemon", (await Cli("sync", "-w", folder, "--json")).Json["via"]!.GetValue<string>());

        await _daemon.Mcp("stop");

        Assert.Equal("direct", (await Cli("sync", "-w", folder, "--json")).Json["via"]!.GetValue<string>());
    }

    [Fact]
    public async Task Sync_endpoint_needs_the_secret_and_a_known_workspace()
    {
        var folder = await _daemon.Workspace("a", "Alpha");
        var status = await _daemon.Start();
        var token = DaemonFiles.ReadInfo()!.Token;
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{status.Port}") };
        var body = new { kind = "files", path = folder };

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/daemon/sync", body)).StatusCode);

        HttpRequestMessage Request(object? content)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/daemon/sync") { Content = JsonContent.Create(content) };
            request.Headers.Add(DaemonClient.ControlHeader, token);
            return request;
        }

        var ok = await http.SendAsync(Request(body));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(0, JsonNode.Parse(await ok.Content.ReadAsStringAsync())!["problemCount"]!.GetValue<int>());

        var unknown = await http.SendAsync(Request(new { kind = "files", path = Path.Combine(_daemon.Root, "unknown") }));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(Request(new { kind = "files", path = "" }))).StatusCode);
    }

    [Fact]
    public async Task Formats_endpoint_reads_the_initial_check_without_rescanning_and_sync_refreshes_it()
    {
        var folder = await _daemon.Workspace("daemon-format-cache", "Alpha");
        var project = ProjectFile(folder);
        await SetFormatVersion(project, FormatVersions.Current - 1);
        var status = await _daemon.Start();
        var token = DaemonFiles.ReadInfo()!.Token;
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{status.Port}") };

        HttpRequestMessage Get(string path)
        {
            var url = $"/daemon/formats?path={Uri.EscapeDataString(path)}";
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add(DaemonClient.ControlHeader, token);
            return request;
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync($"/daemon/formats?path={Uri.EscapeDataString(folder)}")).StatusCode);
        var missingPath = new HttpRequestMessage(HttpMethod.Get, "/daemon/formats");
        missingPath.Headers.Add(DaemonClient.ControlHeader, token);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(missingPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.SendAsync(Get(Path.Combine(_daemon.Root, "unknown")))).StatusCode);

        var initialResponse = await http.SendAsync(Get(folder));
        var initial = JsonNode.Parse(await initialResponse.Content.ReadAsStringAsync())!;
        Assert.Equal(1, initial["oldFormatCount"]!.GetValue<int>());
        Assert.Equal(0, initial["newerFormatCount"]!.GetValue<int>());

        var text = await File.ReadAllTextAsync(project);
        await File.WriteAllTextAsync(project, text.Replace($"formatVersion: {FormatVersions.Current - 1}", $"formatVersion: {FormatVersions.Current + 1}"));

        // GET only reads the cached task/result from open; it does not run a second dry-run migration.
        var cachedResponse = await http.SendAsync(Get(folder));
        var cached = JsonNode.Parse(await cachedResponse.Content.ReadAsStringAsync())!;
        Assert.Equal(1, cached["oldFormatCount"]!.GetValue<int>());
        Assert.Equal(0, cached["newerFormatCount"]!.GetValue<int>());

        var sync = new HttpRequestMessage(HttpMethod.Post, "/daemon/sync") { Content = JsonContent.Create(new { path = folder }) };
        sync.Headers.Add(DaemonClient.ControlHeader, token);
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(sync)).StatusCode);

        var refreshedResponse = await http.SendAsync(Get(folder));
        var refreshed = JsonNode.Parse(await refreshedResponse.Content.ReadAsStringAsync())!;
        Assert.Equal(0, refreshed["oldFormatCount"]!.GetValue<int>());
        Assert.Equal(1, refreshed["newerFormatCount"]!.GetValue<int>());
    }
}
