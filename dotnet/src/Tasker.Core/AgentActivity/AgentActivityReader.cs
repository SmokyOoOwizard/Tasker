using Tasker.Core.Agents;
using Tasker.Core.Projects;
using Tasker.Core.Dto;

namespace Tasker.Core.AgentActivity;

/// <summary>Read boundary: agent management and project visibility must both hold.</summary>
public sealed class AgentActivityReader(AgentService agents, IProjectAccess access, IProjectStorage projects, IAgentActivityStorage storage)
{
    /// <returns>null if the agent is missing or not manageable by this human.</returns>
    public async Task<IReadOnlyList<TaskActivityPageItem>?> Read(Guid agentId, long? beforeSequence, int limit,
        CancellationToken ct = default)
    {
        if (await agents.GetById(agentId, ct) is null) return null;
        var allowed = await access.VisibleProjectIds(ct);
        var existing = new List<Guid>();
        var offset = 0;
        while (true)
        {
            var page = await projects.GetRange(allowed, new Page(offset, Page.MaxLimit), ct);
            existing.AddRange(page.Data.Select(p => p.Id));
            offset += page.Data.Length;
            if (page.Data.Length == 0 || offset >= page.TotalCount) break;
        }
        return await storage.VisiblePage(agentId, existing, beforeSequence, limit, ct);
    }
}
