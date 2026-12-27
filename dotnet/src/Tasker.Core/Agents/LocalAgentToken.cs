namespace Tasker.Core.Agents;

/// <summary>
/// Заголовки выбора агента в локальном MCP (демон): id агента и его локальный токен.
/// Идут только в паре; без заголовков вызов идёт от локального агента <c>agent</c> области.
/// </summary>
public static class LocalAgentAuth
{
    public const string AgentHeader = "X-Tasker-Agent";
    public const string TokenHeader = "X-Tasker-Agent-Token";
}

/// <summary>
/// Локальный токен агента для демона MCP (<c>tasker-mcpd</c>). В отличие от серверного токена
/// (<see cref="AgentToken"/>) привязан к провайдеру (папке) и лежит не в <c>.tasker</c>, а в каталоге данных Tasker.
/// Значение показывается один раз при выпуске и хранится только его хэш.
/// </summary>
public record LocalAgentToken
{
    public required Guid Id { get; init; }

    /// <summary>Провайдер (рабочая область), в котором действует токен: <c>WorkspaceLocation.Id</c>.</summary>
    public required string ProviderId { get; init; }

    public required Guid AgentId { get; init; }

    /// <summary>Для людей: где используется токен («Claude Code на ноутбуке»).</summary>
    public required string Name { get; init; }

    /// <summary>Начало токена (<c>tskl_Ab12Cd34</c>) — чтобы узнать его в списке, не храня целиком.</summary>
    public required string Prefix { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>null — бессрочный (до отзыва).</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    public DateTimeOffset? LastUsedAt { get; init; }
    public DateTimeOffset? RevokedAt { get; init; }
}

/// <summary>Выпущенный локальный токен: <see cref="Value"/> показывается только здесь, один раз.</summary>
public record IssuedLocalAgentToken(LocalAgentToken Token, string Value);

/// <summary>
/// Проверка локального токена агента: демон MCP сверяет предъявленное значение с выпущенным
/// ранее токеном этого агента в выбранном провайдере.
/// </summary>
public interface ILocalAgentTokens
{
    /// <returns>true — значение — действующий токен этого агента этого провайдера.</returns>
    Task<bool> Verify(string providerId, Guid agentId, string value, CancellationToken ct = default);
}
