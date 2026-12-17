using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Tasker.Desktop.Services;

/// <summary>
/// Read-only HTTP client for the local Tasker daemon: daemon status plus the workspace GraphQL API.
/// Mirrors the endpoints used by the macOS TaskerAPI client; writes are intentionally absent.
/// </summary>
public sealed class TaskerDaemonClient : ITaskerDaemonClient
{
    public const string ControlHeader = "X-Tasker-Control";
    private const int PageSize = 100;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly MediaTypeHeaderValue JsonMediaType = new("application/json") { CharSet = "utf-8" };

    private readonly HttpClient _http;
    private readonly string _controlToken;

    public TaskerDaemonClient(HttpClient http, string controlToken)
    {
        _http = http;
        _controlToken = controlToken;
    }

    public static TaskerDaemonClient Create(TaskerDaemonInfo info)
    {
        var http = new HttpClient
        {
            BaseAddress = new Uri($"http://127.0.0.1:{info.Port}/"),
            Timeout = TimeSpan.FromSeconds(5),
        };
        return new TaskerDaemonClient(http, info.Token);
    }

    public async Task<TaskerDaemonStatus?> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "daemon/status");
        request.Headers.TryAddWithoutValidation(ControlHeader, _controlToken);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<TaskerDaemonStatus>(json, JsonOptions);
    }

    public async Task<IReadOnlyList<TaskerProjectSummary>> GetProjectsAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default)
    {
        var result = new List<TaskerProjectSummary>();
        while (true)
        {
            var page = await QueryProjectsPageAsync(workspaceKey, result.Count, PageSize, cancellationToken)
                .ConfigureAwait(false);
            result.AddRange(page.Data.Select(item => new TaskerProjectSummary(item.Id, item.Name, item.Version)));
            if (result.Count >= page.TotalCount || page.Data.Length == 0)
            {
                break;
            }
        }

        return result;
    }

    public async Task<TaskerProjectDetails?> GetProjectAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var boards = new List<TaskerBoardSummary>();
        ProjectPayload? first = null;
        var totalBoards = 0;
        do
        {
            var payload = await QueryProjectAsync(workspaceKey, projectId, boards.Count, PageSize, cancellationToken)
                .ConfigureAwait(false);
            if (payload is null)
            {
                return null;
            }

            first ??= payload;
            totalBoards = payload.Boards.TotalCount;
            boards.AddRange(payload.Boards.Data.Select(item => new TaskerBoardSummary(item.Id, item.Name)));
            if (payload.Boards.Data.Length == 0)
            {
                break;
            }
        }
        while (boards.Count < totalBoards);

        return new TaskerProjectDetails(
            first.Id,
            first.Name,
            first.Version,
            new TaskerProjectStats(
                first.Stats.Tasks,
                first.Stats.Boards,
                first.Stats.Statuses,
                first.Stats.StatusSets,
                first.Stats.TaskTypes,
                first.Stats.Series,
                first.Stats.LinkTypes),
            boards);
    }

    private async Task<ProjectsPagePayload> QueryProjectsPageAsync(
        string workspaceKey,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        const string query = """
            query Projects($offset: Int, $limit: Int) {
              projects(offset: $offset, limit: $limit) {
                totalCount
                offset
                limit
                data { id name version }
              }
            }
            """;
        var data = await PostGraphQlAsync<ProjectsEnvelope>(
            workspaceKey,
            query,
            new { offset, limit },
            cancellationToken).ConfigureAwait(false);
        return data.Projects;
    }

    private async Task<ProjectPayload?> QueryProjectAsync(
        string workspaceKey,
        Guid projectId,
        int boardsOffset,
        int boardsLimit,
        CancellationToken cancellationToken)
    {
        const string query = """
            query Project($id: UUID!, $boardsOffset: Int!, $boardsLimit: Int!) {
              project(id: $id) {
                id
                name
                version
                stats { tasks boards statuses statusSets taskTypes series linkTypes }
                boards(offset: $boardsOffset, limit: $boardsLimit) {
                  totalCount
                  offset
                  limit
                  data { id name }
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<ProjectEnvelope>(
            workspaceKey,
            query,
            new { id = projectId, boardsOffset, boardsLimit },
            cancellationToken).ConfigureAwait(false);
        return data.Project;
    }

    private async Task<T> PostGraphQlAsync<T>(
        string workspaceKey,
        string query,
        object variables,
        CancellationToken cancellationToken)
        where T : class
    {
        var requestJson = JsonSerializer.Serialize(new GraphQlRequest(query, variables), JsonOptions);
        using var content = new StringContent(requestJson, Encoding.UTF8);
        content.Headers.ContentType = JsonMediaType;
        using var response = await _http.PostAsync(
            $"w/{Uri.EscapeDataString(workspaceKey)}/api/graphql",
            content,
            cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new TaskerApiException($"GraphQL HTTP {(int)response.StatusCode}: {text}");
        }

        GraphQlResponse<T>? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<GraphQlResponse<T>>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new TaskerApiException("GraphQL returned invalid JSON: " + exception.Message);
        }

        if (envelope?.Errors is { Length: > 0 } errors)
        {
            throw new TaskerApiException(string.Join("; ", errors.Select(error => error.Message)));
        }

        if (envelope?.Data is null)
        {
            throw new TaskerApiException("GraphQL response has no data");
        }

        return envelope.Data;
    }

    public ValueTask DisposeAsync()
    {
        _http.Dispose();
        return ValueTask.CompletedTask;
    }

    private sealed record GraphQlRequest(string Query, object Variables);

    private sealed record GraphQlResponse<T>(T? Data, GraphQlError[]? Errors)
        where T : class;

    private sealed record GraphQlError(string Message);

    private sealed record ProjectsEnvelope(ProjectsPagePayload Projects);

    private sealed record ProjectsPagePayload(int TotalCount, int Offset, int Limit, ProjectPayload[] Data);

    private sealed record ProjectEnvelope(ProjectPayload? Project);

    private sealed record ProjectPayload(
        Guid Id,
        string Name,
        string? Version,
        ProjectStatsPayload Stats,
        BoardsPagePayload Boards);

    private sealed record ProjectStatsPayload(
        int Tasks,
        int Boards,
        int Statuses,
        int StatusSets,
        int TaskTypes,
        int Series,
        int LinkTypes);

    private sealed record BoardsPagePayload(int TotalCount, int Offset, int Limit, BoardPayload[] Data);

    private sealed record BoardPayload(Guid Id, string Name);
}
