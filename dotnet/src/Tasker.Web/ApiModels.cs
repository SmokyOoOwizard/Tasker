using Tasker.Core;
using Tasker.Core.Agents;
using Tasker.Daemon;
using Tasker.Storage.Files.Workspaces;

namespace Tasker.Web;

public sealed record ApiError(string Error, string Code, IReadOnlyDictionary<string, object?> Params, IReadOnlyList<ErrorUsage> Usages)
{
    public static ApiError From(TaskerException exception) =>
        new(exception.Error.Message, exception.Error.Code, exception.Error.Params, exception.Error.Usages);
}

public sealed record AuthRegistration(bool Open);

public sealed record HealthStatus(string Status, string Mode);

public sealed record AgentTokenIssued(string Token, AgentToken Info);

/// <summary>Локальный токен агента (демон MCP): значение показывается один раз.</summary>
public sealed record LocalAgentTokenIssued(string Token, LocalAgentToken Info);

/// <summary>Тело выпуска локального токена: имя необязательно (по умолчанию «MCP»), срок тоже.</summary>
public sealed record CreateLocalAgentToken(string? Name, DateTimeOffset? ExpiresAt);

public sealed record WorkspaceMcpInfo(
    DaemonState Daemon,
    int? Port,
    string? Url,
    string? Workspace,
    WorkspaceState? WorkspaceState,
    string? Error,
    string AgentHeader);

public sealed record GraphQLRequest(string Query, string? OperationName, Dictionary<string, object?>? Variables);

public sealed record GraphQLError(string Message, object[]? Path, Dictionary<string, object?>? Extensions);

public sealed record GraphQLResponse(Dictionary<string, object?>? Data, GraphQLError[]? Errors);
