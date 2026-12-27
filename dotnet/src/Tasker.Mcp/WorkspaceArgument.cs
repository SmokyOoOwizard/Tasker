using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tasker.Core.Agents;
using Tasker.Core.Projects;
using Tasker.Core.Users;

namespace Tasker.Mcp;

/// <summary>
/// Провайдер и проект — аргументы вызова. Адрес MCP один (<see cref="McpRegistration.Path"/>) на все провайдеры (рабочие области);
/// у каждого инструмента, кроме <c>list_workspaces</c> и <c>list_project_providers</c>, есть:
/// <list type="bullet">
/// <item><c>provider</c> — id или ключ провайдера из <c>list_project_providers</c>;</item>
/// <item><c>workspace</c> — прежний аргумент: имя области или её путь (оставлен для совместимости).</item>
/// </list>
/// Если передан <c>projectId</c>, а <c>workspace</c>/<c>provider</c> нет, провайдер ищется по проекту среди всех открытых:
/// провайдер один — он и берётся, несколько (один id проекта в нескольких провайдерах) — <c>[invalid]</c> с подсказкой.
/// Если разрешён ровно один провайдер, его можно не указывать (как <see cref="DefaultProject"/> с <c>projectId</c>).
/// <c>list_projects</c> без провайдера и проекта собирает проекты всех открытых провайдеров. Остальные инструменты
/// без <c>projectId</c> (<c>whoami</c>, <c>list_users</c>, <c>create_project</c>…) по-прежнему требуют выбрать провайдера.
/// <para>
/// Как и <see cref="DefaultProject"/>, делается в одном месте: (1) схема каждого инструмента получает <c>provider</c>
/// и <c>workspace</c> (<see cref="AddTo"/>), (2) фильтр вызова (<see cref="Filter"/>) убирает аргументы, открывает
/// провайдера и подменяет сервисы вызова на контейнер этой области. Сами инструменты не знают о выборе провайдера.
/// </para>
/// <para>
/// Агент в области: заголовок <see cref="McpRegistration.AgentHeader"/> (id агента этой области) вместе с его локальным
/// токеном <see cref="McpRegistration.AgentTokenHeader"/>; без заголовков — её локальный агент <c>agent</c>.
/// </para>
/// </summary>
internal static class WorkspaceArgument
{
    public const string Argument = "workspace";

    /// <summary>Id (хэш пути) или ключ провайдера из <c>list_project_providers</c>.</summary>
    public const string ProviderArgument = "provider";

    /// <summary>Прежний инструмент-список областей; оставлен как псевдоним <c>list_project_providers</c>.</summary>
    public const string ListTool = "list_workspaces";

    public const string ProviderListTool = "list_project_providers";

    /// <summary>Инструмент, который сам обходит открытых провайдеров, когда провайдер не выбран: <c>list_projects</c>.</summary>
    private const string AggregateListTool = "list_projects";

    private static readonly string[] ProviderFreeTools = [ListTool, ProviderListTool];

    public static bool Takes(Tool tool) =>
        !ProviderFreeTools.Contains(tool.Name)
        && tool.InputSchema.ValueKind == JsonValueKind.Object
        && tool.InputSchema.TryGetProperty("properties", out var properties)
        && properties.ValueKind == JsonValueKind.Object
        && properties.TryGetProperty(Argument, out _);

    /// <summary>Схема инструмента: добавляет необязательные <c>provider</c> (основной аргумент) и <c>workspace</c> (прежний псевдоним). Идемпотентна.</summary>
    public static void AddTo(Tool tool)
    {
        if (ProviderFreeTools.Contains(tool.Name))
            return;

        var schema = JsonNode.Parse(tool.InputSchema.GetRawText())!.AsObject();
        if (schema["properties"] is not JsonObject properties)
            schema["properties"] = properties = new JsonObject();

        properties[ProviderArgument] = new JsonObject
        {
            ["type"] = "string",
            ["description"] =
                "Provider (a folder that provides projects, with its data in <folder>/.tasker) to work in: its id or key from list_project_providers. " +
                "Usually omit it: a tool with projectId resolves the provider by the project across all open providers, " +
                "and needs provider only when that projectId exists in several of them. " +
                "For tools without projectId (whoami, list_users, create_project, list_workspace_problems) it chooses the provider when several are available."
        };
        properties[Argument] = new JsonObject
        {
            ["type"] = "string",
            ["description"] =
                "Deprecated alias for `provider`: the legacy workspace locator — a folder name from list_workspaces or its path. " +
                "Prefer projectId alone (a tool with projectId finds its provider) or the provider argument (its id or key from list_project_providers). " +
                "Optional if exactly one provider is available; with several it is required unless projectId or provider is given. " +
                "A provider that is still opening is waited for a few seconds; if it is still not ready the call fails with [unavailable] (retry later), " +
                "and with [failed] if it could not be opened."
        };
        tool.InputSchema = JsonSerializer.SerializeToElement(schema);
    }

