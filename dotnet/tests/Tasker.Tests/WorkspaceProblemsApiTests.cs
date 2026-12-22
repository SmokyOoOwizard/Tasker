using System.Net;
using Tasker.Storage.Files;
using Tasker.Storage.Files.Index;
using Xunit;

namespace Tasker.Tests;

public class WorkspaceProblemsApiTests
{
    [Fact]
    public async Task Local_graphql_reads_workspace_problems()
    {
        await using var api = await ApiHost.Start("files");
        var directory = new TaskerDirectory(api.Root);
        var main = Directory.GetDirectories(directory.Projects).Single();
        var second = Path.Combine(directory.Projects, "old-name-" + api.ProjectId.ToString("N")[..8]);
        var statusFolder = Path.Combine(second, "statuses");
        Directory.CreateDirectory(statusFolder);
        var statusFile = Directory.GetFiles(Path.Combine(main, "statuses")).Single();
        File.Move(statusFile, Path.Combine(statusFolder, Path.GetFileName(statusFile)));
        await api.Lease.Resolve<WorkspaceIndex>().Rescan();

        var (status, body) = await api.Get("/workspace/problems");
        Assert.Equal(HttpStatusCode.OK, status);
        var problem = Assert.Single(body!["data"]!.AsArray());
        Assert.Equal("projects/" + Path.GetFileName(second), problem!["path"]!.GetValue<string>());
        Assert.NotEmpty(problem["error"]!.GetValue<string>());
    }
}
