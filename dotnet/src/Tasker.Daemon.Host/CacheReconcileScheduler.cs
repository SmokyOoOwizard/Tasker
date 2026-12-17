using Serilog;

namespace Tasker.Daemon.Host;

/// <summary>
/// Один отменяемый цикл страховочной сверки. В отличие от <see cref="Timer"/> не создаёт
/// параллельные сверки, если предыдущая ещё идёт, и при остановке хоста отменяет текущую.
/// </summary>
internal sealed class CacheReconcileScheduler(Func<CancellationToken, Task> reconcile) : IAsyncDisposable
{
    private readonly object _sync = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly SemaphoreSlim _changed = new(0);
    private TimeSpan? _interval;
    private Task? _loop;
    private bool _stopped;

    public void Schedule(TimeSpan? interval)
    {
        lock (_sync)
        {
            // SettingsStore может доставить уже начатое уведомление в момент shutdown.
            // Планировать после остановки больше не нужно, но callback не должен падать в фоне.
            if (_stopped)
                return;
            _interval = interval;
            _loop ??= Task.Run(Loop);
            _changed.Release();
        }
    }

    public async Task StopAsync()
    {
        Task? loop;
        lock (_sync)
        {
            if (_stopped)
                return;
            _stopped = true;
            loop = _loop;
        }

        await _stopping.CancelAsync();
        SignalChanged();
        if (loop != null)
            await loop;
    }

    private async Task Loop()
    {
        while (!_stopping.IsCancellationRequested)
        {
            TimeSpan? interval;
            lock (_sync)
                interval = _interval;

            try
            {
                if (interval == null)
                {
                    await _changed.WaitAsync(_stopping.Token);
                    continue;
                }

                var changed = _changed.WaitAsync(_stopping.Token);
                if (await Task.WhenAny(changed, Task.Delay(interval.Value, _stopping.Token)) == changed)
                    continue;

                await reconcile(_stopping.Token);
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                Log.Warning(e, "Periodic workspace cache reconcile failed");
            }
        }
    }

    private void SignalChanged()
    {
        _changed.Release();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _stopping.Dispose();
        _changed.Dispose();
    }
}
