using Tasker.Desktop.Services;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace Tasker.Desktop.Tests;

public sealed class AppUpdateServiceTests
{
    [Fact]
    public async Task Check_reports_available_release_with_version_and_notes()
    {
        var release = Release("1.2.0", "  Fixed the thing  \n");
        var manager = new FakeAppUpdateManager
        {
            Version = "1.0.0",
            OnCheck = _ => Task.FromResult<AppUpdateRelease?>(release),
        };
        var service = new AppUpdateService(manager);
        var states = new List<AppUpdateState>();
        service.Changed += () => states.Add(service.Status.State);

        Assert.True(service.IsSupported);
        Assert.Equal("1.0.0", service.CurrentVersion);
        Assert.Equal(AppUpdateState.Idle, service.Status.State);

        var status = await service.CheckForUpdatesAsync();

        Assert.Equal(AppUpdateState.Available, status.State);
        Assert.Equal("1.2.0", status.AvailableVersion);
        Assert.Equal("  Fixed the thing  \n", status.Notes);
        Assert.Equal(0, status.Progress);
        Assert.NotNull(status.CheckedAt);
        Assert.True(status.IsUpdateAvailable);
        Assert.Equal([AppUpdateState.Checking, AppUpdateState.Available], states);
        Assert.Equal(1, manager.CheckCalls);
    }

    [Fact]
    public async Task Check_without_any_velopack_assets_reports_up_to_date_without_throwing()
    {
        // A GitHub release with no releases.win-x64.json produces an empty Velopack feed and
        // CheckForUpdatesAsync returns null. No exception must reach the UI.
        var manager = new FakeAppUpdateManager { OnCheck = _ => Task.FromResult<AppUpdateRelease?>(null) };
        var service = new AppUpdateService(manager);

        var status = await service.CheckForUpdatesAsync();

        Assert.Equal(AppUpdateState.UpToDate, status.State);
        Assert.Null(status.AvailableVersion);
        Assert.Null(status.Notes);
        Assert.Null(status.Reason);
        Assert.NotNull(status.CheckedAt);
        Assert.False(status.IsUpdateAvailable);
    }

    [Fact]
    public async Task Check_failure_becomes_error_with_the_exception_message()
    {
        var manager = new FakeAppUpdateManager
        {
            OnCheck = _ => Task.FromException<AppUpdateRelease?>(new InvalidOperationException("No assets found in GitHub Release")),
        };
        var service = new AppUpdateService(manager);

        var status = await service.CheckForUpdatesAsync();

        Assert.Equal(AppUpdateState.Error, status.State);
        Assert.Equal("No assets found in GitHub Release", status.Reason);
        Assert.NotNull(status.CheckedAt);
        Assert.False(status.IsUpdateAvailable);
    }

    [Fact]
    public async Task Check_after_error_is_allowed_and_clears_the_previous_error()
    {
        var manager = new FakeAppUpdateManager { OnCheck = _ => Task.FromException<AppUpdateRelease?>(new IOException("offline")) };
        var service = new AppUpdateService(manager);
        await service.CheckForUpdatesAsync();
        Assert.Equal(AppUpdateState.Error, service.Status.State);

        manager.OnCheck = _ => Task.FromResult<AppUpdateRelease?>(Release("1.1.0"));
        var status = await service.CheckForUpdatesAsync();

        Assert.Equal(AppUpdateState.Available, status.State);
        Assert.Null(status.Reason);
        Assert.Equal(2, manager.CheckCalls);
    }

