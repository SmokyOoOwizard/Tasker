using Xunit;

namespace Tasker.Tests;

/// <summary>
/// Глобальный <c>--provider</c> — канонический параметр папки-провайдера; <c>-w</c>/<c>--workspace</c> остаётся
/// устаревшим псевдонимом, а <c>-p</c> — по-прежнему <c>--project</c>, не провайдер.
/// </summary>
public class ProviderNamingTests
{
    private static async Task Seed(TestWorkspace ws)
    {
        var created = await ws.Run("project", "create", "Demo");
        Assert.True(created.Code == 0, $"exit {created.Code}: {created.Err}");
    }

    [Fact]
    public async Task Provider_is_the_canonical_global_option_and_workspace_stays_a_legacy_alias()
    {
        using var ws = TestWorkspace.Create("files");
        await Seed(ws);

        var providerAfter = await TestWorkspace.Invoke(["project", "list", "--provider", ws.Root]);
        Assert.Equal(0, providerAfter.Code);
        Assert.Contains("Demo", providerAfter.Out);
        Assert.Empty(providerAfter.Err);

        // Общие параметры можно ставить в любое место строки.
        var providerBefore = await TestWorkspace.Invoke(["--provider", ws.Root, "project", "list"]);
        Assert.Equal(0, providerBefore.Code);
        Assert.Equal(providerAfter.Out, providerBefore.Out);

        var longAlias = await TestWorkspace.Invoke(["project", "list", "--workspace", ws.Root]);
        Assert.Equal(0, longAlias.Code);
        Assert.Equal(providerAfter.Out, longAlias.Out);

        var shortAlias = await TestWorkspace.Invoke(["project", "list", "-w", ws.Root]);
        Assert.Equal(0, shortAlias.Code);
        Assert.Equal(providerAfter.Out, shortAlias.Out);
    }

    [Fact]
    public async Task Provider_and_workspace_must_name_the_same_folder_when_both_are_given()
    {
        using var ws = TestWorkspace.Create("files");
        await Seed(ws);
        var other = Directory.CreateDirectory(Path.Combine(ws.Root, "other")).FullName;

        var different = await TestWorkspace.Invoke(["project", "list", "--provider", ws.Root, "--workspace", other]);
        Assert.Equal(1, different.Code);
        Assert.Empty(different.Out);
        Assert.Contains("--provider and --workspace point to different folders", different.Err);

        var same = await TestWorkspace.Invoke(["project", "list", "--provider", ws.Root, "--workspace", ws.Root]);
        Assert.Equal(0, same.Code);
        Assert.Contains("Demo", same.Out);
    }

    [Fact]
    public async Task Short_p_remains_the_project_option()
    {
        using var ws = TestWorkspace.Create("files");
        await Seed(ws);

        var result = await ws.Run("status", "list", "--provider", ws.Root, "-p", "Demo");

        Assert.Equal(0, result.Code);
        Assert.Contains("Found 0", result.Out);
    }

    [Fact]
    public async Task Help_offers_provider_and_hides_the_legacy_workspace_alias()
    {
        var help = await TaskerProcess.Run("project", "list", "--help");

        Assert.Equal(0, help.Code);
        Assert.Contains("--provider <provider>", help.Out);
        Assert.DoesNotContain("--workspace", help.Out);
        Assert.DoesNotContain("-w,", help.Out);
        Assert.DoesNotContain("-p, --provider", help.Out);
    }
}
