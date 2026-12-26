using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Tasker.Mcp.Tools;

/// <summary>
/// Провайдеры проектов локального MCP (десктоп и демон). На сервере он один и инструмент не регистрируется.
/// </summary>
[McpServerToolType]
public static class ProjectProviderTools
{
    /// <summary>Результат: объект, а не голый массив — у инструмента MCP корень результата объект.</summary>
    public sealed record ProviderList(McpProjectProvider[] Providers);

    [McpServerTool(Name = WorkspaceArgument.ProviderListTool, ReadOnly = true)]
    [Description(
        "Lists the project providers (local folders that provide projects, with their own projects and users) this MCP server gives access to: " +
        "id (stable hash of the path, the providerId of /api/project-catalog), key (the folder key used by /w/{key} and the legacy `workspace` argument), " +
        "name, path, state (ready/opening/error), projectCount (open providers only) and error. " +
        "A tool that takes projectId can be called with projectId alone: its provider is found by the project across all open providers. " +
        "Pass `provider` (this id or key) or the legacy `workspace` argument to choose a provider explicitly — for example when the same projectId exists in several providers, " +
        "or for tools without projectId (whoami, list_users, create_project, list_workspace_problems).")]
    public static async Task<ProviderList> ListProjectProviders(IMcpWorkspaces workspaces, CancellationToken ct)
    {
        var providers = workspaces.Providers();
        var result = new List<McpProjectProvider>(providers.Count);
        foreach (var provider in providers)
        {
            if (provider.State != McpProviderState.Ready || provider.Key is not { } key)
            {
                result.Add(provider);
                continue;
            }

            try
            {
                if (workspaces.Enter(key) is not { } scope)
                {
                    result.Add(provider);
                    continue;
                }

                await using (scope)
                    result.Add(provider with { ProjectCount = await WorkspaceTools.CountProjects(scope, ct) });
            }
            catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
            {
                // Один нечитаемый провайдер не убирает остальных из списка (как в /api/project-catalog).
                result.Add(provider with { State = McpProviderState.Error, Error = e.Message });
            }
        }

        return new ProviderList([.. result]);
    }
}