    [Fact]
    public async Task Download_reports_progress_and_finishes_ready()
    {
        var release = Release("1.2.0", "notes");
        var manager = new FakeAppUpdateManager
        {
            OnCheck = _ => Task.FromResult<AppUpdateRelease?>(release),
            OnDownload = (_, progress, _) =>
            {
                progress(10);
                progress(45);
                progress(100);
                return Task.CompletedTask;
            },
        };
        var service = new AppUpdateService(manager);
        await service.CheckForUpdatesAsync();
        var snapshots = new List<AppUpdateStatus>();
        service.Changed += () => snapshots.Add(service.Status);
        var reported = new List<int>();

        var status = await service.DownloadAsync(reported.Add);

        Assert.Equal(AppUpdateState.Ready, status.State);
        Assert.Equal(100, status.Progress);
        Assert.Equal(1, manager.DownloadCalls);
        Assert.Same(release, manager.LastDownloaded);
        Assert.Equal([10, 45, 100], reported);
        Assert.Contains(snapshots, x => x.State == AppUpdateState.Downloading && x.Progress == 45);
        Assert.Contains(snapshots, x => x.State == AppUpdateState.Ready && x.Progress == 100);
    }

    [Fact]
    public async Task Download_is_a_no_op_until_an_update_is_available()
    {
        var manager = new FakeAppUpdateManager { OnCheck = _ => Task.FromResult<AppUpdateRelease?>(null) };
        var service = new AppUpdateService(manager);

        var idle = await service.DownloadAsync();
        Assert.Equal(AppUpdateState.Idle, idle.State);
        Assert.Equal(0, manager.DownloadCalls);

        await service.CheckForUpdatesAsync();
        var upToDate = await service.DownloadAsync();
        Assert.Equal(AppUpdateState.UpToDate, upToDate.State);
        Assert.Equal(0, manager.DownloadCalls);
    }

    [Fact]
    public async Task Download_failure_becomes_error_and_apply_is_refused()
    {
        var manager = new FakeAppUpdateManager
        {
            OnCheck = _ => Task.FromResult<AppUpdateRelease?>(Release("1.2.0")),
            OnDownload = (_, _, _) => throw new IOException("disk full"),
        };
        var service = new AppUpdateService(manager);
        await service.CheckForUpdatesAsync();

        var status = await service.DownloadAsync();

        Assert.Equal(AppUpdateState.Error, status.State);
        Assert.Equal("disk full", status.Reason);
        Assert.False(service.ApplyAndRestart());
        Assert.Empty(manager.Applied);
    }

    [Fact]
    public async Task Apply_requires_a_downloaded_update()
    {
        var manager = new FakeAppUpdateManager { OnCheck = _ => Task.FromResult<AppUpdateRelease?>(Release("1.2.0")) };
        var service = new AppUpdateService(manager);

        Assert.False(service.ApplyAndRestart());

        await service.CheckForUpdatesAsync();
        Assert.False(service.ApplyAndRestart());
        Assert.Empty(manager.Applied);

        await service.DownloadAsync();
        Assert.True(service.ApplyAndRestart());
        Assert.Single(manager.Applied);
        Assert.Same(manager.LastDownloaded, manager.Applied[0]);
        Assert.Equal(AppUpdateState.Ready, service.Status.State);
    }

    [Fact]
    public async Task Apply_failure_becomes_error_instead_of_crashing()
    {
        var manager = new FakeAppUpdateManager
        {
            OnCheck = _ => Task.FromResult<AppUpdateRelease?>(Release("1.2.0")),
            OnApply = _ => throw new InvalidOperationException("updater is missing"),
        };
        var service = new AppUpdateService(manager);
        await service.CheckForUpdatesAsync();
        await service.DownloadAsync();
        Assert.Equal(AppUpdateState.Ready, service.Status.State);

        Assert.False(service.ApplyAndRestart());

        Assert.Equal(AppUpdateState.Error, service.Status.State);
        Assert.Equal("updater is missing", service.Status.Reason);
        Assert.Empty(manager.Applied);
    }

    [Fact]
    public async Task Not_installed_manager_disables_updates_without_calling_it()
    {
        var manager = new FakeAppUpdateManager { Installed = false };
        var service = new AppUpdateService(manager);

        Assert.False(service.IsSupported);
        Assert.Equal(AppUpdateState.Idle, service.Status.State);

        await service.CheckForUpdatesAsync();
        await service.DownloadAsync();

        Assert.False(service.IsSupported);
        Assert.Equal(AppUpdateState.Idle, service.Status.State);
        Assert.Null(service.Status.Reason);
        Assert.False(service.ApplyAndRestart());
        Assert.Equal(0, manager.CheckCalls);
        Assert.Equal(0, manager.DownloadCalls);
        Assert.Empty(manager.Applied);
    }

