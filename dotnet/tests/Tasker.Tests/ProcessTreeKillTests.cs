using System.ComponentModel;
using System.Diagnostics;
using Xunit;

namespace Tasker.Tests;

public class ProcessTreeKillTests
{
    [Fact]
    public async Task Kill_is_retried_when_access_is_denied_for_a_descendant_that_is_already_exiting()
    {
        var exited = false;
        var kills = 0;
        await ProcessTreeKill.KillAsync(
            hasExited: () => exited,
            killTree: () =>
            {
                kills++;
                if (kills == 1)
                    throw new AggregateException(new Win32Exception(5));
                exited = true;
            },
            waitForExit: _ => exited ? Task.CompletedTask : throw new TimeoutException(),
            limit: TimeSpan.FromSeconds(5),
            processId: 1);

        Assert.Equal(2, kills);
        Assert.True(exited);
    }

    [Fact]
    public async Task Kill_returns_when_the_process_exits_after_a_denied_tree_kill()
    {
        var exited = false;
        var kills = 0;
        await ProcessTreeKill.KillAsync(
            hasExited: () => exited,
            killTree: () =>
            {
                kills++;
                // Корень уже убит, Kill(entireProcessTree: true) сообщает только о завершающемся потомке.
                throw new AggregateException(new Win32Exception(5));
            },
            waitForExit: _ =>
            {
                exited = true;
                return Task.CompletedTask;
            },
            limit: TimeSpan.FromSeconds(5),
            processId: 1);

        Assert.Equal(1, kills);
        Assert.True(exited);
    }

    [Fact]
    public async Task Kill_does_not_hide_a_process_that_cannot_be_stopped()
    {
        var kills = 0;
        var error = await Assert.ThrowsAsync<TimeoutException>(() => ProcessTreeKill.KillAsync(
            hasExited: () => false,
            killTree: () =>
            {
                kills++;
                throw new AggregateException(new Win32Exception(5));
            },
            waitForExit: async remaining =>
            {
                await Task.Delay(remaining);
                throw new TimeoutException();
            },
            limit: TimeSpan.FromMilliseconds(20),
            processId: 1));

        Assert.True(kills > 0);
        Assert.IsType<AggregateException>(error.InnerException);
    }

    [Fact]
    public async Task Kill_does_nothing_when_the_process_has_already_exited()
    {
        using var process = Process.Start(new ProcessStartInfo("dotnet", "--version")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        await process.WaitForExitAsync();

        await ProcessTreeKill.KillAsync(process);

        Assert.True(process.HasExited);
    }
}
