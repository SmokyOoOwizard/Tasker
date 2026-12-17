using Tasker.Core.Agents;
using Tasker.Core.Projects;
using Tasker.Core.Dto;
using Tasker.Core.Tasks;

namespace Tasker.Core.AgentActivity;

/// <summary>Read boundary: agent management and project visibility must both hold.</summary>
public sealed class AgentActivityReader(AgentService agents, IProjectAccess access, IProjectStorage projects, ITaskStorage tasks, IAgentActivityStorage storage)
{
    /// <returns>null if the agent is missing or not manageable by this human.</returns>
    public async Task<IReadOnlyList<TaskActivityPageItem>?> Read(Guid agentId, long? beforeSequence, int limit,
        CancellationToken ct = default)
    {
        if (await agents.GetById(agentId, ct) is null) return null;
        var allowed = await access.VisibleProjectIds(ct);
        var existing = new Dictionary<Guid, string>();
        var offset = 0;
        while (true)
        {
            var page = await projects.GetRange(allowed, new Page(offset, Page.MaxLimit), ct);
            foreach (var project in page.Data) existing[project.Id] = project.Name;
            offset += page.Data.Length;
            if (page.Data.Length == 0 || offset >= page.TotalCount) break;
        }
        var rows = await storage.VisiblePage(agentId, existing.Keys.ToArray(), beforeSequence, limit, ct);
        var titles = new Dictionary<(Guid, Guid), string?>();
        var result = new List<TaskActivityPageItem>(rows.Count);
        foreach (var row in rows)
        {
            var entry = row.Entry;
            string? title = null;
            if (entry.Outcome == TaskActivityOutcome.Success && entry.ProjectId is { } projectId && entry.TaskId is { } taskId)
            {
                if (!titles.TryGetValue((projectId, taskId), out title))
                {
                    title = (await tasks.GetById(projectId, taskId, ct))?.Title;
                    titles[(projectId, taskId)] = title;
                }
                title ??= entry.After?.Title ?? entry.Before?.Title;
            }
            result.Add(row with { ProjectName = entry.ProjectId is { } p ? existing.GetValueOrDefault(p) : null, TaskTitle = title });
        }
        return result;
    }
}
