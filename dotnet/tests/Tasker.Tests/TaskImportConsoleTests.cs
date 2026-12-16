using Xunit;

namespace Tasker.Tests;

public class TaskImportConsoleTests
{
    private static async Task Ok(Task<CliResult> command)
    {
        var result = await command;
        Assert.True(result.Code == 0, result.Err + result.Out);
    }

    private static async Task Seed(TestWorkspace ws)
    {
        await Ok(ws.Run("project", "create", "Demo"));
        await Ok(ws.Run("status", "create", "Todo"));
        await Ok(ws.Run("status-set", "create", "Flow", "--status", "Todo"));
        await Ok(ws.Run("task-type", "create", "Bug", "--status-set", "Flow"));
        await Ok(ws.Run("series", "create", "Tasks", "--prefix", "TSK"));
    }

    [Theory, MemberData(nameof(TestWorkspace.Storages), MemberType = typeof(TestWorkspace))]
    public async Task Imports_json_from_stdin_and_reports_result(string storage)
    {
        using var home = new IsolatedHome(); using var ws = TestWorkspace.Create(storage); await Seed(ws);
        var r = await ws.RunWithInput("[{\"title\":\"A\",\"type\":\"Bug\",\"series\":[\"TSK\"]},{\"title\":\"B\",\"type\":\"Bug\"}]", false, "task", "import", "-", "--json");
        Assert.True(r.Code == 0, r.Err);
        Assert.Equal(2, r.Json["created"]!.GetValue<int>());
        Assert.Equal(2, r.Json["tasks"]!.AsArray().Count);
        Assert.Empty(r.Json["errors"]!.AsArray());
    }

    [Theory, MemberData(nameof(TestWorkspace.Storages), MemberType = typeof(TestWorkspace))]
    public async Task Continue_reports_lines_and_atomic_mode_does_not_write(string storage)
    {
        using var home = new IsolatedHome(); using var ws = TestWorkspace.Create(storage); await Seed(ws);
        const string input = "{\"title\":\"A\",\"type\":\"Bug\"}\n{\"title\":\"B\",\"type\":\"Missing\"}\n";
        var atomic = await ws.RunWithInput(input, false, "task", "import", "-", "--json");
        Assert.Equal(1, atomic.Code); Assert.Equal(0, atomic.Json["created"]!.GetValue<int>());
        var r = await ws.RunWithInput(input, false, "task", "import", "-", "--continue", "--json");
        Assert.Equal(1, r.Code); Assert.Equal(1, r.Json["created"]!.GetValue<int>());
        Assert.Equal(2, r.Json["errors"]![0]!["line"]!.GetValue<int>());
    }

    [Theory, MemberData(nameof(TestWorkspace.Storages), MemberType = typeof(TestWorkspace))]
    public async Task Jsonl_syntax_errors_are_row_errors_and_atomic_import_writes_nothing(string storage)
    {
        using var home = new IsolatedHome(); using var ws = TestWorkspace.Create(storage); await Seed(ws);
        const string input = "{\"title\":\"A\",\"type\":\"Bug\"}\n{bad}\n42\n{\"title\":\"B\",\"type\":\"Bug\"}\n";
        var atomic = await ws.RunWithInput(input, false, "task", "import", "-", "--format", "jsonl", "--json");
        Assert.Equal(1, atomic.Code); Assert.Equal(0, atomic.Json["created"]!.GetValue<int>());
        var list = await ws.Run("task", "list", "--json"); Assert.Empty(list.Json["data"]!.AsArray());
        var result = await ws.RunWithInput(input, false, "task", "import", "-", "--format", "jsonl", "--continue", "--json");
        Assert.Equal(1, result.Code); Assert.Equal(2, result.Json["created"]!.GetValue<int>());
        Assert.Equal(new[] { 2, 3 }, result.Json["errors"]!.AsArray().Select(e => e!["line"]!.GetValue<int>()));
        Assert.Equal(new[] { 1, 4 }, result.Json["items"]!.AsArray().Select(e => e!["line"]!.GetValue<int>()));
    }

    [Fact]
    public async Task Csv_column_errors_preserve_multiline_record_boundaries()
    {
        using var home = new IsolatedHome(); using var ws = TestWorkspace.Create("files"); await Seed(ws);
        const string input = "title,type,description\r\nA,Bug,\"first\nsecond\"\r\nbad,only\r\nB,Bug,ok\r\n";
        var atomic = await ws.RunWithInput(input, false, "task", "import", "-", "--format", "csv", "--json");
        Assert.Equal(1, atomic.Code); Assert.Equal(0, atomic.Json["created"]!.GetValue<int>());
        var result = await ws.RunWithInput(input, false, "task", "import", "-", "--format", "csv", "--continue", "--json");
        Assert.Equal(1, result.Code); Assert.Equal(2, result.Json["created"]!.GetValue<int>());
        Assert.Equal(4, result.Json["errors"]![0]!["line"]!.GetValue<int>());
        Assert.Equal(new[] { 2, 5 }, result.Json["items"]!.AsArray().Select(e => e!["line"]!.GetValue<int>()));
        Assert.Equal("first\nsecond", result.Json["tasks"]![0]!["description"]!.GetValue<string>());
    }

