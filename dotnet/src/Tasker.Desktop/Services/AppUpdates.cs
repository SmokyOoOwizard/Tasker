using System.Reflection;

namespace Tasker.Desktop.Services;

/// <summary>The state of the manual update flow shown in the application settings dialog.</summary>
public enum AppUpdateState
{
    Idle,
    Checking,
    Available,
    Downloading,
    Ready,
    UpToDate,
    Error,
}

/// <summary>An immutable snapshot of the desktop updater state.</summary>
public sealed record AppUpdateStatus
{
    public AppUpdateState State { get; init; } = AppUpdateState.Idle;

    /// <summary>Human-readable detail for an Error state.</summary>
    public string? Reason { get; init; }

    public string? AvailableVersion { get; init; }

    public string? Notes { get; init; }

    /// <summary>Download progress, 0..100.</summary>
    public int Progress { get; init; }

    public DateTimeOffset? CheckedAt { get; init; }

    public bool IsUpdateAvailable => State is AppUpdateState.Available or AppUpdateState.Downloading or AppUpdateState.Ready;
}

/// <summary>One update found by an <see cref="IAppUpdateManager"/>; Handle is Velopack's UpdateInfo.</summary>
public sealed record AppUpdateRelease(string Version, string? Notes, object Handle);

/// <summary>
/// The slice of Velopack's UpdateManager the updater needs. Keeping this abstraction tiny lets
/// the state machine in <see cref="AppUpdateService"/> be tested with a fake manager.
/// </summary>
public interface IAppUpdateManager
{
    bool IsInstalled { get; }

    string CurrentVersion { get; }

    Task<AppUpdateRelease?> CheckForUpdatesAsync(CancellationToken cancellationToken = default);

    Task DownloadUpdatesAsync(AppUpdateRelease release, Action<int> progress, CancellationToken cancellationToken = default);

    /// <summary>Schedules the downloaded update to be applied after this process exits.</summary>
    void WaitExitThenApplyUpdates(AppUpdateRelease release);
}

/// <summary>The desktop update service consumed by the app settings view model.</summary>
public interface IAppUpdateService
{
    /// <summary>True only when Velopack knows this copy was installed from a Velopack package.</summary>
    bool IsSupported { get; }

    string CurrentVersion { get; }

    AppUpdateStatus Status { get; }

    Task<AppUpdateStatus> CheckForUpdatesAsync(CancellationToken cancellationToken = default);

    Task<AppUpdateStatus> DownloadAsync(Action<int>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Returns true when the updater was scheduled and the app must now exit.</summary>
    bool ApplyAndRestart();
}

/// <summary>
/// Manual, user-driven updater state machine: check -> available -> download -> ready -> restart.
/// It never downloads or installs without an explicit call from the settings UI. When the app
/// was not installed by Velopack (or the platform has no win-x64 feed) all operations are no-ops.
/// </summary>
public sealed class AppUpdateService : IAppUpdateService
{
    private readonly IAppUpdateManager _manager;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _operation = new(1, 1);
    private AppUpdateStatus _status = new();
    private AppUpdateRelease? _release;

    public AppUpdateService(IAppUpdateManager manager)
    {
        _manager = manager;
    }

    /// <summary>Raised after every state/progress change; may be raised from a background thread.</summary>
    public event Action? Changed;

    public bool IsSupported => _manager.IsInstalled;

    public string CurrentVersion => _manager.CurrentVersion;

    public AppUpdateStatus Status
    {
        get
        {
            lock (_lock)
            {
                return _status;
            }
        }
    }

    public async Task<AppUpdateStatus> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        if (!IsSupported || !await _operation.WaitAsync(0).ConfigureAwait(false))
        {
            return Status;
        }

