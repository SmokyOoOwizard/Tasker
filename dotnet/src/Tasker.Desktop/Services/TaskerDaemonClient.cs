using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tasker.Desktop.Services;

/// <summary>
/// HTTP client for the local Tasker daemon: daemon status, workspace GraphQL reads and the REST
/// mutations used by the task card (status/content and comments).
/// </summary>
public sealed class TaskerDaemonClient : ITaskerDaemonClient
{
    public const string ControlHeader = "X-Tasker-Control";
    private const int PageSize = 100;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly MediaTypeHeaderValue JsonMediaType = new("application/json") { CharSet = "utf-8" };

    private readonly HttpClient _http;
    private readonly HttpClient _streamHttp;
    private readonly string _controlToken;
    private readonly TimeSpan _liveIdleTimeout;

    /// <summary>The daemon sends an SSE ping every 20 s; three missed pings mean a dead stream.</summary>
    private static readonly TimeSpan DefaultLiveIdleTimeout = TimeSpan.FromSeconds(60);

    public TaskerDaemonClient(
        HttpClient http,
        string controlToken,
        HttpClient? streamHttp = null,
        TimeSpan? liveIdleTimeout = null)
    {
        _http = http;
        _streamHttp = streamHttp ?? http;
        _controlToken = controlToken;
        _liveIdleTimeout = liveIdleTimeout ?? DefaultLiveIdleTimeout;
    }

    public static TaskerDaemonClient Create(TaskerDaemonInfo info)
    {
        var baseAddress = new Uri($"http://127.0.0.1:{info.Port}/");
        var http = new HttpClient
        {
            BaseAddress = baseAddress,
            Timeout = TimeSpan.FromSeconds(5),
        };
        var streamHttp = new HttpClient
        {
            BaseAddress = baseAddress,
            Timeout = Timeout.InfiniteTimeSpan,
        };
        return new TaskerDaemonClient(http, info.Token, streamHttp);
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

    public async Task<TaskerTaskListData> GetTaskListAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var (statuses, statusSets, series) = await QueryTaskListVocabularyAsync(
            workspaceKey, projectId, cancellationToken).ConfigureAwait(false);

        var tasks = new List<TaskerTaskSummary>();
        var totalCount = 0;
        while (true)
        {
            var page = await QueryTasksPageAsync(workspaceKey, projectId, tasks.Count, PageSize, cancellationToken)
                .ConfigureAwait(false);
            totalCount = page.TotalCount;
            tasks.AddRange(page.Data.Select(MapTaskSummary));
            if (tasks.Count >= page.TotalCount || page.Data.Length == 0)
            {
                break;
            }
        }

        return new TaskerTaskListData(statuses, statusSets, series, tasks, totalCount);
    }

    public async Task<TaskerTaskListData> GetTaskListFirstPageAsync(
        string workspaceKey,
        Guid projectId,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
        {
            limit = PageSize;
        }

        var (statuses, statusSets, series) = await QueryTaskListVocabularyAsync(
            workspaceKey, projectId, cancellationToken).ConfigureAwait(false);
        var page = await QueryTasksPageAsync(workspaceKey, projectId, 0, limit, cancellationToken).ConfigureAwait(false);
        return new TaskerTaskListData(
            statuses,
            statusSets,
            series,
            page.Data.Select(MapTaskSummary).ToArray(),
            page.TotalCount);
    }

    public async Task<TaskerTaskListPage> GetTaskListPageAsync(
        string workspaceKey,
        Guid projectId,
        int offset,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (offset < 0)
        {
            offset = 0;
        }

        if (limit <= 0)
        {
            limit = PageSize;
        }

        var page = await QueryTasksPageAsync(workspaceKey, projectId, offset, limit, cancellationToken).ConfigureAwait(false);
        return new TaskerTaskListPage(
            page.Data.Select(MapTaskSummary).ToArray(),
            page.TotalCount,
            offset,
            limit);
    }

    public async Task<TaskerTaskListData> QueryTaskListFirstPageAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
        {
            limit = PageSize;
        }

