using Tasker.Mcp;
using Xunit;

namespace Tasker.Tests;

public class ActivityToolsTests
{
    [Fact]
    public void Every_mutating_tool_is_explicitly_classified()
    {
        var (missing, stale) = ActivityTools.Validate();
        Assert.Empty(missing);
        Assert.Empty(stale);
        Assert.False(ActivityTools.Mutations.Contains("get_task"));
        Assert.False(ActivityTools.Mutations.Contains("list_tasks"));
    }
}