        try
        {
            lock (_lock)
            {
                _release = null;
            }

            Update(status => status with
            {
                State = AppUpdateState.Checking,
                Reason = null,
                AvailableVersion = null,
                Notes = null,
                Progress = 0,
            });

            try
            {
                var release = await _manager.CheckForUpdatesAsync(cancellationToken).ConfigureAwait(false);
                if (release is null)
                {
                    Update(status => status with
                    {
                        State = AppUpdateState.UpToDate,
                        AvailableVersion = null,
                        Notes = null,
                        Progress = 0,
                        Reason = null,
                        CheckedAt = DateTimeOffset.UtcNow,
                    });
                }
                else
                {
                    lock (_lock)
                    {
                        _release = release;
                    }

                    Update(status => status with
                    {
                        State = AppUpdateState.Available,
                        AvailableVersion = release.Version,
                        Notes = release.Notes,
                        Progress = 0,
                        Reason = null,
                        CheckedAt = DateTimeOffset.UtcNow,
                    });
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Update(status => status with { State = AppUpdateState.Idle, Progress = 0 });
            }
            catch (Exception exception)
            {
                Update(status => status with
                {
                    State = AppUpdateState.Error,
                    Reason = Describe(exception),
                    Progress = 0,
                    CheckedAt = DateTimeOffset.UtcNow,
                });
            }
        }
        finally
        {
            _operation.Release();
        }

        return Status;
    }

    public async Task<AppUpdateStatus> DownloadAsync(Action<int>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!IsSupported || !await _operation.WaitAsync(0).ConfigureAwait(false))
        {
            return Status;
        }

        try
        {
            AppUpdateRelease? release;
            lock (_lock)
            {
                if (_status.State != AppUpdateState.Available || _release is null)
                {
                    return _status;
                }

                release = _release;
            }

            Update(status => status with { State = AppUpdateState.Downloading, Progress = 0, Reason = null });
            try
            {
                await _manager.DownloadUpdatesAsync(
                        release,
                        percent =>
                        {
                            var value = Math.Clamp(percent, 0, 100);
                            Update(status => status with { Progress = value });
                            progress?.Invoke(value);
                        },
                        cancellationToken)
                    .ConfigureAwait(false);

                Update(status => status with { State = AppUpdateState.Ready, Progress = 100, Reason = null });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Update(status => status with { State = AppUpdateState.Available, Progress = 0 });
            }
            catch (Exception exception)
            {
                Update(status => status with { State = AppUpdateState.Error, Reason = Describe(exception) });
            }
        }
        finally
        {
            _operation.Release();
        }

        return Status;
    }

    public bool ApplyAndRestart()
    {
        if (!IsSupported || !_operation.Wait(0))
        {
            return false;
        }

        try
        {
            AppUpdateRelease? release;
            lock (_lock)
            {
                if (_status.State != AppUpdateState.Ready || _release is null)
                {
                    return false;
                }

                release = _release;
            }

            try
            {
                _manager.WaitExitThenApplyUpdates(release);
                Update(status => status with { Reason = null });
                return true;
            }
            catch (Exception exception)
            {
                Update(status => status with { State = AppUpdateState.Error, Reason = Describe(exception) });
                return false;
            }
        }
        finally
        {
            _operation.Release();
        }
    }

    private void Update(Func<AppUpdateStatus, AppUpdateStatus> change)
    {
        lock (_lock)
        {
            _status = change(_status);
        }

        Changed?.Invoke();
    }

    private static string Describe(Exception exception)
    {
        return string.IsNullOrWhiteSpace(exception.Message) ? exception.GetType().Name : exception.Message;
    }
}

/// <summary>Used by the designer/tests when no updater was supplied to the view model.</summary>
public sealed class UnsupportedAppUpdateService : IAppUpdateService
{
    public static UnsupportedAppUpdateService Instance { get; } = new();

    public bool IsSupported => false;

    public string CurrentVersion => AppBuildVersion.Current;

    public AppUpdateStatus Status { get; } = new();

    public Task<AppUpdateStatus> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(Status);
    }

    public Task<AppUpdateStatus> DownloadAsync(Action<int>? progress = null, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(Status);
    }

    public bool ApplyAndRestart() => false;
}

/// <summary>The version compiled into the desktop app, used when Velopack has no installed version.</summary>
public static class AppBuildVersion
{
    public static string Current { get; } = Resolve();

    private static string Resolve()
    {
        var assembly = typeof(AppBuildVersion).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            return informational.Split('+')[0];
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
