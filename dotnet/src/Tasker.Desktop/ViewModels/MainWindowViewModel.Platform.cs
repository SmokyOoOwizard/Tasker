using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.ViewModels;

/// <summary>
/// Platform layer: "Open folder…" through the native picker, autostart, tray, OS notifications
/// and the app-settings popup that exposes them. All OS calls degrade to a visible fallback
/// (a message or the in-app toast) instead of throwing into the UI.
/// </summary>
public partial class MainWindowViewModel
{
    private readonly PlatformServices _platform;
    private readonly IWorkspaceRegistrar? _workspaceRegistrar;
    private readonly ITaskerTaskSearchSource? _taskSearchSource;

    private bool _platformInitialized;
    private bool _trayInitialized;
    private bool _autostartEnabled;
    private bool _isAppSettingsOpen;
    private bool _isSettingAutostart;
    private string _autostartMessage = string.Empty;
    private bool _isAutostartMessageError;
    private bool _isOpeningFolder;
    private string _workspaceOpenMessage = string.Empty;
    private bool _isWindowActive = true;
    private bool _notificationsEnabled;
    private string _lastNotificationTitle = string.Empty;
    private string _lastNotificationBody = string.Empty;
    private string _toastMessage = string.Empty;
    private CancellationTokenSource? _toastCts;

    /// <summary>Asks the window to show/restore itself (tray click or "Show").</summary>
    public event Action? ShowWindowRequested;

    /// <summary>Asks the window to hide to the tray.</summary>
    public event Action? HideWindowRequested;

    /// <summary>Asks the window/application to exit from the tray menu.</summary>
    public event Action? ExitRequested;

    public bool IsTraySupported => _platform.Tray.IsSupported;

    public bool IsTrayInitialized => _trayInitialized;

    public bool IsAppSettingsOpen => _isAppSettingsOpen;

    public string AppSettingsTitle => T(L10nKeys.AppSettingsTitle);

    public string AppSettingsLabel => T(L10nKeys.AppSettingsLabel);

    public string AppSettingsCloseLabel => T(L10nKeys.AppSettingsClose);

    public string AppSettingsAutostartLabel => T(L10nKeys.AppSettingsAutostart);

    public string AppSettingsAutostartHint => _platform.Autostart.IsSupported
        ? T(L10nKeys.AppSettingsAutostartHint)
        : T(L10nKeys.AppSettingsAutostartUnsupported);

    public bool CanChangeAutostart => _platform.Autostart.IsSupported && !_isSettingAutostart;

    public bool AutostartEnabled
    {
        get => _autostartEnabled;
        set
        {
            if (_autostartEnabled == value)
            {
                return;
            }

            _autostartEnabled = value;
            OnPropertyChanged();
            _ = SetAutostartAsync(value);
        }
    }

    public string AutostartMessage => _autostartMessage;

    public bool HasAutostartMessage => _autostartMessage.Length > 0;

    public bool IsAutostartMessageError => _isAutostartMessageError;

    public string AppSettingsNotificationsLabel => T(L10nKeys.AppSettingsNotifications);

    public string AppSettingsNotificationsHint => T(L10nKeys.AppSettingsNotificationsHint);

    public bool NotificationsEnabled
    {
        get => _notificationsEnabled;
        set
        {
            if (SetProperty(ref _notificationsEnabled, value))
            {
                SaveSettings();
            }
        }
    }

    public string AppSettingsTrayLabel => T(L10nKeys.AppSettingsTray);

    public string TrayStatusText => _trayInitialized
        ? T(L10nKeys.AppSettingsTrayAvailable)
        : T(L10nKeys.AppSettingsTrayUnavailable);

    public string WorkspaceOpenMessage => _workspaceOpenMessage;

    public bool HasWorkspaceOpenMessage => _workspaceOpenMessage.Length > 0;

    public string ToastMessage => _toastMessage;

    public bool HasToastMessage => _toastMessage.Length > 0;

    public string LastNotificationTitle => _lastNotificationTitle;

    public string LastNotificationBody => _lastNotificationBody;

    public string NotificationByLabel => T(L10nKeys.NotificationsBy);

    /// <summary>Called by the window on Activated/Deactivated so background notifications work.</summary>
    public void SetWindowActive(bool active)
    {
        _isWindowActive = active;
    }

    /// <summary>Initializes the tray icon and reads the current autostart state, once.</summary>
    public async Task InitializePlatformAsync()
    {
        if (_platformInitialized)
        {
            return;
        }

        _platformInitialized = true;
        await InitializeTrayAsync();

        try
        {
            if (_platform.Autostart.IsSupported)
            {
                _autostartEnabled = await _platform.Autostart.IsEnabledAsync();
                OnPropertyChanged(nameof(AutostartEnabled));
            }
        }
        catch (Exception)
        {
            _autostartEnabled = false;
            OnPropertyChanged(nameof(AutostartEnabled));
        }

        NotifyPlatformChanged();
    }