    [Fact]
    public async Task Operation_while_check_is_running_is_ignored()
    {
        var gate = new TaskCompletionSource<AppUpdateRelease?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = new FakeAppUpdateManager { OnCheck = _ => gate.Task };
        var service = new AppUpdateService(manager);

        var first = service.CheckForUpdatesAsync();
        Assert.Equal(1, manager.CheckCalls);
        Assert.Equal(AppUpdateState.Checking, service.Status.State);

        var second = await service.CheckForUpdatesAsync();
        Assert.Equal(AppUpdateState.Checking, second.State);
        Assert.Equal(1, manager.CheckCalls);

        gate.SetResult(null);
        var final = await first;
        Assert.Equal(AppUpdateState.UpToDate, final.State);
    }

    [Fact]
    public async Task Cancelled_check_returns_to_idle()
    {
        using var cts = new CancellationTokenSource();
        var manager = new FakeAppUpdateManager
        {
            OnCheck = async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return null;
            },
        };
        var service = new AppUpdateService(manager);

        var task = service.CheckForUpdatesAsync(cts.Token);
        cts.Cancel();
        var status = await task;

        Assert.Equal(AppUpdateState.Idle, status.State);
        Assert.Null(status.Reason);
    }

    private static AppUpdateRelease Release(string version, string? notes = null)
    {
        return new AppUpdateRelease(version, notes, new object());
    }
}

public sealed class VelopackAppUpdateManagerTests
{
    [Fact]
    public void Manager_factory_failure_means_updates_are_unavailable()
    {
        var manager = new VelopackAppUpdateManager(() => null);

        Assert.False(manager.IsInstalled);
        Assert.Equal(AppBuildVersion.Current, manager.CurrentVersion);
        Assert.False(string.IsNullOrWhiteSpace(manager.CurrentVersion));
    }

    [Fact]
    public async Task Unavailable_manager_check_returns_null_without_throwing()
    {
        var manager = new VelopackAppUpdateManager(() => null);

        Assert.Null(await manager.CheckForUpdatesAsync());
    }

    [Fact]
    public void Adapter_maps_available_version_and_notes()
    {
        var update = UpdateInfo("1.4.2", "  Fixed layouts  ");
        var release = VelopackAppUpdateManager.ToRelease(update);

        Assert.Equal("1.4.2", release.Version);
        Assert.Equal("Fixed layouts", release.Notes);
        Assert.Same(update, release.Handle);
    }

    [Fact]
    public void Adapter_maps_empty_notes_to_null()
    {
        Assert.Null(VelopackAppUpdateManager.ToRelease(UpdateInfo("1.4.2", "   ")).Notes);
        Assert.Null(VelopackAppUpdateManager.ToRelease(UpdateInfo("1.4.2", null)).Notes);
    }

    [Fact]
    public async Task Adapter_checks_and_downloads_through_velopack_update_manager()
    {
        var update = UpdateInfo("1.4.2", "notes");
        var fake = new FakeVelopackUpdateManager(update);
        var manager = new VelopackAppUpdateManager(() => fake);

        Assert.True(manager.IsInstalled);
        Assert.Equal("1.0.0", manager.CurrentVersion);

        var release = await manager.CheckForUpdatesAsync();
        Assert.NotNull(release);
        Assert.Equal("1.4.2", release!.Version);
        Assert.Equal("notes", release.Notes);
        Assert.True(fake.CheckCalls > 0);

        var progress = new List<int>();
        await manager.DownloadUpdatesAsync(release, progress.Add);
        Assert.True(fake.DownloadCalls > 0);
        Assert.Equal([50, 100], progress);
    }

