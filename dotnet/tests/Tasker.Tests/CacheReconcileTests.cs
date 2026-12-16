using Tasker.Core.Workspace;
using Xunit;

namespace Tasker.Tests;

/// <summary>Страховочная сверка индекса, запускаемая демоном при пропуске файловых событий.</summary>
public class CacheReconcileTests
{
    [Fact]
    public async Task Batched_rescan_removes_a_file_missing_from_disk()
    {
        using var workspace = TestWorkspace.Create("files");
        Assert.Equal(0, (await workspace.Run("project", "create", "Demo")).Code);

        await using var session = await Session.Open(new WorkspaceSettings(workspace.Root), CancellationToken.None);
        var projectFile = Assert.Single(Directory.EnumerateFiles(Path.Combine(workspace.Root, ".tasker", "projects"), "project.yaml", SearchOption.AllDirectories));
        File.Delete(projectFile);

        await session.Get<IWorkspaceIndex>().RescanInBatches();

        var listed = await workspace.Run("project", "list");
        Assert.Equal(0, listed.Code);
        Assert.DoesNotContain("Demo", listed.Out);
    }
}