    private async Task InitializeTrayAsync()
    {
        _trayInitialized = false;
        if (_platform.Tray.IsSupported)
        {
            try
            {
                await _platform.Tray.InitializeAsync(
                    new TrayMenuActions(OnTrayShow, OnTrayHide, OnTrayExit),
                    new TrayMenuLabels(
                        T(L10nKeys.TrayTooltip),
                        T(L10nKeys.TrayShow),
                        T(L10nKeys.TrayHide),
                        T(L10nKeys.TrayExit)));
                _trayInitialized = _platform.Tray.IsInitialized;
            }
            catch (Exception)
            {
                _trayInitialized = false;
            }
        }

        NotifyPlatformChanged();
    }

    private void OnTrayShow() => ShowWindowRequested?.Invoke();

    private void OnTrayHide() => HideWindowRequested?.Invoke();

    private void OnTrayExit() => ExitRequested?.Invoke();

    [RelayCommand]
    private async Task OpenAppSettingsAsync()
    {
        if (!_platformInitialized)
        {
            await InitializePlatformAsync();
        }

        _isAppSettingsOpen = true;
        OnPropertyChanged(nameof(IsAppSettingsOpen));
    }

    [RelayCommand]
    private void CloseAppSettings()
    {
        _isAppSettingsOpen = false;
        OnPropertyChanged(nameof(IsAppSettingsOpen));
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task OpenFolderAsync()
    {
        if (_isOpeningFolder)
        {
            return;
        }

        if (!_platform.FolderPicker.IsSupported)
        {
            SetWorkspaceOpenMessage(T(L10nKeys.WorkspacePickUnavailable));
            return;
        }

        _isOpeningFolder = true;
        try
        {
            var picked = await _platform.FolderPicker.PickFolderAsync(title: WorkspaceOpenLabel);
            if (string.IsNullOrWhiteSpace(picked))
            {
                return;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(picked);
            }
            catch (Exception exception)
            {
                SetWorkspaceOpenMessage(string.Format(T(L10nKeys.WorkspaceOpenFailed), exception.Message));
                return;
            }

            if (!Directory.Exists(fullPath))
            {
                SetWorkspaceOpenMessage(string.Format(T(L10nKeys.WorkspaceOpenFailed), T(L10nKeys.WorkspaceNotFound)));
                return;
            }

            if (_workspaceRegistrar is not null)
            {
                try
                {
                    await _workspaceRegistrar.RegisterAsync(fullPath);
                }
                catch (Exception exception)
                {
                    SetWorkspaceOpenMessage(string.Format(T(L10nKeys.WorkspaceOpenFailed), exception.Message));
                    return;
                }
            }

            SetWorkspaceOpenMessage(string.Empty);
            _fixedRequestedWorkspacePath = fullPath;
            _dismissedWorkspacePath = null;
            if (_workspaceSource is not null)
            {
                await RefreshNowAsync();
            }
        }
        catch (Exception exception)
        {
            SetWorkspaceOpenMessage(string.Format(T(L10nKeys.WorkspaceOpenFailed), exception.Message));
        }
        finally
        {
            _isOpeningFolder = false;
        }
    }

    private void SetWorkspaceOpenMessage(string message)
    {
        if (_workspaceOpenMessage == message)
        {
            return;
        }

        _workspaceOpenMessage = message;
        OnPropertyChanged(nameof(WorkspaceOpenMessage));
        OnPropertyChanged(nameof(HasWorkspaceOpenMessage));
    }

    private async Task SetAutostartAsync(bool enabled)
    {
        if (_isSettingAutostart || !_platform.Autostart.IsSupported)
        {
            return;
        }

        _isSettingAutostart = true;
        _isAutostartMessageError = false;
        _autostartMessage = string.Empty;
        OnPropertyChanged(nameof(CanChangeAutostart));
        OnPropertyChanged(nameof(AutostartMessage));
        OnPropertyChanged(nameof(HasAutostartMessage));
        OnPropertyChanged(nameof(IsAutostartMessageError));
        try
        {
            await _platform.Autostart.SetEnabledAsync(enabled);
            _autostartEnabled = await _platform.Autostart.IsEnabledAsync();
        }
        catch (Exception exception)
        {
            _autostartEnabled = !enabled;
            _isAutostartMessageError = true;
            _autostartMessage = string.Format(T(L10nKeys.AppSettingsAutostartFailed), exception.Message);
        }
        finally
        {
            _isSettingAutostart = false;
            OnPropertyChanged(nameof(AutostartEnabled));
            OnPropertyChanged(nameof(CanChangeAutostart));
            OnPropertyChanged(nameof(AutostartMessage));
            OnPropertyChanged(nameof(HasAutostartMessage));
            OnPropertyChanged(nameof(IsAutostartMessageError));
        }
    }

    /// <summary>
    /// Called from the live-change handler. Only background changes made by someone other than
    /// an anonymous/local actor reach this (the live event carries no author for local writes
    /// and the window is active when the user works in it).
    /// </summary>
    private void NotifyLiveChange(TaskerWorkspaceChange change)
    {
        if (!_notificationsEnabled || _isWindowActive || change.Author is null)
        {
            return;
        }

        if (!string.Equals(change.Entity, "task", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var title = T(L10nKeys.NotificationsChanged);
        if (change.Id is Guid id)
        {
            var row = _taskListRows.FirstOrDefault(candidate => candidate.TaskId == id);
            if (row is not null && !string.IsNullOrWhiteSpace(row.Title))
            {
                title = row.Title;
            }
        }

        var body = string.Format(NotificationByLabel, change.Author.Name);
        _lastNotificationTitle = title;
        _lastNotificationBody = body;
        OnPropertyChanged(nameof(LastNotificationTitle));
        OnPropertyChanged(nameof(LastNotificationBody));
        _ = ShowNotificationAsync(title, body, change.Id);
    }

    private async Task ShowNotificationAsync(string title, string body, Guid? taskId)
    {
        var onClick = taskId is Guid id
            ? (Action)(() => Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = OpenTaskFromNotificationAsync(id)))
            : null;
        var shown = false;
        try
        {
            if (_platform.Notifications.IsSupported)
            {
                shown = await _platform.Notifications.ShowAsync(title, body, onClick);
            }
        }
        catch (Exception)
        {
            shown = false;
        }

        if (!shown)
        {
            ShowInAppToast(title + " — " + body);
        }
    }

    private async Task OpenTaskFromNotificationAsync(Guid taskId)
    {
        if (!_isWindowActive)
        {
            ShowWindowRequested?.Invoke();
        }

        await OpenTaskFromPaletteAsync(taskId);
    }

    private void ShowInAppToast(string message)
    {
        _toastCts?.Cancel();
        _toastCts?.Dispose();
        var cts = new CancellationTokenSource();
        _toastCts = cts;
        _toastMessage = message;
        OnPropertyChanged(nameof(ToastMessage));
        OnPropertyChanged(nameof(HasToastMessage));
        _ = HideToastAfterDelayAsync(cts);
    }

    private async Task HideToastAfterDelayAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!ReferenceEquals(_toastCts, cts))
        {
            return;
        }

        cts.Dispose();
        _toastCts = null;
        _toastMessage = string.Empty;
        OnPropertyChanged(nameof(ToastMessage));
        OnPropertyChanged(nameof(HasToastMessage));
    }