    [Fact]
    public async Task Adapter_treats_an_empty_feed_as_no_update()
    {
        var fake = new FakeVelopackUpdateManager(null);
        var manager = new VelopackAppUpdateManager(() => fake);

        Assert.Null(await manager.CheckForUpdatesAsync());
    }

    [Fact]
    public async Task Velopack_errors_are_reported_by_the_service_as_error_state()
    {
        var fake = new FakeVelopackUpdateManager(null)
        {
            CheckException = new InvalidOperationException("feed is not readable"),
        };
        var manager = new VelopackAppUpdateManager(() => fake);
        var service = new AppUpdateService(manager);

        var status = await service.CheckForUpdatesAsync();

        Assert.Equal(AppUpdateState.Error, status.State);
        Assert.Contains("feed is not readable", status.Reason);
        Assert.False(status.IsUpdateAvailable);
    }

    private static UpdateInfo UpdateInfo(string version, string? notes)
    {
        var asset = new VelopackAsset
        {
            PackageId = "TaskerDesktop",
            Version = SemanticVersion.Parse(version),
            Type = VelopackAssetType.Full,
            FileName = $"TaskerDesktop-win-x64-{version}-full.nupkg",
            NotesMarkdown = notes,
        };
        return new UpdateInfo(asset, isDowngrade: false);
    }

    private sealed class FakeVelopackUpdateManager : UpdateManager
    {
        private readonly UpdateInfo? _update;

        public FakeVelopackUpdateManager(UpdateInfo? update)
            : base(
                new GithubSource(VelopackAppUpdateManager.RepositoryUrl, accessToken: null, prerelease: false),
                new UpdateOptions { ExplicitChannel = VelopackAppUpdateManager.Channel },
                new TestVelopackLocator("TaskerDesktop", "1.0.0", Path.Combine(Path.GetTempPath(), "tasker-velopack-tests")))
        {
            _update = update;
        }

        public Exception? CheckException { get; init; }

        public int CheckCalls { get; private set; }

        public int DownloadCalls { get; private set; }

        public override bool IsInstalled => true;

        public override Task<UpdateInfo?> CheckForUpdatesAsync()
        {
            CheckCalls++;
            if (CheckException is not null)
            {
                return Task.FromException<UpdateInfo?>(CheckException);
            }

            return Task.FromResult(_update);
        }

        public override Task DownloadUpdatesAsync(UpdateInfo updates, Action<int>? progress = null, CancellationToken cancelToken = default)
        {
            DownloadCalls++;
            progress?.Invoke(50);
            progress?.Invoke(100);
            return Task.CompletedTask;
        }
    }
}

/// <summary>In-memory stand-in for the Velopack-backed IAppUpdateManager.</summary>
internal sealed class FakeAppUpdateManager : IAppUpdateManager
{
    public bool Installed { get; set; } = true;

    public string Version { get; set; } = "1.0.0";

    public Func<CancellationToken, Task<AppUpdateRelease?>> OnCheck { get; set; } = _ => Task.FromResult<AppUpdateRelease?>(null);

    public Func<AppUpdateRelease, Action<int>, CancellationToken, Task> OnDownload { get; set; } = (_, _, _) => Task.CompletedTask;

    public Action<AppUpdateRelease>? OnApply { get; set; }

    public int CheckCalls { get; private set; }

    public int DownloadCalls { get; private set; }

    public AppUpdateRelease? LastDownloaded { get; private set; }

    public List<AppUpdateRelease> Applied { get; } = [];

    public bool IsInstalled => Installed;

    public string CurrentVersion => Version;

    public Task<AppUpdateRelease?> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        CheckCalls++;
        return OnCheck(cancellationToken);
    }

    public Task DownloadUpdatesAsync(AppUpdateRelease release, Action<int> progress, CancellationToken cancellationToken = default)
    {
        DownloadCalls++;
        LastDownloaded = release;
        return OnDownload(release, progress, cancellationToken);
    }

    public void WaitExitThenApplyUpdates(AppUpdateRelease release)
    {
        OnApply?.Invoke(release);
        Applied.Add(release);
    }
}
