using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.ViewModels;

/// <summary>
/// The app-settings "Updates" card: manual check, download with progress, and the
/// "Restart and install" action. Everything is an explicit user action: nothing is
/// downloaded or installed automatically.
/// </summary>
public partial class MainWindowViewModel
{
    private readonly IAppUpdateService _appUpdates;
    private AppUpdateStatus _appUpdateStatus = new();

    public bool IsAppUpdateSupported => _appUpdates.IsSupported;

    public bool IsAppUpdateUnavailable => !_appUpdates.IsSupported;

    public string AppUpdateTitle => T(L10nKeys.DesktopUpdateTitle);

    public string AppUpdateCurrentVersionText =>
        string.Format(T(L10nKeys.DesktopUpdateCurrentVersion), _appUpdates.CurrentVersion);

    public string AppUpdateCheckLabel => T(L10nKeys.DesktopUpdateCheck);

    public string AppUpdateUnavailableText => T(L10nKeys.DesktopUpdateUnavailable);

    public string AppUpdateNotesHeader => T(L10nKeys.DesktopUpdateNotes);

    public bool CanCheckForAppUpdates =>
        _appUpdates.IsSupported &&
        _appUpdateStatus.State is AppUpdateState.Idle or AppUpdateState.UpToDate or AppUpdateState.Error;

    public bool IsAppUpdateActionVisible =>
        _appUpdates.IsSupported &&
        _appUpdateStatus.State is AppUpdateState.Available or AppUpdateState.Ready;

    public bool CanRunAppUpdateAction =>
        _appUpdates.IsSupported &&
        _appUpdateStatus.State is AppUpdateState.Available or AppUpdateState.Ready;

    public string AppUpdateActionLabel => _appUpdateStatus.State == AppUpdateState.Ready
        ? T(L10nKeys.DesktopUpdateRestartInstall)
        : T(L10nKeys.DesktopUpdateDownload);

    public bool IsAppUpdateProgressVisible =>
        _appUpdateStatus.State is AppUpdateState.Downloading or AppUpdateState.Ready;

    public AppUpdateState UpdateState => _appUpdateStatus.State;

    public double AppUpdateProgress => _appUpdateStatus.Progress;

    public string AppUpdateStatusText
    {
        get
        {
            if (!_appUpdates.IsSupported)
            {
                return string.Empty;
            }

            var version = _appUpdateStatus.AvailableVersion ?? string.Empty;
            return _appUpdateStatus.State switch
            {
                AppUpdateState.Checking => T(L10nKeys.DesktopUpdateChecking),
                AppUpdateState.Available => string.Format(T(L10nKeys.DesktopUpdateAvailable), version),
                AppUpdateState.Downloading => string.Format(T(L10nKeys.DesktopUpdateDownloading), _appUpdateStatus.Progress),
                AppUpdateState.Ready => string.Format(T(L10nKeys.DesktopUpdateReady), version),
                AppUpdateState.UpToDate => T(L10nKeys.DesktopUpdateUpToDate),
                AppUpdateState.Error => string.Empty,
                _ => T(L10nKeys.DesktopUpdateIdle),
            };
        }
    }

    public bool HasAppUpdateStatusText => AppUpdateStatusText.Length > 0;

    public bool HasAppUpdateError => _appUpdateStatus.State == AppUpdateState.Error;

    public string AppUpdateErrorText => HasAppUpdateError
        ? string.Format(T(L10nKeys.DesktopUpdateError), _appUpdateStatus.Reason ?? string.Empty)
        : string.Empty;

    public string AppUpdateNotesText => _appUpdateStatus.Notes ?? string.Empty;

    public bool IsAppUpdateNotesVisible =>
        _appUpdateStatus.State is AppUpdateState.Available or AppUpdateState.Downloading or AppUpdateState.Ready &&
        !string.IsNullOrWhiteSpace(_appUpdateStatus.Notes);

    [RelayCommand]
    private async Task CheckForAppUpdatesAsync()
    {
        if (!CanCheckForAppUpdates)
        {
            return;
        }

        ApplyAppUpdateStatus(_appUpdateStatus with
        {
            State = AppUpdateState.Checking,
            Reason = null,
            AvailableVersion = null,
            Notes = null,
            Progress = 0,
        });

        ApplyAppUpdateStatus(await _appUpdates.CheckForUpdatesAsync());
    }

    [RelayCommand]
    private async Task RunAppUpdateActionAsync()
    {
        if (_appUpdateStatus.State == AppUpdateState.Ready)
        {
            var applied = _appUpdates.ApplyAndRestart();
            ApplyAppUpdateStatus(_appUpdates.Status);
            if (applied)
            {
                // Closing the window ends the Avalonia lifetime; Velopack's pre-exit helper
                // then applies the downloaded package and starts the new version.
                ExitRequested?.Invoke();
            }

            return;
        }

        if (_appUpdateStatus.State != AppUpdateState.Available)
        {
            return;
        }

        ApplyAppUpdateStatus(_appUpdateStatus with
        {
            State = AppUpdateState.Downloading,
            Progress = 0,
            Reason = null,
        });

        // Progress is reported from the download thread. Post it through the captured
        // synchronization context when there is one (Avalonia does), otherwise apply it
        // directly so plain unit tests need no dispatcher.
        var context = SynchronizationContext.Current;
        void OnProgress(int percent)
        {
            void Apply()
            {
                _appUpdateStatus = _appUpdateStatus with { Progress = percent };
                OnPropertyChanged(nameof(AppUpdateProgress));
                OnPropertyChanged(nameof(AppUpdateStatusText));
            }

            if (context is null || ReferenceEquals(SynchronizationContext.Current, context))
            {
                Apply();
            }
            else
            {
                context.Post(_ => Apply(), null);
            }
        }

        ApplyAppUpdateStatus(await _appUpdates.DownloadAsync(OnProgress));
    }

    private void ApplyAppUpdateStatus(AppUpdateStatus status)
    {
        _appUpdateStatus = status;
        NotifyAppUpdateChanged();
    }

    private void NotifyAppUpdateChanged()
    {
        OnPropertyChanged(nameof(IsAppUpdateSupported));
        OnPropertyChanged(nameof(IsAppUpdateUnavailable));
        OnPropertyChanged(nameof(AppUpdateCurrentVersionText));
        OnPropertyChanged(nameof(CanCheckForAppUpdates));
        OnPropertyChanged(nameof(IsAppUpdateActionVisible));
        OnPropertyChanged(nameof(CanRunAppUpdateAction));
        OnPropertyChanged(nameof(AppUpdateActionLabel));
        OnPropertyChanged(nameof(IsAppUpdateProgressVisible));
        OnPropertyChanged(nameof(UpdateState));
        OnPropertyChanged(nameof(AppUpdateProgress));
        OnPropertyChanged(nameof(AppUpdateStatusText));
        OnPropertyChanged(nameof(HasAppUpdateStatusText));
        OnPropertyChanged(nameof(HasAppUpdateError));
        OnPropertyChanged(nameof(AppUpdateErrorText));
        OnPropertyChanged(nameof(AppUpdateNotesText));
        OnPropertyChanged(nameof(IsAppUpdateNotesVisible));
    }

    /// <summary>Recomputes the localized labels after a language switch.</summary>
    private void NotifyAppUpdateLocalization()
    {
        OnPropertyChanged(nameof(AppUpdateTitle));
        OnPropertyChanged(nameof(AppUpdateCheckLabel));
        OnPropertyChanged(nameof(AppUpdateUnavailableText));
        OnPropertyChanged(nameof(AppUpdateNotesHeader));
        NotifyAppUpdateChanged();
    }
}
