using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.Tests;

public sealed class TaskerDaemonClientTests
{
    [Fact]
    public async Task Status_uses_control_header_and_parses_workspaces()
    {
        var handler = new StubHandler((_, _) => JsonResponse(
            """
            {
              "pid": 13392,
              "port": 5719,
              "settingsPort": 5719,
              "startedAt": "2026-12-17T03:37:23.6453105+00:00",
              "workspaces": [
                {"kind":"files","path":"D:\\work\\DentaCRM","state":"open","key":"DentaCRM","error":null,"pendingWatcherEvents":0},
                {"kind":"files","path":"D:\\work\\TaskerNew","state":"open","key":"TaskerNew","error":null}
              ],
              "version": "0.1.0",
              "build": "e3d50752",
              "settled": true
            }
            """));
        await using var client = CreateClient(handler, "s3cret");

        var status = await client.GetStatusAsync();

        Assert.NotNull(status);
        Assert.Equal(13392, status!.Pid);
        Assert.Equal("0.1.0", status.Version);
        Assert.Equal("e3d50752", status.Build);
        Assert.Equal(2, status.Workspaces.Length);
        Assert.Equal("TaskerNew", status.Workspaces[1].Key);
        Assert.Equal("D:\\work\\TaskerNew", status.Workspaces[1].Path);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("GET", request.Method);
        Assert.Equal("/daemon/status", request.Path);
        Assert.Equal("s3cret", request.Control);
    }

    [Fact]
    public async Task Unauthorized_status_is_treated_as_no_daemon()
    {
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        await using var client = CreateClient(handler, "wrong");

        Assert.Null(await client.GetStatusAsync());
    }

    [Fact]
    public async Task Projects_are_paginated_until_total_count()
    {
        var handler = new StubHandler((_, body) =>
        {
            var offset = Variables(body).GetProperty("offset").GetInt32();
            return offset == 0
                ? JsonResponse(
                    """
                    {"data":{"projects":{"totalCount":3,"offset":0,"limit":100,"data":[
                      {"id":"11111111-1111-1111-1111-111111111111","name":"Tasker","version":"v1"},
                      {"id":"22222222-2222-2222-2222-222222222222","name":"Demo","version":"v2"}
                    ]}}}
                    """)
                : JsonResponse(
                    """
                    {"data":{"projects":{"totalCount":3,"offset":2,"limit":100,"data":[
                      {"id":"33333333-3333-3333-3333-333333333333","name":"Third","version":"v3"}
                    ]}}}
                    """);
        });
        await using var client = CreateClient(handler, "token");

        var projects = await client.GetProjectsAsync("TaskerNew");

        Assert.Equal(["Tasker", "Demo", "Third"], projects.Select(project => project.Name));
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, request =>
        {
            Assert.Equal("POST", request.Method);
            Assert.Equal("/w/TaskerNew/api/graphql", request.Path);
            Assert.Contains("projects(offset:", request.Body);
        });
        Assert.Equal([0, 2], handler.Requests.Select(request =>
            Variables(request.Body).GetProperty("offset").GetInt32()));
    }

    [Fact]
    public async Task Project_query_reads_stats_and_paginates_boards()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var handler = new StubHandler((_, body) =>
        {
            var offset = Variables(body).GetProperty("boardsOffset").GetInt32();
            var boards = offset == 0
                ? new[] { new { id = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa", name = "Roadmap" } }
                : new[] { new { id = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb", name = "Sprint" } };
            var response = new
            {
                data = new
                {
                    project = new
                    {
                        id = projectId,
                        name = "Tasker",
                        version = "v1",
                        stats = new
                        {
                            tasks = 263,
                            boards = 2,
                            statuses = 6,
                            statusSets = 1,
                            taskTypes = 3,
                            series = 1,
                            linkTypes = 6,
                        },
                        boards = new
                        {
                            totalCount = 2,
                            offset,
                            limit = 100,
                            data = boards,
                        },
                    },
                },
            };
            return JsonResponse(JsonSerializer.Serialize(response));
        });
        await using var client = CreateClient(handler, "token");

        var project = await client.GetProjectAsync("TaskerNew", projectId);

        Assert.NotNull(project);
        Assert.Equal("Tasker", project!.Name);
        Assert.Equal(263, project.Stats.Tasks);
        Assert.Equal(6, project.Stats.Statuses);
        Assert.Equal(["Roadmap", "Sprint"], project.Boards.Select(board => board.Name));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal([0, 1], handler.Requests.Select(request =>
            Variables(request.Body).GetProperty("boardsOffset").GetInt32()));
    }

    [Fact]
    public async Task GraphQl_errors_are_surfaced_as_tasker_api_exception()
    {
        var handler = new StubHandler((_, _) => JsonResponse(
            """{"errors":[{"message":"workspace not found"}],"data":null}"""));
        await using var client = CreateClient(handler, "token");

        var exception = await Assert.ThrowsAsync<TaskerApiException>(
            () => client.GetProjectsAsync("missing"));
        Assert.Contains("workspace not found", exception.Message);
    }

    [Fact]
    public async Task Invalid_project_returns_null()
    {
        var handler = new StubHandler((_, _) => JsonResponse("""{"data":{"project":null}}"""));
        await using var client = CreateClient(handler, "token");

        Assert.Null(await client.GetProjectAsync("TaskerNew", Guid.NewGuid()));
    }

    private static TaskerDaemonClient CreateClient(StubHandler handler, string token)
    {
        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://127.0.0.1:5719/"),
            Timeout = TimeSpan.FromSeconds(5),
        };
        return new TaskerDaemonClient(http, token);
    }

    private static HttpResponseMessage JsonResponse(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    private static JsonElement Variables(string? body)
    {
        Assert.NotNull(body);
        using var document = JsonDocument.Parse(body!);
        return document.RootElement.GetProperty("variables").Clone();
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<string, string?, HttpResponseMessage> _responder;

        public StubHandler(Func<string, string?, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            var control = request.Headers.TryGetValues(TaskerDaemonClient.ControlHeader, out var values)
                ? values.Single()
                : null;
            var captured = new CapturedRequest(
                request.Method.Method,
                request.RequestUri!.AbsolutePath,
                body,
                control);
            Requests.Add(captured);
            return _responder(captured.Method, body);
        }
    }

    private sealed record CapturedRequest(string Method, string Path, string? Body, string? Control);
}
