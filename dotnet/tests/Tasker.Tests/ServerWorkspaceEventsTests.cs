using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Autofac;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Tasker.Web;
using Tasker.Web.Graph;
using Xunit;

namespace Tasker.Tests;

/// <summary>
/// Живые изменения сервера: подписка <c>workspaceChanges</c> без <c>/w</c>, обычный вход, фильтр
/// по доступным проектам, события от REST и MCP, автор изменения и отсутствие дублей.
/// </summary>
public class ServerWorkspaceEventsTests : IAsyncLifetime
{
    private sealed class EmptyModule : Module;

    private const string Password = "Passw0rd!123";

    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        var builder = TaskerWebApp.CreateBuilder<EmptyModule>(
            ["--jwtkey=test-signing-key-012345678901234567890123456789"], TaskerMode.Server);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();
        _app.MapTasker();
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        _http = new HttpClient { BaseAddress = new Uri(address), Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private string ApiBase => new Uri(_http.BaseAddress!, "/api").ToString();

    private async Task<(HttpStatusCode Status, JsonNode? Body)> Send(
        HttpMethod method, string path, string? token = null, object? body = null)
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

    private async Task<JsonNode> Ok(HttpMethod method, string path, string? token = null, object? body = null)
    {
        var (status, result) = await Send(method, path, token, body);
        Assert.True((int)status is >= 200 and < 300, $"{method} {path}: {status} {result}");
        return result ?? new JsonObject();
    }

    private static string Id(JsonNode node) => node["id"]!.GetValue<string>();

    private async Task<(string Token, string Id)> Register(string username = "owner")
    {
        var body = await Ok(HttpMethod.Post, "/api/auth/register",
            body: new { username, email = username + "@example.com", password = Password });
        return (body["accessToken"]!.GetValue<string>(), body["user"]!["id"]!.GetValue<string>());
    }

    private async Task<(string Token, string Id)> CreateUser(string ownerToken, string username)
    {
        var user = await Ok(HttpMethod.Post, "/api/users", ownerToken,
            new { username, email = username + "@example.com", password = Password, isAdmin = false });
        var login = await Ok(HttpMethod.Post, "/api/auth/login", body: new { login = username, password = Password });
        return (login["accessToken"]!.GetValue<string>(), Id(user));
    }

    private async Task<JsonNode> CreateProject(string token, string name = "Main") =>
        await Ok(HttpMethod.Post, "/api/projects", token, new { name });

    private async Task<string> SetupTaskType(string token, string projectId)
    {
        var path = $"/api/projects/{projectId}";
        var status = await Ok(HttpMethod.Post, path + "/statuses", token, new { name = "Todo", color = "#112233" });
        var set = await Ok(HttpMethod.Post, path + "/status-sets", token,
            new { name = "Set", statusIds = new[] { Id(status) } });
        var type = await Ok(HttpMethod.Post, path + "/task-types", token,
            new { name = "Task", statusSetId = Id(set) });
        return Id(type);
    }

    private async Task<JsonNode> CreateTask(string token, string projectId, string typeId, string title = "Task") =>
        await Ok(HttpMethod.Post, $"/api/projects/{projectId}/tasks", token, new { title, typeId });

    /// <summary>SSE-подписка workspaceChanges; тело запроса — как у обычного GraphQL-чтения, но с Accept: text/event-stream.</summary>
    private async Task<HttpResponseMessage> Subscribe(string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/graphql")
        {
            Content = JsonContent.Create(new
            {
                query = "subscription { workspaceChanges { entity projectId id author { key name } } }"
            })
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
    }

    private static async Task<Sse> OpenSse(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        return new Sse(response);
    }

    private static bool IsEntity(JsonNode change, string entity, string? id = null) =>
        change["entity"]!.GetValue<string>() == entity
        && (id == null || change["id"]?.GetValue<string>() == id);

    private static void AssertAuthor(JsonNode change, string key, string name)
    {
        Assert.Equal(key, change["author"]!["key"]!.GetValue<string>());
        Assert.Equal(name, change["author"]!["name"]!.GetValue<string>());
    }

    private async Task<(string Result, bool IsError)> Mcp(string token, string tool, object arguments)
    {
        var call = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = tool,
                ["arguments"] = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(arguments))
            }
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
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = body.Split('\n').First(x => x.StartsWith("data:", StringComparison.Ordinal))["data:".Length..].Trim();
        var result = JsonNode.Parse(data)!["result"]!;
        return (result["content"]![0]!["text"]!.GetValue<string>(), result["isError"]?.GetValue<bool>() ?? false);
    }

