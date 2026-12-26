using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Tasker.Core.Dto;
using Tasker.Core.Projects;

namespace Tasker.Mcp.Tools;

/// <summary>Рабочие области MCP (десктоп и демон). На сервере область одна, инструмент не регистрируется.</summary>
[McpServerToolType]
public static class WorkspaceTools
{
    /// <summary>Результат: объект, а не голый массив — у инструмента MCP корень результата объект.</summary>
    public record WorkspaceList(McpWorkspace[] Workspaces);

    [McpServerTool(Name = WorkspaceArgument.ListTool, ReadOnly = true)]
    [Description(
        "Deprecated alias for list_project_providers: lists the legacy workspaces (provider folders with their own projects and tasks) this MCP server gives access to: " +
        "name (the key used by the legacy `workspace` argument), path, status (open/opening/failed) and the number of projects. " +
        "Prefer list_project_providers: it also gives the provider id and key. " +
        "Only these workspaces can be used: any other folder is not found.")]
    public static async Task<WorkspaceList> ListWorkspaces(IMcpWorkspaces workspaces, CancellationToken ct)
    {
        var result = new List<McpWorkspace>();
        foreach (var workspace in workspaces.List())
        {
            if (workspace.Status != McpWorkspaceStatus.Open || workspaces.Enter(workspace.Name) is not { } scope)
            {
                result.Add(workspace);
                continue;
            }

            await using (scope)
                result.Add(workspace with { Projects = await CountProjects(scope, ct) });
        }

        return new WorkspaceList([.. result]);
    }

    /// <summary>Сколько проектов у открытого провайдера (для list_workspaces и list_project_providers).</summary>
    internal static async Task<int> CountProjects(McpWorkspaceScope scope, CancellationToken ct) =>
        (await scope.Services.GetRequiredService<ProjectService>().GetRange(new Page(0, 1), ct)).TotalCount;
}