    private void NotifyPlatformChanged()
    {
        OnPropertyChanged(nameof(IsTraySupported));
        OnPropertyChanged(nameof(IsTrayInitialized));
        OnPropertyChanged(nameof(TrayStatusText));
        OnPropertyChanged(nameof(AppSettingsAutostartHint));
        OnPropertyChanged(nameof(CanChangeAutostart));
    }

    /// <summary>Recomputes localized platform/palette labels after a language switch.</summary>
    private void NotifyPlatformLocalization()
    {
        OnPropertyChanged(nameof(PaletteTitleText));
        OnPropertyChanged(nameof(PalettePlaceholder));
        OnPropertyChanged(nameof(PaletteEmptyText));
        OnPropertyChanged(nameof(PaletteHint));
        OnPropertyChanged(nameof(PaletteOpenHelp));
        OnPropertyChanged(nameof(PaletteHeader));
        OnPropertyChanged(nameof(AppSettingsTitle));
        OnPropertyChanged(nameof(AppSettingsLabel));
        OnPropertyChanged(nameof(AppSettingsCloseLabel));
        OnPropertyChanged(nameof(AppSettingsAutostartLabel));
        OnPropertyChanged(nameof(AppSettingsAutostartHint));
        OnPropertyChanged(nameof(AppSettingsNotificationsLabel));
        OnPropertyChanged(nameof(AppSettingsNotificationsHint));
        OnPropertyChanged(nameof(AppSettingsTrayLabel));
        OnPropertyChanged(nameof(TrayStatusText));
        OnPropertyChanged(nameof(NotificationByLabel));
        if (_isPaletteOpen)
        {
            RebuildPaletteEntries(preserveSelection: true);
        }
    }
}