    [Fact]
    public async Task Server_subscription_requires_a_normal_sign_in_and_opens_a_stream_when_signed_in()
    {
        var (token, _) = await Register();

        // Без входа та же ошибка, что у остальных чтений сервера; до подписки не доходит.
        var (status, body) = await Send(HttpMethod.Post, "/api/graphql",
            body: new { query = "subscription { workspaceChanges { entity } }" });
        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("auth.required", body!["errors"]![0]!["extensions"]!["code"]!.GetValue<string>());

        // Вошедшему пользователю подписка открывается без /w/{key} и без отдельного адреса.
        using var response = await Subscribe(token);
        await using var sse = await OpenSse(response);
        Assert.Null(await sse.NextFor(TimeSpan.FromMilliseconds(400)));
    }

    [Fact]
    public async Task Rest_writes_are_delivered_with_the_user_author_and_only_to_project_members()
    {
        var (ownerToken, ownerId) = await Register("owner");
        var project = await CreateProject(ownerToken, "Alpha");
        var projectId = Id(project);
        var typeId = await SetupTaskType(ownerToken, projectId);

        var (guestToken, guestId) = await CreateUser(ownerToken, "guest");
        await Ok(HttpMethod.Post, $"/api/projects/{projectId}/members", ownerToken, new { userId = guestId });
        var (strangerToken, _) = await CreateUser(ownerToken, "stranger");

        // События настройки (проект, статусы, тип) — до подписки; их таймер склейки уже должен сработать.
        await Task.Delay(300);

        using var ownerResponse = await Subscribe(ownerToken);
        await using var ownerEvents = await OpenSse(ownerResponse);
        using var guestResponse = await Subscribe(guestToken);
        await using var guestEvents = await OpenSse(guestResponse);
        using var strangerResponse = await Subscribe(strangerToken);
        await using var strangerEvents = await OpenSse(strangerResponse);

        var task = await CreateTask(ownerToken, projectId, typeId, "First");
        var taskId = Id(task);

        var ownerChange = await ownerEvents.WaitFor(x => IsEntity(x, "task", taskId));
        Assert.Equal(projectId, ownerChange["projectId"]!.GetValue<string>());
        AssertAuthor(ownerChange, $"user:{ownerId}", "owner");

        var guestChange = await guestEvents.WaitFor(x => IsEntity(x, "task", taskId));
        Assert.Equal(projectId, guestChange["projectId"]!.GetValue<string>());
        AssertAuthor(guestChange, $"user:{ownerId}", "owner");

        // Одинаковые события (например, запись задачи и её полей) склеены: дубля нет.
        Assert.DoesNotContain(await ownerEvents.CollectFor(TimeSpan.FromMilliseconds(400)),
            x => IsEntity(x, "task", taskId));

        // Проект чужой: подписка открыта, но ни одного id из него не приходит.
        Assert.Null(await strangerEvents.NextFor(TimeSpan.FromMilliseconds(600)));

        var updated = await Ok(HttpMethod.Patch, $"/api/projects/{projectId}/tasks/{taskId}", ownerToken,
            new { title = "Changed", version = task["version"]!.GetValue<string>() });
        AssertAuthor(await ownerEvents.WaitFor(x => IsEntity(x, "task", taskId)), $"user:{ownerId}", "owner");
        AssertAuthor(await guestEvents.WaitFor(x => IsEntity(x, "task", taskId)), $"user:{ownerId}", "owner");
        Assert.Null(await strangerEvents.NextFor(TimeSpan.FromMilliseconds(500)));

        await Ok(HttpMethod.Delete,
            $"/api/projects/{projectId}/tasks/{taskId}?version={Uri.EscapeDataString(updated["version"]!.GetValue<string>())}",
            ownerToken);
        AssertAuthor(await ownerEvents.WaitFor(x => IsEntity(x, "task", taskId)), $"user:{ownerId}", "owner");
        AssertAuthor(await guestEvents.WaitFor(x => IsEntity(x, "task", taskId)), $"user:{ownerId}", "owner");
        Assert.Null(await strangerEvents.NextFor(TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public async Task Mcp_agent_writes_are_delivered_with_the_agent_author()
    {
        var (ownerToken, _) = await Register("owner");
        var project = await CreateProject(ownerToken, "Main");
        var projectId = Id(project);
        var typeId = await SetupTaskType(ownerToken, projectId);

        var agent = await Ok(HttpMethod.Post, "/api/agents", ownerToken, new { username = "bot" });
        var agentId = Id(agent);
        var agentToken = (await Ok(HttpMethod.Post, $"/api/agents/{agentId}/tokens", ownerToken, new { name = "test" }))["token"]!
            .GetValue<string>();
        await Ok(HttpMethod.Post, $"/api/projects/{projectId}/members", ownerToken, new { userId = agentId });

        await Task.Delay(300);

        using var response = await Subscribe(ownerToken);
        await using var events = await OpenSse(response);

        var (created, createError) = await Mcp(agentToken, "create_task", new { projectId, title = "From agent", typeId });
        Assert.False(createError, created);
        var task = JsonNode.Parse(created)!;
        var taskId = Id(task);
        var createdChange = await events.WaitFor(x => IsEntity(x, "task", taskId));
        Assert.Equal(projectId, createdChange["projectId"]!.GetValue<string>());
        AssertAuthor(createdChange, $"user:{agentId}", "bot");

        var (updated, updateError) = await Mcp(agentToken, "update_task",
            new { projectId, taskId = taskId[..8], version = task["version"]!.GetValue<string>(), title = "Changed" });
        Assert.False(updateError, updated);
        AssertAuthor(await events.WaitFor(x => IsEntity(x, "task", taskId)), $"user:{agentId}", "bot");

        var changed = JsonNode.Parse(updated)!;
        var (deleted, deleteError) = await Mcp(agentToken, "delete_task",
            new { projectId, taskId = taskId[..8], version = changed["version"]!.GetValue<string>() });
        Assert.False(deleteError, deleted);
        AssertAuthor(await events.WaitFor(x => IsEntity(x, "task", taskId)), $"user:{agentId}", "bot");
    }

    [Fact]
    public async Task Project_create_rename_delete_are_delivered_once_with_the_author()
    {
        var (ownerToken, ownerId) = await Register("owner");
        using var response = await Subscribe(ownerToken);
        await using var events = await OpenSse(response);

        var project = await CreateProject(ownerToken, "Alpha");
        var projectId = Id(project);

        var created = await events.WaitFor(x => IsEntity(x, "project", projectId));
        Assert.Equal(projectId, created["projectId"]!.GetValue<string>());
        AssertAuthor(created, $"user:{ownerId}", "owner");

        // Создание проекта — ещё и добавление создателя участником: это то же изменение проекта,
        // склеенное в одно событие, а не два подряд.
        Assert.DoesNotContain(await events.CollectFor(TimeSpan.FromMilliseconds(400)),
            x => IsEntity(x, "project", projectId));

        var renamed = await Ok(HttpMethod.Patch, $"/api/projects/{projectId}", ownerToken,
            new { name = "Renamed", version = project["version"]!.GetValue<string>() });
        var renameChange = await events.WaitFor(x => IsEntity(x, "project", projectId));
        AssertAuthor(renameChange, $"user:{ownerId}", "owner");

        await Ok(HttpMethod.Delete,
            $"/api/projects/{projectId}?version={Uri.EscapeDataString(renamed["version"]!.GetValue<string>())}", ownerToken);
        var deleteChange = await events.WaitFor(x => IsEntity(x, "project", projectId));
        Assert.Equal(projectId, deleteChange["projectId"]!.GetValue<string>());
        AssertAuthor(deleteChange, $"user:{ownerId}", "owner");
    }

    [Fact]
    public async Task Server_subscription_follows_membership_and_never_leaks_other_projects()
    {
        var (ownerToken, _) = await Register("owner");
        var alpha = await CreateProject(ownerToken, "Alpha");
        var alphaId = Id(alpha);
        var alphaType = await SetupTaskType(ownerToken, alphaId);
        var beta = await CreateProject(ownerToken, "Beta");
        var betaId = Id(beta);
        var betaType = await SetupTaskType(ownerToken, betaId);

        var (guestToken, guestId) = await CreateUser(ownerToken, "guest");
        await Task.Delay(300);

        using var guestResponse = await Subscribe(guestToken);
        await using var guestEvents = await OpenSse(guestResponse);

        // Пока не участник — проекта не видно (и событие добавления в участники ему не адресовано).
        await Ok(HttpMethod.Post, $"/api/projects/{alphaId}/members", ownerToken, new { userId = guestId });
        var added = await guestEvents.WaitFor(x => IsEntity(x, "project", alphaId));
        Assert.Equal(alphaId, added["projectId"]!.GetValue<string>());

        // Участнику приходят изменения его проекта…
        var alphaTask = await CreateTask(ownerToken, alphaId, alphaType, "In alpha");
        await guestEvents.WaitFor(x => IsEntity(x, "task", Id(alphaTask)));

        // …но не чужого (ни проект, ни его задачи).
        var betaTask = await CreateTask(ownerToken, betaId, betaType, "In beta");
        var leaked = await guestEvents.CollectFor(TimeSpan.FromMilliseconds(600));
        Assert.DoesNotContain(leaked, x => x["projectId"]?.GetValue<string>() == betaId);
        Assert.DoesNotContain(leaked, x => x["id"]?.GetValue<string>() == Id(betaTask));

        // Убрали из участников: дальнейшие изменения Alpha больше не приходят,
        // а последнее событие project даёт интерфейсу убрать проект из списка.
        await Ok(HttpMethod.Delete, $"/api/projects/{alphaId}/members/{guestId}", ownerToken);
        await guestEvents.WaitFor(x => IsEntity(x, "project", alphaId));

        var afterRemove = await CreateTask(ownerToken, alphaId, alphaType, "After removal");
        var afterLeak = await guestEvents.CollectFor(TimeSpan.FromMilliseconds(600));
        Assert.DoesNotContain(afterLeak, x => x["projectId"]?.GetValue<string>() == alphaId);
        Assert.DoesNotContain(afterLeak, x => x["id"]?.GetValue<string>() == Id(afterRemove));

        // Вернули в участники — снова приходят (доступ проверяется на каждом событии, не только при подписке).
        await Ok(HttpMethod.Post, $"/api/projects/{alphaId}/members", ownerToken, new { userId = guestId });
        await guestEvents.WaitFor(x => IsEntity(x, "project", alphaId));
        await CreateTask(ownerToken, alphaId, alphaType, "After re-add");
        var readded = await guestEvents.WaitFor(x => IsEntity(x, "task"));
        Assert.Equal(alphaId, readded["projectId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Other_project_entities_and_comments_are_delivered()
    {
        var (ownerToken, ownerId) = await Register("owner");
        var project = await CreateProject(ownerToken, "Main");
        var projectId = Id(project);
        using var response = await Subscribe(ownerToken);
        await using var events = await OpenSse(response);

        var scratch = await Ok(HttpMethod.Post, $"/api/projects/{projectId}/statuses", ownerToken,
            new { name = "Scratch", color = "#112233" });
        var statusId = Id(scratch);
        AssertAuthor(await events.WaitFor(x => IsEntity(x, "status", statusId)), $"user:{ownerId}", "owner");

        var patched = await Ok(HttpMethod.Patch, $"/api/projects/{projectId}/statuses/{statusId}", ownerToken,
            new { name = "Scratch 2", color = "#445566", version = scratch["version"]!.GetValue<string>() });
        AssertAuthor(await events.WaitFor(x => IsEntity(x, "status", statusId)), $"user:{ownerId}", "owner");

        await Ok(HttpMethod.Delete,
            $"/api/projects/{projectId}/statuses/{statusId}?version={Uri.EscapeDataString(patched["version"]!.GetValue<string>())}",
            ownerToken);
        AssertAuthor(await events.WaitFor(x => IsEntity(x, "status", statusId)), $"user:{ownerId}", "owner");

        var typeId = await SetupTaskType(ownerToken, projectId);
        var task = await CreateTask(ownerToken, projectId, typeId, "With comments");
        var taskId = Id(task);
        await events.WaitFor(x => IsEntity(x, "task", taskId));

        var comments = $"/api/projects/{projectId}/tasks/{taskId}/comments";
        var comment = await Ok(HttpMethod.Post, comments, ownerToken, new { body = "Hello" });
        var commentId = Id(comment);
        var commented = await events.WaitFor(x => IsEntity(x, "comment", commentId));
        Assert.Equal(projectId, commented["projectId"]!.GetValue<string>());
        AssertAuthor(commented, $"user:{ownerId}", "owner");

        var changed = await Ok(HttpMethod.Patch, comments + $"/{commentId}", ownerToken,
            new { body = "Hello again", version = comment["version"]!.GetValue<string>() });
        AssertAuthor(await events.WaitFor(x => IsEntity(x, "comment", commentId)), $"user:{ownerId}", "owner");

        await Ok(HttpMethod.Delete,
            comments + $"/{commentId}?version={Uri.EscapeDataString(changed["version"]!.GetValue<string>())}", ownerToken);
        AssertAuthor(await events.WaitFor(x => IsEntity(x, "comment", commentId)), $"user:{ownerId}", "owner");
    }

    [Fact]
    public async Task Batch_task_creation_is_delivered_per_task()
    {
        var (ownerToken, _) = await Register("owner");
        var project = await CreateProject(ownerToken, "Main");
        var projectId = Id(project);
        var typeId = await SetupTaskType(ownerToken, projectId);
        await Task.Delay(300);

        using var response = await Subscribe(ownerToken);
        await using var events = await OpenSse(response);

        var items = new object[]
        {
            new { externalId = "a", task = new { title = "A", typeId } },
            new { externalId = "b", task = new { title = "B", typeId } }
        };
        var result = await Ok(HttpMethod.Post, $"/api/projects/{projectId}/tasks/batch", ownerToken, new { items });
        var ids = result["items"]!.AsArray().Select(x => x!["task"]!["id"]!.GetValue<string>()).ToArray();
        Assert.Equal(2, ids.Length);

        foreach (var id in ids)
            Assert.Equal(projectId, (await events.WaitFor(x => IsEntity(x, "task", id)))["projectId"]!.GetValue<string>());

        // Пачка со связью проходит через ApplyMixedBatch (добавленные и обновлённые задачи) — событие на каждую.
        var (linkTypesStatus, linkTypes) = await GraphReads.Get(_http, ApiBase, $"/projects/{projectId}/link-types", ownerToken);
        Assert.Equal(HttpStatusCode.OK, linkTypesStatus);
        var blocksId = linkTypes!["data"]!.AsArray()
            .Single(x => x!["name"]!.GetValue<string>() == "Blocks")!["id"]!.GetValue<string>();
        var linkedItems = new object[]
        {
            new
            {
                @ref = "source", task = new { title = "Linked source", typeId },
                links = new[] { new { typeId = blocksId, @ref = "target" } }
            },
            new { @ref = "target", task = new { title = "Linked target", typeId } }
        };
        var linked = await Ok(HttpMethod.Post, $"/api/projects/{projectId}/tasks/batch", ownerToken, new { items = linkedItems });
        var linkedIds = linked["items"]!.AsArray().Select(x => x!["task"]!["id"]!.GetValue<string>()).ToArray();
        Assert.Equal(2, linkedIds.Length);
        foreach (var id in linkedIds)
            Assert.Equal(projectId, (await events.WaitFor(x => IsEntity(x, "task", id)))["projectId"]!.GetValue<string>());
    }

    /// <summary>Читает SSE-поток в фоне в канал: ожидание с таймаутом не ломает сам поток.</summary>
    private sealed class Sse : IAsyncDisposable
    {
        private readonly Channel<JsonNode> _changes = Channel.CreateUnbounded<JsonNode>();
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _pump;

        public Sse(HttpResponseMessage response)
        {
            _pump = Task.Run(async () =>
            {
                try
                {
                    await using var stream = await response.Content.ReadAsStreamAsync(_stop.Token);
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    while (true)
                    {
                        var line = await reader.ReadLineAsync(_stop.Token);
                        if (line == null)
                            break;
                        if (!line.StartsWith("data:", StringComparison.Ordinal) || line.Length <= "data:".Length)
                            continue;
                        var payload = JsonNode.Parse(line["data:".Length..].Trim());
                        if (payload?["data"]?["workspaceChanges"] is { } change)
                            _changes.Writer.TryWrite(change.DeepClone());
                    }
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    _changes.Writer.TryComplete();
                }
            });
        }

        public async Task<JsonNode> WaitFor(Func<JsonNode, bool> match, int seconds = 20)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            while (true)
            {
                JsonNode change;
                try
                {
                    change = await _changes.Reader.ReadAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    throw new TimeoutException("No matching workspaceChange arrived");
                }
                catch (ChannelClosedException)
                {
                    throw new EndOfStreamException("The workspaceChanges stream ended");
                }

                if (match(change))
                    return change;
            }
        }

        public async Task<JsonNode?> NextFor(TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            try
            {
                return await _changes.Reader.ReadAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (ChannelClosedException)
            {
                return null;
            }
        }

        /// <summary>Все события, пришедшие до паузы длиной <paramref name="quiet"/>.</summary>
        public async Task<List<JsonNode>> CollectFor(TimeSpan quiet)
        {
            var seen = new List<JsonNode>();
            while (await NextFor(quiet) is { } change)
                seen.Add(change);
            return seen;
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            try
            {
                await _pump;
            }
            catch
            {
                // Поток оборван при закрытии подписки.
            }
            _stop.Dispose();
            _changes.Writer.TryComplete();
        }
    }
}
