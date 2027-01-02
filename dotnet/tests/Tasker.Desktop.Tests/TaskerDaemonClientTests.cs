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

    [Fact]
    public async Task Task_list_query_reads_statuses_sets_series_and_paginated_tasks()
    {
        var statusTodo = Guid.Parse("11111111-aaaa-aaaa-aaaa-111111111111");
        var statusReview = Guid.Parse("22222222-bbbb-bbbb-bbbb-222222222222");
        var statusSet = Guid.Parse("33333333-cccc-cccc-cccc-333333333333");
        var series = Guid.Parse("44444444-dddd-dddd-dddd-444444444444");
        var taskOne = Guid.Parse("55555555-eeee-eeee-eeee-555555555555");
        var taskTwo = Guid.Parse("66666666-ffff-ffff-ffff-666666666666");
        var taskType = Guid.Parse("77777777-1111-1111-1111-777777777777");
        var fieldId = Guid.Parse("99999999-9999-9999-9999-999999999999");
        var taskRequests = new List<int>();
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString() ?? string.Empty;
            var variables = document.RootElement.GetProperty("variables");
            var offset = variables.TryGetProperty("offset", out var offsetElement) ? offsetElement.GetInt32() : 0;
            if (query.Contains("query Statuses", StringComparison.Ordinal))
            {
                return JsonResponse(
                    """
                    {"data":{"project":{"statuses":{"totalCount":2,"offset":0,"limit":100,"data":[
                      {"id":"22222222-bbbb-bbbb-bbbb-222222222222","name":"Review","color":"#E0A23B","icon":"review"},
                      {"id":"11111111-aaaa-aaaa-aaaa-111111111111","name":"Todo","color":"#2684FF","icon":""}
                    ]}}}}
                    """);
            }

            if (query.Contains("query StatusSets", StringComparison.Ordinal))
            {
                return JsonResponse(
                    """
                    {"data":{"project":{"statusSets":{"totalCount":1,"offset":0,"limit":100,"data":[
                      {"id":"33333333-cccc-cccc-cccc-333333333333","name":"Default","statusIds":[
                        "11111111-aaaa-aaaa-aaaa-111111111111","22222222-bbbb-bbbb-bbbb-222222222222"
                      ]}
                    ]}}}}
                    """);
            }

            if (query.Contains("query Series", StringComparison.Ordinal))
            {
                return JsonResponse(
                    """
                    {"data":{"project":{"seriesList":{"totalCount":1,"offset":0,"limit":100,"data":[
                      {"id":"44444444-dddd-dddd-dddd-444444444444","name":"Tasks","prefix":"TSK"}
                    ]}}}}
                    """);
            }

            Assert.Contains("query Tasks", query);
            Assert.Contains("description", query);
            Assert.Contains("fields { fieldId values }", query);
            Assert.Contains("createdAt", query);
            taskRequests.Add(offset);
            return offset == 0
                ? JsonResponse(
                    """
                    {"data":{"project":{"tasks":{"totalCount":2,"offset":0,"limit":100,"data":[
                      {"id":"55555555-eeee-eeee-eeee-555555555555","title":"First task","description":"Searchable description","statusId":"11111111-aaaa-aaaa-aaaa-111111111111","typeId":"77777777-1111-1111-1111-777777777777","seriesNumbers":[{"seriesId":"44444444-dddd-dddd-dddd-444444444444","number":7}],"fields":[{"fieldId":"99999999-9999-9999-9999-999999999999","values":["Alpha","Beta"]}],"createdAt":"2026-12-10T09:00:00.000000Z","updatedAt":"2026-12-17T10:20:30.000000Z"}
                    ]}}}}
                    """)
                : JsonResponse(
                    """
                    {"data":{"project":{"tasks":{"totalCount":2,"offset":1,"limit":100,"data":[
                      {"id":"66666666-ffff-ffff-ffff-666666666666","title":"Second task","statusId":"22222222-bbbb-bbbb-bbbb-222222222222","typeId":"77777777-1111-1111-1111-777777777777","seriesNumbers":[],"updatedAt":"2026-12-16T08:00:00.000000Z"}
                    ]}}}}
                    """);
        });
        await using var client = CreateClient(handler, "token");

        var taskList = await client.GetTaskListAsync("TaskerNew", Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded"));

        Assert.Equal(["Review", "Todo"], taskList.Statuses.Select(status => status.Name));
        Assert.Equal("review", taskList.Statuses[0].Icon);
        Assert.Equal(statusTodo, taskList.StatusSets[0].StatusIds[0]);
        Assert.Equal("TSK", taskList.Series[0].Prefix);
        Assert.Equal(2, taskList.Tasks.Count);
        Assert.Equal(taskOne, taskList.Tasks[0].Id);
        Assert.Equal("First task", taskList.Tasks[0].Title);
        Assert.Equal(statusTodo, taskList.Tasks[0].StatusId);
        Assert.Equal(taskType, taskList.Tasks[0].TypeId);
        Assert.Equal(series, taskList.Tasks[0].SeriesNumbers[0].SeriesId);
        Assert.Equal(7, taskList.Tasks[0].SeriesNumbers[0].Number);
        Assert.Equal("Searchable description", taskList.Tasks[0].Description);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero), taskList.Tasks[0].CreatedAt);
        var field = Assert.Single(taskList.Tasks[0].Fields!);
        Assert.Equal(fieldId, field.FieldId);
        Assert.Equal(["Alpha", "Beta"], field.Values);
        Assert.Equal(taskTwo, taskList.Tasks[1].Id);
        Assert.Null(taskList.Tasks[1].Description);
        Assert.Null(taskList.Tasks[1].Fields);
        Assert.Null(taskList.Tasks[1].CreatedAt);
        Assert.Equal([0, 1], taskRequests);
        Assert.Equal(5, handler.Requests.Count);
        Assert.All(handler.Requests, request => Assert.Equal("/w/TaskerNew/api/graphql", request.Path));
    }

    [Fact]
    public async Task Task_details_query_maps_description_fields_links_and_dates()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var taskId = Guid.Parse("92fe297b-38fa-4237-8f7a-511511fa8677");
        var statusId = Guid.Parse("4ce1556d-867c-4e2a-a7a6-8de92081babc");
        var typeId = Guid.Parse("52c69d59-658f-467b-8e64-0eb42c3dd961");
        var seriesId = Guid.Parse("d7ef1523-7d8d-46f8-b3c1-996e24fbd2c1");
        var linkedId = Guid.Parse("3de817a9-9b9d-4be2-8096-7874712928dc");
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            Assert.Contains(
                "query TaskDetails",
                document.RootElement.GetProperty("query").GetString());
            Assert.Equal(projectId, document.RootElement.GetProperty("variables").GetProperty("projectId").GetGuid());
            Assert.Equal(taskId, document.RootElement.GetProperty("variables").GetProperty("taskId").GetGuid());
            return JsonResponse(
                """
                {"data":{"project":{"task":{
                  "id":"92fe297b-38fa-4237-8f7a-511511fa8677",
                  "projectId":"6cb8f29b-d6d5-4987-a61d-745df39b1ded",
                  "title":"Avalonia: read-only карточка задачи",
                  "description":"Первая строка описания.\nВторая строка.",
                  "typeId":"52c69d59-658f-467b-8e64-0eb42c3dd961",
                  "statusId":"4ce1556d-867c-4e2a-a7a6-8de92081babc",
                  "seriesNumbers":[{"seriesId":"d7ef1523-7d8d-46f8-b3c1-996e24fbd2c1","number":265}],
                  "createdAt":"2026-12-17T04:33:23.3118067Z",
                  "updatedAt":"2026-12-17T04:33:32.1022147Z",
                  "version":"1609e10e37378dd2",
                  "fieldViews":[
                    {"fieldId":"11111111-1111-1111-1111-111111111111","name":"Приоритет","type":"enum","multiple":false,"enumId":"33333333-3333-3333-3333-333333333333","required":false,"source":"catalog","values":["v1"],"texts":["Высокий"]},
                    {"fieldId":"22222222-2222-2222-2222-222222222222","name":"Оценка","type":"int","multiple":false,"required":false,"source":"type","values":["3"],"texts":["3"]}
                  ],
                  "linkViews":[
                    {"typeId":"9fdfc900-1e6f-8733-ac44-aad690f1a850","typeName":"Parent/Child","direction":"inward","name":"is part of","task":{"id":"3de817a9-9b9d-4be2-8096-7874712928dc","title":"Эпик: нативный клиент Tasker","statusId":"19d3f76d-e068-4e23-83c9-cebd1c982ca3","seriesNumbers":[{"seriesId":"d7ef1523-7d8d-46f8-b3c1-996e24fbd2c1","number":261}]}}
                  ]
                }}}}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var details = await client.GetTaskAsync("TaskerNew", projectId, taskId);

        Assert.NotNull(details);
        Assert.Equal(taskId, details!.Id);
        Assert.Equal(projectId, details.ProjectId);
        Assert.Equal("Avalonia: read-only карточка задачи", details.Title);
        Assert.Equal("Первая строка описания.\nВторая строка.", details.Description);
        Assert.Equal(statusId, details.StatusId);
        Assert.Equal(typeId, details.TypeId);
        Assert.Equal(265, details.SeriesNumbers[0].Number);
        Assert.Equal(statusId, details.StatusId);
        Assert.Equal(2, details.FieldViews.Count);
        Assert.Equal("Приоритет", details.FieldViews[0].Name);
        Assert.Equal("enum", details.FieldViews[0].Type);
        Assert.Equal(["Высокий"], details.FieldViews[0].Texts);
        Assert.Equal(Guid.Parse("33333333-3333-3333-3333-333333333333"), details.FieldViews[0].EnumId);
        Assert.Null(details.FieldViews[1].EnumId);
        Assert.Equal("3", details.FieldViews[1].Values[0]);
        var link = Assert.Single(details.LinkViews);
        Assert.Equal("is part of", link.Name);
        Assert.Equal("inward", link.Direction);
        Assert.Equal("Эпик: нативный клиент Tasker", link.Task.Title);
        Assert.Equal(linkedId, link.Task.Id);
        Assert.Equal(261, link.Task.SeriesNumbers[0].Number);
        Assert.Equal("1609e10e37378dd2", details.Version);
        Assert.Equal(DateTimeOffset.Parse("2026-12-17T04:33:23.3118067Z"), details.CreatedAt);
        Assert.Single(handler.Requests);
        Assert.Equal("/w/TaskerNew/api/graphql", handler.Requests[0].Path);
    }

    [Fact]
    public async Task Missing_task_details_are_returned_as_null()
    {
        var handler = new StubHandler((_, _) => JsonResponse("""{"data":{"project":{"task":null}}}"""));
        await using var client = CreateClient(handler, "token");

        Assert.Null(await client.GetTaskAsync("TaskerNew", Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public async Task Update_status_patches_with_version_and_maps_returned_task()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var taskId = Guid.Parse("1750d8ab-a5e2-4dd2-8cbd-1c084ef00880");
        var statusId = Guid.Parse("19d3f76d-e068-4e23-83c9-cebd1c982ca3");
        var handler = new StubHandler((method, _) =>
        {
            Assert.Equal("PATCH", method);
            return JsonResponse(
                """
                {"id":"1750d8ab-a5e2-4dd2-8cbd-1c084ef00880","projectId":"6cb8f29b-d6d5-4987-a61d-745df39b1ded","title":"Task","description":null,"typeId":"52c69d59-658f-467b-8e64-0eb42c3dd961","statusId":"19d3f76d-e068-4e23-83c9-cebd1c982ca3","seriesNumbers":[],"links":[],"fields":[],"fieldViews":[],"linkViews":[],"linkCount":0,"createdAt":"2026-12-17T04:41:25Z","updatedAt":"2026-12-17T04:42:30Z","version":"v2"}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var details = await client.UpdateTaskStatusAsync("TaskerNew", projectId, taskId, statusId, "v1");

        Assert.Equal(statusId, details.StatusId);
        Assert.Equal("v2", details.Version);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("PATCH", request.Method);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/tasks/{taskId}", request.Path);
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal(statusId, body.RootElement.GetProperty("statusId").GetGuid());
        Assert.Equal("v1", body.RootElement.GetProperty("version").GetString());
    }

    [Fact]
    public async Task Update_status_conflict_exposes_api_code_and_http_status()
    {
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent(
                """{"error":"The task was changed","code":"entity.modified","params":{},"usages":[]}""",
                Encoding.UTF8,
                "application/json"),
        });
        await using var client = CreateClient(handler, "token");

        var exception = await Assert.ThrowsAsync<TaskerApiException>(() =>
            client.UpdateTaskStatusAsync("TaskerNew", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "v1"));

        Assert.Equal("entity.modified", exception.Code);
        Assert.Equal(409, exception.StatusCode);
    }

    [Fact]
    public async Task Update_content_patches_title_description_and_version()
    {
        var taskId = Guid.NewGuid();
        var projectId = Guid.NewGuid();
        var handler = new StubHandler((method, _) =>
        {
            Assert.Equal("PATCH", method);
            return JsonResponse(
                """
                {"id":"760d00bf-e812-4304-a3bf-5d784bea590b","projectId":"6cb8f29b-d6d5-4987-a61d-745df39b1ded","title":"New title","description":"New body","typeId":"52c69d59-658f-467b-8e64-0eb42c3dd961","statusId":"19d3f76d-e068-4e23-83c9-cebd1c982ca3","seriesNumbers":[],"links":[],"fields":[],"fieldViews":[],"linkViews":[],"linkCount":0,"createdAt":"2026-12-17T04:41:25Z","updatedAt":"2026-12-17T04:42:30Z","version":"v2"}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var details = await client.UpdateTaskContentAsync("TaskerNew", projectId, taskId, "New title", "New body", "v1");

        Assert.Equal("New title", details.Title);
        Assert.Equal("New body", details.Description);
        Assert.Equal("v2", details.Version);
        var request = Assert.Single(handler.Requests);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/tasks/{taskId}", request.Path);
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("New title", body.RootElement.GetProperty("title").GetString());
        Assert.Equal("New body", body.RootElement.GetProperty("description").GetString());
        Assert.Equal("v1", body.RootElement.GetProperty("version").GetString());
        Assert.False(body.RootElement.TryGetProperty("statusId", out _));
    }

    [Fact]
    public async Task Resolve_reference_queries_project_tasks_and_maps_first_task()
    {
        var projectId = Guid.NewGuid();
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            Assert.Contains("ResolveTaskReference", document.RootElement.GetProperty("query").GetString());
            var variables = document.RootElement.GetProperty("variables");
            Assert.Equal(projectId, variables.GetProperty("projectId").GetGuid());
            Assert.Equal("TSK-267", variables.GetProperty("ref").GetString());
            return JsonResponse(
                """
                {"data":{"project":{"resolveTasks":[
                  {"id":"760d00bf-e812-4304-a3bf-5d784bea590b","title":"Resolved task","statusId":"4ce1556d-867c-4e2a-a7a6-8de92081babc","typeId":"52c69d59-658f-467b-8e64-0eb42c3dd961","seriesNumbers":[{"seriesId":"d7ef1523-7d8d-46f8-b3c1-996e24fbd2c1","number":267}],"updatedAt":"2026-12-17T04:54:39Z"}
                ]}}}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var resolved = await client.ResolveTaskReferenceAsync("TaskerNew", projectId, "TSK-267");

        Assert.NotNull(resolved);
        Assert.Equal(Guid.Parse("760d00bf-e812-4304-a3bf-5d784bea590b"), resolved!.Id);
        Assert.Equal("Resolved task", resolved.Title);
        Assert.Equal(267, resolved.SeriesNumbers[0].Number);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Comments_query_maps_tree_author_kind_and_edit_metadata()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var taskId = Guid.Parse("92fe297b-38fa-4237-8f7a-511511fa8677");
        var rootId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var replyId = Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa");
        var authorId = Guid.Parse("bbbbbbbb-cccc-dddd-eeee-ffffffffffff");
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString();
            Assert.Contains("query TaskComments", query);
            Assert.Contains("taskComments(id: $taskId)", query);
            var variables = document.RootElement.GetProperty("variables");
            Assert.Equal(projectId, variables.GetProperty("projectId").GetGuid());
            Assert.Equal(taskId, variables.GetProperty("taskId").GetGuid());
            return JsonResponse(
                """
                {"data":{"project":{"taskComments":[
                  {"id":"11111111-2222-3333-4444-555555555555","taskId":"92fe297b-38fa-4237-8f7a-511511fa8677","parentId":null,"depth":0,"author":{"id":"bbbbbbbb-cccc-dddd-eeee-ffffffffffff","name":"Alice","kind":"human"},"body":"Root **comment**","createdAt":"2026-12-17T10:00:00Z","editedAt":"2026-12-17T10:05:00Z","deleted":false,"mine":true,"version":"c1"},
                  {"id":"66666666-7777-8888-9999-aaaaaaaaaaaa","taskId":"92fe297b-38fa-4237-8f7a-511511fa8677","parentId":"11111111-2222-3333-4444-555555555555","depth":1,"author":{"id":"bbbbbbbb-cccc-dddd-eeee-ffffffffffff","name":"Review Bot","kind":"agent"},"body":"Agent reply","createdAt":"2026-12-17T10:10:00Z","editedAt":null,"deleted":false,"mine":false,"version":"c2"},
                  {"id":"aaaaaaaa-1111-2222-3333-444444444444","taskId":"92fe297b-38fa-4237-8f7a-511511fa8677","parentId":"11111111-2222-3333-4444-555555555555","depth":1,"author":null,"body":"","createdAt":"2026-12-17T10:11:00Z","editedAt":null,"deleted":true,"mine":false,"version":"c3"}
                ]}}}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var comments = await client.GetTaskCommentsAsync("TaskerNew", projectId, taskId);

        Assert.NotNull(comments);
        Assert.Equal(3, comments!.Count);
        var root = comments[0];
        Assert.Equal(rootId, root.Id);
        Assert.Equal(taskId, root.TaskId);
        Assert.Null(root.ParentId);
        Assert.Equal(0, root.Depth);
        Assert.NotNull(root.Author);
        Assert.Equal(authorId, root.Author!.Id);
        Assert.Equal("Alice", root.Author.Name);
        Assert.Equal("human", root.Author.Kind);
        Assert.Equal("Root **comment**", root.Body);
        Assert.Equal(DateTimeOffset.Parse("2026-12-17T10:00:00Z"), root.CreatedAt);
        Assert.Equal(DateTimeOffset.Parse("2026-12-17T10:05:00Z"), root.EditedAt);
        Assert.False(root.Deleted);
        Assert.True(root.Mine);
        Assert.Equal("c1", root.Version);
        var reply = comments[1];
        Assert.Equal(replyId, reply.Id);
        Assert.Equal(rootId, reply.ParentId);
        Assert.Equal(1, reply.Depth);
        Assert.Equal("agent", reply.Author!.Kind);
        Assert.Equal("Review Bot", reply.Author.Name);
        Assert.Null(reply.EditedAt);
        Assert.False(reply.Mine);
        var deleted = comments[2];
        Assert.True(deleted.Deleted);
        Assert.Null(deleted.Author);
        Assert.Equal(string.Empty, deleted.Body);
        Assert.Single(handler.Requests);
        Assert.Equal("/w/TaskerNew/api/graphql", handler.Requests[0].Path);
    }

    [Fact]
    public async Task Missing_task_comments_are_returned_as_null()
    {
        var handler = new StubHandler((_, _) => JsonResponse("""{"data":{"project":{"taskComments":null}}}"""));
        await using var client = CreateClient(handler, "token");

        Assert.Null(await client.GetTaskCommentsAsync("TaskerNew", Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public async Task Add_comment_posts_root_and_reply_with_parent_id()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var parentId = Guid.NewGuid();
        var handler = new StubHandler((method, _) =>
        {
            Assert.Equal("POST", method);
            return JsonResponse(
                """
                {"id":"11111111-2222-3333-4444-555555555555","taskId":"92fe297b-38fa-4237-8f7a-511511fa8677","parentId":null,"depth":0,"author":{"id":"bbbbbbbb-cccc-dddd-eeee-ffffffffffff","name":"Alice","kind":"human"},"body":"Hello","createdAt":"2026-12-17T10:00:00Z","editedAt":null,"deleted":false,"mine":true,"version":"c1"}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var root = await client.AddTaskCommentAsync("TaskerNew", projectId, taskId, "Hello");
        await client.AddTaskCommentAsync("TaskerNew", projectId, taskId, "Reply", parentId);

        Assert.Equal(Guid.Parse("11111111-2222-3333-4444-555555555555"), root.Id);
        Assert.Equal("Hello", root.Body);
        Assert.Equal("Alice", root.Author!.Name);
        Assert.Equal("human", root.Author.Kind);
        Assert.Equal("c1", root.Version);
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, request =>
            Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/tasks/{taskId}/comments", request.Path));
        using var rootBody = JsonDocument.Parse(handler.Requests[0].Body!);
        Assert.Equal("Hello", rootBody.RootElement.GetProperty("body").GetString());
        Assert.True(
            !rootBody.RootElement.TryGetProperty("parentId", out var rootParent) ||
            rootParent.ValueKind == JsonValueKind.Null);
        using var replyBody = JsonDocument.Parse(handler.Requests[1].Body!);
        Assert.Equal("Reply", replyBody.RootElement.GetProperty("body").GetString());
        Assert.Equal(parentId, replyBody.RootElement.GetProperty("parentId").GetGuid());
    }

    [Fact]
    public async Task Update_comment_patches_body_and_version_and_maps_edited_view()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var commentId = Guid.NewGuid();
        var handler = new StubHandler((method, _) =>
        {
            Assert.Equal("PATCH", method);
            return JsonResponse(
                """
                {"id":"11111111-2222-3333-4444-555555555555","taskId":"92fe297b-38fa-4237-8f7a-511511fa8677","parentId":null,"depth":0,"author":{"id":"bbbbbbbb-cccc-dddd-eeee-ffffffffffff","name":"Alice","kind":"human"},"body":"Edited body","createdAt":"2026-12-17T10:00:00Z","editedAt":"2026-12-17T10:05:00Z","deleted":false,"mine":true,"version":"c2"}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var comment = await client.UpdateTaskCommentAsync(
            "TaskerNew", projectId, taskId, commentId, "Edited body", "c1");

        Assert.Equal("Edited body", comment.Body);
        Assert.Equal("c2", comment.Version);
        Assert.Equal(DateTimeOffset.Parse("2026-12-17T10:05:00Z"), comment.EditedAt);
        var request = Assert.Single(handler.Requests);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/tasks/{taskId}/comments/{commentId}", request.Path);
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("Edited body", body.RootElement.GetProperty("body").GetString());
        Assert.Equal("c1", body.RootElement.GetProperty("version").GetString());
    }

    [Fact]
    public async Task Delete_comment_sends_version_query_and_accepts_no_content()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var commentId = Guid.NewGuid();
        var version = "c1+/=";
        var handler = new StubHandler((method, _) =>
        {
            Assert.Equal("DELETE", method);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });
        await using var client = CreateClient(handler, "token");

        await client.DeleteTaskCommentAsync("TaskerNew", projectId, taskId, commentId, version);

        var request = Assert.Single(handler.Requests);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/tasks/{taskId}/comments/{commentId}", request.Path);
        Assert.Equal($"?version={Uri.EscapeDataString(version)}", request.Query);
        Assert.Null(request.Body);
    }

    [Fact]
    public async Task Comment_conflict_exposes_api_code_http_status_and_server_message()
    {
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent(
                """{"error":"Comment was changed","code":"entity.modified","params":{},"usages":[]}""",
                Encoding.UTF8,
                "application/json"),
        });
        await using var client = CreateClient(handler, "token");

        var exception = await Assert.ThrowsAsync<TaskerApiException>(() =>
            client.UpdateTaskCommentAsync(
                "TaskerNew", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Edited", "c1"));

        Assert.Equal("entity.modified", exception.Code);
        Assert.Equal(409, exception.StatusCode);
        Assert.Equal("Comment was changed", exception.Message);
    }

    [Fact]
    public async Task Board_query_reads_columns_and_paginates_column_tasks()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var boardId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var setId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var todoId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var doneId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var todoStatusId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var doneStatusId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var firstId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var secondId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var thirdId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var fourthId = Guid.Parse("66666666-6666-6666-6666-666666666666");
        var typeId = Guid.Parse("77777777-7777-7777-7777-777777777777");
        var seriesId = Guid.Parse("88888888-8888-8888-8888-888888888888");
        var updatedAt = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);

        static object TaskPayload(
            Guid id,
            string title,
            Guid statusId,
            Guid typeId,
            Guid seriesId,
            int number,
            DateTimeOffset updatedAt,
            string version = "v1",
            DateTimeOffset? createdAt = null)
        {
            return new
            {
                id,
                title,
                statusId,
                typeId,
                seriesNumbers = new[] { new { seriesId, number } },
                createdAt = createdAt ?? updatedAt,
                updatedAt,
                version,
            };
        }

        static string ColumnPage(int totalCount, int offset, params object[] data)
        {
            return JsonSerializer.Serialize(new
            {
                data = new
                {
                    project = new
                    {
                        columnTasks = new { totalCount, offset, limit = 100, data },
                    },
                },
            });
        }

        var handler = new StubHandler((_, body) =>
        {
            var variables = Variables(body);
            if (!variables.TryGetProperty("columnId", out var columnIdElement))
            {
                return JsonResponse(JsonSerializer.Serialize(new
                {
                    data = new
                    {
                        project = new
                        {
                            board = new
                            {
                                id = boardId,
                                projectId,
                                name = "Main",
                                statusSetIds = new[] { setId },
                                columns = new[]
                                {
                                    new
                                    {
                                        id = todoId,
                                        name = "Todo",
                                        statusIds = new[] { todoStatusId },
                                        query = (string?)null,
                                        dropStatuses = new[] { new { statusSetId = setId, statusId = todoStatusId } },
                                    },
                                    new
                                    {
                                        id = doneId,
                                        name = "Done",
                                        statusIds = new[] { doneStatusId },
                                        query = (string?)"label:done",
                                        dropStatuses = new[] { new { statusSetId = setId, statusId = doneStatusId } },
                                    },
                                },
                            },
                        },
                    },
                }));
            }

            var columnId = columnIdElement.GetGuid();
            var offset = variables.GetProperty("offset").GetInt32();
            if (columnId == todoId)
            {
                return offset == 0
                    ? JsonResponse(ColumnPage(
                        3,
                        0,
                        TaskPayload(firstId, "First", todoStatusId, typeId, seriesId, 7, updatedAt),
                        TaskPayload(secondId, "Second", todoStatusId, typeId, seriesId, 8, updatedAt)))
                    : JsonResponse(ColumnPage(
                        3,
                        offset,
                        TaskPayload(thirdId, "Third", todoStatusId, typeId, seriesId, 9, updatedAt)));
            }

            return JsonResponse(ColumnPage(
                1,
                0,
                TaskPayload(fourthId, "Fourth", doneStatusId, typeId, seriesId, 10, updatedAt)));
        });
        await using var client = CreateClient(handler, "token");

        var board = await client.GetBoardAsync("TaskerNew", projectId, boardId);

        Assert.NotNull(board);
        Assert.Equal(boardId, board!.Id);
        Assert.Equal(projectId, board.ProjectId);
        Assert.Equal("Main", board.Name);
        Assert.Equal([setId], board.StatusSetIds);
        Assert.Equal(2, board.Columns.Count);

        var todo = board.Columns[0];
        Assert.Equal(todoId, todo.Id);
        Assert.Equal("Todo", todo.Name);
        Assert.Equal([todoStatusId], todo.StatusIds);
        Assert.Null(todo.Query);
        Assert.Equal(["First", "Second", "Third"], todo.Tasks.Select(task => task.Title));
        Assert.Equal([firstId, secondId, thirdId], todo.Tasks.Select(task => task.Id));
        Assert.Equal(typeId, todo.Tasks[0].TypeId);
        Assert.Equal(todoStatusId, todo.Tasks[0].StatusId);
        Assert.Equal([new TaskerSeriesNumber(seriesId, 7)], todo.Tasks[0].SeriesNumbers);
        Assert.Equal(updatedAt, todo.Tasks[0].UpdatedAt);
        Assert.Equal(updatedAt, todo.Tasks[0].CreatedAt);
        Assert.Equal("v1", todo.Tasks[0].Version);
        Assert.Equal([new TaskerBoardDropStatus(setId, todoStatusId)], todo.DropStatuses);

        var done = board.Columns[1];
        Assert.Equal(doneId, done.Id);
        Assert.Equal("Done", done.Name);
        Assert.Equal("label:done", done.Query);
        Assert.Equal("Fourth", Assert.Single(done.Tasks).Title);
        Assert.Equal(doneStatusId, done.Tasks[0].StatusId);
        Assert.Equal([new TaskerBoardDropStatus(setId, doneStatusId)], done.DropStatuses);

        Assert.Equal(4, handler.Requests.Count);
        Assert.All(handler.Requests, request =>
        {
            Assert.Equal("POST", request.Method);
            Assert.Equal("/w/TaskerNew/api/graphql", request.Path);
        });
        Assert.Contains("board(id: $boardId)", handler.Requests[0].Body);
        Assert.Contains("columns { id name statusIds query dropStatuses { statusSetId statusId } }", handler.Requests[0].Body);
        Assert.Contains("dropStatuses", handler.Requests[0].Body);
        var boardVariables = Variables(handler.Requests[0].Body);
        Assert.Equal(projectId, boardVariables.GetProperty("projectId").GetGuid());
        Assert.Equal(boardId, boardVariables.GetProperty("boardId").GetGuid());

        var todoPages = handler.Requests.Skip(1)
            .Where(request => Variables(request.Body).GetProperty("columnId").GetGuid() == todoId)
            .ToArray();
        Assert.Equal(2, todoPages.Length);
        Assert.Equal([0, 2], todoPages.Select(request => Variables(request.Body).GetProperty("offset").GetInt32()));
        Assert.All(todoPages, request =>
        {
            var variables = Variables(request.Body);
            Assert.Equal(100, variables.GetProperty("limit").GetInt32());
            Assert.Equal(projectId, variables.GetProperty("projectId").GetGuid());
            Assert.Equal(boardId, variables.GetProperty("boardId").GetGuid());
            Assert.Contains("columnTasks(boardId:", request.Body);
            Assert.Contains("totalCount", request.Body);
            Assert.Contains("version", request.Body);
            Assert.Contains("createdAt", request.Body);
        });
    }

    [Fact]
    public async Task Missing_board_returns_null()
    {
        var handler = new StubHandler((_, _) => JsonResponse(
            """{"data":{"project":{"board":null}}}"""));
        await using var client = CreateClient(handler, "token");

        var board = await client.GetBoardAsync("TaskerNew", Guid.NewGuid(), Guid.NewGuid());

        Assert.Null(board);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Board_page_reads_metadata_and_only_the_first_column_pages()
    {
        var projectId = Guid.NewGuid();
        var boardId = Guid.NewGuid();
        var setId = Guid.NewGuid();
        var todoId = Guid.NewGuid();
        var doneId = Guid.NewGuid();
        var todoStatusId = Guid.NewGuid();
        var doneStatusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var updatedAt = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);

        object TaskPayload(Guid id, string title, Guid statusId) => new
        {
            id,
            title,
            statusId,
            typeId,
            seriesNumbers = new[] { new { seriesId, number = 7 } },
            createdAt = updatedAt,
            updatedAt,
            version = "v1",
        };

        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString()!;
            var variables = document.RootElement.GetProperty("variables");
            if (query.Contains("query Board(", StringComparison.Ordinal))
            {
                return JsonResponse(JsonSerializer.Serialize(new
                {
                    data = new
                    {
                        project = new
                        {
                            board = new
                            {
                                id = boardId,
                                projectId,
                                name = "Main",
                                statusSetIds = new[] { setId },
                                version = "v7",
                                columns = new[]
                                {
                                    new
                                    {
                                        id = todoId,
                                        name = "Todo",
                                        statusIds = new[] { todoStatusId },
                                        query = (string?)null,
                                        dropStatuses = new object[] { new { statusSetId = setId, statusId = todoStatusId } },
                                    },
                                    new
                                    {
                                        id = doneId,
                                        name = "Done",
                                        statusIds = new[] { doneStatusId },
                                        query = (string?)"label:done",
                                        dropStatuses = Array.Empty<object>(),
                                    },
                                },
                            },
                        },
                    },
                }));
            }

            if (query.Contains("query ProjectTaskCount", StringComparison.Ordinal))
            {
                Assert.Equal(new[] { typeId }, variables.GetProperty("typeIds").EnumerateArray().Select(item => item.GetGuid()));
                return JsonResponse("""{"data":{"project":{"tasks":{"totalCount":135}}}}""");
            }

            if (query.Contains("query ProjectTasksByTypes", StringComparison.Ordinal))
            {
                Assert.Equal(new[] { typeId }, variables.GetProperty("typeIds").EnumerateArray().Select(item => item.GetGuid()));
                return JsonResponse(JsonSerializer.Serialize(new
                {
                    data = new
                    {
                        project = new
                        {
                            tasks = new
                            {
                                totalCount = 135,
                                offset = 0,
                                limit = 100,
                                data = new[] { TaskPayload(secondId, "Outside", doneStatusId) },
                            },
                        },
                    },
                }));
            }

            Assert.Contains("query BoardColumnTasks", query, StringComparison.Ordinal);
            var columnId = variables.GetProperty("columnId").GetGuid();
            if (columnId == todoId)
            {
                return JsonResponse(JsonSerializer.Serialize(new
                {
                    data = new
                    {
                        project = new
                        {
                            columnTasks = new
                            {
                                totalCount = 120,
                                offset = variables.GetProperty("offset").GetInt32(),
                                limit = variables.GetProperty("limit").GetInt32(),
                                data = new[] { TaskPayload(firstId, "First", todoStatusId) },
                            },
                        },
                    },
                }));
            }

            return JsonResponse("""
                {"data":{"project":{"columnTasks":{"totalCount":0,"offset":0,"limit":50,"data":[]}}}}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var board = await client.GetBoardPageAsync("TaskerNew", projectId, boardId, 50, null);

        Assert.NotNull(board);
        Assert.Equal("v7", board!.Version);
        Assert.Equal(2, board.Columns.Count);
        var todo = board.Columns[0];
        Assert.Equal(120, todo.TotalCount);
        var first = Assert.Single(todo.Tasks);
        Assert.Equal(firstId, first.Id);
        Assert.Equal("v1", first.Version);
        Assert.Equal(updatedAt, first.CreatedAt);
        var done = board.Columns[1];
        Assert.Equal(0, done.TotalCount);
        Assert.Empty(done.Tasks);
        Assert.Equal(3, handler.Requests.Count);
        var columnRequests = handler.Requests
            .Where(request => request.Body!.Contains("query BoardColumnTasks", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(2, columnRequests.Length);
        foreach (var request in columnRequests)
        {
            using var document = JsonDocument.Parse(request.Body!);
            var variables = document.RootElement.GetProperty("variables");
            Assert.Equal(50, variables.GetProperty("limit").GetInt32());
            Assert.Equal(0, variables.GetProperty("offset").GetInt32());
            Assert.Equal(JsonValueKind.Null, variables.GetProperty("query").ValueKind);
        }

        // Metadata only: one board request, no columnTasks request at all.
        var info = await client.GetBoardInfoAsync("TaskerNew", projectId, boardId);
        Assert.NotNull(info);
        Assert.Equal("v7", info!.Version);
        Assert.Equal(2, info.Columns.Count);
        Assert.All(info.Columns, column => Assert.Empty(column.Tasks));
        Assert.Equal(4, handler.Requests.Count);

        var page = await client.GetBoardColumnTasksAsync("TaskerNew", projectId, boardId, todoId, "label:bug", 50, 200);
        Assert.Equal(120, page.TotalCount);
        Assert.Equal(50, page.Offset);
        Assert.Equal(200, page.Limit);
        Assert.Equal(firstId, Assert.Single(page.Tasks).Id);
        using (var document = JsonDocument.Parse(handler.Requests[^1].Body!))
        {
            var variables = document.RootElement.GetProperty("variables");
            Assert.Equal("label:bug", variables.GetProperty("query").GetString());
            Assert.Equal(50, variables.GetProperty("offset").GetInt32());
            Assert.Equal(200, variables.GetProperty("limit").GetInt32());
            Assert.Equal(todoId, variables.GetProperty("columnId").GetGuid());
        }

        Assert.Equal(135, await client.GetProjectTaskCountAsync("TaskerNew", projectId, [typeId]));
        var outside = await client.GetProjectTasksByTypesAsync("TaskerNew", projectId, [typeId], 0, 100);
        Assert.Equal(135, outside.TotalCount);
        var outsideTask = Assert.Single(outside.Tasks);
        Assert.Equal(secondId, outsideTask.Id);
        Assert.Equal("v1", outsideTask.Version);
    }

    [Fact]
    public async Task Board_mutations_post_columns_with_drop_rules_query_and_version()
    {
        var projectId = Guid.NewGuid();
        var boardId = Guid.NewGuid();
        var existingColumnId = Guid.NewGuid();
        var setId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        var call = 0;
        var handler = new StubHandler((method, _) =>
        {
            call++;
            return call switch
            {
                1 => JsonResponse(JsonSerializer.Serialize(new
                {
                    id = boardId,
                    projectId,
                    name = "Board",
                    statusSetIds = new[] { setId },
                    columns = Array.Empty<object>(),
                    version = "v1",
                })),
                2 => JsonResponse(JsonSerializer.Serialize(new
                {
                    id = boardId,
                    projectId,
                    name = "Renamed",
                    statusSetIds = new[] { setId },
                    columns = Array.Empty<object>(),
                    version = "v2",
                })),
                3 => new HttpResponseMessage(HttpStatusCode.NoContent),
                _ => throw new InvalidOperationException("Unexpected request " + call + " " + method),
            };
        });
        await using var client = CreateClient(handler, "token");
        var draft = new TaskerBoardDraft(
            "Board",
            [setId],
            [
                new TaskerBoardColumnDraft(
                    existingColumnId,
                    "Todo",
                    [statusId],
                    new Dictionary<Guid, Guid> { [setId] = statusId },
                    "label:bug"),
                new TaskerBoardColumnDraft(null, "Done", [statusId], new Dictionary<Guid, Guid>(), null),
            ]);

        var created = await client.CreateBoardAsync("TaskerNew", projectId, draft);
        Assert.Equal(boardId, created.Id);
        Assert.Equal("Board", created.Name);
        var updated = await client.UpdateBoardAsync("TaskerNew", projectId, boardId, draft with { Name = "Renamed" }, "v1");
        Assert.Equal("Renamed", updated.Name);
        await client.DeleteBoardAsync("TaskerNew", projectId, boardId, "v2");

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("POST", handler.Requests[0].Method);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/boards", handler.Requests[0].Path);
        Assert.Contains("\"name\":\"Board\"", handler.Requests[0].Body);
        Assert.Contains($"\"statusSetIds\":[\"{setId}\"]", handler.Requests[0].Body);
        Assert.Contains($"\"id\":\"{existingColumnId}\"", handler.Requests[0].Body);
        Assert.Contains($"\"dropStatuses\":{{\"{setId}\":\"{statusId}\"}}", handler.Requests[0].Body);
        Assert.Contains("\"query\":\"label:bug\"", handler.Requests[0].Body);
        // The new column has no id; the empty drop map is still sent explicitly.
        Assert.Contains("\"name\":\"Done\"", handler.Requests[0].Body);
        Assert.Contains("\"dropStatuses\":{}", handler.Requests[0].Body);
        Assert.DoesNotContain("null,\"name\":\"Done\"", handler.Requests[0].Body);

        Assert.Equal("PATCH", handler.Requests[1].Method);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/boards/{boardId}", handler.Requests[1].Path);
        Assert.Contains("\"name\":\"Renamed\"", handler.Requests[1].Body);
        Assert.Contains("\"version\":\"v1\"", handler.Requests[1].Body);

        Assert.Equal("DELETE", handler.Requests[2].Method);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/boards/{boardId}", handler.Requests[2].Path);
        Assert.Equal("?version=v2", handler.Requests[2].Query);
    }

    [Fact]
    public async Task Move_task_to_board_column_posts_task_version_and_returns_result()
    {
        var projectId = Guid.NewGuid();
        var boardId = Guid.NewGuid();
        var columnId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var handler = new StubHandler((method, body) =>
        {
            Assert.Equal("POST", method);
            using var document = JsonDocument.Parse(body!);
            Assert.Equal(taskId, document.RootElement.GetProperty("taskId").GetGuid());
            Assert.Equal("v7", document.RootElement.GetProperty("version").GetString());
            return JsonResponse(JsonSerializer.Serialize(new
            {
                id = taskId,
                projectId,
                title = "Moved task",
                typeId,
                statusId,
                version = "v8",
            }));
        });
        await using var client = CreateClient(handler, "token");

        var moved = await client.MoveTaskToBoardColumnAsync(
            "TaskerNew",
            projectId,
            boardId,
            columnId,
            taskId,
            "v7");

        Assert.Equal(taskId, moved.TaskId);
        Assert.Equal(statusId, moved.StatusId);
        Assert.Equal(typeId, moved.TypeId);
        Assert.Equal("v8", moved.Version);
        Assert.Single(handler.Requests);
        Assert.Equal(
            $"/w/TaskerNew/api/projects/{projectId}/boards/{boardId}/columns/{columnId}/move",
            handler.Requests[0].Path);
    }

    [Fact]
    public async Task Move_task_conflict_exposes_api_code_and_http_status()
    {
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent(
                """{"error":"The task was changed","code":"entity.modified","params":{},"usages":[]}""",
                Encoding.UTF8,
                "application/json"),
        });
        await using var client = CreateClient(handler, "token");

        var exception = await Assert.ThrowsAsync<TaskerApiException>(() =>
            client.MoveTaskToBoardColumnAsync(
                "TaskerNew",
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                Guid.NewGuid(),
                "v1"));

        Assert.Equal("entity.modified", exception.Code);
        Assert.Equal(409, exception.StatusCode);
    }

    [Fact]
    public async Task Vocabulary_query_maps_task_types_fields_and_enums()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var typeId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var statusSetId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var enumId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var fieldId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var highId = Guid.Parse("66666666-6666-6666-6666-666666666666");
        var lowId = Guid.Parse("77777777-7777-7777-7777-777777777777");
        var blocksLinkId = Guid.Parse("88888888-8888-8888-8888-888888888888");
        var parentLinkId = Guid.Parse("99999999-9999-9999-9999-999999999999");
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString();
            Assert.Contains("query TaskVocabulary", query);
            Assert.Contains("taskTypes(offset: $typesOffset, limit: $limit, descriptionLength: 0)", query);
            Assert.Contains("fields { fieldId required }", query);
            Assert.Contains("linkTypes(offset: $linkTypesOffset, limit: $limit)", query);
            Assert.Contains("taskOwnFields { name type required multiple enumId }", query);
            var variables = document.RootElement.GetProperty("variables");
            Assert.Equal(projectId, variables.GetProperty("projectId").GetGuid());
            Assert.Equal(0, variables.GetProperty("typesOffset").GetInt32());
            Assert.Equal(0, variables.GetProperty("fieldsOffset").GetInt32());
            Assert.Equal(0, variables.GetProperty("enumsOffset").GetInt32());
            Assert.Equal(0, variables.GetProperty("linkTypesOffset").GetInt32());
            Assert.Equal(200, variables.GetProperty("limit").GetInt32());
            return JsonResponse(
                """
                {"data":{"project":{
                  "taskTypes":{"totalCount":1,"data":[{"id":"22222222-2222-2222-2222-222222222222","name":"Bug","statusSetId":"33333333-3333-3333-3333-333333333333","fields":[{"fieldId":"55555555-5555-5555-5555-555555555555","required":true}]}]},
                  "fields":{"totalCount":1,"data":[{"id":"55555555-5555-5555-5555-555555555555","name":"Priority","type":"enum","multiple":false,"enumId":"44444444-4444-4444-4444-444444444444"}]},
                  "enums":{"totalCount":1,"data":[{"id":"44444444-4444-4444-4444-444444444444","name":"Priority","values":[{"id":"66666666-6666-6666-6666-666666666666","name":"High"},{"id":"77777777-7777-7777-7777-777777777777","name":"Low"}]}]},
                  "taskOwnFields":[
                    {"name":"Stage","type":"string","required":false,"multiple":false,"enumId":null},
                    {"name":"Ship","type":"date","required":true,"multiple":false,"enumId":"44444444-4444-4444-4444-444444444444"}
                  ],
                  "linkTypes":{"totalCount":2,"data":[
                    {"id":"88888888-8888-8888-8888-888888888888","name":"Blocks","outwardName":"blocks","inwardName":"is blocked by","allowCycles":true,"hierarchical":false,"isSymmetric":false},
                    {"id":"99999999-9999-9999-9999-999999999999","name":"Parent/Child","outwardName":"includes","inwardName":"is part of","allowCycles":false,"hierarchical":true,"isSymmetric":false}
                  ]}
                }}}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var vocabulary = await client.GetTaskVocabularyAsync("TaskerNew", projectId);

        Assert.NotNull(vocabulary);
        var type = Assert.Single(vocabulary!.TaskTypes);
        Assert.Equal(typeId, type.Id);
        Assert.Equal("Bug", type.Name);
        Assert.Equal(statusSetId, type.StatusSetId);
        Assert.Equal([fieldId], type.FieldIds);
        Assert.True(type.IsFieldRequired(fieldId));
        Assert.Equal([new TaskerTaskTypeField(fieldId, true)], type.Fields);
        var field = Assert.Single(vocabulary.Fields);
        Assert.Equal(fieldId, field.Id);
        Assert.Equal("Priority", field.Name);
        Assert.Equal("enum", field.Type);
        Assert.False(field.Multiple);
        Assert.Equal(enumId, field.EnumId);
        var enumeration = Assert.Single(vocabulary.Enums);
        Assert.Equal(enumId, enumeration.Id);
        Assert.Equal("Priority", enumeration.Name);
        Assert.Equal([highId, lowId], enumeration.Values.Select(value => value.Id));
        Assert.Equal(["High", "Low"], enumeration.Values.Select(value => value.Name));
        Assert.Equal(
            [
                new TaskerOwnField("Stage", "string", false, false, null),
                new TaskerOwnField("Ship", "date", true, false, enumId),
            ],
            vocabulary.AllOwnFields);
        Assert.NotNull(vocabulary.LinkTypes);
        Assert.Equal(2, vocabulary.LinkTypes!.Count);
        var blocks = vocabulary.LinkTypes[0];
        Assert.Equal(blocksLinkId, blocks.Id);
        Assert.Equal("Blocks", blocks.Name);
        Assert.Equal("blocks", blocks.OutwardName);
        Assert.Equal("is blocked by", blocks.InwardName);
        Assert.True(blocks.AllowCycles);
        Assert.False(blocks.Hierarchical);
        Assert.False(blocks.IsSymmetric);
        var hierarchy = vocabulary.LinkTypes[1];
        Assert.Equal(parentLinkId, hierarchy.Id);
        Assert.Equal("includes", hierarchy.OutwardName);
        Assert.Equal("is part of", hierarchy.InwardName);
        Assert.False(hierarchy.AllowCycles);
        Assert.True(hierarchy.Hierarchical);
        Assert.False(hierarchy.IsSymmetric);
        Assert.Single(handler.Requests);
        Assert.Equal("/w/TaskerNew/api/graphql", handler.Requests[0].Path);
    }

    [Fact]
    public async Task Vocabulary_link_types_paginate_until_total_count()
    {
        var projectId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString();
            Assert.Contains("linkTypes(offset: $linkTypesOffset, limit: $limit)", query);
            var variables = document.RootElement.GetProperty("variables");
            Assert.Equal(projectId, variables.GetProperty("projectId").GetGuid());
            var offset = variables.GetProperty("linkTypesOffset").GetInt32();
            var item = offset == 0
                ? new { id = firstId, name = "Blocks", outwardName = "blocks", inwardName = "is blocked by", allowCycles = true, hierarchical = false, isSymmetric = false }
                : new { id = secondId, name = "Parent/Child", outwardName = "includes", inwardName = "is part of", allowCycles = false, hierarchical = true, isSymmetric = false };
            return JsonResponse(JsonSerializer.Serialize(new
            {
                data = new
                {
                    project = new
                    {
                        taskTypes = new { totalCount = 0, data = Array.Empty<object>() },
                        fields = new { totalCount = 0, data = Array.Empty<object>() },
                        enums = new { totalCount = 0, data = Array.Empty<object>() },
                        linkTypes = new { totalCount = 2, data = new[] { item } },
                    },
                },
            }));
        });
        await using var client = CreateClient(handler, "token");

        var vocabulary = await client.GetTaskVocabularyAsync("TaskerNew", projectId);

        Assert.NotNull(vocabulary);
        Assert.Equal(["Blocks", "Parent/Child"], vocabulary!.LinkTypes!.Select(type => type.Name));
        Assert.Equal([firstId, secondId], vocabulary.LinkTypes!.Select(type => type.Id));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(
            [0, 1],
            handler.Requests.Select(request =>
                Variables(request.Body).GetProperty("linkTypesOffset").GetInt32()));
    }

    [Fact]
    public async Task Update_task_field_changes_patches_values_add_remove_and_new_own_fields()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var taskId = Guid.Parse("1750d8ab-a5e2-4dd2-8cbd-1c084ef00880");
        var valueFieldId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var addId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var removeId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var ownId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var enumId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var enumValueId = Guid.Parse("66666666-6666-6666-6666-666666666666");
        var handler = new StubHandler((method, _) =>
        {
            Assert.Equal("PATCH", method);
            return JsonResponse(
                $$"""
                {"id":"{{taskId}}","projectId":"{{projectId}}","title":"Task","description":null,"typeId":"52c69d59-658f-467b-8e64-0eb42c3dd961","statusId":"19d3f76d-e068-4e23-83c9-cebd1c982ca3","seriesNumbers":[],"links":[],"fields":[],"fieldViews":[{"fieldId":"{{valueFieldId}}","name":"Note","type":"string","multiple":false,"enumId":null,"required":false,"source":"extra","values":["new"],"texts":["new"]},{"fieldId":"{{ownId}}","name":"Risk","type":"enum","multiple":true,"enumId":"{{enumId}}","required":true,"source":"own","values":["{{enumValueId}}"],"texts":["High"]}],"linkViews":[],"linkCount":0,"createdAt":"2026-12-17T04:41:25Z","updatedAt":"2026-12-17T04:42:30Z","version":"v2"}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var details = await client.UpdateTaskFieldChangesAsync(
            "TaskerNew",
            projectId,
            taskId,
            new TaskerTaskFieldChanges(
                Values: [new TaskerTaskFieldChange(valueFieldId, ["new"])],
                AddFields: [addId],
                NewOwnFields: [new TaskerNewOwnField("Risk", "enum", [enumValueId.ToString("D")], true, true, enumId)],
                RemoveFields: [removeId]),
            "v1");

        Assert.Equal("v2", details.Version);
        Assert.Equal(["Note", "Risk"], details.FieldViews.Select(view => view.Name));
        var ownView = details.FieldViews[1];
        Assert.Equal(ownId, ownView.FieldId);
        Assert.Equal("enum", ownView.Type);
        Assert.True(ownView.Multiple);
        Assert.True(ownView.Required);
        Assert.Equal(enumId, ownView.EnumId);
        Assert.Equal("own", ownView.Source);
        Assert.Equal([enumValueId.ToString("D")], ownView.Values);
        Assert.Equal(["High"], ownView.Texts);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("PATCH", request.Method);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/tasks/{taskId}", request.Path);
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("v1", body.RootElement.GetProperty("version").GetString());
        var fields = body.RootElement.GetProperty("fields");
        var value = Assert.Single(fields.GetProperty("values").EnumerateArray());
        Assert.Equal(valueFieldId, value.GetProperty("fieldId").GetGuid());
        Assert.Equal(["new"], value.GetProperty("values").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal([addId], fields.GetProperty("addFields").EnumerateArray().Select(item => item.GetGuid()));
        Assert.Equal([removeId], fields.GetProperty("removeFields").EnumerateArray().Select(item => item.GetGuid()));
        var own = Assert.Single(fields.GetProperty("newOwnFields").EnumerateArray());
        Assert.Equal("Risk", own.GetProperty("name").GetString());
        Assert.Equal("enum", own.GetProperty("type").GetString());
        Assert.True(own.GetProperty("required").GetBoolean());
        Assert.True(own.GetProperty("multiple").GetBoolean());
        Assert.Equal(enumId, own.GetProperty("enumId").GetGuid());
        Assert.Equal([enumValueId.ToString("D")], own.GetProperty("values").EnumerateArray().Select(item => item.GetString()));
        Assert.False(body.RootElement.TryGetProperty("title", out _));
        Assert.False(body.RootElement.TryGetProperty("statusId", out _));
    }

    [Fact]
    public async Task Update_task_field_changes_omits_unused_parts_and_surfaces_api_error()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var fieldId = Guid.NewGuid();
        var handler = new StubHandler((_, _) => JsonResponse(
            """
            {"id":"1750d8ab-a5e2-4dd2-8cbd-1c084ef00880","projectId":"6cb8f29b-d6d5-4987-a61d-745df39b1ded","title":"Task","description":null,"typeId":"52c69d59-658f-467b-8e64-0eb42c3dd961","statusId":"19d3f76d-e068-4e23-83c9-cebd1c982ca3","seriesNumbers":[],"links":[],"fields":[],"fieldViews":[],"linkViews":[],"linkCount":0,"createdAt":"2026-12-17T04:41:25Z","updatedAt":"2026-12-17T04:42:30Z","version":"v2"}
            """));
        await using var client = CreateClient(handler, "token");

        await client.UpdateTaskFieldChangesAsync(
            "TaskerNew",
            projectId,
            taskId,
            new TaskerTaskFieldChanges(AddFields: [fieldId]),
            "v1");

        var request = Assert.Single(handler.Requests);
        using var body = JsonDocument.Parse(request.Body!);
        var fields = body.RootElement.GetProperty("fields");
        Assert.Equal([fieldId], fields.GetProperty("addFields").EnumerateArray().Select(item => item.GetGuid()));
        Assert.False(fields.TryGetProperty("values", out _));
        Assert.False(fields.TryGetProperty("newOwnFields", out _));
        Assert.False(fields.TryGetProperty("removeFields", out _));

        var failingHandler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent(
                """{"error":"RemoveFields: field is a field of the task type","code":"validation.invalid","params":{},"usages":[]}""",
                Encoding.UTF8,
                "application/json"),
        });
        await using var failingClient = CreateClient(failingHandler, "token");
        var exception = await Assert.ThrowsAsync<TaskerApiException>(() =>
            failingClient.UpdateTaskFieldChangesAsync(
                "TaskerNew",
                projectId,
                taskId,
                new TaskerTaskFieldChanges(RemoveFields: [fieldId]),
                "v1"));
        Assert.Equal("RemoveFields: field is a field of the task type", exception.Message);
        Assert.Equal("validation.invalid", exception.Code);
        Assert.Equal(409, exception.StatusCode);
    }

    [Fact]
    public async Task Update_fields_patches_values_with_version_and_maps_returned_task()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var taskId = Guid.Parse("1750d8ab-a5e2-4dd2-8cbd-1c084ef00880");
        var fieldId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var handler = new StubHandler((method, _) =>
        {
            Assert.Equal("PATCH", method);
            return JsonResponse(
                """
                {"id":"1750d8ab-a5e2-4dd2-8cbd-1c084ef00880","projectId":"6cb8f29b-d6d5-4987-a61d-745df39b1ded","title":"Task","description":null,"typeId":"52c69d59-658f-467b-8e64-0eb42c3dd961","statusId":"19d3f76d-e068-4e23-83c9-cebd1c982ca3","seriesNumbers":[],"links":[],"fields":[],"fieldViews":[{"fieldId":"11111111-1111-1111-1111-111111111111","name":"Note","type":"string","multiple":false,"enumId":null,"required":false,"source":"catalog","values":["New value"],"texts":["New value"]}],"linkViews":[],"linkCount":0,"createdAt":"2026-12-17T04:41:25Z","updatedAt":"2026-12-17T04:42:30Z","version":"v2"}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var details = await client.UpdateTaskFieldsAsync(
            "TaskerNew",
            projectId,
            taskId,
            [new TaskerTaskFieldChange(fieldId, ["New value"])],
            "v1");

        Assert.Equal("v2", details.Version);
        var view = Assert.Single(details.FieldViews);
        Assert.Equal("Note", view.Name);
        Assert.Equal(["New value"], view.Values);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("PATCH", request.Method);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/tasks/{taskId}", request.Path);
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("v1", body.RootElement.GetProperty("version").GetString());
        var values = body.RootElement.GetProperty("fields").GetProperty("values");
        var value = Assert.Single(values.EnumerateArray());
        Assert.Equal(fieldId, value.GetProperty("fieldId").GetGuid());
        Assert.Equal(["New value"], value.GetProperty("values").EnumerateArray().Select(item => item.GetString()));
        Assert.False(body.RootElement.TryGetProperty("title", out _));
        Assert.False(body.RootElement.TryGetProperty("statusId", out _));
    }

    [Fact]
    public async Task Update_type_patches_type_optional_status_and_version()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var taskId = Guid.Parse("1750d8ab-a5e2-4dd2-8cbd-1c084ef00880");
        var newTypeId = Guid.Parse("aaaaaaaa-1111-2222-3333-bbbbbbbbbbbb");
        var newStatusId = Guid.Parse("cccccccc-1111-2222-3333-dddddddddddd");
        var handler = new StubHandler((method, _) =>
        {
            Assert.Equal("PATCH", method);
            return JsonResponse(
                """
                {"id":"1750d8ab-a5e2-4dd2-8cbd-1c084ef00880","projectId":"6cb8f29b-d6d5-4987-a61d-745df39b1ded","title":"Task","description":null,"typeId":"aaaaaaaa-1111-2222-3333-bbbbbbbbbbbb","statusId":"cccccccc-1111-2222-3333-dddddddddddd","seriesNumbers":[],"links":[],"fields":[],"fieldViews":[],"linkViews":[],"linkCount":0,"createdAt":"2026-12-17T04:41:25Z","updatedAt":"2026-12-17T04:42:30Z","version":"v2"}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var withoutStatus = await client.UpdateTaskTypeAsync("TaskerNew", projectId, taskId, newTypeId, null, "v1");
        var withStatus = await client.UpdateTaskTypeAsync(
            "TaskerNew", projectId, taskId, newTypeId, newStatusId, "v1");

        Assert.Equal(newTypeId, withoutStatus.TypeId);
        Assert.Equal(newTypeId, withStatus.TypeId);
        Assert.Equal(newStatusId, withStatus.StatusId);
        Assert.Equal("v2", withStatus.Version);
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, request =>
            Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/tasks/{taskId}", request.Path));
        using var firstBody = JsonDocument.Parse(handler.Requests[0].Body!);
        Assert.Equal(newTypeId, firstBody.RootElement.GetProperty("typeId").GetGuid());
        Assert.Equal("v1", firstBody.RootElement.GetProperty("version").GetString());
        Assert.True(
            !firstBody.RootElement.TryGetProperty("statusId", out var firstStatus) ||
            firstStatus.ValueKind == JsonValueKind.Null);
        Assert.False(firstBody.RootElement.TryGetProperty("fields", out _));
        using var secondBody = JsonDocument.Parse(handler.Requests[1].Body!);
        Assert.Equal(newTypeId, secondBody.RootElement.GetProperty("typeId").GetGuid());
        Assert.Equal(newStatusId, secondBody.RootElement.GetProperty("statusId").GetGuid());
        Assert.Equal("v1", secondBody.RootElement.GetProperty("version").GetString());
    }

    [Fact]
    public async Task Delete_task_sends_version_query_and_accepts_no_content()
    {
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var version = "v1+/=";
        var handler = new StubHandler((method, _) =>
        {
            Assert.Equal("DELETE", method);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });
        await using var client = CreateClient(handler, "token");

        await client.DeleteTaskAsync("TaskerNew", projectId, taskId, version);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("DELETE", request.Method);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/tasks/{taskId}", request.Path);
        Assert.Equal($"?version={Uri.EscapeDataString(version)}", request.Query);
        Assert.Null(request.Body);
    }

    [Fact]
    public async Task Delete_task_api_error_exposes_code_status_and_server_message()
    {
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent(
                """{"error":"Task was changed","code":"entity.modified","params":{},"usages":[]}""",
                Encoding.UTF8,
                "application/json"),
        });
        await using var client = CreateClient(handler, "token");

        var exception = await Assert.ThrowsAsync<TaskerApiException>(() =>
            client.DeleteTaskAsync("TaskerNew", Guid.NewGuid(), Guid.NewGuid(), "v1"));

        Assert.Equal("Task was changed", exception.Message);
        Assert.Equal("entity.modified", exception.Code);
        Assert.Equal(409, exception.StatusCode);
    }

    [Fact]
    public async Task Workspace_changes_subscription_posts_graphql_maps_sse_changes_and_completes()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var taskId = Guid.Parse("1750d8ab-a5e2-4dd2-8cbd-1c084ef00880");
        var sse =
            ": connected\n\n" +
            $"event: next\ndata: {{\"data\":{{\"workspaceChanges\":{{\"entity\":\"task\",\"projectId\":\"{projectId:D}\",\"id\":\"{taskId:D}\",\"author\":{{\"key\":\"local\",\"name\":\"Alice\"}}}}}}}}\n\n" +
            "event: next\ndata: {\"data\":{\"workspaceChanges\":{\"entity\":\"unknown\",\"projectId\":null,\"id\":null,\"author\":null}}}\n\n" +
            "event: complete\ndata:\n\n";
        var handler = new StubHandler((method, _) =>
        {
            Assert.Equal("POST", method);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(sse, Encoding.UTF8, "text/event-stream"),
            };
        });
        await using var client = CreateClient(handler, "token");

        var events = new List<TaskerLiveEvent>();
        await foreach (var liveEvent in client.WatchWorkspaceChangesAsync("TaskerNew"))
        {
            events.Add(liveEvent);
        }

        Assert.Equal(3, events.Count);
        Assert.Equal(TaskerLiveEventKind.Connected, events[0].Kind);
        Assert.Equal(TaskerLiveEventKind.Change, events[1].Kind);
        var change = events[1].Change!;
        Assert.Equal("task", change.Entity);
        Assert.Equal(projectId, change.ProjectId);
        Assert.Equal(taskId, change.Id);
        Assert.Equal("local", change.Author!.Key);
        Assert.Equal("Alice", change.Author.Name);
        Assert.Equal("unknown", events[2].Change!.Entity);
        Assert.Null(events[2].Change!.ProjectId);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Equal("/w/TaskerNew/api/graphql", request.Path);
        Assert.Equal("text/event-stream", request.Accept);
        using var body = JsonDocument.Parse(request.Body!);
        var query = body.RootElement.GetProperty("query").GetString();
        Assert.Contains("subscription WorkspaceChanges", query);
        Assert.Contains("workspaceChanges", query);
        Assert.Contains("entity", query);
        Assert.Contains("projectId", query);
        Assert.Contains("author", query);
    }

    [Fact]
    public async Task Workspace_changes_subscription_rejects_non_event_stream_response()
    {
        var handler = new StubHandler((_, _) => JsonResponse("""{"data":{"workspaceChanges":{}}}"""));
        await using var client = CreateClient(handler, "token");

        var exception = await Assert.ThrowsAsync<TaskerApiException>(async () =>
        {
            await foreach (var _ in client.WatchWorkspaceChangesAsync("TaskerNew"))
            {
            }
        });

        Assert.Contains("event stream", exception.Message);
    }

    [Fact]
    public async Task Workspace_changes_subscription_abandons_a_silent_stream_after_the_idle_timeout()
    {
        using var callerCts = new CancellationTokenSource();
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new HangingStream())
            {
                Headers = { ContentType = new MediaTypeHeaderValue("text/event-stream") },
            },
        });
        await using var client = CreateStreamingClient(handler, TimeSpan.FromMilliseconds(150));

        var events = new List<TaskerLiveEvent>();
        var started = Environment.TickCount64;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var liveEvent in client.WatchWorkspaceChangesAsync("TaskerNew", callerCts.Token))
            {
                events.Add(liveEvent);
            }
        });

        var elapsed = Environment.TickCount64 - started;
        var connected = Assert.Single(events);
        Assert.Equal(TaskerLiveEventKind.Connected, connected.Kind);
        // The idle timeout is not the caller's cancellation: the reconnect loop must see a failure.
        Assert.False(callerCts.IsCancellationRequested);
        Assert.InRange(elapsed, 100, 2500);
    }

    [Fact]
    public async Task Workspace_changes_subscription_resets_the_idle_timeout_on_heartbeat_pings()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var change =
            $"event: next\ndata: {{\"data\":{{\"workspaceChanges\":{{\"entity\":\"task\",\"projectId\":\"{projectId:D}\",\"id\":null,\"author\":null}}}}}}\n\n";
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new ScriptedStream(
                (60, ": ping\n\n"),
                (60, ": ping\n\n"),
                (60, change),
                (60, ": ping\n\n"),
                (60, "event: complete\ndata:\n\n")))
            {
                Headers = { ContentType = new MediaTypeHeaderValue("text/event-stream") },
            },
        });
        // Every gap is 60 ms while the timeout is 180 ms: the stream is silent longer than the
        // timeout in total, but each ping resets the timer so the change still arrives.
        await using var client = CreateStreamingClient(handler, TimeSpan.FromMilliseconds(180));

        var events = new List<TaskerLiveEvent>();
        await foreach (var liveEvent in client.WatchWorkspaceChangesAsync("TaskerNew"))
        {
            events.Add(liveEvent);
        }

        Assert.Equal(2, events.Count);
        Assert.Equal(TaskerLiveEventKind.Connected, events[0].Kind);
        Assert.Equal(TaskerLiveEventKind.Change, events[1].Kind);
        Assert.Equal(projectId, events[1].Change!.ProjectId);
    }

    [Fact]
    public async Task First_task_page_fetches_vocabulary_and_only_one_tasks_page_with_total_count()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var taskRequests = new List<(int Offset, int Limit)>();
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString() ?? string.Empty;
            var variables = document.RootElement.GetProperty("variables");
            if (query.Contains("query Statuses", StringComparison.Ordinal))
            {
                return JsonResponse(
                    """
                    {"data":{"project":{"statuses":{"totalCount":1,"offset":0,"limit":100,"data":[{"id":"11111111-aaaa-aaaa-aaaa-111111111111","name":"Todo","color":"#2684FF","icon":""}]}}}}
                    """);
            }

            if (query.Contains("query StatusSets", StringComparison.Ordinal))
            {
                return JsonResponse(
                    """
                    {"data":{"project":{"statusSets":{"totalCount":0,"offset":0,"limit":100,"data":[]}}}}
                    """);
            }

            if (query.Contains("query Series", StringComparison.Ordinal))
            {
                return JsonResponse(
                    """
                    {"data":{"project":{"seriesList":{"totalCount":0,"offset":0,"limit":100,"data":[]}}}}
                    """);
            }

            Assert.Contains("query Tasks", query);
            taskRequests.Add((variables.GetProperty("offset").GetInt32(), variables.GetProperty("limit").GetInt32()));
            return JsonResponse(
                """
                {"data":{"project":{"tasks":{"totalCount":3,"offset":0,"limit":1,"data":[
                  {"id":"55555555-eeee-eeee-eeee-555555555555","title":"First task","description":"Details","statusId":"11111111-aaaa-aaaa-aaaa-111111111111","typeId":"77777777-1111-1111-1111-777777777777","seriesNumbers":[],"fields":[{"fieldId":"99999999-9999-9999-9999-999999999999","values":["high"]}],"updatedAt":"2026-12-17T10:20:30.000000Z"}
                ]}}}}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var taskList = await client.GetTaskListFirstPageAsync("TaskerNew", projectId, 1);

        Assert.Equal([(0, 1)], taskRequests);
        Assert.Equal(3, taskList.TotalTasks);
        Assert.True(taskList.HasMoreTasks);
        var task = Assert.Single(taskList.Tasks);
        Assert.Equal("First task", task.Title);
        Assert.Equal("Details", task.Description);
        Assert.Equal("high", Assert.Single(Assert.Single(task.Fields!).Values));
        Assert.Single(taskList.Statuses);
        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task Task_page_requests_offset_and_limit_and_maps_tasks()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString() ?? string.Empty;
            Assert.Contains("query Tasks", query);
            var variables = document.RootElement.GetProperty("variables");
            Assert.Equal(2, variables.GetProperty("offset").GetInt32());
            Assert.Equal(2, variables.GetProperty("limit").GetInt32());
            return JsonResponse(
                """
                {"data":{"project":{"tasks":{"totalCount":4,"offset":2,"limit":2,"data":[
                  {"id":"66666666-ffff-ffff-ffff-666666666666","title":"Third task","description":null,"statusId":"11111111-aaaa-aaaa-aaaa-111111111111","typeId":"77777777-1111-1111-1111-777777777777","seriesNumbers":[],"fields":[],"updatedAt":"2026-12-16T08:00:00.000000Z"}
                ]}}}}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var page = await client.GetTaskListPageAsync("TaskerNew", projectId, 2, 2);

        Assert.Equal(4, page.TotalCount);
        Assert.Equal(2, page.Offset);
        Assert.Equal(2, page.Limit);
        var task = Assert.Single(page.Tasks);
        Assert.Equal("Third task", task.Title);
        Assert.Null(task.Description);
        Assert.Empty(task.Fields!);
    }

    [Fact]
    public async Task Create_task_posts_payload_and_maps_returned_task()
    {
        var projectId = Guid.NewGuid();
        var createdId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var enumFieldId = Guid.NewGuid();
        var noteFieldId = Guid.NewGuid();
        var enumId = Guid.NewGuid();
        var highId = Guid.NewGuid();
        var handler = new StubHandler((method, body) =>
        {
            Assert.Equal("POST", method);
            using var document = JsonDocument.Parse(body!);
            var root = document.RootElement;
            Assert.Equal("New bug", root.GetProperty("title").GetString());
            Assert.Equal("Initial description", root.GetProperty("description").GetString());
            Assert.Equal(typeId, root.GetProperty("typeId").GetGuid());
            Assert.Equal(statusId, root.GetProperty("statusId").GetGuid());
            Assert.Equal([seriesId], root.GetProperty("seriesIds").EnumerateArray().Select(item => item.GetGuid()));
            var values = root.GetProperty("fields").GetProperty("values").EnumerateArray().ToArray();
            Assert.Equal(2, values.Length);
            Assert.Equal(enumFieldId, values[0].GetProperty("fieldId").GetGuid());
            Assert.Equal([highId.ToString("D")], values[0].GetProperty("values").EnumerateArray().Select(item => item.GetString()));
            Assert.Equal(noteFieldId, values[1].GetProperty("fieldId").GetGuid());
            Assert.Equal(["hello"], values[1].GetProperty("values").EnumerateArray().Select(item => item.GetString()));
            var response = JsonSerializer.Serialize(new
            {
                id = createdId,
                projectId,
                title = "New bug",
                description = "Initial description",
                typeId,
                statusId,
                seriesNumbers = new[] { new { seriesId, number = 42 } },
                createdAt = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero),
                updatedAt = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero),
                version = "v1",
                fieldViews = new[]
                {
                    new
                    {
                        fieldId = enumFieldId,
                        name = "Priority",
                        type = "enum",
                        multiple = false,
                        required = true,
                        source = "type",
                        values = new[] { highId.ToString("D") },
                        texts = new[] { "High" },
                        enumId,
                    },
                },
                linkViews = Array.Empty<object>(),
            });
            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json"),
            };
        });
        await using var client = CreateClient(handler, "token");

        var details = await client.CreateTaskAsync(
            "TaskerNew",
            projectId,
            new TaskerCreateTaskRequest(
                "New bug",
                "Initial description",
                typeId,
                statusId,
                [seriesId],
                [
                    new TaskerTaskFieldChange(enumFieldId, [highId.ToString("D")]),
                    new TaskerTaskFieldChange(noteFieldId, ["hello"]),
                ]));

        Assert.Equal(createdId, details.Id);
        Assert.Equal(projectId, details.ProjectId);
        Assert.Equal("New bug", details.Title);
        Assert.Equal("Initial description", details.Description);
        Assert.Equal(typeId, details.TypeId);
        Assert.Equal(statusId, details.StatusId);
        Assert.Equal([new TaskerSeriesNumber(seriesId, 42)], details.SeriesNumbers);
        Assert.Equal("v1", details.Version);
        var field = Assert.Single(details.FieldViews);
        Assert.Equal("Priority", field.Name);
        Assert.Equal(enumId, field.EnumId);
        Assert.Equal([highId.ToString("D")], field.Values);
        Assert.Equal(["High"], field.Texts);
        var request = Assert.Single(handler.Requests);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/tasks", request.Path);
    }

    [Fact]
    public async Task Create_task_sends_null_optional_fields()
    {
        var projectId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var root = document.RootElement;
            Assert.Equal("Only title", root.GetProperty("title").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("description").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("statusId").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("seriesIds").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("fields").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("links").ValueKind);
            return JsonResponse(JsonSerializer.Serialize(new
            {
                id = Guid.NewGuid(),
                projectId,
                title = "Only title",
                description = (string?)null,
                typeId,
                statusId = Guid.NewGuid(),
                seriesNumbers = Array.Empty<object>(),
                createdAt = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero),
                updatedAt = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero),
                version = "v1",
                fieldViews = Array.Empty<object>(),
                linkViews = Array.Empty<object>(),
            }));
        });
        await using var client = CreateClient(handler, "token");

        var details = await client.CreateTaskAsync(
            "TaskerNew",
            projectId,
            new TaskerCreateTaskRequest("Only title", string.Empty, typeId));

        Assert.Equal("Only title", details.Title);
        Assert.Null(details.Description);
        Assert.Empty(details.FieldViews);
        Assert.Empty(details.LinkViews);
    }

    [Fact]
    public async Task Create_task_sends_parent_and_link_directions_and_maps_link_views()
    {
        var projectId = Guid.NewGuid();
        var createdId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var parentTypeId = Guid.NewGuid();
        var parentTaskId = Guid.NewGuid();
        var blocksTypeId = Guid.NewGuid();
        var blockerTaskId = Guid.NewGuid();
        var parentStatusId = Guid.NewGuid();
        var blockerStatusId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var handler = new StubHandler((method, body) =>
        {
            Assert.Equal("POST", method);
            using var document = JsonDocument.Parse(body!);
            var links = document.RootElement.GetProperty("links").EnumerateArray().ToArray();
            Assert.Equal(2, links.Length);
            Assert.Equal(parentTypeId, links[0].GetProperty("typeId").GetGuid());
            Assert.Equal(parentTaskId, links[0].GetProperty("taskId").GetGuid());
            Assert.Equal("inward", links[0].GetProperty("direction").GetString());
            Assert.Equal(blocksTypeId, links[1].GetProperty("typeId").GetGuid());
            Assert.Equal(blockerTaskId, links[1].GetProperty("taskId").GetGuid());
            Assert.Equal("outward", links[1].GetProperty("direction").GetString());
            return JsonResponse(JsonSerializer.Serialize(new
            {
                id = createdId,
                projectId,
                title = "Linked child",
                description = (string?)null,
                typeId,
                statusId,
                seriesNumbers = Array.Empty<object>(),
                createdAt = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero),
                updatedAt = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero),
                version = "v1",
                fieldViews = Array.Empty<object>(),
                linkViews = new[]
                {
                    new
                    {
                        typeId = parentTypeId,
                        typeName = "Parent/Child",
                        direction = "inward",
                        name = "is part of",
                        task = new
                        {
                            id = parentTaskId,
                            title = "Parent task",
                            statusId = parentStatusId,
                            seriesNumbers = new[] { new { seriesId, number = 12 } },
                        },
                    },
                    new
                    {
                        typeId = blocksTypeId,
                        typeName = "Blocks",
                        direction = "outward",
                        name = "blocks",
                        task = new
                        {
                            id = blockerTaskId,
                            title = "Blocker task",
                            statusId = blockerStatusId,
                            seriesNumbers = new[] { new { seriesId, number = 13 } },
                        },
                    },
                },
            }));
        });
        await using var client = CreateClient(handler, "token");

        var details = await client.CreateTaskAsync(
            "TaskerNew",
            projectId,
            new TaskerCreateTaskRequest(
                "Linked child",
                null,
                typeId,
                statusId,
                Links:
                [
                    new TaskerNewTaskLink(parentTypeId, parentTaskId, Outward: false),
                    new TaskerNewTaskLink(blocksTypeId, blockerTaskId, Outward: true),
                ]));

        Assert.Equal(createdId, details.Id);
        Assert.Equal(2, details.LinkViews.Count);
        var parent = details.LinkViews[0];
        Assert.Equal(parentTypeId, parent.TypeId);
        Assert.Equal("inward", parent.Direction);
        Assert.Equal("is part of", parent.Name);
        Assert.Equal(parentTaskId, parent.Task.Id);
        Assert.Equal("Parent task", parent.Task.Title);
        Assert.Equal([new TaskerSeriesNumber(seriesId, 12)], parent.Task.SeriesNumbers);
        var blocker = details.LinkViews[1];
        Assert.Equal(blocksTypeId, blocker.TypeId);
        Assert.Equal("outward", blocker.Direction);
        Assert.Equal("blocks", blocker.Name);
        Assert.Equal(blockerTaskId, blocker.Task.Id);
        Assert.Single(handler.Requests);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/tasks", handler.Requests[0].Path);
    }

    [Fact]
    public async Task Create_task_conflict_exposes_api_code_http_status_and_message()
    {
        var projectId = Guid.NewGuid();
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent(
                """{"error":"Task was changed","code":"entity.modified","params":{},"usages":[]}""",
                Encoding.UTF8,
                "application/json"),
        });
        await using var client = CreateClient(handler, "token");

        var exception = await Assert.ThrowsAsync<TaskerApiException>(() =>
            client.CreateTaskAsync(
                "TaskerNew",
                projectId,
                new TaskerCreateTaskRequest("Conflict", null, Guid.NewGuid())));

        Assert.Equal("entity.modified", exception.Code);
        Assert.Equal(409, exception.StatusCode);
        Assert.Equal("Task was changed", exception.Message);
    }

    [Fact]
    public async Task Project_settings_query_paginates_and_maps_all_catalog_lists()
    {
        var projectId = Guid.NewGuid();
        var statusA = Guid.NewGuid();
        var statusB = Guid.NewGuid();
        var setA = Guid.NewGuid();
        var typeA = Guid.NewGuid();
        var seriesA = Guid.NewGuid();
        var fieldA = Guid.NewGuid();
        var enumA = Guid.NewGuid();
        var valueA = Guid.NewGuid();
        var linkA = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString();
            Assert.Contains("query ProjectSettings", query);
            Assert.Contains("statuses(offset: $statusesOffset, limit: $limit)", query);
            var variables = document.RootElement.GetProperty("variables");
            Assert.Equal(projectId, variables.GetProperty("projectId").GetGuid());
            Assert.Equal(200, variables.GetProperty("limit").GetInt32());
            var statusesOffset = variables.GetProperty("statusesOffset").GetInt32();
            if (statusesOffset == 0)
            {
                return JsonResponse(JsonSerializer.Serialize(new
                {
                    data = new
                    {
                        project = new
                        {
                            id = projectId,
                            name = "Tasker",
                            createdAt,
                            version = "p1",
                            statuses = new
                            {
                                totalCount = 2,
                                data = new[]
                                {
                                    new
                                    {
                                        id = statusA,
                                        name = "Todo",
                                        color = "#2684FF",
                                        description = "First status",
                                        icon = "dashed",
                                        version = "st1",
                                    },
                                },
                            },
                            statusSets = new
                            {
                                totalCount = 1,
                                data = new[]
                                {
                                    new { id = setA, name = "Default", statusIds = new[] { statusA, statusB }, version = "set1" },
                                },
                            },
                            taskTypes = new
                            {
                                totalCount = 1,
                                data = new[]
                                {
                                    new
                                    {
                                        id = typeA,
                                        name = "Task",
                                        description = "Task type description",
                                        statusSetId = setA,
                                        fields = new[] { new { fieldId = fieldA, required = true } },
                                        version = "t1",
                                    },
                                },
                            },
                            seriesList = new
                            {
                                totalCount = 1,
                                data = new[] { new { id = seriesA, name = "Tasks", prefix = "TSK", version = "se1" } },
                            },
                            fields = new
                            {
                                totalCount = 1,
                                data = new[]
                                {
                                    new { id = fieldA, name = "Priority", type = "enum", multiple = false, enumId = (Guid?)enumA, version = "f1" },
                                },
                            },
                            enums = new
                            {
                                totalCount = 1,
                                data = new[]
                                {
                                    new
                                    {
                                        id = enumA,
                                        name = "Priority",
                                        version = "e1",
                                        values = new[] { new { id = valueA, name = "High" } },
                                    },
                                },
                            },
                            linkTypes = new
                            {
                                totalCount = 1,
                                data = new[]
                                {
                                    new
                                    {
                                        id = linkA,
                                        name = "Blocks",
                                        outwardName = "blocks",
                                        inwardName = "is blocked by",
                                        allowCycles = false,
                                        hierarchical = false,
                                        isSymmetric = false,
                                        version = "l1",
                                    },
                                },
                            },
                        },
                    },
                }));
            }

            Assert.Equal(1, statusesOffset);
            return JsonResponse(JsonSerializer.Serialize(new
            {
                data = new
                {
                    project = new
                    {
                        id = projectId,
                        name = "Tasker",
                        createdAt,
                        version = "p1",
                        statuses = new
                        {
                            totalCount = 2,
                            data = new[]
                            {
                                new
                                {
                                    id = statusB,
                                    name = "Done",
                                    color = "#36B37E",
                                    description = "Second status",
                                    icon = "done",
                                    version = "st2",
                                },
                            },
                        },
                        statusSets = new { totalCount = 1, data = Array.Empty<object>() },
                        taskTypes = new { totalCount = 1, data = Array.Empty<object>() },
                        seriesList = new { totalCount = 1, data = Array.Empty<object>() },
                        fields = new { totalCount = 1, data = Array.Empty<object>() },
                        enums = new { totalCount = 1, data = Array.Empty<object>() },
                        linkTypes = new { totalCount = 1, data = Array.Empty<object>() },
                    },
                },
            }));
        });
        await using var client = CreateClient(handler, "token");

        var settings = await client.GetProjectSettingsAsync("TaskerNew", projectId);

        Assert.NotNull(settings);
        Assert.Equal(projectId, settings!.Project.Id);
        Assert.Equal("Tasker", settings.Project.Name);
        Assert.Equal(createdAt, settings.Project.CreatedAt);
        Assert.Equal("p1", settings.Project.Version);
        Assert.Equal(["Todo", "Done"], settings.Statuses.Select(status => status.Name));
        Assert.Equal("#2684FF", settings.Statuses[0].Color);
        Assert.Equal("First status", settings.Statuses[0].Description);
        Assert.Equal("dashed", settings.Statuses[0].Icon);
        Assert.Equal("st2", settings.Statuses[1].Version);
        var statusSet = Assert.Single(settings.StatusSets);
        Assert.Equal(setA, statusSet.Id);
        Assert.Equal([statusA, statusB], statusSet.StatusIds);
        var type = Assert.Single(settings.TaskTypes);
        Assert.Equal("Task type description", type.Description);
        Assert.Equal(setA, type.StatusSetId);
        Assert.Equal([new TaskerTaskTypeField(fieldA, true)], type.Fields);
        Assert.Equal("t1", type.Version);
        Assert.Equal(("TSK", "Tasks", "se1"), (
            Assert.Single(settings.Series).Prefix,
            settings.Series[0].Name,
            settings.Series[0].Version));
        var field = Assert.Single(settings.Fields);
        Assert.Equal("Priority", field.Name);
        Assert.Equal("enum", field.Type);
        Assert.False(field.Multiple);
        Assert.Equal(enumA, field.EnumId);
        var enumeration = Assert.Single(settings.Enums);
        Assert.Equal("Priority", enumeration.Name);
        Assert.Equal([valueA], enumeration.Values.Select(value => value.Id));
        Assert.Equal(["High"], enumeration.Values.Select(value => value.Name));
        var linkType = Assert.Single(settings.LinkTypes);
        Assert.Equal("Blocks", linkType.Name);
        Assert.Equal(("blocks", "is blocked by"), (linkType.OutwardName, linkType.InwardName));
        Assert.False(linkType.AllowCycles);
        Assert.False(linkType.Hierarchical);
        Assert.False(linkType.IsSymmetric);
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, request => Assert.Equal("/w/TaskerNew/api/graphql", request.Path));
        Assert.Equal([0, 1], handler.Requests.Select(request =>
            Variables(request.Body).GetProperty("statusesOffset").GetInt32()));
    }

    [Fact]
    public async Task Missing_project_settings_return_null()
    {
        var handler = new StubHandler((_, _) => JsonResponse(
            """{"data":{"project":null}}"""));
        await using var client = CreateClient(handler, "token");

        Assert.Null(await client.GetProjectSettingsAsync("TaskerNew", Guid.NewGuid()));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Admin_query_paginates_users_agents_and_agent_tokens()
    {
        var meId = Guid.NewGuid();
        var user1 = Guid.NewGuid();
        var user2 = Guid.NewGuid();
        var user3 = Guid.NewGuid();
        var agent1 = Guid.NewGuid();
        var agent2 = Guid.NewGuid();
        var token1 = Guid.NewGuid();
        var token2 = Guid.NewGuid();
        var token3 = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);

        static object Rights(bool edit, bool delete, bool configure, bool series)
        {
            return new { editTasks = edit, deleteTasks = delete, configureProject = configure, manageSeries = series };
        }

        static object User(
            Guid id,
            string name,
            string kind,
            bool isAdmin,
            bool isAgent,
            string? email,
            object? rights,
            DateTimeOffset createdAt)
        {
            return new
            {
                id,
                username = name,
                kind,
                ownerId = (Guid?)null,
                email,
                isAdmin,
                createdAt,
                version = "u1",
                isAgent,
                rights,
            };
        }

        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString();
            var variables = document.RootElement.GetProperty("variables");
            if (query!.Contains("query AdminData", StringComparison.Ordinal))
            {
                var usersOffset = variables.GetProperty("usersOffset").GetInt32();
                var agentsOffset = variables.GetProperty("agentsOffset").GetInt32();
                Assert.Equal(200, variables.GetProperty("limit").GetInt32());
                if (usersOffset == 0)
                {
                    Assert.Equal(0, agentsOffset);
                    return JsonResponse(JsonSerializer.Serialize(new
                    {
                        data = new
                        {
                            users = new
                            {
                                totalCount = 3,
                                data = new[]
                                {
                                    User(user1, "Alice", "human", true, false, "alice@example.test", null, createdAt),
                                    User(user2, "Bob", "human", false, false, null, null, createdAt),
                                },
                            },
                            agents = new
                            {
                                totalCount = 2,
                                data = new[]
                                {
                                    User(agent1, "Coder", "agent", false, true, null, Rights(true, false, false, true), createdAt),
                                },
                            },
                        },
                    }));
                }

                Assert.Equal(2, usersOffset);
                Assert.Equal(1, agentsOffset);
                return JsonResponse(JsonSerializer.Serialize(new
                {
                    data = new
                    {
                        users = new
                        {
                            totalCount = 3,
                            data = new[]
                            {
                                User(user3, "Carol", "human", false, false, "carol@example.test", null, createdAt),
                            },
                        },
                        agents = new
                        {
                            totalCount = 2,
                            data = new[]
                            {
                                User(agent2, "Reviewer", "agent", false, true, null, Rights(false, false, false, false), createdAt),
                            },
                        },
                    },
                }));
            }

            if (query.Contains("query AdminMe", StringComparison.Ordinal))
            {
                using var meDocument = JsonDocument.Parse(body!);
                Assert.Equal(JsonValueKind.Object, meDocument.RootElement.GetProperty("variables").ValueKind);
                return JsonResponse(JsonSerializer.Serialize(new
                {
                    data = new
                    {
                        me = User(
                            meId,
                            "Admin",
                            "human",
                            true,
                            false,
                            "admin@example.test",
                            Rights(true, true, true, true),
                            createdAt),
                    },
                }));
            }

            Assert.Contains("query AgentTokens", query);
            Assert.Contains("agentTokens(agentId: $agentId, offset: $offset, limit: $limit)", query);
            var agentId = variables.GetProperty("agentId").GetGuid();
            var offset = variables.GetProperty("offset").GetInt32();
            Assert.Equal(200, variables.GetProperty("limit").GetInt32());
            if (agentId == agent1)
            {
                var first = offset == 0;
                return JsonResponse(JsonSerializer.Serialize(new
                {
                    data = new
                    {
                        agentTokens = new
                        {
                            totalCount = 2,
                            offset,
                            limit = 200,
                            data = new[]
                            {
                                first
                                    ? new
                                    {
                                        id = token1,
                                        agentId = agent1,
                                        name = "Claude",
                                        prefix = "tsk_abc",
                                        createdAt,
                                        expiresAt = (DateTimeOffset?)null,
                                        lastUsedAt = (DateTimeOffset?)null,
                                        revokedAt = (DateTimeOffset?)null,
                                    }
                                    : new
                                    {
                                        id = token2,
                                        agentId = agent1,
                                        name = "Old token",
                                        prefix = "tsk_old",
                                        createdAt,
                                        expiresAt = (DateTimeOffset?)null,
                                        lastUsedAt = (DateTimeOffset?)null,
                                        revokedAt = (DateTimeOffset?)createdAt,
                                    },
                            },
                        },
                    },
                }));
            }

            Assert.Equal(agent2, agentId);
            Assert.Equal(0, offset);
            return JsonResponse(JsonSerializer.Serialize(new
            {
                data = new
                {
                    agentTokens = new
                    {
                        totalCount = 1,
                        offset = 0,
                        limit = 200,
                        data = new[]
                        {
                            new
                            {
                                id = token3,
                                agentId = agent2,
                                name = "Review",
                                prefix = "tsk_rev",
                                createdAt,
                                expiresAt = (DateTimeOffset?)null,
                                lastUsedAt = (DateTimeOffset?)createdAt,
                                revokedAt = (DateTimeOffset?)null,
                            },
                        },
                    },
                },
            }));
        });
        await using var client = CreateClient(handler, "token");

        var admin = await client.GetAdminDataAsync("TaskerNew");

        Assert.NotNull(admin);
        Assert.NotNull(admin!.Me);
        Assert.Equal(meId, admin.Me!.Id);
        Assert.Equal("Admin", admin.Me.Username);
        Assert.True(admin.Me.IsAdmin);
        Assert.True(admin.Me.Rights!.IsFull);
        Assert.True(admin.TokensAvailable);
        Assert.Equal(["Alice", "Bob", "Carol"], admin.Users.Select(user => user.Username));
        Assert.Equal(2, admin.Agents.Count);
        var coder = admin.Agents[0];
        Assert.Equal(agent1, coder.Id);
        Assert.Equal("Coder", coder.Username);
        Assert.True(coder.Rights!.EditTasks);
        Assert.False(coder.Rights.DeleteTasks);
        Assert.Equal(2, coder.Tokens.Count);
        Assert.Equal(token1, coder.Tokens[0].Id);
        Assert.Equal("Claude", coder.Tokens[0].Name);
        Assert.Equal("tsk_abc", coder.Tokens[0].Prefix);
        Assert.Null(coder.Tokens[0].RevokedAt);
        Assert.Equal(token2, coder.Tokens[1].Id);
        Assert.Equal(createdAt, coder.Tokens[1].RevokedAt);
        var reviewer = admin.Agents[1];
        Assert.Equal(agent2, reviewer.Id);
        Assert.True(reviewer.Rights!.IsReadOnly);
        Assert.Equal("Review", Assert.Single(reviewer.Tokens).Name);
        Assert.Equal(createdAt, reviewer.Tokens[0].LastUsedAt);

        Assert.Equal(6, handler.Requests.Count);
        Assert.Single(
            handler.Requests,
            request => request.Body!.Contains("query AdminMe", StringComparison.Ordinal));
        var adminQueries = handler.Requests
            .Where(request => request.Body!.Contains("query AdminData", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(2, adminQueries.Length);
        Assert.Equal([0, 2], adminQueries.Select(request =>
            Variables(request.Body).GetProperty("usersOffset").GetInt32()));
        Assert.Equal([0, 1], adminQueries.Select(request =>
            Variables(request.Body).GetProperty("agentsOffset").GetInt32()));
        var agentTokenQueries = handler.Requests
            .Where(request => request.Body!.Contains("query AgentTokens", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(3, agentTokenQueries.Length);
        Assert.Equal(2, agentTokenQueries.Count(request =>
            Variables(request.Body).GetProperty("agentId").GetGuid() == agent1));
        Assert.Equal([0, 1], agentTokenQueries
            .Where(request => Variables(request.Body).GetProperty("agentId").GetGuid() == agent1)
            .Select(request => Variables(request.Body).GetProperty("offset").GetInt32()));
    }

    [Fact]
    public async Task Admin_query_keeps_lists_when_tokens_are_server_only()
    {
        var agentId = Guid.NewGuid();
        var handler = new StubHandler((_, body) =>
        {
            if (body!.Contains("query AdminData", StringComparison.Ordinal))
            {
                Assert.DoesNotContain("me {", body);
                var user = new
                {
                    id = agentId,
                    username = "Coder",
                    kind = "agent",
                    ownerId = (Guid?)null,
                    email = (string?)null,
                    isAdmin = false,
                    createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero),
                    version = "u1",
                    isAgent = true,
                    rights = new { editTasks = true, deleteTasks = false, configureProject = false, manageSeries = false },
                };
                return JsonResponse(JsonSerializer.Serialize(new
                {
                    data = new
                    {
                        users = new { totalCount = 1, data = new[] { user } },
                        agents = new { totalCount = 1, data = new[] { user } },
                    },
                }));
            }

            Assert.Contains("query AdminMe", body);
            return JsonResponse(
                """{"errors":[{"message":"me is available only on the server"}],"data":null}""");
        });
        await using var client = CreateClient(handler, "token");

        var admin = await client.GetAdminDataAsync("TaskerNew");

        Assert.NotNull(admin);
        Assert.Null(admin!.Me);
        Assert.False(admin.TokensAvailable);
        Assert.Equal("Coder", Assert.Single(admin.Users).Username);
        var agent = Assert.Single(admin.Agents);
        Assert.Equal("Coder", agent.Username);
        Assert.Empty(agent.Tokens);
        Assert.True(agent.Rights!.EditTasks);
        Assert.Equal(2, handler.Requests.Count);
        Assert.DoesNotContain(
            handler.Requests,
            request => request.Body?.Contains("agentTokens", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Project_members_query_paginates_and_maps_rights()
    {
        var projectId = Guid.NewGuid();
        var humanId = Guid.NewGuid();
        var agentId = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
        object Member(Guid id, string name, bool agent, bool admin, object? rights) => new
        {
            id,
            username = name,
            kind = agent ? "agent" : "human",
            ownerId = agent ? (Guid?)humanId : null,
            email = agent ? null : $"{name}@example.test",
            isAdmin = admin,
            createdAt,
            version = "u1",
            isAgent = agent,
            rights,
        };
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString();
            Assert.Contains("members(offset: $offset, limit: $limit)", query);
            var variables = document.RootElement.GetProperty("variables");
            Assert.Equal(projectId, variables.GetProperty("projectId").GetGuid());
            Assert.Equal(200, variables.GetProperty("limit").GetInt32());
            var offset = variables.GetProperty("offset").GetInt32();
            var data = offset == 0
                ? new object[]
                {
                    Member(humanId, "Alice", false, true, null),
                    Member(agentId, "Coder", true, false, new { editTasks = true, deleteTasks = false, configureProject = true, manageSeries = false }),
                }
                : [Member(Guid.NewGuid(), "Bob", false, false, null)];
            return JsonResponse(JsonSerializer.Serialize(new
            {
                data = new
                {
                    project = new
                    {
                        members = new { totalCount = 3, data },
                    },
                },
            }));
        });
        await using var client = CreateClient(handler, "token");

        var members = await client.GetProjectMembersAsync("TaskerNew", projectId);

        Assert.Equal(3, members.Count);
        Assert.Equal(["Alice", "Coder", "Bob"], members.Select(member => member.Username));
        var alice = members[0];
        Assert.Equal(humanId, alice.Id);
        Assert.False(alice.IsAgent);
        Assert.True(alice.IsAdmin);
        Assert.Equal("Alice@example.test", alice.Email);
        Assert.Null(alice.Rights);
        var coder = members[1];
        Assert.True(coder.IsAgent);
        Assert.Equal(humanId, coder.OwnerId);
        Assert.Null(coder.Email);
        Assert.Equal(new TaskerUserRights(true, false, true, false), coder.Rights);
        Assert.Equal("Bob", members[2].Username);
        Assert.False(members[2].IsAdmin);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(
            [0, 2],
            handler.Requests.Select(request => Variables(request.Body).GetProperty("offset").GetInt32()));
    }

    [Fact]
    public async Task Project_member_candidates_paginate_global_users()
    {
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            Assert.Contains("users(offset: $offset, limit: $limit)", document.RootElement.GetProperty("query").GetString());
            var offset = document.RootElement.GetProperty("variables").GetProperty("offset").GetInt32();
            var item = offset == 0
                ? new { id = firstId, username = "Alice", kind = "human", ownerId = (Guid?)null, email = (string?)"alice@example.test", isAdmin = false, createdAt, version = "u1", isAgent = false, rights = (object?)null }
                : new { id = secondId, username = "Coder", kind = "agent", ownerId = (Guid?)firstId, email = (string?)null, isAdmin = false, createdAt, version = "u1", isAgent = true, rights = (object?)new { editTasks = true, deleteTasks = true, configureProject = false, manageSeries = false } };
            return JsonResponse(JsonSerializer.Serialize(new
            {
                data = new { users = new { totalCount = 2, data = new[] { item } } },
            }));
        });
        await using var client = CreateClient(handler, "token");

        var candidates = await client.GetProjectMemberCandidatesAsync("TaskerNew");

        Assert.Equal(["Alice", "Coder"], candidates.Select(user => user.Username));
        Assert.False(candidates[0].IsAgent);
        Assert.True(candidates[1].IsAgent);
        Assert.Equal(new TaskerUserRights(true, true, false, false), candidates[1].Rights);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal([0, 1], handler.Requests.Select(request => Variables(request.Body).GetProperty("offset").GetInt32()));
    }

    [Fact]
    public async Task Project_member_mutations_send_user_rights_and_map_updated_user()
    {
        var projectId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var rights = new TaskerUserRights(true, false, true, false);
        var handler = new StubHandler((method, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var root = document.RootElement;
            if (method == "POST")
            {
                Assert.Equal(userId, root.GetProperty("userId").GetGuid());
                var sent = root.GetProperty("rights");
                Assert.True(sent.GetProperty("editTasks").GetBoolean());
                Assert.False(sent.GetProperty("deleteTasks").GetBoolean());
                Assert.True(sent.GetProperty("configureProject").GetBoolean());
                Assert.False(sent.GetProperty("manageSeries").GetBoolean());
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(MemberJson(userId, rights), Encoding.UTF8, "application/json"),
                };
            }

            Assert.Equal("PATCH", method);
            var updated = root.GetProperty("rights");
            Assert.False(updated.GetProperty("editTasks").GetBoolean());
            Assert.True(updated.GetProperty("deleteTasks").GetBoolean());
            Assert.False(updated.GetProperty("configureProject").GetBoolean());
            Assert.True(updated.GetProperty("manageSeries").GetBoolean());
            return JsonResponse(MemberJson(userId, new TaskerUserRights(false, true, false, true)));
        });
        await using var client = CreateClient(handler, "token");

        var added = await client.AddProjectMemberAsync("TaskerNew", projectId, userId, rights);

        Assert.Equal(userId, added.Id);
        Assert.True(added.IsAgent);
        Assert.Equal(rights, added.Rights);

        var patched = await client.UpdateProjectMemberAsync(
            "TaskerNew",
            projectId,
            userId,
            new TaskerUserRights(false, true, false, true));

        Assert.Equal(userId, patched.Id);
        Assert.Equal(new TaskerUserRights(false, true, false, true), patched.Rights);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("POST", handler.Requests[0].Method);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/members", handler.Requests[0].Path);
        Assert.Equal("PATCH", handler.Requests[1].Method);
        Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/members/{userId}", handler.Requests[1].Path);
    }

    [Fact]
    public async Task Remove_project_member_deletes_and_surfaces_last_person_conflict()
    {
        var projectId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var calls = 0;
        var handler = new StubHandler((method, _) =>
        {
            calls++;
            Assert.Equal("DELETE", method);
            if (calls == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent(
                    """{"error":"The last person cannot be removed from the project","code":"project.lastPerson","params":[],"usages":[]}""",
                    Encoding.UTF8,
                    "application/json"),
            };
        });
        await using var client = CreateClient(handler, "token");

        await client.RemoveProjectMemberAsync("TaskerNew", projectId, userId);
        var exception = await Assert.ThrowsAsync<TaskerApiException>(() =>
            client.RemoveProjectMemberAsync("TaskerNew", projectId, userId));

        Assert.Equal("project.lastPerson", exception.Code);
        Assert.Equal(409, exception.StatusCode);
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, request =>
            Assert.Equal($"/w/TaskerNew/api/projects/{projectId}/members/{userId}", request.Path));
        Assert.Null(handler.Requests[0].Body);
    }

    private static string MemberJson(Guid userId, TaskerUserRights rights)
    {
        return JsonSerializer.Serialize(new
        {
            id = userId,
            username = "Coder",
            kind = "agent",
            ownerId = (Guid?)Guid.NewGuid(),
            email = (string?)null,
            isAdmin = false,
            createdAt = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero),
            version = "u1",
            isAgent = true,
            rights = new
            {
                editTasks = rights.EditTasks,
                deleteTasks = rights.DeleteTasks,
                configureProject = rights.ConfigureProject,
                manageSeries = rights.ManageSeries,
            },
        });
    }

    [Fact]
    public async Task Admin_mutations_call_rest_endpoints_with_expected_payloads()
    {
        var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
        var agentId = Guid.NewGuid();
        var tokenId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var expiresAt = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var call = 0;

        object AgentJson(string name, string version, object? rights) => new
        {
            id = agentId,
            username = name,
            kind = "agent",
            ownerId = (Guid?)null,
            email = (string?)null,
            isAdmin = false,
            createdAt,
            version,
            isAgent = true,
            rights,
        };

        var handler = new StubHandler((method, body) =>
        {
            call++;
            return call switch
            {
                1 => JsonResponse(JsonSerializer.Serialize(AgentJson("NewBot", "a1", null))),
                2 => JsonResponse(JsonSerializer.Serialize(AgentJson("Renamed", "a2", null))),
                3 => JsonResponse(JsonSerializer.Serialize(AgentJson(
                    "Renamed",
                    "a3",
                    new { editTasks = true, deleteTasks = false, configureProject = true, manageSeries = false }))),
                4 => new HttpResponseMessage(HttpStatusCode.NoContent),
                5 => JsonResponse(JsonSerializer.Serialize(new
                {
                    token = "tsk_secret_value",
                    info = new
                    {
                        id = tokenId,
                        agentId,
                        name = "Laptop",
                        prefix = "tsk_secret",
                        createdAt,
                        expiresAt,
                        lastUsedAt = (DateTimeOffset?)null,
                        revokedAt = (DateTimeOffset?)null,
                    },
                })),
                6 => new HttpResponseMessage(HttpStatusCode.NoContent),
                7 => JsonResponse(JsonSerializer.Serialize(new
                {
                    id = userId,
                    username = "Alice2",
                    kind = "human",
                    ownerId = (Guid?)null,
                    email = "alice2@example.test",
                    isAdmin = false,
                    createdAt,
                    version = "u2",
                    isAgent = false,
                    rights = (object?)null,
                })),
                8 => new HttpResponseMessage(HttpStatusCode.NoContent),
                _ => throw new InvalidOperationException("Unexpected request " + call + " " + method),
            };
        });
        await using var client = CreateClient(handler, "token");

        var created = await client.CreateAgentAsync("TaskerNew", "NewBot");
        Assert.Equal(agentId, created.Id);
        Assert.Equal("NewBot", created.Username);
        Assert.True(created.IsAgent);

        var renamed = await client.UpdateAgentAsync("TaskerNew", agentId, "Renamed", null, "a1");
        Assert.Equal("Renamed", renamed.Username);
        Assert.Equal("a2", renamed.Version);

        var rights = new TaskerUserRights(true, false, true, false);
        var withRights = await client.UpdateAgentAsync("TaskerNew", agentId, null, rights, "a2");
        Assert.Equal("a3", withRights.Version);
        Assert.True(withRights.Rights!.EditTasks);
        Assert.False(withRights.Rights.DeleteTasks);
        Assert.True(withRights.Rights.ConfigureProject);
        Assert.False(withRights.Rights.ManageSeries);

        await client.DeleteAgentAsync("TaskerNew", agentId, "a3");

        var issued = await client.CreateAgentTokenAsync("TaskerNew", agentId, "Laptop", expiresAt);
        Assert.Equal("tsk_secret_value", issued.Token);
        Assert.Equal(tokenId, issued.Info.Id);
        Assert.Equal("Laptop", issued.Info.Name);
        Assert.Equal("tsk_secret", issued.Info.Prefix);
        Assert.Equal(expiresAt, issued.Info.ExpiresAt);

        await client.RevokeAgentTokenAsync("TaskerNew", agentId, tokenId);

        var updatedUser = await client.UpdateUserAsync(
            "TaskerNew",
            userId,
            "Alice2",
            "alice2@example.test",
            "u1");
        Assert.Equal(userId, updatedUser.Id);
        Assert.Equal("Alice2", updatedUser.Username);
        Assert.Equal("u2", updatedUser.Version);

        await client.ChangeUserPasswordAsync("TaskerNew", userId, "old-password", "new-password");

        Assert.Equal(8, handler.Requests.Count);
        var requests = handler.Requests;
        Assert.Equal(("POST", "/w/TaskerNew/api/agents"), (requests[0].Method, requests[0].Path));
        Assert.Contains("\"username\":\"NewBot\"", requests[0].Body);

        Assert.Equal(("PATCH", $"/w/TaskerNew/api/agents/{agentId}"), (requests[1].Method, requests[1].Path));
        Assert.Contains("\"username\":\"Renamed\"", requests[1].Body);
        Assert.Contains("\"version\":\"a1\"", requests[1].Body);
        Assert.DoesNotContain("rights", requests[1].Body);

        Assert.Equal(("PATCH", $"/w/TaskerNew/api/agents/{agentId}"), (requests[2].Method, requests[2].Path));
        Assert.DoesNotContain("username", requests[2].Body);
        Assert.Contains("\"version\":\"a2\"", requests[2].Body);
        Assert.Contains("\"editTasks\":true", requests[2].Body);
        Assert.Contains("\"deleteTasks\":false", requests[2].Body);
        Assert.Contains("\"configureProject\":true", requests[2].Body);
        Assert.Contains("\"manageSeries\":false", requests[2].Body);

        Assert.Equal(("DELETE", $"/w/TaskerNew/api/agents/{agentId}"), (requests[3].Method, requests[3].Path));
        Assert.Equal("?version=a3", requests[3].Query);

        Assert.Equal(
            ("POST", $"/w/TaskerNew/api/agents/{agentId}/tokens"),
            (requests[4].Method, requests[4].Path));
        Assert.Contains("\"name\":\"Laptop\"", requests[4].Body);
        Assert.Contains("expiresAt", requests[4].Body);

        Assert.Equal(
            ("DELETE", $"/w/TaskerNew/api/agents/{agentId}/tokens/{tokenId}"),
            (requests[5].Method, requests[5].Path));

        Assert.Equal(("PATCH", $"/w/TaskerNew/api/users/{userId}"), (requests[6].Method, requests[6].Path));
        Assert.Contains("\"username\":\"Alice2\"", requests[6].Body);
        Assert.Contains("\"email\":\"alice2@example.test\"", requests[6].Body);
        Assert.Contains("\"version\":\"u1\"", requests[6].Body);

        Assert.Equal(
            ("POST", $"/w/TaskerNew/api/users/{userId}/password"),
            (requests[7].Method, requests[7].Path));
        Assert.Contains("\"currentPassword\":\"old-password\"", requests[7].Body);
        Assert.Contains("\"newPassword\":\"new-password\"", requests[7].Body);
    }

    [Fact]
    public async Task Admin_mutation_errors_keep_status_and_code()
    {
        var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent(
                """{"error":"The agent was changed","code":"entity.modified"}""",
                Encoding.UTF8,
                "application/json"),
        });
        await using var client = CreateClient(handler, "token");

        var exception = await Assert.ThrowsAsync<TaskerApiException>(() =>
            client.UpdateAgentAsync("TaskerNew", Guid.NewGuid(), "Renamed", null, "a1"));

        Assert.Equal("The agent was changed", exception.Message);
        Assert.Equal("entity.modified", exception.Code);
        Assert.Equal(409, exception.StatusCode);

        handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(
                """{"error":"Agent tokens are available only on the server: local MCP needs no token"}""",
                Encoding.UTF8,
                "application/json"),
        });
        await using var localClient = CreateClient(handler, "token");
        var serverOnly = await Assert.ThrowsAsync<TaskerApiException>(() =>
            localClient.CreateAgentTokenAsync("TaskerNew", Guid.NewGuid(), "Laptop", null));
        Assert.Contains("available only on the server", serverOnly.Message);
    }

    [Fact]
    public async Task Palette_task_search_uses_broad_tasks_search_and_maps_hits_and_snippet()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var taskId = Guid.Parse("aaaaaaaa-1111-2222-3333-bbbbbbbbbbbb");
        var secondId = Guid.Parse("bbbbbbbb-1111-2222-3333-cccccccccccc");
        var statusId = Guid.Parse("cccccccc-1111-2222-3333-dddddddddddd");
        var typeId = Guid.Parse("eeeeeeee-1111-2222-3333-ffffffffffff");
        var seriesId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var handler = new StubHandler((method, body) =>
        {
            Assert.Equal("POST", method);
            Assert.NotNull(body);
            Assert.Contains("query TaskPaletteSearch", body);
            Assert.Contains("tasks(search: $search, limit: $limit, descriptionLength: -1)", body);
            Assert.DoesNotContain("taskSearch", body);
            var variables = Variables(body);
            Assert.Equal("alpha", variables.GetProperty("search").GetString());
            Assert.Equal(30, variables.GetProperty("limit").GetInt32());
            const string template = """
                {"data":{"project":{"tasks":{"totalCount":2,"offset":0,"limit":30,"data":[
                  {"id":"__TASK__","title":"Field match title","description":"Description needle Alpha bug fix tail","statusId":"__STATUS__","typeId":"__TYPE__",
                    "seriesNumbers":[{"seriesId":"__SERIES__","number":7}],"updatedAt":"2026-12-17T04:00:00+00:00"},
                  {"id":"__SECOND__","title":"Alpha title","description":null,"statusId":"__STATUS__","typeId":"__TYPE__",
                    "seriesNumbers":[],"updatedAt":"2026-12-17T04:00:00+00:00"}
                ]}}}}
                """;
            return JsonResponse(template
                .Replace("__TASK__", taskId.ToString())
                .Replace("__SECOND__", secondId.ToString())
                .Replace("__STATUS__", statusId.ToString())
                .Replace("__TYPE__", typeId.ToString())
                .Replace("__SERIES__", seriesId.ToString()));
        });
        await using var client = CreateClient(handler, "token");

        var hits = await client.SearchTasksAsync("TaskerNew", projectId, "alpha", 30);

        Assert.Equal(2, hits!.Count);
        var hit = hits[0];
        Assert.Equal(taskId, hit.Task.Id);
        Assert.Equal("Field match title", hit.Task.Title);
        Assert.Equal("Description needle Alpha bug fix tail", hit.Task.Description);
        Assert.Equal(7, Assert.Single(hit.Task.SeriesNumbers).Number);
        Assert.Equal(1.0, hit.Score);
        Assert.Equal("search", hit.Field);
        Assert.Equal("contains", hit.Match);
        Assert.Contains("Alpha bug fix", hit.SnippetText);
        Assert.Equal(secondId, hits[1].Task.Id);
        Assert.Equal("Alpha title", hits[1].Task.Title);
        Assert.Equal(0.99, hits[1].Score);
        Assert.Null(hits[1].SnippetText);
        Assert.Equal("/w/TaskerNew/api/graphql", Assert.Single(handler.Requests).Path);
        Assert.Equal(projectId, Variables(handler.Requests[0].Body).GetProperty("projectId").GetGuid());
    }


    [Fact]
    public async Task Me_query_reads_the_current_user_without_admin_lists_or_agent_tokens()
    {
        var meId = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);
        var handler = new StubHandler((method, body) =>
        {
            Assert.Equal("POST", method);
            Assert.Contains("query AdminMe", body);
            Assert.DoesNotContain("agentTokens", body);
            Assert.DoesNotContain("query AdminData", body);
            Assert.DoesNotContain("query AgentTokens", body);
            var user = new
            {
                id = meId,
                username = "Admin",
                kind = "human",
                ownerId = (Guid?)null,
                email = "admin@example.test",
                isAdmin = true,
                createdAt,
                version = "u7",
                isAgent = false,
                rights = new { editTasks = true, deleteTasks = true, configureProject = true, manageSeries = true },
            };
            return JsonResponse(JsonSerializer.Serialize(new { data = new { me = user } }));
        });
        await using var client = CreateClient(handler, "token");

        var me = await client.GetMeAsync("TaskerNew");

        Assert.NotNull(me);
        Assert.Equal(meId, me!.Id);
        Assert.Equal("Admin", me.Username);
        Assert.Equal("admin@example.test", me.Email);
        Assert.True(me.IsAdmin);
        Assert.False(me.IsAgent);
        Assert.Equal(createdAt, me.CreatedAt);
        Assert.Equal("u7", me.Version);
        Assert.True(me.Rights!.IsFull);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Equal("/w/TaskerNew/api/graphql", request.Path);
        Assert.Null(request.Control);
    }

    [Fact]
    public async Task Profile_and_token_http_errors_keep_status_and_code()
    {
        var userId = Guid.NewGuid();
        var agentId = Guid.NewGuid();
        var cases = new (HttpStatusCode Status, string Code, string Message)[]
        {
            (HttpStatusCode.Unauthorized, "auth.sessionExpired", "The session has expired"),
            (HttpStatusCode.Forbidden, "user.adminOnly", "Only an administrator can do this"),
            (HttpStatusCode.Conflict, "entity.modified", "The agent was changed"),
            (HttpStatusCode.TooManyRequests, "auth.tooManyAttempts", "Too many attempts"),
        };
        foreach (var item in cases)
        {
            var handler = new StubHandler((_, _) => new HttpResponseMessage(item.Status)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new { error = item.Message, code = item.Code }),
                    Encoding.UTF8,
                    "application/json"),
            });
            await using var client = CreateClient(handler, "token");

            var update = await Assert.ThrowsAsync<TaskerApiException>(() =>
                client.UpdateUserAsync("TaskerNew", userId, "Admin", "admin@example.test", "u1"));
            Assert.Equal((int)item.Status, update.StatusCode);
            Assert.Equal(item.Code, update.Code);
            Assert.Equal(item.Message, update.Message);

            var password = await Assert.ThrowsAsync<TaskerApiException>(() =>
                client.ChangeUserPasswordAsync("TaskerNew", userId, "old-password", "new-password"));
            Assert.Equal((int)item.Status, password.StatusCode);
            Assert.Equal(item.Code, password.Code);

            var token = await Assert.ThrowsAsync<TaskerApiException>(() =>
                client.CreateAgentTokenAsync("TaskerNew", agentId, "Laptop", null));
            Assert.Equal((int)item.Status, token.StatusCode);
            Assert.Equal(item.Code, token.Code);
        }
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

    private static TaskerDaemonClient CreateStreamingClient(StubHandler handler, TimeSpan liveIdleTimeout)
    {
        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://127.0.0.1:5719/"),
            Timeout = TimeSpan.FromSeconds(5),
        };
        return new TaskerDaemonClient(http, "token", liveIdleTimeout: liveIdleTimeout);
    }

    private abstract class ReadOnlyTestStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class HangingStream : ReadOnlyTestStream
    {
        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }

    private sealed class ScriptedStream : ReadOnlyTestStream
    {
        private readonly Queue<(int DelayMs, byte[] Data)> _chunks;

        public ScriptedStream(params (int DelayMs, string Text)[] chunks)
        {
            _chunks = new Queue<(int DelayMs, byte[] Data)>(
                chunks.Select(chunk => (chunk.DelayMs, Encoding.UTF8.GetBytes(chunk.Text))));
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (_chunks.Count == 0)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return 0;
            }

            var (delayMs, data) = _chunks.Dequeue();
            if (delayMs > 0)
            {
                await Task.Delay(delayMs, cancellationToken);
            }

            data.CopyTo(buffer.Span);
            return data.Length;
        }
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

    [Fact]
    public async Task Settings_catalog_client_sends_rest_crud_payloads_and_maps_responses()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var setId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var fieldId = Guid.NewGuid();
        var enumId = Guid.NewGuid();
        var highId = Guid.NewGuid();
        var lowId = Guid.NewGuid();
        var linkId = Guid.NewGuid();
        StubHandler? handler = null;
        handler = new StubHandler((method, _) =>
        {
            var path = handler!.Requests[^1].Path;
            if (method == "DELETE")
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            var version = method == "PATCH" ? "v2" : "v1";
            if (path.EndsWith("/statuses", StringComparison.Ordinal))
            {
                return JsonResponse($$"""{"id":"{{statusId}}","projectId":"{{projectId}}","name":"Review","color":"#E0A23B","description":"Review step","icon":"review","version":"{{version}}"}""");
            }

            if (path.Contains("/statuses/", StringComparison.Ordinal))
            {
                return JsonResponse($$"""{"id":"{{statusId}}","name":"Code review","color":"#E0A23B","description":"Updated","icon":"flag","version":"{{version}}"}""");
            }

            if (path.EndsWith("/status-sets", StringComparison.Ordinal) || path.Contains("/status-sets/", StringComparison.Ordinal))
            {
                return JsonResponse($$"""{"id":"{{setId}}","name":"Flow","statusIds":["{{statusId}}"],"version":"{{version}}"}""");
            }

            if (path.EndsWith("/task-types", StringComparison.Ordinal) || path.Contains("/task-types/", StringComparison.Ordinal))
            {
                return JsonResponse($$"""{"id":"{{typeId}}","name":"Review task","description":"desc","statusSetId":"{{setId}}","fields":[{"fieldId":"{{fieldId}}","required":true}],"version":"{{version}}","affectedTasks":2}""");
            }

            if (path.EndsWith("/series", StringComparison.Ordinal) || path.Contains("/series/", StringComparison.Ordinal))
            {
                return method == "PATCH"
                    ? JsonResponse($$"""{"id":"{{seriesId}}","name":"Bug reports","prefix":"BR","version":"{{version}}"}""")
                    : JsonResponse($$"""{"id":"{{seriesId}}","name":"Bugs","prefix":"BUG","version":"{{version}}"}""");
            }

            if (path.EndsWith("/fields", StringComparison.Ordinal) || path.Contains("/fields/", StringComparison.Ordinal))
            {
                return JsonResponse($$"""{"id":"{{fieldId}}","name":"TeamNote","type":"enum","multiple":true,"enumId":"{{enumId}}","version":"{{version}}"}""");
            }

            if (path.EndsWith("/enums", StringComparison.Ordinal) || path.Contains("/enums/", StringComparison.Ordinal))
            {
                return JsonResponse($$"""{"id":"{{enumId}}","name":"Priority","values":[{"id":"{{highId}}","name":"High"},{"id":"{{lowId}}","name":"Low"}],"version":"{{version}}","affectedTasks":1}""");
            }

            if (path.EndsWith("/link-types", StringComparison.Ordinal) || path.Contains("/link-types/", StringComparison.Ordinal))
            {
                return JsonResponse($$"""{"id":"{{linkId}}","name":"Includes","outwardName":"includes","inwardName":"is part of","allowCycles":false,"hierarchical":true,"isSymmetric":false,"version":"{{version}}"}""");
            }

            throw new Xunit.Sdk.XunitException($"Unexpected settings request {method} {path}");
        });
        var client = CreateClient(handler, "control-token");
        const string workspace = "TaskerNew";
        JsonElement Body()
        {
            var body = handler.Requests[^1].Body;
            Assert.NotNull(body);
            using var document = JsonDocument.Parse(body!);
            return document.RootElement.Clone();
        }

        var status = await client.CreateStatusAsync(workspace, projectId, new TaskerSettingsStatusEdit("Review", "#E0A23B", "Review step", "review"));
        Assert.Equal((statusId, "Review", "#E0A23B", "Review step", "review", "v1"), (status.Id, status.Name, status.Color, status.Description, status.Icon, status.Version));
        Assert.Equal($"w/{workspace}/api/projects/{projectId}/statuses", handler.Requests[^1].Path.TrimStart('/'));
        var body = Body();
        Assert.Equal("#E0A23B", body.GetProperty("color").GetString());
        Assert.False(body.TryGetProperty("version", out _));

        status = await client.UpdateStatusAsync(workspace, projectId, statusId, new TaskerSettingsStatusEdit("Code review", "#E0A23B", "Updated", "flag"), "v1");
        Assert.Equal(("Code review", "Updated", "flag", "v2"), (status.Name, status.Description, status.Icon, status.Version));
        body = Body();
        Assert.Equal("v1", body.GetProperty("version").GetString());
        Assert.Equal("PATCH", handler.Requests[^1].Method);
        Assert.Equal($"w/{workspace}/api/projects/{projectId}/statuses/{statusId}", handler.Requests[^1].Path.TrimStart('/'));

        var set = await client.CreateStatusSetAsync(workspace, projectId, new TaskerSettingsStatusSetEdit("Flow", [statusId]));
        Assert.Equal((setId, "Flow", "v1"), (set.Id, set.Name, set.Version));
        Assert.Equal([statusId], set.StatusIds);
        Assert.Equal(["name", "statusIds"], Body().EnumerateObject().Select(property => property.Name));
        set = await client.UpdateStatusSetAsync(workspace, projectId, setId, new TaskerSettingsStatusSetEdit("Flow 2", [statusId]), "v1");
        Assert.Equal("v2", set.Version);
        Assert.Equal("v1", Body().GetProperty("version").GetString());
        Assert.Equal($"w/{workspace}/api/projects/{projectId}/status-sets/{setId}", handler.Requests[^1].Path.TrimStart('/'));

        var type = await client.CreateTaskTypeAsync(workspace, projectId, new TaskerSettingsTaskTypeEdit("Review task", "desc", setId, [new TaskerSettingsTaskTypeField(fieldId, true)]));
        Assert.Equal((typeId, "Review task", "desc", setId, "v1"), (type.Id, type.Name, type.Description, type.StatusSetId, type.Version));
        Assert.Equal([new TaskerTaskTypeField(fieldId, true)], type.Fields);
        body = Body();
        Assert.Equal("desc", body.GetProperty("description").GetString());
        Assert.True(body.GetProperty("fields")[0].GetProperty("required").GetBoolean());
        Assert.Equal(fieldId, body.GetProperty("fields")[0].GetProperty("fieldId").GetGuid());
        type = await client.UpdateTaskTypeAsync(workspace, projectId, typeId, new TaskerSettingsTaskTypeEdit("Review task", "desc", setId, []), "v1");
        Assert.Equal("v2", type.Version);
        Assert.Equal("v1", Body().GetProperty("version").GetString());
        Assert.Equal($"w/{workspace}/api/projects/{projectId}/task-types/{typeId}", handler.Requests[^1].Path.TrimStart('/'));

        var series = await client.CreateSeriesAsync(workspace, projectId, new TaskerSettingsSeriesEdit("Bugs", "BUG"));
        Assert.Equal((seriesId, "Bugs", "BUG", "v1"), (series.Id, series.Name, series.Prefix, series.Version));
        series = await client.UpdateSeriesAsync(workspace, projectId, seriesId, new TaskerSettingsSeriesEdit("Bug reports", "BR"), "v1");
        Assert.Equal(("Bug reports", "BR", "v2"), (series.Name, series.Prefix, series.Version));
        body = Body();
        Assert.Equal("BR", body.GetProperty("prefix").GetString());
        Assert.Equal("v1", body.GetProperty("version").GetString());
        Assert.Equal($"w/{workspace}/api/projects/{projectId}/series/{seriesId}", handler.Requests[^1].Path.TrimStart('/'));

        var field = await client.CreateFieldAsync(workspace, projectId, new TaskerSettingsFieldEdit("TeamNote", "string", true, null));
        Assert.Equal((fieldId, "TeamNote", "enum", true, enumId, "v1"), (field.Id, field.Name, field.Type, field.Multiple, field.EnumId, field.Version));
        body = Body();
        Assert.Equal("string", body.GetProperty("type").GetString());
        Assert.True(body.GetProperty("multiple").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("enumId").ValueKind);
        field = await client.UpdateFieldAsync(workspace, projectId, fieldId, new TaskerSettingsFieldEdit("TeamNote", "enum", false, enumId), "v1");
        Assert.Equal("v2", field.Version);
        body = Body();
        Assert.Equal("enum", body.GetProperty("type").GetString());
        Assert.Equal(enumId, body.GetProperty("enumId").GetGuid());
        Assert.Equal("v1", body.GetProperty("version").GetString());
        Assert.Equal($"w/{workspace}/api/projects/{projectId}/fields/{fieldId}", handler.Requests[^1].Path.TrimStart('/'));

        var enumeration = await client.CreateEnumAsync(workspace, projectId, new TaskerSettingsEnumEdit("Priority", [new TaskerSettingsEnumValueEdit(null, "High"), new TaskerSettingsEnumValueEdit(null, "Low")]));
        Assert.Equal((enumId, "Priority", "v1"), (enumeration.Id, enumeration.Name, enumeration.Version));
        Assert.Equal(["High", "Low"], enumeration.Values.Select(value => value.Name));
        Assert.Equal(["High", "Low"], Body().GetProperty("values").EnumerateArray().Select(value => value.GetString()!).ToArray());
        var updatedEnum = await client.UpdateEnumAsync(
            workspace,
            projectId,
            enumId,
            new TaskerSettingsEnumEdit("Priority", [new TaskerSettingsEnumValueEdit(highId, "Highest"), new TaskerSettingsEnumValueEdit(null, "Low")]),
            "v1");
        Assert.Equal("v2", updatedEnum.Version);
        Assert.Equal([highId, lowId], updatedEnum.Values.Select(value => value.Id).ToArray());
        body = Body();
        Assert.Equal(highId, body.GetProperty("values")[0].GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("values")[1].GetProperty("id").ValueKind);
        Assert.Equal("v1", body.GetProperty("version").GetString());
        Assert.Equal($"w/{workspace}/api/projects/{projectId}/enums/{enumId}", handler.Requests[^1].Path.TrimStart('/'));

        var link = await client.CreateLinkTypeAsync(workspace, projectId, new TaskerSettingsLinkTypeEdit("Relates", "relates to", "", true, false));
        Assert.Equal((linkId, "Includes", "includes", "is part of", false, true, "v1"), (link.Id, link.Name, link.OutwardName, link.InwardName, link.AllowCycles, link.Hierarchical, link.Version));
        body = Body();
        Assert.Equal(JsonValueKind.Null, body.GetProperty("inwardName").ValueKind);
        Assert.True(body.GetProperty("allowCycles").GetBoolean());
        link = await client.UpdateLinkTypeAsync(workspace, projectId, linkId, new TaskerSettingsLinkTypeEdit("Includes", "includes", "is part of", false, true), "v1");
        Assert.Equal("v2", link.Version);
        body = Body();
        Assert.Equal("is part of", body.GetProperty("inwardName").GetString());
        Assert.False(body.GetProperty("allowCycles").GetBoolean());
        Assert.True(body.GetProperty("hierarchical").GetBoolean());
        Assert.Equal("v1", body.GetProperty("version").GetString());
        Assert.Equal($"w/{workspace}/api/projects/{projectId}/link-types/{linkId}", handler.Requests[^1].Path.TrimStart('/'));

        await client.DeleteStatusAsync(workspace, projectId, statusId, "v2");
        await client.DeleteStatusSetAsync(workspace, projectId, setId, "v2");
        await client.DeleteTaskTypeAsync(workspace, projectId, typeId, "v2");
        await client.DeleteSeriesAsync(workspace, projectId, seriesId, "v2");
        await client.DeleteFieldAsync(workspace, projectId, fieldId, "v2");
        await client.DeleteEnumAsync(workspace, projectId, enumId, "v2");
        await client.DeleteLinkTypeAsync(workspace, projectId, linkId, "v2");
        var deleteRequests = handler.Requests.TakeLast(7).ToArray();
        Assert.All(deleteRequests, request =>
        {
            Assert.Equal("DELETE", request.Method);
            Assert.Equal("?version=v2", request.Query);
            Assert.Equal("", request.Body ?? string.Empty);
        });
        Assert.Equal(
            ["statuses", "status-sets", "task-types", "series", "fields", "enums", "link-types"],
            deleteRequests.Select(request => request.Path.Split('/')[^2]).ToArray());
        Assert.Equal(
            [statusId, setId, typeId, seriesId, fieldId, enumId, linkId],
            deleteRequests.Select(request => Guid.Parse(request.Path.Split('/')[^1])).ToArray());
    }

    [Fact]
    public async Task Settings_catalog_client_surfaces_409_in_use_errors_without_hiding_details()
    {
        var handler = new StubHandler((method, _) =>
        {
            Assert.Equal("DELETE", method);
            return new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent(
                    """{"error":"Status “Todo” is in use: set “Default”.","code":"status.inUse"}""",
                    Encoding.UTF8,
                    "application/json"),
            };
        });
        var client = CreateClient(handler, "control-token");

        var error = await Assert.ThrowsAsync<TaskerApiException>(() =>
            client.DeleteStatusAsync("TaskerNew", Guid.NewGuid(), Guid.NewGuid(), "v1"));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal("status.inUse", error.Code);
        Assert.Contains("in use", error.Message);
        Assert.Equal("?version=v1", Assert.Single(handler.Requests).Query);
    }

    [Fact]
    public async Task Settings_catalog_client_sends_cascade_choice_payloads()
    {
        var projectId = Guid.NewGuid();
        var fieldId = Guid.NewGuid();
        var taskTypeId = Guid.NewGuid();
        var enumId = Guid.NewGuid();
        var linkId = Guid.NewGuid();
        var oldValueId = Guid.NewGuid();
        var newValueId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        StubHandler? handler = null;
        handler = new StubHandler((method, _) =>
        {
            Assert.Equal("PATCH", method);
            var path = handler!.Requests[^1].Path;
            if (path.Contains("/fields/", StringComparison.Ordinal))
            {
                return JsonResponse($$"""{"id":"{{fieldId}}","name":"Priority","type":"enum","multiple":false,"enumId":"{{enumId}}","version":"v2"}""");
            }

            if (path.Contains("/task-types/", StringComparison.Ordinal))
            {
                return JsonResponse($$"""{"id":"{{taskTypeId}}","name":"Task","description":"","statusSetId":"{{Guid.NewGuid()}}","fields":[],"version":"v2","affectedTasks":2}""");
            }

            if (path.Contains("/enums/", StringComparison.Ordinal))
            {
                return JsonResponse($$"""{"id":"{{enumId}}","name":"Priority","values":[{"id":"{{targetId}}","name":"High"}],"version":"v2","affectedTasks":2}""");
            }

            if (path.Contains("/link-types/", StringComparison.Ordinal))
            {
                return JsonResponse($$"""{"id":"{{linkId}}","name":"Blocks","outwardName":"relates to","inwardName":"relates to","allowCycles":false,"hierarchical":false,"isSymmetric":true,"version":"v2"}""");
            }

            throw new Xunit.Sdk.XunitException($"Unexpected request {path}");
        });
        var client = CreateClient(handler, "control-token");
        const string workspace = "TaskerNew";
        JsonElement Body()
        {
            var body = handler.Requests[^1].Body;
            Assert.NotNull(body);
            using var document = JsonDocument.Parse(body!);
            return document.RootElement.Clone();
        }

        await client.UpdateFieldAsync(
            workspace,
            projectId,
            fieldId,
            new TaskerSettingsFieldEdit(
                "Priority",
                "enum",
                false,
                enumId,
                new TaskerSettingsFieldChangeChoice(
                    true,
                    "keepFirst",
                    [new TaskerSettingsFieldMapping(oldValueId.ToString("D"), newValueId.ToString("D"))])),
            "v1");
        var body = Body();
        Assert.Equal("v1", body.GetProperty("version").GetString());
        var choice = body.GetProperty("choice");
        Assert.True(choice.GetProperty("clearUnconvertible").GetBoolean());
        Assert.Equal("keepFirst", choice.GetProperty("several").GetString());
        var mapping = Assert.Single(choice.GetProperty("mapping").EnumerateArray());
        Assert.Equal(oldValueId.ToString("D"), mapping.GetProperty("from").GetString());
        Assert.Equal(newValueId.ToString("D"), mapping.GetProperty("to").GetString());

        await client.UpdateTaskTypeAsync(
            workspace,
            projectId,
            taskTypeId,
            new TaskerSettingsTaskTypeEdit("Task", "", Guid.NewGuid(), [], "keep"),
            "v1");
        body = Body();
        Assert.Equal("keep", body.GetProperty("removedFields").GetString());
        Assert.Equal("v1", body.GetProperty("version").GetString());

        await client.UpdateEnumAsync(
            workspace,
            projectId,
            enumId,
            new TaskerSettingsEnumEdit(
                "Priority",
                [new TaskerSettingsEnumValueEdit(targetId, "High")],
                new TaskerSettingsEnumRemoval(false, targetId)),
            "v1");
        body = Body();
        var removed = body.GetProperty("removed");
        Assert.False(removed.GetProperty("clear").GetBoolean());
        Assert.Equal(targetId, removed.GetProperty("reassignTo").GetGuid());
        Assert.Equal("v1", body.GetProperty("version").GetString());

        await client.UpdateEnumAsync(
            workspace,
            projectId,
            enumId,
            new TaskerSettingsEnumEdit(
                "Priority",
                [new TaskerSettingsEnumValueEdit(targetId, "High")],
                new TaskerSettingsEnumRemoval(true)),
            "v2");
        removed = Body().GetProperty("removed");
        Assert.True(removed.GetProperty("clear").GetBoolean());
        Assert.Equal(JsonValueKind.Null, removed.GetProperty("reassignTo").ValueKind);

        var updatedLink = await client.UpdateLinkTypeAsync(
            workspace,
            projectId,
            linkId,
            new TaskerSettingsLinkTypeEdit("Blocks", "relates to", "", false, false),
            "v1");
        Assert.True(updatedLink.IsSymmetric);
        Assert.Equal("relates to", Body().GetProperty("inwardName").GetString());
        Assert.Equal("relates to", updatedLink.InwardName);
    }

    [Fact]
    public async Task Task_query_posts_server_filters_sort_and_query_with_pagination()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var statusId = Guid.Parse("11111111-aaaa-aaaa-aaaa-111111111111");
        var typeId = Guid.Parse("77777777-1111-1111-1111-777777777777");
        var seriesId = Guid.Parse("44444444-dddd-dddd-dddd-444444444444");
        var taskId = Guid.Parse("55555555-eeee-eeee-eeee-555555555555");
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString() ?? string.Empty;
            var variables = document.RootElement.GetProperty("variables");
            Assert.Contains("query Tasks", query);
            Assert.Contains("tasks(statusIds: $statusIds, typeIds: $typeIds, seriesIds: $seriesIds, search: $search, field: $field, sort: $sort, query: $query", query);
            Assert.Equal("needle", variables.GetProperty("search").GetString());
            Assert.Equal([statusId], variables.GetProperty("statusIds").EnumerateArray().Select(item => item.GetGuid()));
            Assert.Equal([typeId], variables.GetProperty("typeIds").EnumerateArray().Select(item => item.GetGuid()));
            Assert.Equal([seriesId], variables.GetProperty("seriesIds").EnumerateArray().Select(item => item.GetGuid()));
            Assert.Equal(["Estimate>=3", "Level=high"], variables.GetProperty("field").EnumerateArray().Select(item => item.GetString()));
            Assert.Equal("-updated", variables.GetProperty("sort").GetString());
            Assert.Equal(".Field.Estimate > 3", variables.GetProperty("query").GetString());
            Assert.Equal(25, variables.GetProperty("offset").GetInt32());
            Assert.Equal(40, variables.GetProperty("limit").GetInt32());
            return JsonResponse(
                """
                {"data":{"project":{"tasks":{"totalCount":61,"offset":25,"limit":40,"data":[
                  {"id":"55555555-eeee-eeee-eeee-555555555555","title":"Filtered task","description":"Details","statusId":"11111111-aaaa-aaaa-aaaa-111111111111","typeId":"77777777-1111-1111-1111-777777777777","seriesNumbers":[],"fields":[{"fieldId":"99999999-9999-9999-9999-999999999999","values":["3"]}],"updatedAt":"2026-12-17T10:20:30.000000Z"}
                ]}}}}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var page = await client.QueryTaskListPageAsync(
            "TaskerNew",
            projectId,
            new TaskerTaskListQuery(
                "needle",
                [statusId],
                [typeId],
                [seriesId],
                ["Estimate>=3", "Level=high"],
                "-updated",
                ".Field.Estimate > 3"),
            25,
            40);

        Assert.Equal(61, page.TotalCount);
        Assert.Equal(25, page.Offset);
        Assert.Equal(40, page.Limit);
        var task = Assert.Single(page.Tasks);
        Assert.Equal(taskId, task.Id);
        Assert.Equal("Filtered task", task.Title);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Task_tree_posts_filters_and_maps_depth_repeated_children_and_parents()
    {
        var projectId = Guid.NewGuid();
        var statusId = Guid.NewGuid();
        var typeId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var rootId = Guid.NewGuid();
        var childId = Guid.NewGuid();
        var fieldId = Guid.NewGuid();
        var updatedAt = new DateTimeOffset(2026, 12, 20, 1, 0, 0, TimeSpan.Zero);
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString() ?? string.Empty;
            var variables = document.RootElement.GetProperty("variables");
            Assert.Contains("query TaskTree", query);
            Assert.Contains("taskTree(statusIds: $statusIds, typeIds: $typeIds, seriesIds: $seriesIds", query);
            Assert.Contains("topLevelCount", query);
            Assert.Contains("treeChildCount", query);
            Assert.Equal("Epic", variables.GetProperty("search").GetString());
            Assert.Equal([typeId], variables.GetProperty("typeIds").EnumerateArray().Select(item => item.GetGuid()));
            Assert.Equal(2, variables.GetProperty("offset").GetInt32());
            Assert.Equal(5, variables.GetProperty("limit").GetInt32());
            return JsonResponse(JsonSerializer.Serialize(new
            {
                data = new
                {
                    project = new
                    {
                        taskTree = new
                        {
                            totalCount = 7,
                            topLevelCount = 3,
                            offset = 2,
                            limit = 5,
                            data = new object[]
                            {
                                new
                                {
                                    id = rootId,
                                    title = "Epic",
                                    description = "Details",
                                    statusId,
                                    typeId,
                                    seriesNumbers = new[] { new { seriesId, number = 3 } },
                                    fields = new[] { new { fieldId, values = new[] { "x" } } },
                                    createdAt = updatedAt,
                                    updatedAt,
                                    depth = 0,
                                    repeated = false,
                                    treeChildCount = 2,
                                    parentIds = Array.Empty<Guid>(),
                                },
                                new
                                {
                                    id = childId,
                                    title = "Child",
                                    description = (string?)null,
                                    statusId,
                                    typeId,
                                    seriesNumbers = Array.Empty<object>(),
                                    fields = Array.Empty<object>(),
                                    createdAt = updatedAt,
                                    updatedAt,
                                    depth = 1,
                                    repeated = true,
                                    treeChildCount = 0,
                                    parentIds = new[] { rootId },
                                },
                            },
                        },
                    },
                },
            }));
        });
        await using var client = CreateClient(handler, "token");

        var page = await client.GetTaskTreeAsync(
            "TaskerNew",
            projectId,
            new TaskerTaskListQuery(Search: "Epic", TypeIds: [typeId]),
            2,
            5);

        Assert.NotNull(page);
        Assert.Equal((7, 3, 2, 5), (page!.TotalCount, page.TopLevelCount, page.Offset, page.Limit));
        Assert.Equal(2, page.Items.Count);
        var root = page.Items[0];
        Assert.Equal(rootId, root.Task.Id);
        Assert.Equal("Epic", root.Task.Title);
        Assert.Equal("Details", root.Task.Description);
        Assert.Equal("3", Assert.Single(root.Task.SeriesNumbers).Number.ToString());
        Assert.Equal(fieldId, Assert.Single(root.Task.Fields!).FieldId);
        Assert.Equal(["x"], root.Task.Fields![0].Values);
        Assert.Equal(updatedAt, root.Task.CreatedAt);
        Assert.Equal(0, root.Depth);
        Assert.False(root.Repeated);
        Assert.Equal(2, root.TreeChildCount);
        Assert.Empty(root.ParentIds);
        var child = page.Items[1];
        Assert.Equal(childId, child.Task.Id);
        Assert.Equal(1, child.Depth);
        Assert.True(child.Repeated);
        Assert.Equal(0, child.TreeChildCount);
        Assert.Equal(rootId, Assert.Single(child.ParentIds));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Task_query_analysis_posts_cursor_and_maps_errors_and_suggestions()
    {
        var projectId = Guid.Parse("6cb8f29b-d6d5-4987-a61d-745df39b1ded");
        var handler = new StubHandler((_, body) =>
        {
            using var document = JsonDocument.Parse(body!);
            var query = document.RootElement.GetProperty("query").GetString() ?? string.Empty;
            var variables = document.RootElement.GetProperty("variables");
            Assert.Contains("taskQueryAnalysis", query);
            Assert.Contains("errors { code message params { name value } start end }", query);
            Assert.Contains("suggestions { kind label insert start end caret detail }", query);
            Assert.Equal("Status", variables.GetProperty("text").GetString());
            Assert.Equal(6, variables.GetProperty("cursor").GetInt32());
            return JsonResponse(
                """
                {"data":{"project":{"taskQueryAnalysis":{
                  "valid":false,"hasSort":true,
                  "errors":[{"code":"query.expectedOperator","message":"Expected an operator","params":[{"name":"property","value":"Status"}],"start":0,"end":6}],
                  "suggestions":[{"kind":"operator","label":"==","insert":" == ","start":6,"end":6,"caret":4,"detail":"equal"}]
                }}}}
                """);
        });
        await using var client = CreateClient(handler, "token");

        var analysis = await client.AnalyzeTaskQueryAsync("TaskerNew", projectId, "Status", 6);

        Assert.NotNull(analysis);
        Assert.False(analysis.Valid);
        Assert.True(analysis.HasSort);
        var error = Assert.Single(analysis.Errors);
        Assert.Equal("query.expectedOperator", error.Code);
        Assert.Equal("Expected an operator", error.Message);
        Assert.Equal(new TaskerTaskQueryParam("property", "Status"), Assert.Single(error.Params));
        Assert.Equal(0, error.Start);
        Assert.Equal(6, error.End);
        var suggestion = Assert.Single(analysis.Suggestions);
        Assert.Equal("operator", suggestion.Kind);
        Assert.Equal("==", suggestion.Label);
        Assert.Equal(" == ", suggestion.Insert);
        Assert.Equal(6, suggestion.Start);
        Assert.Equal(6, suggestion.End);
        Assert.Equal(4, suggestion.Caret);
        Assert.Equal("equal", suggestion.Detail);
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
                control,
                request.RequestUri.Query,
                string.Join(",", request.Headers.Accept.Select(value => value.MediaType)));
            Requests.Add(captured);
            return _responder(captured.Method, body);
        }
    }

    private sealed record CapturedRequest(
        string Method,
        string Path,
        string? Body,
        string? Control,
        string Query,
        string Accept);
}