    [Fact]
    public async Task Csv_ambiguous_quote_error_is_fatal_even_with_continue()
    {
        using var home = new IsolatedHome(); using var ws = TestWorkspace.Create("files"); await Seed(ws);
        var result = await ws.RunWithInput("title,type\nA,Bug\n\"broken,Bug\nB,Bug\n", false, "task", "import", "-", "--format", "csv", "--continue", "--json");
        Assert.NotEqual(0, result.Code);
        var list = await ws.Run("task", "list", "--json"); Assert.Empty(list.Json["data"]!.AsArray());
    }

    [Fact]
    public async Task Csv_quotes_and_dry_run_are_safe()
    {
        using var home = new IsolatedHome(); using var ws = TestWorkspace.Create("files"); await Seed(ws);
        const string csv = "title,type,description\r\n\"hello, world\",Bug,\"first\nsecond\"\r\n";
        var dry = await ws.RunWithInput(csv, false, "task", "import", "-", "--format", "csv", "--dry-run");
        Assert.Equal(0, dry.Code); Assert.Contains("dry-run", dry.Out);
        var r = await ws.RunWithInput(csv, false, "task", "import", "-", "--format", "csv", "--json");
        Assert.True(r.Code == 0, r.Err); Assert.Equal("hello, world", r.Json["tasks"]![0]!["title"]!.GetValue<string>());
    }
    [Fact]
    public async Task External_id_is_idempotent_and_dry_run_writes_nothing()
    {
        using var home = new IsolatedHome(); using var ws = TestWorkspace.Create("files"); await Seed(ws);
        const string input = "[{\"title\":\"A\",\"type\":\"Bug\",\"externalId\":\"source-1\"}]";
        var dry = await ws.RunWithInput(input, false, "task", "import", "-", "--dry-run", "--json");
        Assert.Equal(0, dry.Code); Assert.Equal("validated", dry.Json["items"]![0]!["status"]!.GetValue<string>());
        var first = await ws.RunWithInput(input, false, "task", "import", "-", "--json");
        Assert.Equal(1, first.Json["created"]!.GetValue<int>());
        var second = await ws.RunWithInput(input, false, "task", "import", "-", "--json");
        Assert.Equal(0, second.Json["created"]!.GetValue<int>());
        Assert.Equal("existing", second.Json["items"]![0]!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Continue_resolves_forward_refs_in_same_component()
    {
        using var home = new IsolatedHome(); using var ws = TestWorkspace.Create("files"); await Seed(ws);
        const string input = "[{\"ref\":\"a\",\"title\":\"A\",\"type\":\"Bug\",\"links\":[{\"type\":\"Blocks\",\"ref\":\"b\"}]},{\"ref\":\"b\",\"title\":\"B\",\"type\":\"Bug\"}]";
        var result = await ws.RunWithInput(input, false, "task", "import", "-", "--continue", "--json");
        Assert.True(result.Code == 0, result.Err + result.Out);
        Assert.Equal(2, result.Json["created"]!.GetValue<int>());
        Assert.Equal(result.Json["items"]![1]!["task"]!["id"]!.ToString(), result.Json["items"]![0]!["task"]!["links"]![0]!["targetId"]!.ToString());
    }

    [Fact]
    public async Task Continue_can_link_new_task_to_existing_external_id()
    {
        using var home = new IsolatedHome(); using var ws = TestWorkspace.Create("files"); await Seed(ws);
        const string first = "[{\"title\":\"A\",\"type\":\"Bug\",\"externalId\":\"source-1\"}]";
        await Ok(ws.RunWithInput(first, false, "task", "import", "-", "--json"));
        const string input = "[{\"ref\":\"a\",\"title\":\"A\",\"type\":\"Bug\",\"externalId\":\"source-1\"},{\"ref\":\"b\",\"title\":\"B\",\"type\":\"Bug\",\"links\":[{\"type\":\"Blocks\",\"ref\":\"a\"}]}]";
        var result = await ws.RunWithInput(input, false, "task", "import", "-", "--continue", "--json");
        Assert.True(result.Code == 0, result.Err + result.Out);
        Assert.Equal("existing", result.Json["items"]![0]!["status"]!.GetValue<string>());
        Assert.Equal("created", result.Json["items"]![1]!["status"]!.GetValue<string>());
        Assert.Equal(result.Json["items"]![0]!["task"]!["id"]!.ToString(), result.Json["items"]![1]!["task"]!["links"]![0]!["targetId"]!.ToString());
    }

    [Fact]
    public async Task Concurrent_process_imports_reuse_external_id_in_files()
    {
        using var home = new IsolatedHome(); using var ws = TestWorkspace.Create("files"); await Seed(ws);
        const string input = "[{\"title\":\"A\",\"type\":\"Bug\",\"externalId\":\"source-1\"}]";
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            ws.RunWithInput(input, false, "task", "import", "-", "--json")));
        foreach (var result in results) Assert.True(result.Code == 0, result.Err + result.Out);
        Assert.Equal(1, results.Sum(r => r.Json["created"]!.GetValue<int>()));
        Assert.Equal(5, results.Count(r => r.Json["items"]![0]!["status"]!.GetValue<string>() == "existing"));
        var ids = results.Select(r => r.Json["items"]![0]!["task"]!["id"]!.GetValue<Guid>()).Distinct().ToArray();
        Assert.Single(ids);
        var list = await ws.Run("task", "list", "--json");
        Assert.Equal(0, list.Code);
        Assert.Single(list.Json["data"]!.AsArray());
    }
}
