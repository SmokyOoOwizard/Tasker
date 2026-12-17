using Tasker.Daemon;
using Xunit;

namespace Tasker.Tests;

/// <summary>
/// <see cref="DaemonController.LogTail"/> показывает причину падения демона: сообщение Serilog и строки
/// исключения, которые Serilog пишет после него до следующего события журнала.
/// </summary>
public class DaemonLogTailTests : IDisposable
{
    private readonly IsolatedHome _home = new();

    public void Dispose() => _home.Dispose();

    private const string Start = "2026-12-17 00:05:55.598 +02:00 [INF] Starting the MCP server\n";
    private const string Next = "2026-12-17 00:05:56.200 +02:00 [INF] Stopping the MCP server\n";
    private const string Crash = "2026-12-17 00:05:55.900 +02:00 [FTL] The MCP server crashed\n";

    private const string Exception =
        "System.IO.IOException: Failed to bind to address http://127.0.0.1:5719: address already in use.\n" +
        " ---> System.Net.Sockets.SocketException (98): Address already in use\n" +
        "   at System.Net.Sockets.Socket.DoBind(EndPoint endPointSnapshot, SocketAddress socketAddress)\n" +
        "   --- End of inner exception stack trace ---\n" +
        "   at Microsoft.AspNetCore.Server.Kestrel.Core.Internal.AddressBinder.AddressesStrategy.BindAsync(AddressBindContext context, CancellationToken cancellationToken)";

    [Fact]
    public void After_the_crash_message_the_exception_lines_are_returned()
    {
        var tail = DaemonController.LogTail(Start + Crash + Exception + "\n" + Next);

        Assert.NotNull(tail);
        Assert.StartsWith("The MCP server crashed\nSystem.IO.IOException: Failed to bind", tail);
        Assert.Contains("SocketException (98): Address already in use", tail);
        Assert.Contains("at System.Net.Sockets.Socket.DoBind", tail);
        Assert.DoesNotContain("Stopping the MCP server", tail);
        Assert.DoesNotContain("[FTL]", tail);
    }

    [Theory]
    [InlineData("2026-12-17 00:05:55.900 +02:00 [FTL] The MCP server crashed")]
    [InlineData("2026-12-17 00:05:55.900 +02:00 [ERR] The MCP server could not open the workspace")]
    [InlineData("[FTL] The MCP server crashed")]
    public void Without_exception_lines_only_the_message_is_returned(string error)
    {
        Assert.Equal(error[(error.IndexOf(']') + 1)..].Trim(), DaemonController.LogTail(Start + error + "\n" + Next));
    }

    [Fact]
    public void The_next_event_ends_the_exception_block()
    {
        var log = Start + Crash + Exception + "\n" + Next +
            "2026-12-17 00:05:56.201 +02:00 [INF] More text that is not part of the error\n";

        Assert.Equal("The MCP server crashed\n" + Exception, DaemonController.LogTail(log));
    }

    [Fact]
    public void An_old_log_without_timestamps_is_read_the_same_way()
    {
        var log = "Starting the MCP server\n[ERR] The MCP server crashed\nSystem.InvalidOperationException: broken\n   at Old.Code()\n[INF] Next event\n";

        Assert.Equal("The MCP server crashed\nSystem.InvalidOperationException: broken\n   at Old.Code()", DaemonController.LogTail(log));
    }

    [Fact]
    public void Windows_line_endings_do_not_break_the_exception_block()
    {
        var log = (Start + Crash + Exception + "\n" + Next).Replace("\n", "\r\n");

        Assert.Equal("The MCP server crashed\n" + Exception, DaemonController.LogTail(log));
    }

    [Fact]
    public void Only_the_last_error_of_the_last_start_is_returned()
    {
        var log = Start + "2026-12-17 00:05:55.901 +02:00 [FTL] The previous start crashed\nOld.Exception: old\n" +
            "2026-12-17 00:05:56.000 +02:00 [INF] Starting the MCP server\n" + Crash + Exception + "\n" + Next;

        Assert.Equal("The MCP server crashed\n" + Exception, DaemonController.LogTail(log));
    }

    [Fact]
    public void A_long_exception_is_cut_to_the_log_tail_limit()
    {
        var exception = string.Join('\n', Enumerable.Range(0, 200)
            .Select(i => $"   at Some.Very.Long.Namespace.Type.Method{i}()"));
        var tail = DaemonController.LogTail(Start + Crash + exception + "\n" + Next);

        Assert.NotNull(tail);
        Assert.True(tail!.Length <= DaemonController.MaxLogTailChars + 2, $"tail length {tail.Length}");
        Assert.True(tail.Split('\n').Length <= DaemonController.MaxLogTailLines + 1, "line limit");
        Assert.EndsWith("…", tail);
        Assert.Contains("Method0()", tail);
        Assert.DoesNotContain("Method199()", tail);
    }

    [Fact]
    public void Secrets_in_the_exception_are_redacted()
    {
        var log = Start + Crash +
            "System.InvalidOperationException: login failed: password=hunter2 token=abc123 Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.abc.def\n" +
            "   at Passwords.Check(String token) in /src/login.cs:line 1\n" +
            "   at Connection: http://admin:topsecret@db.local/x\n" + Next;

        var tail = DaemonController.LogTail(log);

        Assert.NotNull(tail);
        Assert.DoesNotContain("hunter2", tail);
        Assert.DoesNotContain("abc123", tail);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", tail);
        Assert.DoesNotContain("topsecret", tail);
        Assert.Contains("password=[redacted]", tail);
        Assert.Contains("at Passwords.Check(String token)", tail);
    }

    [Fact]
    public void The_last_log_file_is_read_from_the_isolated_tasker_home()
    {
        var logs = Directory.CreateDirectory(Path.Combine(_home.Path, "logs")).FullName;
        File.WriteAllText(Path.Combine(logs, "mcp-20261217.log"), Start + Crash + Exception + "\n");

        Assert.Equal("The MCP server crashed\n" + Exception, DaemonController.LogTail());
    }

    [Fact]
    public void Without_a_log_or_an_error_there_is_no_tail()
    {
        Assert.Null(DaemonController.LogTail());

        var logs = Directory.CreateDirectory(Path.Combine(_home.Path, "logs")).FullName;
        File.WriteAllText(Path.Combine(logs, "mcp-20261217.log"), Start + Next);

        Assert.Null(DaemonController.LogTail());
    }
}