    /// <summary>Фильтр вызова: открывает провайдера (по аргументу или по projectId) и отвечает понятной ошибкой, если выбрать нельзя.</summary>
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Filter(McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, ct) =>
        {
            if (context.MatchedPrimitive is not McpServerTool tool || !Takes(tool.ProtocolTool))
                return await next(context, ct);

            var services = (context.Services ?? context.Server.Services)!;
            var catalog = services.GetRequiredService<IMcpWorkspaces>();

            if (!TryTake(context.Params, Argument, out var requestedWorkspace))
                return ErrorText.Error($"[invalid] {Argument} must be a string: the legacy folder name or path from {ListTool}");
            if (!TryTake(context.Params, ProviderArgument, out var requestedProvider))
                return ErrorText.Error($"[invalid] {ProviderArgument} must be a string: the provider id or key from {ProviderListTool}");

            var providers = catalog.Providers();
            McpProjectProvider? wanted = null;
            if (requestedProvider != null)
            {
                wanted = FindProvider(providers, requestedProvider);
                if (wanted == null)
                    return ErrorText.Error($"[not_found] Provider '{requestedProvider}' not found; {ProviderListTool} shows the available ones");
            }

            McpWorkspaceScope? scope;
            if (requestedWorkspace != null)
            {
                var chosen = await Choose(catalog, requestedWorkspace, ct);
                scope = chosen.Scope;
                if (scope == null)
                    return chosen.Failure!;

                if (wanted != null && !string.Equals(scope.Provider.Id, wanted.Id, StringComparison.Ordinal))
                {
                    await scope.DisposeAsync();
                    return ErrorText.Error(
                        $"[invalid] {Argument} '{requestedWorkspace}' and {ProviderArgument} '{requestedProvider}' point to different providers");
                }
            }
            else if (wanted != null)
            {
                // Идём по пути, а не по ключу: у открывающейся области ключа ещё нет, а Choose умеет её дождаться.
                var chosen = await Choose(catalog, wanted.Path, ct);
                scope = chosen.Scope;
                if (scope == null)
                    return chosen.Failure!;
            }
            else if (ReadProjectId(context.Params) is { } projectId)
            {
                if (providers.Count == 0)
                    return ErrorText.Error(
                        $"[invalid] provider is required: no provider is available to MCP (allow a folder with 'tasker mcp provider add <path>')");

                var chosen = await ChooseByProject(catalog, providers, projectId, ct);
                scope = chosen.Scope;
                if (scope == null)
                    return chosen.Failure!;
            }
            else
            {
                if (providers.Count == 0)
                    return ErrorText.Error(
                        $"[invalid] provider is required: no provider is available to MCP (allow a folder with 'tasker mcp provider add <path>')");

                if (providers.Count == 1)
                {
                    var chosen = await Choose(catalog, providers[0].Path, ct);
                    scope = chosen.Scope;
                    if (scope == null)
                        return chosen.Failure!;
                }
                else if (tool.ProtocolTool.Name == AggregateListTool)
                {
                    // list_projects без выбранного провайдера сам обходит всех открытых провайдеров.
                    return await next(context, ct);
                }
                else
                {
                    return ErrorText.Error(
                        $"[invalid] provider or projectId is required: {providers.Count} providers are available ({string.Join(", ", providers.Select(Label))}); " +
                        $"{ProviderListTool} shows them. A tool with projectId can also be called with projectId alone.");
                }
            }

            await using (scope)
            {
                var http = services.GetRequiredService<IHttpContextAccessor>().HttpContext;
                if (http != null)
                {
                    var (agentId, failure) = await AgentOf(http, scope, services, ct);
                    if (agentId is not { } actor)
                        return ErrorText.Error(failure!);

                    http.User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(AgentTokenAuthenticationHandler.UserIdClaim, actor.ToString())], "LocalAgent"));
                }

                context.Services = scope.Services;
                var author = await scope.Services.GetRequiredService<Tasker.Core.Locks.IEditorIdentity>().Current(ct);
                using (Tasker.Core.Locks.ChangeAuthor.Begin(author))
                    return await next(context, ct);
            }
        };

    /// <summary>Сколько вызов ждёт открытия области (демон открывает их в фоне после старта), прежде чем отдать <c>[unavailable]</c>.</summary>
    internal static TimeSpan OpenWait { get; set; } =
        int.TryParse(Environment.GetEnvironmentVariable("TASKER_MCP_OPEN_WAIT_MS"), out var ms) && ms >= 0 ? TimeSpan.FromMilliseconds(ms) : TimeSpan.FromSeconds(5);

    private static readonly TimeSpan OpenPoll = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Открывает область по аргументу или (аргумента нет) единственную разрешённую; иначе — ошибка для агента.
    /// Область, которая ещё открывается, вызов ждёт до <see cref="OpenWait"/>: после запуска демона это секунды, а не ошибка агента.
    /// </summary>
    private static async Task<(McpWorkspaceScope? Scope, CallToolResult? Failure)> Choose(IMcpWorkspaces catalog, string? requested, CancellationToken ct)
    {
        var all = catalog.List();

        if (requested == null)
        {
            if (all.Count == 0)
            {
                return (null, ErrorText.Error(
                    $"[invalid] provider is required: no provider is available to MCP (allow one with 'tasker mcp provider add <path>')"));
            }

            if (all.Count > 1)
            {
                return (null, ErrorText.Error(
                    $"[invalid] provider is required: {all.Count} providers are available ({string.Join(", ", all.Select(x => x.Name))}); {ProviderListTool} shows them"));
            }

            requested = all[0].Path;
        }

        var deadline = DateTime.UtcNow + OpenWait;
        while (true)
        {
            if (catalog.Enter(requested) is { } scope)
                return (scope, null);

            // Разрешена, но не открыта (открывается или не открылась): область «есть», но работать в ней пока нельзя.
            var unavailable = catalog.List().FirstOrDefault(x =>
                string.Equals(x.Name, requested, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Path, requested, StringComparison.Ordinal));
            if (unavailable == null)
            {
                // Неизвестная и не разрешённая — одинаковый ответ: по нему нельзя узнать, какие ещё папки есть на машине.
                return (null, ErrorText.Error($"[not_found] Provider '{requested}' not found; {ProviderListTool} shows the available ones"));
            }

            if (unavailable.Status == McpWorkspaceStatus.Failed)
            {
                return (null, ErrorText.Error(
                    $"[failed] Provider '{unavailable.Name}' could not be opened"
                    + (unavailable.Error == null ? "" : $": {unavailable.Error}")
                    + "; fix the folder (the server retries on its own every 30 s) or check status in " + ProviderListTool));
            }

            // Opening (или уже Open, но Enter не удался из-за закрытия) — ждём.
            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                return (null, ErrorText.Error(
                    $"[unavailable] Provider '{unavailable.Name}' is opening, retry in {RetryAfterSeconds} s (this is temporary, not an error in the call)"));
            }

            await Task.Delay(left < OpenPoll ? left : OpenPoll, ct);
        }
    }

    /// <summary>
    /// Открывает провайдера по projectId среди всех открытых провайдеров. Один проект с таким id — его провайдер;
    /// несколько (один id проекта в разных провайдерах) — <c>[invalid]</c> с подсказкой передать <c>provider</c> или <c>workspace</c>;
    /// ни одного — <c>[not_found]</c>. Пока провайдеры открываются, вызов ждёт до <see cref="OpenWait"/>.
    /// </summary>
    private static async Task<(McpWorkspaceScope? Scope, CallToolResult? Failure)> ChooseByProject(
        IMcpWorkspaces catalog, IReadOnlyList<McpProjectProvider> initial, Guid projectId, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + OpenWait;
        var providers = initial;

        while (true)
        {
            var matches = new List<McpProjectProvider>();
            foreach (var provider in providers)
            {
                if (provider.State != McpProviderState.Ready || provider.Key is not { } key)
                    continue;

                if (catalog.Enter(key) is not { } probe)
                    continue;

                await using (probe)
                {
                    try
                    {
                        if (await probe.Services.GetRequiredService<ProjectService>().GetById(projectId, ct) != null)
                            matches.Add(provider);
                    }
                    catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
                    {
                        // Один нечитаемый провайдер не должен мешать поиску в остальных.
                    }
                }
            }

            if (matches.Count > 1)
            {
                return (null, ErrorText.Error(
                    $"[invalid] projectId '{projectId}' exists in {matches.Count} providers ({string.Join(", ", matches.Select(Label))}); " +
                    $"pass {ProviderArgument} (its id or key) or {Argument} (its name or path) to choose one"));
            }

            if (matches.Count == 1)
            {
                // Вход мог не получиться, пока мы читали: область закрывается — пробуем ещё раз до срока.
                if (catalog.Enter(matches[0].Key!) is { } scope)
                    return (scope, null);
            }
            else
            {
                var opening = providers.Where(x => x.State == McpProviderState.Opening).ToArray();
                if (opening.Length == 0)
                {
                    return (null, ErrorText.Error(
                        $"[not_found] projectId '{projectId}' not found in any provider ({string.Join(", ", providers.Select(Label))}); " +
                        $"{ProviderListTool} shows the available providers"));
                }

                var leftForOpening = deadline - DateTime.UtcNow;
                if (leftForOpening <= TimeSpan.Zero)
                {
                    return (null, ErrorText.Error(
                        $"[unavailable] projectId '{projectId}' was not found yet: providers {string.Join(", ", opening.Select(Label))} are opening, " +
                        $"retry in {RetryAfterSeconds} s (this is temporary, not an error in the call)"));
                }
            }

            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                return (null, ErrorText.Error(
                    $"[unavailable] projectId '{projectId}' is not available yet: a provider is closing, retry in {RetryAfterSeconds} s " +
                    "(this is temporary, not an error in the call)"));
            }

            await Task.Delay(left < OpenPoll ? left : OpenPoll, ct);
            providers = catalog.Providers();
        }
    }

    /// <summary>Через сколько секунд стоит повторить вызов, когда область ещё открывается.</summary>
    internal const int RetryAfterSeconds = 2;

    /// <summary>Провайдер по id (хэш пути) или ключу из <c>list_project_providers</c>; иначе null.</summary>
    private static McpProjectProvider? FindProvider(IReadOnlyList<McpProjectProvider> providers, string locator) =>
        providers.FirstOrDefault(x => string.Equals(x.Id, locator, StringComparison.OrdinalIgnoreCase))
        ?? providers.FirstOrDefault(x => x.Key != null && string.Equals(x.Key, locator, StringComparison.OrdinalIgnoreCase));

    private static string Label(McpProjectProvider provider) => provider.Key ?? provider.Name;

    /// <summary>projectId из аргументов, если он задан (null и отсутствие — «не задан», как в <see cref="DefaultProject"/>).</summary>
    private static Guid? ReadProjectId(CallToolRequestParams? request)
    {
        if (request?.Arguments is not { } arguments
            || !arguments.TryGetValue(DefaultProject.Argument, out var value)
            || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;

        return value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var id) ? id : null;
    }

    /// <summary>
    /// Агент вызова. Без заголовков — локальный агент области (как и раньше): вызов без заголовка разрешён.
    /// Заголовок id действует только вместе с локальным токеном именно этого агента в выбранной области:
    /// один id (чужой или свой) без секрета писать от имени агента не даёт.
    /// </summary>
    private static async Task<(Guid? Id, string? Failure)> AgentOf(
        HttpContext http, McpWorkspaceScope scope, IServiceProvider services, CancellationToken ct)
    {
        var idHeader = http.Request.Headers[McpRegistration.AgentHeader].ToString();
        var tokenHeader = http.Request.Headers[McpRegistration.AgentTokenHeader].ToString();

        if (string.IsNullOrEmpty(idHeader) && string.IsNullOrEmpty(tokenHeader))
            return (await scope.Services.GetRequiredService<LocalMcpAgent>().GetId(scope.Services, ct), null);

        if (string.IsNullOrEmpty(idHeader))
            return (null,
                $"[forbidden] {McpRegistration.AgentHeader} is required with {McpRegistration.AgentTokenHeader}: " +
                "pass the agent id in that header together with its local token");

        // Неизвестный id (в том числе из чужой области) — как и раньше: такого агента здесь нет.
        if (!Guid.TryParse(idHeader, out var id)
            || await scope.Services.GetRequiredService<IUserStorage>().GetById(id, ct) is not { IsAgent: true })
            return (null, $"[forbidden] {McpRegistration.AgentHeader}: no agent with id '{idHeader}' in provider '{scope.Name}'");

        if (string.IsNullOrEmpty(tokenHeader))
            return (null,
                $"[forbidden] {McpRegistration.AgentTokenHeader} is required with {McpRegistration.AgentHeader}: " +
                "an agent id alone is not enough; issue a local agent token with 'tasker agent connect <agent>' and pass it in that header");

        var tokens = services.GetService<ILocalAgentTokens>();
        if (tokens == null || !await tokens.Verify(scope.Provider.Id, id, tokenHeader, ct))
            return (null,
                $"[forbidden] {McpRegistration.AgentTokenHeader}: invalid token for agent '{id}' in provider '{scope.Name}'; " +
                "issue a new one with 'tasker agent connect <agent>'");

        return (id, null);
    }

    /// <summary>Забирает аргумент из аргументов вызова (инструмент его не знает). false — значение не строка.</summary>
    private static bool TryTake(CallToolRequestParams? request, string name, out string? value)
    {
        value = null;
        if (request?.Arguments is not { } arguments || !arguments.Remove(name, out var raw))
            return true;

        switch (raw.ValueKind)
        {
            case JsonValueKind.Null or JsonValueKind.Undefined:
                return true;
            case JsonValueKind.String:
                value = string.IsNullOrWhiteSpace(raw.GetString()) ? null : raw.GetString()!.Trim();
                return true;
            default:
                return false;
        }
    }
}
