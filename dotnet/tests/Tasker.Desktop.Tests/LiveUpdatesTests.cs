using System.Runtime.CompilerServices;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.Tests;

public sealed class LiveUpdatesTests
{
    [Fact]
    public void Sse_parser_handles_comments_multiline_data_and_split_crlf()
    {
        var parser = new ServerSentEventParser();
        var events = new List<ServerSentEvent>();

        events.AddRange(parser.Feed(": connected\r\n\r\nevent: next\r"));
        events.AddRange(parser.Feed("\ndata: first line\r\ndata: second line\r\n\r\n"));
        events.AddRange(parser.Feed("id: 7\nretry: 500\nevent: next\ndata: {\"a\":1}\n\n"));
        events.AddRange(parser.Feed(": ping\n\nevent: complete\ndata:\n\n"));

        Assert.Equal(3, events.Count);
        Assert.Equal("next", events[0].Event);
        Assert.Equal("first line\nsecond line", events[0].Data);
        Assert.Equal("next", events[1].Event);
        Assert.Equal("{\"a\":1}", events[1].Data);
        Assert.Equal("complete", events[2].Event);
        Assert.Equal(string.Empty, events[2].Data);
    }

    [Fact]
    public void Sse_parser_resets_state_and_ignores_incomplete_events_without_blank_line()
    {
        var parser = new ServerSentEventParser();
        Assert.Empty(parser.Feed("event: next\ndata: ignored-before-reset"));

        parser.Reset();

        var events = parser.Feed("data: fresh\n\n");
        var single = Assert.Single(events);
        Assert.Equal("message", single.Event);
        Assert.Equal("fresh", single.Data);
    }

    [Fact]
    public void Workspace_change_parser_maps_entity_project_id_id_and_author()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var data = System.Text.Json.JsonSerializer.Serialize(new
        {
            data = new
            {
                workspaceChanges = new
                {
                    entity = "task",
                    projectId,
                    id = taskId,
                    author = new { key = "agent:review", name = "Review Bot" },
                },
            },
        });

        Assert.True(WorkspaceChangeMessageParser.TryParse(data, out var change));
        Assert.NotNull(change);
        Assert.Equal("task", change!.Entity);
        Assert.Equal(projectId, change.ProjectId);
        Assert.Equal(taskId, change.Id);
        Assert.NotNull(change.Author);
        Assert.Equal("agent:review", change.Author!.Key);
        Assert.Equal("Review Bot", change.Author.Name);

        Assert.True(WorkspaceChangeMessageParser.TryParse(
            """{"data":{"workspaceChanges":{"entity":"project","projectId":null,"id":null,"author":null}}}""",
            out var projectChange));
        Assert.Equal("project", projectChange!.Entity);
        Assert.Null(projectChange.ProjectId);
        Assert.Null(projectChange.Id);
        Assert.Null(projectChange.Author);