        var (statuses, statusSets, series) = await QueryTaskListVocabularyAsync(
            workspaceKey, projectId, cancellationToken).ConfigureAwait(false);
        var page = await QueryTasksPageAsync(workspaceKey, projectId, 0, limit, cancellationToken, query)
            .ConfigureAwait(false);
        return new TaskerTaskListData(
            statuses,
            statusSets,
            series,
            page.Data.Select(MapTaskSummary).ToArray(),
            page.TotalCount);
    }

    public async Task<TaskerTaskListPage> QueryTaskListPageAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int offset,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (offset < 0)
        {
            offset = 0;
        }

        if (limit <= 0)
        {
            limit = PageSize;
        }

        var page = await QueryTasksPageAsync(workspaceKey, projectId, offset, limit, cancellationToken, query)
            .ConfigureAwait(false);
        return new TaskerTaskListPage(
            page.Data.Select(MapTaskSummary).ToArray(),
            page.TotalCount,
            offset,
            limit);
    }

    public async Task<TaskerTaskTreePage?> GetTaskTreeAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery query,
        int offset,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (offset < 0)
        {
            offset = 0;
        }

        if (limit <= 0)
        {
            limit = 500;
        }

        var page = await QueryTaskTreePageAsync(workspaceKey, projectId, query, offset, limit, cancellationToken)
            .ConfigureAwait(false);
        if (page is null)
        {
            return null;
        }

        return new TaskerTaskTreePage(
            page.Data
                .Select(item => new TaskerTaskTreeItem(
                    new TaskerTaskSummary(
                        item.Id,
                        item.Title,
                        item.StatusId,
                        item.TypeId,
                        item.SeriesNumbers
                            .Select(number => new TaskerSeriesNumber(number.SeriesId, number.Number))
                            .ToArray(),
                        item.UpdatedAt,
                        item.Description,
                        item.Fields?
                            .Select(field => new TaskerTaskFieldSummary(field.FieldId, field.Values))
                            .ToArray(),
                        CreatedAt: item.CreatedAt),
                    item.Depth,
                    item.Repeated,
                    item.TreeChildCount,
                    item.ParentIds ?? []))
                .ToArray(),
            page.TotalCount,
            page.TopLevelCount,
            page.Offset,
            page.Limit);
    }

    private async Task<TaskTreePagePayload?> QueryTaskTreePageAsync(
        string workspaceKey,
        Guid projectId,
        TaskerTaskListQuery criteria,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        const string query = """
            query TaskTree($id: UUID!, $offset: Int!, $limit: Int!, $statusIds: [UUID!], $typeIds: [UUID!], $seriesIds: [UUID!], $search: String, $field: [String!], $sort: String, $query: String) {
              project(id: $id) {
                taskTree(statusIds: $statusIds, typeIds: $typeIds, seriesIds: $seriesIds, search: $search, field: $field, sort: $sort, query: $query, offset: $offset, limit: $limit) {
                  totalCount
                  topLevelCount
                  offset
                  limit
                  data {
                    id
                    title
                    description
                    statusId
                    typeId
                    seriesNumbers { seriesId number }
                    fields { fieldId values }
                    createdAt
                    updatedAt
                    depth
                    repeated
                    treeChildCount
                    parentIds
                  }
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<TaskTreeEnvelope>(
            workspaceKey,
            query,
            new
            {
                id = projectId,
                offset,
                limit,
                statusIds = criteria.StatusIds?.ToArray(),
                typeIds = criteria.TypeIds?.ToArray(),
                seriesIds = criteria.SeriesIds?.ToArray(),
                search = criteria.Search,
                field = criteria.FieldFilters?.ToArray(),
                sort = criteria.Sort,
                query = criteria.Query,
            },
            cancellationToken).ConfigureAwait(false);
        return data.Project?.TaskTree ?? throw new TaskerApiException("The project was not found in the workspace response");
    }

    public async Task<TaskerTaskQueryAnalysis?> AnalyzeTaskQueryAsync(
        string workspaceKey,
        Guid projectId,
        string text,
        int? cursor = null,
        CancellationToken cancellationToken = default)
    {
        const string query = """
            query TaskQueryAnalysis($projectId: UUID!, $text: String!, $cursor: Int) {
              project(id: $projectId) {
                taskQueryAnalysis(text: $text, cursor: $cursor) {
                  valid
                  hasSort
                  errors { code message params { name value } start end }
                  suggestions { kind label insert start end caret detail }
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<TaskQueryAnalysisEnvelope>(
            workspaceKey,
            query,
            new { projectId, text, cursor },
            cancellationToken).ConfigureAwait(false);
        var analysis = data.Project?.TaskQueryAnalysis;
        if (analysis is null)
        {
            return null;
        }

        return new TaskerTaskQueryAnalysis(
            analysis.Valid,
            analysis.HasSort,
            (analysis.Errors ?? [])
                .Select(error => new TaskerTaskQueryError(
                    error.Code,
                    error.Message,
                    (error.Params ?? [])
                        .Select(parameter => new TaskerTaskQueryParam(parameter.Name, parameter.Value))
                        .ToArray(),
                    error.Start,
                    error.End))
                .ToArray(),
            (analysis.Suggestions ?? [])
                .Select(suggestion => new TaskerTaskQuerySuggestion(
                    suggestion.Kind,
                    suggestion.Label,
                    suggestion.Insert,
                    suggestion.Start,
                    suggestion.End,
                    suggestion.Caret,
                    suggestion.Detail))
                .ToArray());
    }

    public async IAsyncEnumerable<TaskerLiveEvent> WatchWorkspaceChangesAsync(
        string workspaceKey,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        const string query = """
            subscription WorkspaceChanges {
              workspaceChanges {
                entity
                projectId
                id
                author { key name }
              }
            }
            """;
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/graphql";
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        var payload = JsonSerializer.Serialize(new GraphQlRequest(query, new { }), JsonOptions);
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        idleCts.CancelAfter(_liveIdleTimeout);
        using var response = await _streamHttp.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            idleCts.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var errorText = await response.Content.ReadAsStringAsync(idleCts.Token).ConfigureAwait(false);
            throw CreateApiException(response.StatusCode, errorText);
        }

        if (!string.Equals(
                response.Content.Headers.ContentType?.MediaType,
                "text/event-stream",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new TaskerApiException("The workspace changes subscription did not return an event stream");
        }

        yield return TaskerLiveEvent.Connected();

        await using var stream = await response.Content.ReadAsStreamAsync(idleCts.Token).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var parser = new ServerSentEventParser();
        var buffer = new char[1024];
        while (true)
        {
            // Any received characters, including the server's ": ping" heartbeat comments,
            // reset the idle timer. A stream silent for longer than the timeout is abandoned
            // with an OperationCanceledException that is not the caller's cancellation, so the
            // reconnect loop treats it as a failure and polling covers the gap.
            idleCts.CancelAfter(_liveIdleTimeout);
            var read = await reader.ReadAsync(buffer.AsMemory(), idleCts.Token).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            foreach (var message in parser.Feed(buffer.AsSpan(0, read)))
            {
                if (message.Event == "complete")
                {
                    yield break;
                }

                if (message.Event == "error")
                {
                    throw new TaskerApiException("The workspace changes subscription returned an error");
                }

                if (message.Event == "next" &&
                    WorkspaceChangeMessageParser.TryParse(message.Data, out var change) &&
                    change is not null)
                {
                    yield return TaskerLiveEvent.ForChange(change);
                }
            }
        }

        throw new IOException("The workspace changes event stream ended");
    }

    private async Task<(List<TaskerStatusSummary> Statuses, List<TaskerStatusSetSummary> StatusSets, List<TaskerSeriesSummary> Series)>
        QueryTaskListVocabularyAsync(
            string workspaceKey,
            Guid projectId,
            CancellationToken cancellationToken)
    {
        var statuses = new List<TaskerStatusSummary>();
        while (true)
        {
            var page = await QueryStatusesPageAsync(workspaceKey, projectId, statuses.Count, PageSize, cancellationToken)
                .ConfigureAwait(false);
            statuses.AddRange(page.Data.Select(item => new TaskerStatusSummary(item.Id, item.Name, item.Color, item.Icon)));
            if (statuses.Count >= page.TotalCount || page.Data.Length == 0)
            {
                break;
            }
        }

        var statusSets = new List<TaskerStatusSetSummary>();
        while (true)
        {
            var page = await QueryStatusSetsPageAsync(workspaceKey, projectId, statusSets.Count, PageSize, cancellationToken)
                .ConfigureAwait(false);
            statusSets.AddRange(page.Data.Select(item =>
                new TaskerStatusSetSummary(item.Id, item.Name, item.StatusIds)));
            if (statusSets.Count >= page.TotalCount || page.Data.Length == 0)
            {
                break;
            }
        }

        var series = new List<TaskerSeriesSummary>();
        while (true)
        {
            var page = await QuerySeriesPageAsync(workspaceKey, projectId, series.Count, PageSize, cancellationToken)
                .ConfigureAwait(false);
            series.AddRange(page.Data.Select(item => new TaskerSeriesSummary(item.Id, item.Name, item.Prefix)));
            if (series.Count >= page.TotalCount || page.Data.Length == 0)
            {
                break;
            }
        }

        return (statuses, statusSets, series);
    }

    private static TaskerTaskSummary MapTaskSummary(TaskPayload item)
    {
        return new TaskerTaskSummary(
            item.Id,
            item.Title,
            item.StatusId,
            item.TypeId,
            item.SeriesNumbers
                .Select(number => new TaskerSeriesNumber(number.SeriesId, number.Number))
                .ToArray(),
            item.UpdatedAt,
            item.Description,
            item.Fields?
                .Select(field => new TaskerTaskFieldSummary(field.FieldId, field.Values))
                .ToArray(),
            CreatedAt: item.CreatedAt);
    }

    public async Task<TaskerBoardData?> GetBoardAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        CancellationToken cancellationToken = default)
    {
        return await LoadBoardAsync(
            workspaceKey,
            projectId,
            boardId,
            columnLimit: null,
            query: null,
            fetchAllTasks: true,
            cancellationToken).ConfigureAwait(false);
    }

    public Task<TaskerBoardData?> GetBoardPageAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        int columnLimit,
        string? query,
        CancellationToken cancellationToken = default)
    {
        return LoadBoardAsync(
            workspaceKey,
            projectId,
            boardId,
            Math.Max(1, columnLimit),
            NormalizeBoardQuery(query),
            fetchAllTasks: false,
            cancellationToken);
    }

    public Task<TaskerBoardData?> GetBoardInfoAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        CancellationToken cancellationToken = default)
    {
        return LoadBoardAsync(
            workspaceKey,
            projectId,
            boardId,
            columnLimit: null,
            query: null,
            fetchAllTasks: false,
            cancellationToken);
    }

    public async Task<TaskerBoardColumnPage> GetBoardColumnTasksAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        Guid columnId,
        string? query,
        int offset,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var page = await QueryBoardColumnTasksPageAsync(
            workspaceKey,
            projectId,
            boardId,
            columnId,
            NormalizeBoardQuery(query),
            offset,
            Math.Max(1, limit),
            cancellationToken).ConfigureAwait(false);
        if (page is null)
        {
            throw new TaskerApiException(
                $"The board column {columnId} was not found in the project response");
        }

        return new TaskerBoardColumnPage(
            page.Data.Select(MapBoardTask).ToArray(),
            page.TotalCount,
            offset,
            limit);
    }

    public async Task<int> GetProjectTaskCountAsync(
        string workspaceKey,
        Guid projectId,
        IReadOnlyList<Guid> typeIds,
        CancellationToken cancellationToken = default)
    {
        const string query = """
            query ProjectTaskCount($projectId: UUID!, $typeIds: [UUID!]) {
              project(id: $projectId) {
                tasks(typeIds: $typeIds, offset: 0, limit: 1) {
                  totalCount
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<TaskCountEnvelope>(
            workspaceKey,
            query,
            new { projectId, typeIds = typeIds.ToArray() },
            cancellationToken).ConfigureAwait(false);
        return data.Project?.Tasks?.TotalCount ?? 0;
    }

    public async Task<TaskerBoardColumnPage> GetProjectTasksByTypesAsync(
        string workspaceKey,
        Guid projectId,
        IReadOnlyList<Guid> typeIds,
        int offset,
        int limit,
        CancellationToken cancellationToken = default)
    {
        const string query = """
            query ProjectTasksByTypes($projectId: UUID!, $typeIds: [UUID!], $offset: Int!, $limit: Int!) {
              project(id: $projectId) {
                tasks(typeIds: $typeIds, offset: $offset, limit: $limit, descriptionLength: 0) {
                  totalCount
                  offset
                  limit
                  data {
                    id
                    title
                    statusId
                    typeId
                    seriesNumbers { seriesId number }
                    createdAt
                    updatedAt
                    version
                  }
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<TasksEnvelope>(
            workspaceKey,
            query,
            new { projectId, typeIds = typeIds.ToArray(), offset, limit },
            cancellationToken).ConfigureAwait(false);
        var page = data.Project?.Tasks
            ?? throw new TaskerApiException("The project was not found in the workspace response");
        return new TaskerBoardColumnPage(
            page.Data.Select(MapBoardTask).ToArray(),
            page.TotalCount,
            offset,
            limit);
    }

    public async Task<TaskerBoardSummary> CreateBoardAsync(
        string workspaceKey,
        Guid projectId,
        TaskerBoardDraft draft,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId:D}/boards";
        var saved = await SendJsonAsync<BoardSavedPayload>(
            HttpMethod.Post,
            path,
            new CreateBoardRequest(
                draft.Name,
                draft.StatusSetIds.ToArray(),
                draft.Columns.Select(BuildBoardColumnInput).ToArray()),
            cancellationToken).ConfigureAwait(false);
        return new TaskerBoardSummary(saved.Id, saved.Name);
    }

    public async Task<TaskerBoardSummary> UpdateBoardAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        TaskerBoardDraft draft,
        string version,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId:D}/boards/{boardId:D}";
        var saved = await SendJsonAsync<BoardSavedPayload>(
            HttpMethod.Patch,
            path,
            new UpdateBoardRequest(
                draft.Name,
                draft.StatusSetIds.ToArray(),
                draft.Columns.Select(BuildBoardColumnInput).ToArray(),
                version),
            cancellationToken).ConfigureAwait(false);
        return new TaskerBoardSummary(saved.Id, saved.Name);
    }

    public async Task DeleteBoardAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId:D}/boards/{boardId:D}" +
                   $"?version={Uri.EscapeDataString(version)}";
        using var response = await _http.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw CreateApiException(response.StatusCode, text);
        }
    }

    private static BoardColumnInputRequest BuildBoardColumnInput(TaskerBoardColumnDraft column)
    {
        return new BoardColumnInputRequest(
            column.Id,
            column.Name,
            column.StatusIds.ToArray(),
            column.DropStatuses.ToDictionary(
                pair => pair.Key.ToString("D"),
                pair => pair.Value.ToString("D")),
            NormalizeBoardQuery(column.Query));
    }

    private static string? NormalizeBoardQuery(string? query)
    {
        var trimmed = query?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private async Task<TaskerBoardData?> LoadBoardAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        int? columnLimit,
        string? query,
        bool fetchAllTasks,
        CancellationToken cancellationToken)
    {
        var board = await QueryBoardAsync(workspaceKey, projectId, boardId, cancellationToken)
            .ConfigureAwait(false);
        if (board is null)
        {
            return null;
        }

        var columns = new List<TaskerBoardColumnData>();
        foreach (var column in board.Columns)
        {
            var tasks = new List<TaskerTaskSummary>();
            var total = 0;
            if (fetchAllTasks || columnLimit is int)
            {
                var pageLimit = fetchAllTasks ? PageSize : columnLimit!.Value;
                while (true)
                {
                    var page = await QueryBoardColumnTasksPageAsync(
                        workspaceKey,
                        projectId,
                        boardId,
                        column.Id,
                        query,
                        tasks.Count,
                        pageLimit,
                        cancellationToken).ConfigureAwait(false);
                    if (page is null)
                    {
                        throw new TaskerApiException(
                            $"The board column {column.Id} was not found in the project response");
                    }

                    total = page.TotalCount;
                    tasks.AddRange(page.Data.Select(MapBoardTask));
                    if (!fetchAllTasks || tasks.Count >= page.TotalCount || page.Data.Length == 0)
                    {
                        break;
                    }
                }
            }

            columns.Add(new TaskerBoardColumnData(
                column.Id,
                column.Name,
                column.StatusIds,
                column.Query,
                tasks,
                column.DropStatuses?
                    .Select(drop => new TaskerBoardDropStatus(drop.StatusSetId, drop.StatusId))
                    .ToArray() ?? [],
                total));
        }

        return new TaskerBoardData(
            board.Id,
            board.ProjectId,
            board.Name,
            board.StatusSetIds,
            columns,
            board.Version ?? string.Empty);
    }

    private static TaskerTaskSummary MapBoardTask(TaskPayload item)
    {
        return new TaskerTaskSummary(
            item.Id,
            item.Title,
            item.StatusId,
            item.TypeId,
            item.SeriesNumbers
                .Select(number => new TaskerSeriesNumber(number.SeriesId, number.Number))
                .ToArray(),
            item.UpdatedAt,
            Version: item.Version,
            CreatedAt: item.CreatedAt);
    }

    public async Task<TaskerBoardMoveResult> MoveTaskToBoardColumnAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        Guid columnId,
        Guid taskId,
        string? version,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId}/boards/{boardId}" +
                   $"/columns/{columnId}/move";
        var requestJson = JsonSerializer.Serialize(new MoveTaskRequest(taskId, version), JsonOptions);
        using var content = new StringContent(requestJson, Encoding.UTF8);
        content.Headers.ContentType = JsonMediaType;
        using var response = await _http.PostAsync(path, content, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response.StatusCode, text);
        }

        BoardMovePayload? moved;
        try
        {
            moved = JsonSerializer.Deserialize<BoardMovePayload>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new TaskerApiException("Board move returned invalid JSON: " + exception.Message);
        }

        if (moved is null)
        {
            throw new TaskerApiException("Board move returned no task");
        }

        return new TaskerBoardMoveResult(moved.Id, moved.StatusId, moved.Version, moved.TypeId);
    }

    public async Task<TaskerTaskVocabulary?> GetTaskVocabularyAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        const string query = """
            query TaskVocabulary($projectId: UUID!, $typesOffset: Int!, $fieldsOffset: Int!, $enumsOffset: Int!, $linkTypesOffset: Int!, $limit: Int!) {
              project(id: $projectId) {
                taskTypes(offset: $typesOffset, limit: $limit, descriptionLength: 0) {
                  totalCount
                  data { id name statusSetId fields { fieldId required } }
                }
                fields(offset: $fieldsOffset, limit: $limit) {
                  totalCount
                  data { id name type multiple enumId }
                }
                enums(offset: $enumsOffset, limit: $limit) {
                  totalCount
                  data { id name values { id name } }
                }
                linkTypes(offset: $linkTypesOffset, limit: $limit) {
                  totalCount
                  data { id name outwardName inwardName allowCycles hierarchical isSymmetric }
                }
                taskOwnFields { name type required multiple enumId }
              }
            }
            """;
        const int limit = 200;
        var taskTypes = new List<TaskerTaskTypeSummary>();
        var fields = new List<TaskerFieldDefinition>();
        var enums = new List<TaskerFieldEnum>();
        var linkTypes = new List<TaskerLinkTypeSummary>();
        var ownFields = new List<TaskerOwnField>();
        var typesOffset = 0;
        var fieldsOffset = 0;
        var enumsOffset = 0;
        var linkTypesOffset = 0;
        while (true)
        {
            var data = await PostGraphQlAsync<TaskVocabularyEnvelope>(
                workspaceKey,
                query,
                new { projectId, typesOffset, fieldsOffset, enumsOffset, linkTypesOffset, limit },
                cancellationToken).ConfigureAwait(false);
            var project = data.Project;
            if (project is null)
            {
                return null;
            }

            taskTypes.AddRange(project.TaskTypes.Data.Select(type => new TaskerTaskTypeSummary(
                type.Id,
                type.Name,
                type.StatusSetId,
                type.Fields.Select(field => field.FieldId).ToArray(),
                type.Fields.Select(field => new TaskerTaskTypeField(field.FieldId, field.Required)).ToArray())));
            fields.AddRange(project.Fields.Data.Select(field => new TaskerFieldDefinition(
                field.Id,
                field.Name,
                field.Type,
                field.Multiple,
                field.EnumId)));
            enums.AddRange(project.Enums.Data.Select(item => new TaskerFieldEnum(
                item.Id,
                item.Name,
                item.Values.Select(value => new TaskerFieldEnumValue(value.Id, value.Name)).ToArray())));
            if (project.LinkTypes is { } linkTypePage)
            {
                linkTypes.AddRange(linkTypePage.Data.Select(item => new TaskerLinkTypeSummary(
                    item.Id,
                    item.Name,
                    item.OutwardName,
                    item.InwardName,
                    item.AllowCycles,
                    item.Hierarchical,
                    item.IsSymmetric)));
                linkTypesOffset += linkTypePage.Data.Length;
            }

            if (project.TaskOwnFields is { } own)
            {
                ownFields.AddRange(own.Select(field => new TaskerOwnField(
                    field.Name,
                    field.Type,
                    field.Required,
                    field.Multiple,
                    field.EnumId)));
            }

            typesOffset += project.TaskTypes.Data.Length;
            fieldsOffset += project.Fields.Data.Length;
            enumsOffset += project.Enums.Data.Length;
            var moreTypes = project.TaskTypes.Data.Length > 0 && typesOffset < project.TaskTypes.TotalCount;
            var moreFields = project.Fields.Data.Length > 0 && fieldsOffset < project.Fields.TotalCount;
            var moreEnums = project.Enums.Data.Length > 0 && enumsOffset < project.Enums.TotalCount;
            var moreLinkTypes = project.LinkTypes is { Data.Length: > 0 } linkPage &&
                linkTypesOffset < linkPage.TotalCount;
            if (!moreTypes && !moreFields && !moreEnums && !moreLinkTypes)
            {
                break;
            }
        }

        return new TaskerTaskVocabulary(
            taskTypes,
            fields,
            enums,
            linkTypes,
            ownFields.Distinct().ToArray());
    }

    public async Task<TaskerProjectSettings?> GetProjectSettingsAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        const string query = """
            query ProjectSettings($projectId: UUID!, $statusesOffset: Int!, $statusSetsOffset: Int!, $taskTypesOffset: Int!, $seriesOffset: Int!, $fieldsOffset: Int!, $enumsOffset: Int!, $linkTypesOffset: Int!, $limit: Int!) {
              project(id: $projectId) {
                id
                name
                createdAt
                version
                statuses(offset: $statusesOffset, limit: $limit) {
                  totalCount
                  data { id name color description icon version }
                }
                statusSets(offset: $statusSetsOffset, limit: $limit) {
                  totalCount
                  data { id name statusIds version }
                }
                taskTypes(offset: $taskTypesOffset, limit: $limit) {
                  totalCount
                  data { id name description statusSetId fields { fieldId required } version }
                }
                seriesList(offset: $seriesOffset, limit: $limit) {
                  totalCount
                  data { id name prefix version }
                }
                fields(offset: $fieldsOffset, limit: $limit) {
                  totalCount
                  data { id name type multiple enumId version }
                }
                enums(offset: $enumsOffset, limit: $limit) {
                  totalCount
                  data { id name version values { id name } }
                }
                linkTypes(offset: $linkTypesOffset, limit: $limit) {
                  totalCount
                  data { id name outwardName inwardName allowCycles hierarchical isSymmetric version }
                }
              }
            }
            """;
        const int limit = 200;
        var statuses = new List<TaskerSettingsStatus>();
        var statusSets = new List<TaskerSettingsStatusSet>();
        var taskTypes = new List<TaskerSettingsTaskType>();
        var series = new List<TaskerSettingsSeries>();
        var fields = new List<TaskerSettingsField>();
        var enums = new List<TaskerSettingsEnum>();
        var linkTypes = new List<TaskerSettingsLinkType>();
        var statusesOffset = 0;
        var statusSetsOffset = 0;
        var taskTypesOffset = 0;
        var seriesOffset = 0;
        var fieldsOffset = 0;
        var enumsOffset = 0;
        var linkTypesOffset = 0;
        TaskerSettingsProject? projectInfo = null;
        while (true)
        {
            var data = await PostGraphQlAsync<ProjectSettingsEnvelope>(
                workspaceKey,
                query,
                new
                {
                    projectId,
                    statusesOffset,
                    statusSetsOffset,
                    taskTypesOffset,
                    seriesOffset,
                    fieldsOffset,
                    enumsOffset,
                    linkTypesOffset,
                    limit,
                },
                cancellationToken).ConfigureAwait(false);
            var project = data.Project;
            if (project is null)
            {
                return null;
            }

            projectInfo ??= new TaskerSettingsProject(project.Id, project.Name, project.CreatedAt, project.Version);
            statuses.AddRange(project.Statuses.Data.Select(item => new TaskerSettingsStatus(
                item.Id,
                item.Name,
                item.Color,
                item.Description,
                item.Icon,
                item.Version)));
            statusSets.AddRange(project.StatusSets.Data.Select(item => new TaskerSettingsStatusSet(
                item.Id,
                item.Name,
                item.StatusIds,
                item.Version)));
            taskTypes.AddRange(project.TaskTypes.Data.Select(item => new TaskerSettingsTaskType(
                item.Id,
                item.Name,
                item.Description,
                item.StatusSetId,
                item.Fields.Select(field => new TaskerTaskTypeField(field.FieldId, field.Required)).ToArray(),
                item.Version)));
            series.AddRange(project.SeriesList.Data.Select(item => new TaskerSettingsSeries(
                item.Id,
                item.Name,
                item.Prefix,
                item.Version)));
            fields.AddRange(project.Fields.Data.Select(item => new TaskerSettingsField(
                item.Id,
                item.Name,
                item.Type,
                item.Multiple,
                item.EnumId,
                item.Version)));
            enums.AddRange(project.Enums.Data.Select(item => new TaskerSettingsEnum(
                item.Id,
                item.Name,
                item.Values.Select(value => new TaskerFieldEnumValue(value.Id, value.Name)).ToArray(),
                item.Version)));
            linkTypes.AddRange(project.LinkTypes.Data.Select(item => new TaskerSettingsLinkType(
                item.Id,
                item.Name,
                item.OutwardName,
                item.InwardName,
                item.AllowCycles,
                item.Hierarchical,
                item.IsSymmetric,
                item.Version)));

            statusesOffset += project.Statuses.Data.Length;
            statusSetsOffset += project.StatusSets.Data.Length;
            taskTypesOffset += project.TaskTypes.Data.Length;
            seriesOffset += project.SeriesList.Data.Length;
            fieldsOffset += project.Fields.Data.Length;
            enumsOffset += project.Enums.Data.Length;
            linkTypesOffset += project.LinkTypes.Data.Length;
            var moreStatuses = project.Statuses.Data.Length > 0 && statusesOffset < project.Statuses.TotalCount;
            var moreStatusSets = project.StatusSets.Data.Length > 0 && statusSetsOffset < project.StatusSets.TotalCount;
            var moreTaskTypes = project.TaskTypes.Data.Length > 0 && taskTypesOffset < project.TaskTypes.TotalCount;
            var moreSeries = project.SeriesList.Data.Length > 0 && seriesOffset < project.SeriesList.TotalCount;
            var moreFields = project.Fields.Data.Length > 0 && fieldsOffset < project.Fields.TotalCount;
            var moreEnums = project.Enums.Data.Length > 0 && enumsOffset < project.Enums.TotalCount;
            var moreLinkTypes = project.LinkTypes.Data.Length > 0 && linkTypesOffset < project.LinkTypes.TotalCount;
            if (!moreStatuses && !moreStatusSets && !moreTaskTypes && !moreSeries &&
                !moreFields && !moreEnums && !moreLinkTypes)
            {
                break;
            }
        }

        return new TaskerProjectSettings(
            projectInfo!,
            statuses,
            statusSets,
            taskTypes,
            series,
            fields,
            enums,
            linkTypes);
    }

    public async Task<TaskerAdminData?> GetAdminDataAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default)
    {
        const string query = """
            query AdminData($usersOffset: Int!, $agentsOffset: Int!, $limit: Int!) {
              users(offset: $usersOffset, limit: $limit) {
                totalCount
                data {
                  id username kind ownerId email isAdmin createdAt version isAgent
                  rights { editTasks deleteTasks configureProject manageSeries }
                }
              }
              agents(offset: $agentsOffset, limit: $limit) {
                totalCount
                data {
                  id username kind ownerId email isAdmin createdAt version isAgent
                  rights { editTasks deleteTasks configureProject manageSeries }
                }
              }
            }
            """;
        const int limit = 200;
        var users = new List<TaskerAdminUser>();
        var agents = new List<TaskerAdminUser>();
        var usersOffset = 0;
        var agentsOffset = 0;
        while (true)
        {
            var data = await PostGraphQlAsync<AdminDataEnvelope>(
                workspaceKey,
                query,
                new { usersOffset, agentsOffset, limit },
                cancellationToken).ConfigureAwait(false);
            users.AddRange(data.Users.Data.Select(MapAdminUser));
            agents.AddRange(data.Agents.Data.Select(MapAdminUser));
            usersOffset += data.Users.Data.Length;
            agentsOffset += data.Agents.Data.Length;
            var moreUsers = data.Users.Data.Length > 0 && usersOffset < data.Users.TotalCount;
            var moreAgents = data.Agents.Data.Length > 0 && agentsOffset < data.Agents.TotalCount;
            if (!moreUsers && !moreAgents)
            {
                break;
            }
        }

        // `me` exists only on the server, so it doubles as a reliable probe of the mode:
        // the local daemon answers with "me is available only on the server". This also
        // covers the case of a local workspace with no agents, where no token query would
        // have been attempted and the tokens could have been mistaken for available.
        TaskerAdminUser? me = null;
        var tokensAvailable = false;
        try
        {
            me = await GetMeAsync(workspaceKey, cancellationToken).ConfigureAwait(false);
            tokensAvailable = me is not null;
        }
        catch (TaskerApiException exception) when (IsServerOnly(exception))
        {
        }

        var adminAgents = new List<TaskerAdminAgent>();
        foreach (var agent in agents)
        {
            var tokens = new List<TaskerAgentToken>();
            if (tokensAvailable)
            {
                try
                {
                    var offset = 0;
                    while (true)
                    {
                        var page = await QueryAgentTokensPageAsync(workspaceKey, agent.Id, offset, limit, cancellationToken)
                            .ConfigureAwait(false);
                        if (page is null)
                        {
                            break;
                        }

                        tokens.AddRange(page.Data.Select(MapAgentToken));
                        offset += page.Data.Length;
                        if (page.Data.Length == 0 || offset >= page.TotalCount)
                        {
                            break;
                        }
                    }
                }
                catch (TaskerApiException exception) when (
                    IsServerOnly(exception))
                {
                    tokensAvailable = false;
                    tokens.Clear();
                }
            }

            adminAgents.Add(new TaskerAdminAgent(
                agent.Id,
                agent.Username,
                agent.CreatedAt,
                agent.Version,
                agent.Rights,
                tokens));
        }

        return new TaskerAdminData(me, users, adminAgents, tokensAvailable);
    }

    public async Task<TaskerAdminUser?> GetMeAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default)
    {
        var meData = await PostGraphQlAsync<MeEnvelope>(
            workspaceKey,
            MeQuery,
            new { },
            cancellationToken).ConfigureAwait(false);
        return meData.Me is null ? null : MapAdminUser(meData.Me);
    }

    private const string MeQuery = """
        query AdminMe {
          me {
            id username kind ownerId email isAdmin createdAt version isAgent
            rights { editTasks deleteTasks configureProject manageSeries }
          }
        }
        """;

    private static bool IsServerOnly(TaskerApiException exception)
    {
        return exception.Message.Contains("available only on the server", StringComparison.OrdinalIgnoreCase);
    }

    private static TaskerAgentToken MapAgentToken(AgentTokenPayload item)
    {
        return new TaskerAgentToken(
            item.Id,
            item.AgentId,
            item.Name,
            item.Prefix,
            item.CreatedAt,
            item.ExpiresAt,
            item.LastUsedAt,
            item.RevokedAt);
    }

    public async Task<TaskerAdminUser> CreateAgentAsync(
        string workspaceKey,
        string username,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/agents";
        var user = await SendJsonAsync<AdminUserPayload>(
            HttpMethod.Post,
            path,
            new CreateAgentRequest(username),
            cancellationToken).ConfigureAwait(false);
        return MapAdminUser(user);
    }

    public async Task<TaskerAdminUser> UpdateAgentAsync(
        string workspaceKey,
        Guid agentId,
        string? username,
        TaskerUserRights? rights,
        string version,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/agents/{agentId:D}";
        var user = await SendJsonAsync<AdminUserPayload>(
            HttpMethod.Patch,
            path,
            new UpdateAgentRequest(
                username,
                version,
                rights is null
                    ? null
                    : new AdminRightsRequest(
                        rights.EditTasks,
                        rights.DeleteTasks,
                        rights.ConfigureProject,
                        rights.ManageSeries)),
            cancellationToken).ConfigureAwait(false);
        return MapAdminUser(user);
    }

    public async Task DeleteAgentAsync(
        string workspaceKey,
        Guid agentId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/agents/{agentId:D}" +
                   $"?version={Uri.EscapeDataString(version)}";
        using var response = await _http.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw CreateApiException(response.StatusCode, text);
        }
    }

    public async Task<TaskerIssuedAgentToken> CreateAgentTokenAsync(
        string workspaceKey,
        Guid agentId,
        string name,
        DateTimeOffset? expiresAt,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/agents/{agentId:D}/tokens";
        var issued = await SendJsonAsync<AgentTokenIssuedPayload>(
            HttpMethod.Post,
            path,
            new CreateAgentTokenRequest(name, expiresAt),
            cancellationToken).ConfigureAwait(false);
        return new TaskerIssuedAgentToken(issued.Token, MapAgentToken(issued.Info));
    }

    public async Task RevokeAgentTokenAsync(
        string workspaceKey,
        Guid agentId,
        Guid tokenId,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/agents/{agentId:D}/tokens/{tokenId:D}";
        using var response = await _http.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw CreateApiException(response.StatusCode, text);
        }
    }

    public async Task<TaskerAdminUser> UpdateUserAsync(
        string workspaceKey,
        Guid userId,
        string? username,
        string? email,
        string version,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/users/{userId:D}";
        var user = await SendJsonAsync<AdminUserPayload>(
            HttpMethod.Patch,
            path,
            new UpdateUserRequest(username, email, version),
            cancellationToken).ConfigureAwait(false);
        return MapAdminUser(user);
    }

    public async Task ChangeUserPasswordAsync(
        string workspaceKey,
        Guid userId,
        string? currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/users/{userId:D}/password";
        using var content = new StringContent(
            JsonSerializer.Serialize(new ChangePasswordRequest(currentPassword, newPassword), JsonOptions),
            Encoding.UTF8);
        content.Headers.ContentType = JsonMediaType;
        using var response = await _http.PostAsync(path, content, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw CreateApiException(response.StatusCode, text);
        }
    }

    public async Task<IReadOnlyList<TaskerAdminUser>> GetProjectMembersAsync(
        string workspaceKey,
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        const string query = """
            query ProjectMembers($projectId: UUID!, $offset: Int!, $limit: Int!) {
              project(id: $projectId) {
                members(offset: $offset, limit: $limit) {
                  totalCount
                  data {
                    id username kind ownerId email isAdmin createdAt version isAgent
                    rights { editTasks deleteTasks configureProject manageSeries }
                  }
                }
              }
            }
            """;
        const int limit = 200;
        var members = new List<TaskerAdminUser>();
        var offset = 0;
        while (true)
        {
            var data = await PostGraphQlAsync<ProjectMembersEnvelope>(
                workspaceKey,
                query,
                new { projectId, offset, limit },
                cancellationToken).ConfigureAwait(false);
            if (data.Project is null)
            {
                throw new TaskerApiException("The project was not found");
            }

            members.AddRange(data.Project.Members.Data.Select(MapAdminUser));
            offset += data.Project.Members.Data.Length;
            if (data.Project.Members.Data.Length == 0 || offset >= data.Project.Members.TotalCount)
            {
                break;
            }
        }

        return members;
    }

    public async Task<IReadOnlyList<TaskerAdminUser>> GetProjectMemberCandidatesAsync(
        string workspaceKey,
        CancellationToken cancellationToken = default)
    {
        const string query = """
            query MemberCandidates($offset: Int!, $limit: Int!) {
              users(offset: $offset, limit: $limit) {
                totalCount
                data {
                  id username kind ownerId email isAdmin createdAt version isAgent
                  rights { editTasks deleteTasks configureProject manageSeries }
                }
              }
            }
            """;
        const int limit = 200;
        var users = new List<TaskerAdminUser>();
        var offset = 0;
        while (true)
        {
            var data = await PostGraphQlAsync<MemberCandidatesEnvelope>(
                workspaceKey,
                query,
                new { offset, limit },
                cancellationToken).ConfigureAwait(false);
            users.AddRange(data.Users.Data.Select(MapAdminUser));
            offset += data.Users.Data.Length;
            if (data.Users.Data.Length == 0 || offset >= data.Users.TotalCount)
            {
                break;
            }
        }

        return users;
    }

    public async Task<TaskerAdminUser> AddProjectMemberAsync(
        string workspaceKey,
        Guid projectId,
        Guid userId,
        TaskerUserRights? rights,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId}/members";
        var payload = new AddProjectMemberRequest(
            userId,
            rights is null ? null : new ProjectMemberRightsRequest(
                rights.EditTasks, rights.DeleteTasks, rights.ConfigureProject, rights.ManageSeries));
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        using var content = new StringContent(json, Encoding.UTF8);
        content.Headers.ContentType = JsonMediaType;
        using var response = await _http.PostAsync(path, content, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response.StatusCode, text);
        }

        AdminUserPayload? user;
        try
        {
            user = JsonSerializer.Deserialize<AdminUserPayload>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new TaskerApiException("Project member update returned invalid JSON: " + exception.Message);
        }

        return user is null
            ? throw new TaskerApiException("Project member update returned no user")
            : MapAdminUser(user);
    }

    public async Task<TaskerAdminUser> UpdateProjectMemberAsync(
        string workspaceKey,
        Guid projectId,
        Guid userId,
        TaskerUserRights rights,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId}/members/{userId}";
        var payload = new UpdateProjectMemberRequest(new ProjectMemberRightsRequest(
            rights.EditTasks, rights.DeleteTasks, rights.ConfigureProject, rights.ManageSeries));
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        using var content = new StringContent(json, Encoding.UTF8);
        content.Headers.ContentType = JsonMediaType;
        using var response = await _http.PatchAsync(path, content, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response.StatusCode, text);
        }

        AdminUserPayload? user;
        try
        {
            user = JsonSerializer.Deserialize<AdminUserPayload>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new TaskerApiException("Project member update returned invalid JSON: " + exception.Message);
        }

        return user is null
            ? throw new TaskerApiException("Project member update returned no user")
            : MapAdminUser(user);
    }

    public async Task RemoveProjectMemberAsync(
        string workspaceKey,
        Guid projectId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId}/members/{userId}";
        using var response = await _http.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw CreateApiException(response.StatusCode, text);
        }
    }

    public async Task<TaskerTaskDetails?> GetTaskAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken = default)
    {
        var task = await QueryTaskAsync(workspaceKey, projectId, taskId, cancellationToken).ConfigureAwait(false);
        if (task is null)
        {
            return null;
        }

        return MapTaskDetails(task);
    }

    public async Task<TaskerTaskDetails> CreateTaskAsync(
        string workspaceKey,
        Guid projectId,
        TaskerCreateTaskRequest request,
        CancellationToken cancellationToken = default)
    {
        var fields = request.Fields is { Count: > 0 }
            ? new TaskFieldChangesRequest
            {
                Values = request.Fields.Select(change => new TaskFieldValueRequest(
                    change.FieldId,
                    change.Values.ToArray())).ToArray(),
            }
            : null;
        var payload = new CreateTaskRequestPayload(
            request.Title,
            string.IsNullOrEmpty(request.Description) ? null : request.Description,
            request.TypeId,
            request.StatusId,
            request.SeriesIds is { Count: > 0 } ? request.SeriesIds.ToArray() : null,
            fields,
            request.Links is { Count: > 0 }
                ? request.Links
                    .Select(link => new NewTaskLinkRequest(
                        link.TypeId,
                        link.TaskId,
                        link.Outward ? "outward" : "inward"))
                    .ToArray()
                : null);
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId}/tasks";
        var requestJson = JsonSerializer.Serialize(payload, JsonOptions);
        using var content = new StringContent(requestJson, Encoding.UTF8);
        content.Headers.ContentType = JsonMediaType;
        using var response = await _http.PostAsync(path, content, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response.StatusCode, text);
        }

        TaskDetailsPayload? task;
        try
        {
            task = JsonSerializer.Deserialize<TaskDetailsPayload>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new TaskerApiException("Task creation returned invalid JSON: " + exception.Message);
        }

        if (task is null)
        {
            throw new TaskerApiException("Task creation returned no task");
        }

        return MapTaskDetails(task);
    }

    public async Task<TaskerTaskDetails> UpdateTaskStatusAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid statusId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId}/tasks/{taskId}";
        var requestJson = JsonSerializer.Serialize(new UpdateTaskRequest(statusId, version), JsonOptions);
        using var content = new StringContent(requestJson, Encoding.UTF8);
        content.Headers.ContentType = JsonMediaType;
        using var response = await _http.PatchAsync(path, content, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response.StatusCode, text);
        }

        TaskDetailsPayload? task;
        try
        {
            task = JsonSerializer.Deserialize<TaskDetailsPayload>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new TaskerApiException("Task update returned invalid JSON: " + exception.Message);
        }

        if (task is null)
        {
            throw new TaskerApiException("Task update returned no task");
        }

        return MapTaskDetails(task);
    }

    public async Task<TaskerTaskDetails> UpdateTaskContentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string title,
        string description,
        string version,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId}/tasks/{taskId}";
        var requestJson = JsonSerializer.Serialize(new UpdateTaskContentRequest(title, description, version), JsonOptions);
        using var content = new StringContent(requestJson, Encoding.UTF8);
        content.Headers.ContentType = JsonMediaType;
        using var response = await _http.PatchAsync(path, content, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response.StatusCode, text);
        }

        TaskDetailsPayload? task;
        try
        {
            task = JsonSerializer.Deserialize<TaskDetailsPayload>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new TaskerApiException("Task update returned invalid JSON: " + exception.Message);
        }

        if (task is null)
        {
            throw new TaskerApiException("Task update returned no task");
        }

        return MapTaskDetails(task);
    }

    public async Task<TaskerTaskDetails> UpdateTaskFieldsAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        IReadOnlyList<TaskerTaskFieldChange> changes,
        string version,
        CancellationToken cancellationToken = default)
    {
        return await UpdateTaskFieldChangesAsync(
            workspaceKey,
            projectId,
            taskId,
            new TaskerTaskFieldChanges(Values: changes),
            version,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerTaskDetails> UpdateTaskFieldChangesAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        TaskerTaskFieldChanges changes,
        string version,
        CancellationToken cancellationToken = default)
    {
        var requestJson = JsonSerializer.Serialize(
            new UpdateTaskFieldsRequest(
                new TaskFieldChangesRequest
                {
                    Values = changes.Values?
                        .Select(change => new TaskFieldValueRequest(change.FieldId, change.Values.ToArray()))
                        .ToArray(),
                    AddFields = changes.AddFields?.ToArray(),
                    NewOwnFields = changes.NewOwnFields?
                        .Select(field => new NewOwnFieldRequest(
                            field.Name,
                            field.Type,
                            field.Values?.ToArray(),
                            field.Required,
                            field.Multiple,
                            field.EnumId))
                        .ToArray(),
                    RemoveFields = changes.RemoveFields?.ToArray(),
                },
                version),
            JsonOptions);
        return await PatchTaskAsync(workspaceKey, projectId, taskId, requestJson, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskerTaskDetails> UpdateTaskTypeAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid typeId,
        Guid? statusId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var requestJson = JsonSerializer.Serialize(new UpdateTaskTypeRequest(typeId, statusId, version), JsonOptions);
        return await PatchTaskAsync(workspaceKey, projectId, taskId, requestJson, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TaskerTaskDetails> PatchTaskAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string requestJson,
        CancellationToken cancellationToken)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId}/tasks/{taskId}";
        using var content = new StringContent(requestJson, Encoding.UTF8);
        content.Headers.ContentType = JsonMediaType;
        using var response = await _http.PatchAsync(path, content, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response.StatusCode, text);
        }

        TaskDetailsPayload? task;
        try
        {
            task = JsonSerializer.Deserialize<TaskDetailsPayload>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new TaskerApiException("Task update returned invalid JSON: " + exception.Message);
        }

        if (task is null)
        {
            throw new TaskerApiException("Task update returned no task");
        }

        return MapTaskDetails(task);
    }

    public async Task DeleteTaskAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId}/tasks/{taskId}" +
                   $"?version={Uri.EscapeDataString(version)}";
        using var response = await _http.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw CreateApiException(response.StatusCode, text);
        }
    }

    public async Task<TaskerTaskSummary?> ResolveTaskReferenceAsync(
        string workspaceKey,
        Guid projectId,
        string reference,
        CancellationToken cancellationToken = default)
    {
        const string query = """
            query ResolveTaskReference($projectId: UUID!, $ref: String!) {
              project(id: $projectId) {
                resolveTasks(ref: $ref) {
                  id
                  title
                  statusId
                  typeId
                  seriesNumbers { seriesId number }
                  updatedAt
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<ResolveTaskEnvelope>(
            workspaceKey,
            query,
            new { projectId, @ref = reference },
            cancellationToken).ConfigureAwait(false);
        var task = data.Project?.ResolveTasks.FirstOrDefault();
        return task is null
            ? null
            : new TaskerTaskSummary(
                task.Id,
                task.Title,
                task.StatusId,
                task.TypeId,
                task.SeriesNumbers.Select(number => new TaskerSeriesNumber(number.SeriesId, number.Number)).ToArray(),
                task.UpdatedAt);
    }

    public async Task<IReadOnlyList<TaskerTaskSearchHit>?> SearchTasksAsync(
        string workspaceKey,
        Guid projectId,
        string query,
        int limit,
        CancellationToken cancellationToken = default)
    {
        const string document = """
            query TaskPaletteSearch($projectId: UUID!, $search: String!, $limit: Int) {
              project(id: $projectId) {
                tasks(search: $search, limit: $limit, descriptionLength: -1) {
                  data {
                    id
                    title
                    description
                    statusId
                    typeId
                    seriesNumbers { seriesId number }
                    updatedAt
                  }
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<TasksEnvelope>(
            workspaceKey,
            document,
            new { projectId, search = query, limit },
            cancellationToken).ConfigureAwait(false);
        var tasks = data.Project?.Tasks;
        if (tasks is null)
        {
            return null;
        }

        return tasks.Data
            .Select((task, index) => new TaskerTaskSearchHit(
                MapTaskSummary(task),
                Math.Max(0.01, 1.0 - index * 0.01),
                "search",
                "contains",
                PaletteSearchSnippet(task.Description, query)))
            .ToArray();
    }

    private static string? PaletteSearchSnippet(string? description, string query)
    {
        if (string.IsNullOrEmpty(description) || string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        var match = description.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase);
        if (match < 0)
        {
            return null;
        }

        var start = Math.Max(0, match - 40);
        var length = Math.Min(160, description.Length - start);
        return description.Substring(start, length).ReplaceLineEndings(" ");
    }

    public async Task<IReadOnlyList<TaskerTaskComment>?> GetTaskCommentsAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken = default)
    {
        // Reads go through GraphQL (same query as the macOS TaskCommentsQuery); writes use the REST endpoints.
        const string query = """
            query TaskComments($projectId: UUID!, $taskId: UUID!) {
              project(id: $projectId) {
                taskComments(id: $taskId) {
                  id
                  taskId
                  parentId
                  depth
                  author { id name kind }
                  body
                  createdAt
                  editedAt
                  deleted
                  mine
                  version
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<TaskCommentsEnvelope>(
            workspaceKey,
            query,
            new { projectId, taskId },
            cancellationToken).ConfigureAwait(false);
        if (data.Project is null)
        {
            return null;
        }

        return data.Project.TaskComments?.Select(MapTaskComment).ToArray();
    }

    public async Task<TaskerTaskComment> AddTaskCommentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        string body,
        Guid? parentId = null,
        CancellationToken cancellationToken = default)
    {
        var path = CommentPath(workspaceKey, projectId, taskId);
        var requestJson = JsonSerializer.Serialize(new AddTaskCommentRequest(body, parentId), JsonOptions);
        using var content = new StringContent(requestJson, Encoding.UTF8);
        content.Headers.ContentType = JsonMediaType;
        using var response = await _http.PostAsync(path, content, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response.StatusCode, text);
        }

        return ParseTaskComment(text, "Comment creation");
    }

    public async Task<TaskerTaskComment> UpdateTaskCommentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid commentId,
        string body,
        string version,
        CancellationToken cancellationToken = default)
    {
        var path = $"{CommentPath(workspaceKey, projectId, taskId)}/{commentId}";
        var requestJson = JsonSerializer.Serialize(new UpdateTaskCommentRequest(body, version), JsonOptions);
        using var content = new StringContent(requestJson, Encoding.UTF8);
        content.Headers.ContentType = JsonMediaType;
        using var response = await _http.PatchAsync(path, content, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response.StatusCode, text);
        }

        return ParseTaskComment(text, "Comment update");
    }

    public async Task DeleteTaskCommentAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        Guid commentId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var path = $"{CommentPath(workspaceKey, projectId, taskId)}/{commentId}" +
                   $"?version={Uri.EscapeDataString(version)}";
        using var response = await _http.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw CreateApiException(response.StatusCode, text);
        }
    }

    private static string CommentPath(string workspaceKey, Guid projectId, Guid taskId)
    {
        return $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId}/tasks/{taskId}/comments";
    }

    private static TaskerTaskComment ParseTaskComment(string text, string what)
    {
        TaskCommentPayload? comment;
        try
        {
            comment = JsonSerializer.Deserialize<TaskCommentPayload>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new TaskerApiException($"{what} returned invalid JSON: {exception.Message}");
        }

        if (comment is null)
        {
            throw new TaskerApiException($"{what} returned no comment");
        }

        return MapTaskComment(comment);
    }

    private static TaskerTaskComment MapTaskComment(TaskCommentPayload comment)
    {
        return new TaskerTaskComment(
            comment.Id,
            comment.TaskId,
            comment.ParentId,
            comment.Depth,
            comment.Author is null
                ? null
                : new TaskerCommentAuthor(comment.Author.Id, comment.Author.Name, comment.Author.Kind),
            comment.Body ?? string.Empty,
            comment.CreatedAt,
            comment.EditedAt,
            comment.Deleted,
            comment.Mine,
            comment.Version);
    }

    private static TaskerTaskDetails MapTaskDetails(TaskDetailsPayload task)
    {
        return new TaskerTaskDetails(
            task.Id,
            task.ProjectId,
            task.Title,
            task.Description,
            task.TypeId,
            task.StatusId,
            task.SeriesNumbers.Select(number => new TaskerSeriesNumber(number.SeriesId, number.Number)).ToArray(),
            task.CreatedAt,
            task.UpdatedAt,
            task.Version,
            task.FieldViews.Select(field => new TaskerTaskFieldView(
                field.FieldId,
                field.Name,
                field.Type,
                field.Multiple,
                field.Required,
                field.Source,
                field.Values,
                field.Texts,
                field.EnumId)).ToArray(),
            task.LinkViews.Select(link => new TaskerTaskLinkView(
                link.TypeId,
                link.TypeName,
                link.Direction,
                link.Name,
                new TaskerLinkedTask(
                    link.Task.Id,
                    link.Task.Title,
                    link.Task.StatusId,
                    link.Task.SeriesNumbers.Select(number => new TaskerSeriesNumber(number.SeriesId, number.Number)).ToArray()))).ToArray());
    }

    private static TaskerAdminUser MapAdminUser(AdminUserPayload user)
    {
        return new TaskerAdminUser(
            user.Id,
            user.Username,
            user.Kind,
            user.OwnerId,
            user.Email,
            user.IsAdmin,
            user.CreatedAt,
            user.Version,
            user.IsAgent,
            user.Rights is null
                ? null
                : new TaskerUserRights(
                    user.Rights.EditTasks,
                    user.Rights.DeleteTasks,
                    user.Rights.ConfigureProject,
                    user.Rights.ManageSeries));
    }

    public async Task<TaskerSettingsStatus> CreateStatusAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsStatusEdit input,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestStatusPayload>(
            HttpMethod.Post,
            workspaceKey,
            projectId,
            "statuses",
            new { name = input.Name, color = input.Color, description = input.Description, icon = input.Icon },
            "Status creation",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsStatus(payload);
    }

    public async Task<TaskerSettingsStatus> UpdateStatusAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsStatusEdit input,
        string version,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestStatusPayload>(
            HttpMethod.Patch,
            workspaceKey,
            projectId,
            $"statuses/{id}",
            new
            {
                name = input.Name,
                color = input.Color,
                version,
                description = input.Description,
                icon = input.Icon,
            },
            "Status update",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsStatus(payload);
    }

    public Task DeleteStatusAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default) =>
        DeleteSettingsAsync(workspaceKey, projectId, "statuses", id, version, cancellationToken);

    public async Task<TaskerSettingsStatusSet> CreateStatusSetAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsStatusSetEdit input,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestStatusSetPayload>(
            HttpMethod.Post,
            workspaceKey,
            projectId,
            "status-sets",
            new { name = input.Name, statusIds = input.StatusIds.ToArray() },
            "Status set creation",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsStatusSet(payload);
    }

    public async Task<TaskerSettingsStatusSet> UpdateStatusSetAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsStatusSetEdit input,
        string version,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestStatusSetPayload>(
            HttpMethod.Patch,
            workspaceKey,
            projectId,
            $"status-sets/{id}",
            new { name = input.Name, statusIds = input.StatusIds.ToArray(), version },
            "Status set update",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsStatusSet(payload);
    }

    public Task DeleteStatusSetAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default) =>
        DeleteSettingsAsync(workspaceKey, projectId, "status-sets", id, version, cancellationToken);

    public async Task<TaskerSettingsTaskType> CreateTaskTypeAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsTaskTypeEdit input,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestTaskTypePayload>(
            HttpMethod.Post,
            workspaceKey,
            projectId,
            "task-types",
            new
            {
                name = input.Name,
                statusSetId = input.StatusSetId,
                fields = SettingsTypeFields(input),
                description = input.Description,
            },
            "Task type creation",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsTaskType(payload);
    }

    public async Task<TaskerSettingsTaskType> UpdateTaskTypeAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsTaskTypeEdit input,
        string version,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestTaskTypePayload>(
            HttpMethod.Patch,
            workspaceKey,
            projectId,
            $"task-types/{id}",
            new
            {
                name = input.Name,
                description = input.Description,
                statusSetId = input.StatusSetId,
                fields = SettingsTypeFields(input),
                removedFields = input.RemovedFields,
                version,
            },
            "Task type update",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsTaskType(payload);
    }

    public Task DeleteTaskTypeAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default) =>
        DeleteSettingsAsync(workspaceKey, projectId, "task-types", id, version, cancellationToken);

    public async Task<TaskerSettingsSeries> CreateSeriesAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsSeriesEdit input,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestSeriesPayload>(
            HttpMethod.Post,
            workspaceKey,
            projectId,
            "series",
            new { name = input.Name, prefix = input.Prefix },
            "Series creation",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsSeries(payload);
    }

    public async Task<TaskerSettingsSeries> UpdateSeriesAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsSeriesEdit input,
        string version,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestSeriesPayload>(
            HttpMethod.Patch,
            workspaceKey,
            projectId,
            $"series/{id}",
            new { name = input.Name, prefix = input.Prefix, version },
            "Series update",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsSeries(payload);
    }

    public Task DeleteSeriesAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default) =>
        DeleteSettingsAsync(workspaceKey, projectId, "series", id, version, cancellationToken);

    public async Task<TaskerSettingsField> CreateFieldAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsFieldEdit input,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestFieldPayload>(
            HttpMethod.Post,
            workspaceKey,
            projectId,
            "fields",
            new { name = input.Name, type = input.Type, multiple = input.Multiple, enumId = input.EnumId },
            "Field creation",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsField(payload);
    }

    public async Task<TaskerSettingsField> UpdateFieldAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsFieldEdit input,
        string version,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestFieldPayload>(
            HttpMethod.Patch,
            workspaceKey,
            projectId,
            $"fields/{id}",
            new
            {
                name = input.Name,
                type = input.Type,
                multiple = input.Multiple,
                enumId = input.EnumId,
                choice = input.Choice is null
                    ? null
                    : new
                    {
                        clearUnconvertible = input.Choice.ClearUnconvertible,
                        several = input.Choice.Several,
                        mapping = input.Choice.Mapping is null
                            ? null
                            : input.Choice.Mapping
                                .Select(mapping => new { from = mapping.From, to = mapping.To })
                                .ToArray(),
                    },
                version,
            },
            "Field update",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsField(payload);
    }

    public Task DeleteFieldAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default) =>
        DeleteSettingsAsync(workspaceKey, projectId, "fields", id, version, cancellationToken);

    public async Task<TaskerSettingsEnum> CreateEnumAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsEnumEdit input,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestEnumPayload>(
            HttpMethod.Post,
            workspaceKey,
            projectId,
            "enums",
            new { name = input.Name, values = input.Values.Select(value => value.Name).ToArray() },
            "Enum creation",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsEnum(payload);
    }

    public async Task<TaskerSettingsEnum> UpdateEnumAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsEnumEdit input,
        string version,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestEnumPayload>(
            HttpMethod.Patch,
            workspaceKey,
            projectId,
            $"enums/{id}",
            new
            {
                name = input.Name,
                values = input.Values
                    .Select(value => new { id = value.Id, name = value.Name })
                    .ToArray(),
                removed = input.Removed is null
                    ? null
                    : new { clear = input.Removed.Clear, reassignTo = input.Removed.ReassignTo },
                version,
            },
            "Enum update",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsEnum(payload);
    }

    public Task DeleteEnumAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default) =>
        DeleteSettingsAsync(workspaceKey, projectId, "enums", id, version, cancellationToken);

    public async Task<TaskerSettingsLinkType> CreateLinkTypeAsync(
        string workspaceKey,
        Guid projectId,
        TaskerSettingsLinkTypeEdit input,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestLinkTypePayload>(
            HttpMethod.Post,
            workspaceKey,
            projectId,
            "link-types",
            new
            {
                name = input.Name,
                outwardName = input.OutwardName,
                inwardName = string.IsNullOrEmpty(input.InwardName) ? null : input.InwardName,
                allowCycles = input.AllowCycles,
                hierarchical = input.Hierarchical,
            },
            "Link type creation",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsLinkType(payload);
    }

    public async Task<TaskerSettingsLinkType> UpdateLinkTypeAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        TaskerSettingsLinkTypeEdit input,
        string version,
        CancellationToken cancellationToken = default)
    {
        var payload = await SendSettingsAsync<SettingsRestLinkTypePayload>(
            HttpMethod.Patch,
            workspaceKey,
            projectId,
            $"link-types/{id}",
            new
            {
                name = input.Name,
                outwardName = input.OutwardName,
                inwardName = string.IsNullOrEmpty(input.InwardName) ? input.OutwardName : input.InwardName,
                version,
                allowCycles = input.AllowCycles,
                hierarchical = input.Hierarchical,
            },
            "Link type update",
            cancellationToken).ConfigureAwait(false);
        return MapSettingsLinkType(payload);
    }

    public Task DeleteLinkTypeAsync(
        string workspaceKey,
        Guid projectId,
        Guid id,
        string version,
        CancellationToken cancellationToken = default) =>
        DeleteSettingsAsync(workspaceKey, projectId, "link-types", id, version, cancellationToken);

    private static object SettingsTypeFields(TaskerSettingsTaskTypeEdit input) =>
        input.Fields
            .Select(field => new { fieldId = field.FieldId, required = field.Required })
            .ToArray();

    private async Task<T> SendSettingsAsync<T>(
        HttpMethod method,
        string workspaceKey,
        Guid projectId,
        string suffix,
        object payload,
        string action,
        CancellationToken cancellationToken)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId}/{suffix}";
        using var request = new HttpRequestMessage(method, path);
        var requestJson = JsonSerializer.Serialize(payload, JsonOptions);
        request.Content = new StringContent(requestJson, Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response.StatusCode, text);
        }

        T? result;
        try
        {
            result = JsonSerializer.Deserialize<T>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new TaskerApiException($"{action} returned invalid JSON: {exception.Message}");
        }

        return result ?? throw new TaskerApiException($"{action} returned no entity");
    }

    private async Task DeleteSettingsAsync(
        string workspaceKey,
        Guid projectId,
        string segment,
        Guid id,
        string version,
        CancellationToken cancellationToken)
    {
        var path = $"w/{Uri.EscapeDataString(workspaceKey)}/api/projects/{projectId}/{segment}/{id}" +
                   $"?version={Uri.EscapeDataString(version)}";
        using var response = await _http.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw CreateApiException(response.StatusCode, text);
        }
    }

    private static TaskerSettingsStatus MapSettingsStatus(SettingsRestStatusPayload status) =>
        new(status.Id, status.Name, status.Color, status.Description ?? "", status.Icon ?? "", status.Version);

    private static TaskerSettingsStatusSet MapSettingsStatusSet(SettingsRestStatusSetPayload set) =>
        new(set.Id, set.Name, set.StatusIds ?? [], set.Version);

    private static TaskerSettingsTaskType MapSettingsTaskType(SettingsRestTaskTypePayload type) =>
        new(
            type.Id,
            type.Name,
            type.Description ?? "",
            type.StatusSetId,
            (type.Fields ?? [])
                .Select(field => new TaskerTaskTypeField(field.FieldId, field.Required))
                .ToArray(),
            type.Version);

    private static TaskerSettingsSeries MapSettingsSeries(SettingsRestSeriesPayload series) =>
        new(series.Id, series.Name, series.Prefix, series.Version);

    private static TaskerSettingsField MapSettingsField(SettingsRestFieldPayload field) =>
        new(field.Id, field.Name, field.Type, field.Multiple, field.EnumId, field.Version);

    private static TaskerSettingsEnum MapSettingsEnum(SettingsRestEnumPayload enumeration) =>
        new(
            enumeration.Id,
            enumeration.Name,
            (enumeration.Values ?? [])
                .Select(value => new TaskerFieldEnumValue(value.Id, value.Name))
                .ToArray(),
            enumeration.Version);

    private static TaskerSettingsLinkType MapSettingsLinkType(SettingsRestLinkTypePayload linkType) =>
        new(
            linkType.Id,
            linkType.Name,
            linkType.OutwardName,
            linkType.InwardName,
            linkType.AllowCycles,
            linkType.Hierarchical,
            string.Equals(linkType.OutwardName, linkType.InwardName, StringComparison.OrdinalIgnoreCase),
            linkType.Version);

    private static TaskerApiException CreateApiException(HttpStatusCode statusCode, string text)
    {
        try
        {
            var error = JsonSerializer.Deserialize<ApiErrorPayload>(text, JsonOptions);
            if (error is not null && (!string.IsNullOrWhiteSpace(error.Error) || !string.IsNullOrWhiteSpace(error.Code)))
            {
                return new TaskerApiException(
                    error.Error ?? error.Code ?? "Tasker API request failed",
                    error.Code,
                    (int)statusCode);
            }
        }
        catch (JsonException)
        {
        }

        return new TaskerApiException($"Tasker API HTTP {(int)statusCode}: {text}", statusCode: (int)statusCode);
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

    private async Task<StatusPagePayload> QueryStatusesPageAsync(
        string workspaceKey,
        Guid projectId,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        const string query = """
            query Statuses($id: UUID!, $offset: Int!, $limit: Int!) {
              project(id: $id) {
                statuses(offset: $offset, limit: $limit) {
                  totalCount
                  offset
                  limit
                  data { id name color icon }
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<StatusesEnvelope>(
            workspaceKey,
            query,
            new { id = projectId, offset, limit },
            cancellationToken).ConfigureAwait(false);
        return data.Project?.Statuses ?? throw new TaskerApiException("The project was not found in the workspace response");
    }

    private async Task<StatusSetsPagePayload> QueryStatusSetsPageAsync(
        string workspaceKey,
        Guid projectId,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        const string query = """
            query StatusSets($id: UUID!, $offset: Int!, $limit: Int!) {
              project(id: $id) {
                statusSets(offset: $offset, limit: $limit) {
                  totalCount
                  offset
                  limit
                  data { id name statusIds }
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<StatusSetsEnvelope>(
            workspaceKey,
            query,
            new { id = projectId, offset, limit },
            cancellationToken).ConfigureAwait(false);
        return data.Project?.StatusSets ?? throw new TaskerApiException("The project was not found in the workspace response");
    }

    private async Task<SeriesPagePayload> QuerySeriesPageAsync(
        string workspaceKey,
        Guid projectId,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        const string query = """
            query Series($id: UUID!, $offset: Int!, $limit: Int!) {
              project(id: $id) {
                seriesList(offset: $offset, limit: $limit) {
                  totalCount
                  offset
                  limit
                  data { id name prefix }
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<SeriesEnvelope>(
            workspaceKey,
            query,
            new { id = projectId, offset, limit },
            cancellationToken).ConfigureAwait(false);
        return data.Project?.SeriesList ?? throw new TaskerApiException("The project was not found in the workspace response");
    }

    private async Task<TasksPagePayload> QueryTasksPageAsync(
        string workspaceKey,
        Guid projectId,
        int offset,
        int limit,
        CancellationToken cancellationToken,
        TaskerTaskListQuery? criteria = null)
    {
        const string query = """
            query Tasks($id: UUID!, $offset: Int!, $limit: Int!, $statusIds: [UUID!], $typeIds: [UUID!], $seriesIds: [UUID!], $search: String, $field: [String!], $sort: String, $query: String) {
              project(id: $id) {
                tasks(statusIds: $statusIds, typeIds: $typeIds, seriesIds: $seriesIds, search: $search, field: $field, sort: $sort, query: $query, offset: $offset, limit: $limit) {
                  totalCount
                  offset
                  limit
                  data {
                    id
                    title
                    description
                    statusId
                    typeId
                    seriesNumbers { seriesId number }
                    fields { fieldId values }
                    createdAt
                    updatedAt
                  }
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<TasksEnvelope>(
            workspaceKey,
            query,
            new
            {
                id = projectId,
                offset,
                limit,
                statusIds = criteria?.StatusIds?.ToArray(),
                typeIds = criteria?.TypeIds?.ToArray(),
                seriesIds = criteria?.SeriesIds?.ToArray(),
                search = criteria?.Search,
                field = criteria?.FieldFilters?.ToArray(),
                sort = criteria?.Sort,
                query = criteria?.Query,
            },
            cancellationToken).ConfigureAwait(false);
        return data.Project?.Tasks ?? throw new TaskerApiException("The project was not found in the workspace response");
    }

    private async Task<BoardDataPayload?> QueryBoardAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        CancellationToken cancellationToken)
    {
        const string query = """
            query Board($projectId: UUID!, $boardId: UUID!) {
              project(id: $projectId) {
                board(id: $boardId) {
                  id
                  projectId
                  name
                  statusSetIds
                  version
                  columns { id name statusIds query dropStatuses { statusSetId statusId } }
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<BoardEnvelope>(
            workspaceKey,
            query,
            new { projectId, boardId },
            cancellationToken).ConfigureAwait(false);
        return data.Project?.Board;
    }

    private async Task<TasksPagePayload?> QueryBoardColumnTasksPageAsync(
        string workspaceKey,
        Guid projectId,
        Guid boardId,
        Guid columnId,
        string? queryText,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        const string query = """
            query BoardColumnTasks($projectId: UUID!, $boardId: UUID!, $columnId: UUID!, $query: String, $offset: Int!, $limit: Int!) {
              project(id: $projectId) {
                columnTasks(boardId: $boardId, columnId: $columnId, query: $query, offset: $offset, limit: $limit, descriptionLength: 0) {
                  totalCount
                  offset
                  limit
                  data {
                    id
                    title
                    statusId
                    typeId
                    seriesNumbers { seriesId number }
                    createdAt
                    updatedAt
                    version
                  }
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<BoardColumnTasksEnvelope>(
            workspaceKey,
            query,
            new { projectId, boardId, columnId, query = queryText, offset, limit },
            cancellationToken).ConfigureAwait(false);
        return data.Project?.ColumnTasks;
    }

    private async Task<TaskDetailsPayload?> QueryTaskAsync(
        string workspaceKey,
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken)
    {
        const string query = """
            query TaskDetails($projectId: UUID!, $taskId: UUID!) {
              project(id: $projectId) {
                task(id: $taskId) {
                  id
                  projectId
                  title
                  description
                  typeId
                  statusId
                  seriesNumbers { seriesId number }
                  createdAt
                  updatedAt
                  version
                  fieldViews { fieldId name type multiple enumId required source values texts }
                  linkViews {
                    typeId
                    typeName
                    direction
                    name
                    task { id title statusId seriesNumbers { seriesId number } }
                  }
                }
              }
            }
            """;
        var data = await PostGraphQlAsync<TaskEnvelope>(
            workspaceKey,
            query,
            new { projectId, taskId },
            cancellationToken).ConfigureAwait(false);
        return data.Project?.Task;
    }

    private async Task<AgentTokensPagePayload?> QueryAgentTokensPageAsync(
        string workspaceKey,
        Guid agentId,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        const string query = """
            query AgentTokens($agentId: UUID!, $offset: Int!, $limit: Int!) {
              agentTokens(agentId: $agentId, offset: $offset, limit: $limit) {
                totalCount
                offset
                limit
                data { id agentId name prefix createdAt expiresAt lastUsedAt revokedAt }
              }
            }
            """;
        var data = await PostGraphQlAsync<AgentTokensEnvelope>(
            workspaceKey,
            query,
            new { agentId, offset, limit },
            cancellationToken).ConfigureAwait(false);
        return data.AgentTokens;
    }

    private async Task<T> SendJsonAsync<T>(
        HttpMethod method,
        string path,
        object? body,
        CancellationToken cancellationToken)
        where T : class
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(
                JsonSerializer.Serialize(body, JsonOptions),
                Encoding.UTF8);
            request.Content.Headers.ContentType = JsonMediaType;
        }

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateApiException(response.StatusCode, text);
        }

        T? result;
        try
        {
            result = JsonSerializer.Deserialize<T>(text, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new TaskerApiException("Tasker API returned invalid JSON: " + exception.Message);
        }

        return result ?? throw new TaskerApiException("Tasker API returned no data");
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
            throw new TaskerApiException(
                $"GraphQL HTTP {(int)response.StatusCode}: {text}",
                statusCode: (int)response.StatusCode);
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
        if (!ReferenceEquals(_streamHttp, _http))
        {
            _streamHttp.Dispose();
        }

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

    private sealed record BoardEnvelope(BoardProjectPayload? Project);

    private sealed record BoardProjectPayload(BoardDataPayload? Board);

    private sealed record BoardDataPayload(
        Guid Id,
        Guid ProjectId,
        string Name,
        Guid[] StatusSetIds,
        BoardColumnPayload[] Columns,
        string? Version = null);

    private sealed record BoardColumnPayload(
        Guid Id,
        string Name,
        Guid[] StatusIds,
        string? Query,
        BoardDropStatusPayload[]? DropStatuses);

    private sealed record BoardDropStatusPayload(Guid StatusSetId, Guid StatusId);

    private sealed record MoveTaskRequest(Guid TaskId, string? Version);

    private sealed record BoardMovePayload(Guid Id, Guid StatusId, string Version, Guid TypeId);

    private sealed record BoardSavedPayload(Guid Id, string Name, string? Version);

    private sealed record BoardColumnInputRequest(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? Id,
        string Name,
        Guid[] StatusIds,
        Dictionary<string, string> DropStatuses,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Query);

    private sealed record CreateBoardRequest(
        string Name,
        Guid[] StatusSetIds,
        BoardColumnInputRequest[] Columns);

    private sealed record UpdateBoardRequest(
        string Name,
        Guid[] StatusSetIds,
        BoardColumnInputRequest[] Columns,
        string Version);

    private sealed record TaskCountEnvelope(TaskCountProjectPayload? Project);

    private sealed record TaskCountProjectPayload(TaskCountPagePayload? Tasks);

    private sealed record TaskCountPagePayload(int TotalCount);

    private sealed record BoardColumnTasksEnvelope(BoardColumnTasksProjectPayload? Project);

    private sealed record BoardColumnTasksProjectPayload(TasksPagePayload? ColumnTasks);

    private sealed record StatusesEnvelope(StatusesProjectPayload? Project);

    private sealed record StatusesProjectPayload(StatusPagePayload Statuses);

    private sealed record StatusPagePayload(int TotalCount, int Offset, int Limit, StatusPayload[] Data);

    private sealed record StatusPayload(Guid Id, string Name, string Color, string Icon);

    private sealed record StatusSetsEnvelope(StatusSetsProjectPayload? Project);

    private sealed record StatusSetsProjectPayload(StatusSetsPagePayload StatusSets);

    private sealed record StatusSetsPagePayload(int TotalCount, int Offset, int Limit, StatusSetPayload[] Data);

    private sealed record StatusSetPayload(Guid Id, string Name, Guid[] StatusIds);

    private sealed record SeriesEnvelope(SeriesProjectPayload? Project);

    private sealed record SeriesProjectPayload(SeriesPagePayload SeriesList);

    private sealed record SeriesPagePayload(int TotalCount, int Offset, int Limit, SeriesPayload[] Data);

    private sealed record SeriesPayload(Guid Id, string Name, string Prefix);

    private sealed record TasksEnvelope(TasksProjectPayload? Project);

    private sealed record TasksProjectPayload(TasksPagePayload Tasks);

    private sealed record TasksPagePayload(int TotalCount, int Offset, int Limit, TaskPayload[] Data);

    private sealed record TaskTreeEnvelope(TaskTreeProjectPayload? Project);

    private sealed record TaskTreeProjectPayload(TaskTreePagePayload TaskTree);

    private sealed record TaskTreePagePayload(
        int TotalCount,
        int TopLevelCount,
        int Offset,
        int Limit,
        TaskTreeItemPayload[] Data);

    private sealed record TaskTreeItemPayload(
        Guid Id,
        string Title,
        Guid StatusId,
        Guid TypeId,
        SeriesNumberPayload[] SeriesNumbers,
        DateTimeOffset UpdatedAt,
        int Depth,
        bool Repeated,
        int TreeChildCount,
        Guid[]? ParentIds = null,
        string? Description = null,
        TaskFieldSummaryPayload[]? Fields = null,
        DateTimeOffset? CreatedAt = null);

    private sealed record TaskPayload(
        Guid Id,
        string Title,
        Guid StatusId,
        Guid TypeId,
        SeriesNumberPayload[] SeriesNumbers,
        DateTimeOffset UpdatedAt,
        string? Description = null,
        TaskFieldSummaryPayload[]? Fields = null,
        string? Version = null,
        DateTimeOffset? CreatedAt = null);

    private sealed record TaskFieldSummaryPayload(Guid FieldId, string[] Values);

    private sealed record SeriesNumberPayload(Guid SeriesId, int Number);

    private sealed record TaskEnvelope(TaskProjectPayload? Project);

    private sealed record TaskProjectPayload(TaskDetailsPayload? Task);

    private sealed record TaskDetailsPayload(
        Guid Id,
        Guid ProjectId,
        string Title,
        string? Description,
        Guid TypeId,
        Guid StatusId,
        SeriesNumberPayload[] SeriesNumbers,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt,
        string Version,
        TaskFieldViewPayload[] FieldViews,
        TaskLinkViewPayload[] LinkViews);

    private sealed record TaskFieldViewPayload(
        Guid FieldId,
        string Name,
        string Type,
        bool Multiple,
        Guid? EnumId,
        bool Required,
        string Source,
        string[] Values,
        string[] Texts);

    private sealed record TaskLinkViewPayload(
        Guid TypeId,
        string TypeName,
        string Direction,
        string Name,
        LinkedTaskPayload Task);

    private sealed record LinkedTaskPayload(
        Guid Id,
        string Title,
        Guid StatusId,
        SeriesNumberPayload[] SeriesNumbers);

    private sealed record UpdateTaskRequest(Guid StatusId, string Version);

    private sealed record CreateTaskRequestPayload(
        string Title,
        string? Description,
        Guid TypeId,
        Guid? StatusId,
        Guid[]? SeriesIds,
        TaskFieldChangesRequest? Fields,
        NewTaskLinkRequest[]? Links = null);

    private sealed record NewTaskLinkRequest(Guid TypeId, Guid TaskId, string Direction);

    private sealed record UpdateTaskContentRequest(string Title, string Description, string Version);

    private sealed record TaskFieldChangesRequest
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public TaskFieldValueRequest[]? Values { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Guid[]? AddFields { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public NewOwnFieldRequest[]? NewOwnFields { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Guid[]? RemoveFields { get; init; }
    }

    private sealed record NewOwnFieldRequest(
        string Name,
        string Type,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Values,
        bool Required,
        bool Multiple,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? EnumId);

    private sealed record TaskFieldValueRequest(Guid FieldId, string[] Values);

    private sealed record UpdateTaskFieldsRequest(TaskFieldChangesRequest Fields, string Version);

    private sealed record UpdateTaskTypeRequest(Guid TypeId, Guid? StatusId, string Version);

    private sealed record TaskVocabularyEnvelope(TaskVocabularyProjectPayload? Project);

    private sealed record TaskVocabularyProjectPayload(
        TaskTypePagePayload TaskTypes,
        FieldDefinitionPagePayload Fields,
        FieldEnumPagePayload Enums,
        LinkTypePagePayload? LinkTypes = null,
        TaskOwnFieldPayload[]? TaskOwnFields = null);

    private sealed record TaskOwnFieldPayload(
        string Name,
        string Type,
        bool Required,
        bool Multiple,
        Guid? EnumId);

    private sealed record TaskTypePagePayload(int TotalCount, TaskTypeItemPayload[] Data);

    private sealed record TaskTypeItemPayload(
        Guid Id,
        string Name,
        Guid StatusSetId,
        TaskTypeFieldPayload[] Fields);

    private sealed record TaskTypeFieldPayload(Guid FieldId, bool Required);

    private sealed record FieldDefinitionPagePayload(int TotalCount, FieldDefinitionPayload[] Data);

    private sealed record FieldDefinitionPayload(Guid Id, string Name, string Type, bool Multiple, Guid? EnumId);

    private sealed record LinkTypePagePayload(int TotalCount, LinkTypeItemPayload[] Data);

    private sealed record LinkTypeItemPayload(
        Guid Id,
        string Name,
        string OutwardName,
        string InwardName,
        bool AllowCycles,
        bool Hierarchical,
        bool IsSymmetric);

    private sealed record FieldEnumPagePayload(int TotalCount, FieldEnumPayload[] Data);

    private sealed record FieldEnumPayload(Guid Id, string Name, FieldEnumValuePayload[] Values);

    private sealed record FieldEnumValuePayload(Guid Id, string Name);

    private sealed record ProjectSettingsEnvelope(ProjectSettingsProjectPayload? Project);

    private sealed record ProjectSettingsProjectPayload(
        Guid Id,
        string Name,
        DateTimeOffset CreatedAt,
        string Version,
        SettingsStatusPage Statuses,
        SettingsStatusSetPage StatusSets,
        SettingsTaskTypePage TaskTypes,
        SettingsSeriesPage SeriesList,
        SettingsFieldPage Fields,
        SettingsEnumPage Enums,
        SettingsLinkTypePage LinkTypes);

    private sealed record SettingsStatusPage(int TotalCount, SettingsStatusPayload[] Data);

    private sealed record SettingsStatusPayload(
        Guid Id,
        string Name,
        string Color,
        string Description,
        string Icon,
        string Version);

    private sealed record SettingsStatusSetPage(int TotalCount, SettingsStatusSetPayload[] Data);

    private sealed record SettingsStatusSetPayload(
        Guid Id,
        string Name,
        Guid[] StatusIds,
        string Version);

    private sealed record SettingsTaskTypePage(int TotalCount, SettingsTaskTypePayload[] Data);

    private sealed record SettingsTaskTypePayload(
        Guid Id,
        string Name,
        string Description,
        Guid StatusSetId,
        TaskTypeFieldPayload[] Fields,
        string Version);

    private sealed record SettingsSeriesPage(int TotalCount, SettingsSeriesPayload[] Data);

    private sealed record SettingsSeriesPayload(Guid Id, string Name, string Prefix, string Version);

    private sealed record SettingsFieldPage(int TotalCount, SettingsFieldPayload[] Data);

    private sealed record SettingsFieldPayload(
        Guid Id,
        string Name,
        string Type,
        bool Multiple,
        Guid? EnumId,
        string Version);

    private sealed record SettingsEnumPage(int TotalCount, SettingsEnumPayload[] Data);

    private sealed record SettingsEnumPayload(
        Guid Id,
        string Name,
        string Version,
        FieldEnumValuePayload[] Values);

    private sealed record SettingsLinkTypePage(int TotalCount, SettingsLinkTypePayload[] Data);

    private sealed record SettingsLinkTypePayload(
        Guid Id,
        string Name,
        string OutwardName,
        string InwardName,
        bool AllowCycles,
        bool Hierarchical,
        bool IsSymmetric,
        string Version);

    private sealed record AdminDataEnvelope(
        AdminUserPagePayload Users,
        AdminUserPagePayload Agents);

    private sealed record AdminUserPagePayload(int TotalCount, AdminUserPayload[] Data);

    private sealed record AdminUserPayload(
        Guid Id,
        string Username,
        string Kind,
        Guid? OwnerId,
        string? Email,
        bool IsAdmin,
        DateTimeOffset CreatedAt,
        string Version,
        bool IsAgent,
        AdminRightsPayload? Rights);

    private sealed record AdminRightsPayload(
        bool EditTasks,
        bool DeleteTasks,
        bool ConfigureProject,
        bool ManageSeries);

    private sealed record ProjectMembersEnvelope(ProjectMembersProjectPayload? Project);

    private sealed record ProjectMembersProjectPayload(AdminUserPagePayload Members);

    private sealed record MemberCandidatesEnvelope(AdminUserPagePayload Users);

    private sealed record ProjectMemberRightsRequest(
        bool EditTasks,
        bool DeleteTasks,
        bool ConfigureProject,
        bool ManageSeries);

    private sealed record AddProjectMemberRequest(Guid UserId, ProjectMemberRightsRequest? Rights);

    private sealed record UpdateProjectMemberRequest(ProjectMemberRightsRequest Rights);

    private sealed record AgentTokensEnvelope(AgentTokensPagePayload? AgentTokens);

    private sealed record AgentTokensPagePayload(
        int TotalCount,
        int Offset,
        int Limit,
        AgentTokenPayload[] Data);

    private sealed record AgentTokenPayload(
        Guid Id,
        Guid AgentId,
        string Name,
        string Prefix,
        DateTimeOffset CreatedAt,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset? LastUsedAt,
        DateTimeOffset? RevokedAt);

    private sealed record MeEnvelope(AdminUserPayload? Me);

    private sealed record CreateAgentRequest(string Username);

    private sealed record UpdateAgentRequest(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Username,
        string Version,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AdminRightsRequest? Rights);

    private sealed record AdminRightsRequest(
        bool EditTasks,
        bool DeleteTasks,
        bool ConfigureProject,
        bool ManageSeries);

    private sealed record CreateAgentTokenRequest(string Name, DateTimeOffset? ExpiresAt);

    private sealed record AgentTokenIssuedPayload(string Token, AgentTokenPayload Info);

    private sealed record UpdateUserRequest(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Username,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Email,
        string Version);

    private sealed record ChangePasswordRequest(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CurrentPassword,
        string NewPassword);

    private sealed record AddTaskCommentRequest(string Body, Guid? ParentId);

    private sealed record UpdateTaskCommentRequest(string Body, string Version);

    private sealed record ApiErrorPayload(string? Error, string? Code);

    private sealed record ResolveTaskEnvelope(ResolveTaskProjectPayload? Project);

    private sealed record ResolveTaskProjectPayload(TaskPayload[] ResolveTasks);

    private sealed record TaskSearchEnvelope(TaskSearchProjectPayload? Project);

    private sealed record TaskSearchProjectPayload(TaskSearchHitPayload[]? TaskSearch);

    private sealed record TaskSearchHitPayload(
        double Score,
        string? Field,
        string? Match,
        TaskSearchSnippetPayload? Snippet,
        TaskPayload? Task);

    private sealed record TaskSearchSnippetPayload(string Text);

    private sealed record TaskCommentsEnvelope(TaskCommentsProjectPayload? Project);

    private sealed record TaskCommentsProjectPayload(TaskCommentPayload[]? TaskComments);

    private sealed record TaskCommentPayload(
        Guid Id,
        Guid TaskId,
        Guid? ParentId,
        int Depth,
        CommentAuthorPayload? Author,
        string? Body,
        DateTimeOffset CreatedAt,
        DateTimeOffset? EditedAt,
        bool Deleted,
        bool Mine,
        string Version);

    private sealed record CommentAuthorPayload(Guid Id, string Name, string Kind);

    private sealed record SettingsRestStatusPayload(
        Guid Id,
        string Name,
        string Color,
        string? Description,
        string? Icon,
        string Version);

    private sealed record SettingsRestStatusSetPayload(
        Guid Id,
        string Name,
        Guid[]? StatusIds,
        string Version);

    private sealed record SettingsRestTypeFieldPayload(Guid FieldId, bool Required);

    private sealed record SettingsRestTaskTypePayload(
        Guid Id,
        string Name,
        string? Description,
        Guid StatusSetId,
        SettingsRestTypeFieldPayload[]? Fields,
        string Version);

    private sealed record SettingsRestSeriesPayload(Guid Id, string Name, string Prefix, string Version);

    private sealed record SettingsRestFieldPayload(
        Guid Id,
        string Name,
        string Type,
        bool Multiple,
        Guid? EnumId,
        string Version);

    private sealed record SettingsRestEnumValuePayload(Guid Id, string Name);

    private sealed record SettingsRestEnumPayload(
        Guid Id,
        string Name,
        SettingsRestEnumValuePayload[]? Values,
        string Version);

    private sealed record SettingsRestLinkTypePayload(
        Guid Id,
        string Name,
        string OutwardName,
        string InwardName,
        bool AllowCycles,
        bool Hierarchical,
        string Version);

    private sealed record TaskQueryAnalysisEnvelope(TaskQueryAnalysisProjectPayload? Project);

    private sealed record TaskQueryAnalysisProjectPayload(TaskQueryAnalysisPayload? TaskQueryAnalysis);

    private sealed record TaskQueryAnalysisPayload(
        bool Valid,
        bool HasSort,
        TaskQueryErrorPayload[]? Errors,
        TaskQuerySuggestionPayload[]? Suggestions);

    private sealed record TaskQueryErrorPayload(
        string Code,
        string Message,
        TaskQueryParamPayload[]? Params,
        int Start,
        int End);

    private sealed record TaskQueryParamPayload(string Name, string Value);

    private sealed record TaskQuerySuggestionPayload(
        string Kind,
        string Label,
        string Insert,
        int Start,
        int End,
        int Caret,
        string? Detail);
}
