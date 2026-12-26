using Velopack;
using Velopack.Sources;

namespace Tasker.Desktop.Services;

/// <summary>
/// Velopack UpdateManager pointed at Tasker's public GitHub Releases. Only stable releases
/// (no pre-releases) from the win-x64 channel are considered. No GitHub token is used:
/// unauthenticated GitHub API limits apply. Updates exist only for the Windows build and
/// only when the app was installed by the Velopack Setup.exe.
/// </summary>
public sealed class VelopackAppUpdateManager : IAppUpdateManager
{
    public const string RepositoryUrl = "https://github.com/SmokyOoOwizard/Tasker";
    public const string Channel = "win-x64";

    private readonly Func<UpdateManager?> _createManager;
    private readonly object _lock = new();
    private UpdateManager? _manager;
    private bool _managerCreated;

    public VelopackAppUpdateManager()
        : this(CreateDefaultManager)
    {
    }

    /// <summary>Creates a manager from the supplied Velopack factory (used by tests).</summary>
    public VelopackAppUpdateManager(Func<UpdateManager?> createManager)
    {
        _createManager = createManager;
    }

    public bool IsInstalled => Manager is { IsInstalled: true };

    public string CurrentVersion
    {
        get
        {
            var installed = Manager is { IsInstalled: true } manager ? manager.CurrentVersion?.ToString() : null;
            return string.IsNullOrWhiteSpace(installed) ? AppBuildVersion.Current : installed;
        }
    }

    public async Task<AppUpdateRelease?> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        if (Manager is not { IsInstalled: true } manager)
        {
            return null;
        }

        var update = await manager.CheckForUpdatesAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        return update is null ? null : ToRelease(update);
    }

    public async Task DownloadUpdatesAsync(
        AppUpdateRelease release,
        Action<int> progress,
        CancellationToken cancellationToken = default)
    {
        if (Manager is not { IsInstalled: true } manager || release.Handle is not UpdateInfo update)
        {
            throw new InvalidOperationException("The update is not available in this session.");
        }

        await manager.DownloadUpdatesAsync(update, progress, cancellationToken).ConfigureAwait(false);
    }

    public void WaitExitThenApplyUpdates(AppUpdateRelease release)
    {
        if (Manager is not { IsInstalled: true } manager || release.Handle is not UpdateInfo update)
        {
            throw new InvalidOperationException("The update is not available in this session.");
        }

        // The Velopack updater waits for this process to exit, applies the downloaded
        // (possibly delta) package and starts the new version again.
        manager.WaitExitThenApplyUpdates(update.TargetFullRelease, silent: true, restart: true);
    }

    /// <summary>Maps Velopack's update description to the small model used by the service/UI.</summary>
    public static AppUpdateRelease ToRelease(UpdateInfo update)
    {
        var release = update.TargetFullRelease;
        var notes = string.IsNullOrWhiteSpace(release.NotesMarkdown) ? null : release.NotesMarkdown.Trim();
        return new AppUpdateRelease(release.Version.ToString(), notes, update);
    }

    private UpdateManager? Manager
    {
        get
        {
            lock (_lock)
            {
                if (!_managerCreated)
                {
                    _manager = _createManager();
                    _managerCreated = true;
                }

                return _manager;
            }
        }
    }

    private static UpdateManager? CreateDefaultManager()
    {
        // The feed only carries win-x64 packages; other desktop builds cannot update from it.
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var source = new GithubSource(RepositoryUrl, accessToken: null, prerelease: false);
            var options = new UpdateOptions { ExplicitChannel = Channel };
            return new UpdateManager(source, options);
        }
        catch (Exception)
        {
            // VelopackApp.Run() was not called (designer/tests) or this copy is not installed
            // through Velopack. Updates are unavailable; the rest of the app keeps working.
            return null;
        }
    }
}