        Assert.False(WorkspaceChangeMessageParser.TryParse(
            """{"errors":[{"message":"boom"}]}""",
            out _));
        Assert.False(WorkspaceChangeMessageParser.TryParse("not json", out _));
        Assert.False(WorkspaceChangeMessageParser.TryParse(
            """{"data":{"workspaceChanges":{"entity":""}}}""",
            out _));
        Assert.False(WorkspaceChangeMessageParser.TryParse(string.Empty, out _));
    }

    [Fact]
    public async Task Live_stream_reconnects_with_exponential_backoff_and_marks_reconnected()
    {
        var policy = new TaskerLiveReconnectPolicy(
            TimeSpan.FromMilliseconds(10),
            TimeSpan.FromMilliseconds(25),
            MaxAttempts: 2);
        var delays = new List<TimeSpan>();
        var attempts = 0;
        var change = new TaskerWorkspaceChange(
            "task",
            Guid.NewGuid(),
            Guid.NewGuid(),
            new TaskerChangeAuthor("agent:review", "Review Bot"));
        var events = new List<TaskerLiveEvent>();

        await foreach (var liveEvent in TaskerLiveUpdateStream.WatchAsync(
            _ =>
            {
                attempts++;
                return ScriptThenFail(
                    TaskerLiveEvent.Connected(),
                    TaskerLiveEvent.ForChange(change));
            },
            policy,
            CancellationToken.None,
            (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            }))
        {
            events.Add(liveEvent);
        }

        Assert.Equal(3, attempts);
        Assert.Equal([TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20)], delays);
        var connected = events.Where(item => item.Kind == TaskerLiveEventKind.Connected).ToArray();
        Assert.Equal(3, connected.Length);
        Assert.False(connected[0].Reconnected);
        Assert.True(connected[1].Reconnected);
        Assert.True(connected[2].Reconnected);
        Assert.Equal(3, events.Count(item => item.Kind == TaskerLiveEventKind.Disconnected));
        var changes = events.Where(item => item.Kind == TaskerLiveEventKind.Change).ToArray();
        Assert.Equal(3, changes.Length);
        Assert.All(changes, item =>
        {
            Assert.Equal("task", item.Change!.Entity);
            Assert.Equal("Review Bot", item.Change.Author!.Name);
        });
    }

    [Fact]
    public async Task Live_stream_retries_failed_connect_and_stops_at_max_attempts()
    {
        var policy = new TaskerLiveReconnectPolicy(
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(20),
            MaxAttempts: 2);
        var delays = new List<TimeSpan>();
        var attempts = 0;
        var events = new List<TaskerLiveEvent>();

        IAsyncEnumerable<TaskerLiveEvent> Fail(CancellationToken _)
        {
            attempts++;
            throw new IOException("no daemon");
        }

        await foreach (var liveEvent in TaskerLiveUpdateStream.WatchAsync(
            Fail,
            policy,
            CancellationToken.None,
            (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            }))
        {
            events.Add(liveEvent);
        }

        Assert.Equal(3, attempts);
        Assert.Equal([TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(10)], delays);
        Assert.Equal(3, events.Count(item => item.Kind == TaskerLiveEventKind.Disconnected));
        Assert.DoesNotContain(events, item => item.Kind == TaskerLiveEventKind.Connected);
    }

    [Fact]
    public void Reconnect_delay_is_exponential_and_capped()
    {
        var policy = new TaskerLiveReconnectPolicy(
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(30));

        Assert.Equal(TimeSpan.FromSeconds(1), TaskerLiveUpdateStream.ComputeDelay(policy, 1));
        Assert.Equal(TimeSpan.FromSeconds(2), TaskerLiveUpdateStream.ComputeDelay(policy, 2));
        Assert.Equal(TimeSpan.FromSeconds(4), TaskerLiveUpdateStream.ComputeDelay(policy, 3));
        Assert.Equal(TimeSpan.FromSeconds(30), TaskerLiveUpdateStream.ComputeDelay(policy, 7));
        Assert.Equal(TimeSpan.Zero, TaskerLiveUpdateStream.ComputeDelay(TaskerLiveReconnectPolicy.Never, 1));
    }

    [Fact]
    public async Task Live_stream_stops_on_cancellation()
    {
        using var cts = new CancellationTokenSource();
        var events = new List<TaskerLiveEvent>();

        await foreach (var liveEvent in TaskerLiveUpdateStream.WatchAsync(
            token => WaitThenDisconnectAsync(token),
            TaskerLiveReconnectPolicy.Default,
            cts.Token))
        {
            events.Add(liveEvent);
            if (liveEvent.Kind == TaskerLiveEventKind.Connected)
            {
                cts.Cancel();
            }
        }

        Assert.Single(events);
        Assert.Equal(TaskerLiveEventKind.Connected, events[0].Kind);
    }

    private static async IAsyncEnumerable<TaskerLiveEvent> ScriptThenFail(params TaskerLiveEvent[] script)
    {
        await Task.Yield();
        foreach (var liveEvent in script)
        {
            yield return liveEvent;
        }

        throw new IOException("event stream ended");
    }

    private static async IAsyncEnumerable<TaskerLiveEvent> WaitThenDisconnectAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        yield return TaskerLiveEvent.Connected();
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
    }
}
