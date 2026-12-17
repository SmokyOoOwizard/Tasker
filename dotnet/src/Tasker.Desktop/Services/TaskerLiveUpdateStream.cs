using System.Runtime.CompilerServices;

namespace Tasker.Desktop.Services;

public sealed record TaskerLiveReconnectPolicy(
    TimeSpan InitialDelay,
    TimeSpan MaxDelay,
    int? MaxAttempts = null)
{
    public static TaskerLiveReconnectPolicy Default { get; } = new(
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(30));

    public static TaskerLiveReconnectPolicy Never { get; } = new(TimeSpan.Zero, TimeSpan.Zero, 0);
}

/// <summary>
/// Reconnects a workspace-changes event stream with exponential backoff and emits
/// connected/disconnected/change events for the view model.
/// </summary>
public static class TaskerLiveUpdateStream
{
    public static async IAsyncEnumerable<TaskerLiveEvent> WatchAsync(
        Func<CancellationToken, IAsyncEnumerable<TaskerLiveEvent>> connect,
        TaskerLiveReconnectPolicy? policy = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        policy ??= TaskerLiveReconnectPolicy.Default;
        delayAsync ??= static (delay, token) => Task.Delay(delay, token);
        var consecutiveFailures = 0;
        var everConnected = false;
        while (!cancellationToken.IsCancellationRequested)
        {
            var failure = false;
            IAsyncEnumerator<TaskerLiveEvent>? enumerator = null;
            try
            {
                var stream = connect(cancellationToken);
                enumerator = stream.GetAsyncEnumerator(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                yield break;
            }
            catch (Exception)
            {
                failure = true;
            }

            if (enumerator is not null)
            {
                try
                {
                    while (true)
                    {
                        TaskerLiveEvent current;
                        bool hasNext;
                        try
                        {
                            hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
                            current = hasNext ? enumerator.Current : default!;
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            yield break;
                        }
                        catch (Exception)
                        {
                            failure = true;
                            break;
                        }

                        if (!hasNext)
                        {
                            failure = true;
                            break;
                        }

                        if (current.Kind == TaskerLiveEventKind.Connected)
                        {
                            var reconnected = everConnected;
                            everConnected = true;
                            yield return current with { Reconnected = reconnected };
                            continue;
                        }

                        yield return current;
                    }
                }
                finally
                {
                    await enumerator.DisposeAsync().ConfigureAwait(false);
                }
            }

            if (cancellationToken.IsCancellationRequested)
            {
                yield break;
            }

            if (!failure)
            {
                continue;
            }

            yield return TaskerLiveEvent.Disconnected();
            if (policy.MaxAttempts is int maxAttempts && consecutiveFailures >= maxAttempts)
            {
                yield break;
            }

            consecutiveFailures++;
            var delay = ComputeDelay(policy, consecutiveFailures);
            try
            {
                await delayAsync(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                yield break;
            }
        }
    }

    public static TimeSpan ComputeDelay(TaskerLiveReconnectPolicy policy, int attempt)
    {
        if (attempt <= 0 || policy.InitialDelay <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        var multiplier = Math.Pow(2, Math.Min(attempt - 1, 30));
        var milliseconds = Math.Min(
            policy.MaxDelay.TotalMilliseconds,
            policy.InitialDelay.TotalMilliseconds * multiplier);
        return TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
    }
}
