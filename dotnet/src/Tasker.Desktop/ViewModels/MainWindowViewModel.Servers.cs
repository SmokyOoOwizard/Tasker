using System.Windows.Input;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tasker.Desktop.Controls;
using Tasker.Desktop.Localization;
using Tasker.Desktop.Models;
using Tasker.Desktop.Services;

namespace Tasker.Desktop.ViewModels;

/// <summary>
/// Server sources: source tabs (local folder / server), the Servers screen, the connection
/// wizard and the gate placeholder of a server tab that cannot show its projects.
/// </summary>
public partial class MainWindowViewModel
{
    private enum ServersOverlayMode
    {
        List,
        Address,
        Login,
        Register,
    }

    // Brushes are AvaloniaObjects and belong to the UI thread, so they are created per call
    // instead of being cached in static fields (tests construct view models on several threads).
    private const string ServerGreenHex = "#4CB782";
    private const string ServerAmberHex = "#E0A23B";
    private const string ServerRedHex = "#E5604D";

    private readonly ServerHub? _serverHub;
    private readonly List<ServerProfile> _servers = [];
    private readonly List<SourceTabState> _sourceTabs = [];
    private string? _activeSourceTabId;

    private bool _isAddSourceMenuOpen;
    private bool _isServersOverlayOpen;
    private ServersOverlayMode _serversOverlayMode = ServersOverlayMode.List;
    private bool _isServerBusy;
    private string _serverWizardError = string.Empty;
    private string? _wizardServerId;
    private bool _wizardEditingExisting;
    private string _serverListMessage = string.Empty;
    private bool _isServerListMessageError;

    [ObservableProperty]
    private string _serverWizardName = string.Empty;

    [ObservableProperty]
    private string _serverWizardUrl = string.Empty;

    [ObservableProperty]
    private string _serverWizardLogin = string.Empty;

    [ObservableProperty]
    private string _serverWizardPassword = string.Empty;

    [ObservableProperty]
    private string _serverWizardUsername = string.Empty;

    [ObservableProperty]
    private string _serverWizardEmail = string.Empty;

    [ObservableProperty]
    private string _serverWizardPasswordRepeat = string.Empty;

    // ---- source tabs -----------------------------------------------------------------

    private SourceTabState? ActiveSourceTab =>
        _activeSourceTabId is null
            ? null
            : _sourceTabs.FirstOrDefault(tab => tab.Id == _activeSourceTabId);

    public bool HasSourceTabs => _sourceTabs.Count > 0;

    public bool ShowLegacyWorkspaceTab => HasWorkspace && _sourceTabs.Count == 0;

    public IReadOnlyList<SourceTabItem> SourceTabs
    {
        get
        {
            if (_sourceTabs.Count == 0)
            {
                return [];
            }

            var items = new List<SourceTabItem>(_sourceTabs.Count);
            foreach (var tab in _sourceTabs)
            {
                var isServer = tab.Kind == SourceTabKind.Server;
                var profile = isServer && tab.ServerId is not null ? FindServer(tab.ServerId) : null;
                var session = isServer && profile is not null && _serverHub is not null
                    ? _serverHub.GetOrCreateSession(profile.Id)
                    : null;
                var title = string.IsNullOrWhiteSpace(tab.Title)
                    ? profile?.Name ?? AppName
                    : tab.Title;
                items.Add(new SourceTabItem
                {
                    Id = tab.Id,
                    Title = title,
                    IsActive = tab.Id == _activeSourceTabId,
                    IsServer = isServer,
                    HasStatus = isServer,
                    StatusBrush = isServer ? BrushForSession(session?.State) : null,
                    IconKind = isServer ? MockupIconKind.Server : MockupIconKind.Folder,
                    ActivateCommand = new AsyncRelayCommand(() => ActivateSourceTabAsync(tab.Id)),
                    CloseCommand = new AsyncRelayCommand(() => CloseSourceTabAsync(tab.Id)),
                    AutomationName = string.Format(T(L10nKeys.SourcesTabAutomation), title),
                    CloseAutomationName = string.Format(T(L10nKeys.SourcesTabCloseAutomation), title),
                });
            }

            return items;
        }
    }

    private void InitializeSources(DesktopSettings settings, string? workspaceName, string? requestedWorkspacePath)
    {
        foreach (var profile in settings.Servers ?? [])
        {
            if (string.IsNullOrWhiteSpace(profile.Id) || string.IsNullOrWhiteSpace(profile.Url))
            {
                continue;
            }

            _servers.Add(profile);
            _serverHub!.Upsert(profile);
        }

        foreach (var tab in settings.SourceTabs ?? [])
        {
            if (tab.Kind == SourceTabKind.Server &&
                (tab.ServerId is null || !_servers.Any(server => server.Id == tab.ServerId)))
            {
                continue;
            }

            _sourceTabs.Add(tab);
        }

        if (_sourceTabs.Count == 0)
        {
            // Migration of older desktop.json: a single saved workspace becomes the local tab.
            var localPath = requestedWorkspacePath ?? settings.WorkspacePath;
            var title = !string.IsNullOrWhiteSpace(workspaceName)
                ? workspaceName!
                : localPath is not null
                    ? WorkspaceNameFromPath(localPath)
                    : T(L10nKeys.AppName);
            _sourceTabs.Add(new SourceTabState
            {
                Id = NewTabId("local"),
                Kind = SourceTabKind.Local,
                Title = title,
                LocalPath = localPath,
            });
        }

        _activeSourceTabId = !string.IsNullOrWhiteSpace(settings.ActiveSourceTabId) &&
                             _sourceTabs.Any(tab => tab.Id == settings.ActiveSourceTabId)
            ? settings.ActiveSourceTabId
            : _sourceTabs[0].Id;

        var active = ActiveSourceTab;
        if (active is null)
        {
            return;
        }

        if (active.Kind == SourceTabKind.Server && active.ServerId is { } serverId)
        {
            _selectedWorkspacePath = ServerKeys.KeyFor(serverId);
            _fixedRequestedWorkspacePath = null;
            _workspaceName = FindServer(serverId)?.Name ?? active.Title;
        }
        else
        {
            _selectedWorkspacePath = active.LocalPath ?? settings.WorkspacePath;
            _fixedRequestedWorkspacePath = active.LocalPath ?? _fixedRequestedWorkspacePath;
            _workspaceName = active.Title;
        }
    }

    private static string NewTabId(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N")[..8];

    private void NotifySourceTabsChanged()
    {
        OnPropertyChanged(nameof(SourceTabs));
        OnPropertyChanged(nameof(HasSourceTabs));
        OnPropertyChanged(nameof(ShowLegacyWorkspaceTab));
    }

    private async Task ActivateSourceTabAsync(string tabId)
    {
        if (_serverHub is null)
        {
            return;
        }

        var tab = _sourceTabs.FirstOrDefault(item => item.Id == tabId);
        if (tab is null)
        {
            return;
        }

        IsAddSourceMenuOpen = false;
        _activeSourceTabId = tabId;
        _dismissedWorkspacePath = null;
        _preferredProjectId = null;
        if (tab.Kind == SourceTabKind.Server && tab.ServerId is { } serverId)
        {
            _selectedWorkspacePath = ServerKeys.KeyFor(serverId);
            _fixedRequestedWorkspacePath = null;
            _workspaceName = FindServer(serverId)?.Name ?? tab.Title;
        }
        else
        {
            _selectedWorkspacePath = tab.LocalPath;
            _fixedRequestedWorkspacePath = tab.LocalPath;
            _workspaceName = tab.Title;
        }

        SaveSettings();
        ResetSourceScopedViewState();
        NotifySourceTabsChanged();
        OnPropertyChanged(nameof(HasWorkspace));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(WorkspaceTabTitle));
        NotifyServerGateChanged();
        if (_workspaceSource is not null)
        {
            await RefreshNowAsync();
        }
    }

    private async Task CloseSourceTabAsync(string tabId)
    {
        if (_serverHub is null)
        {
            return;
        }

        var index = _sourceTabs.FindIndex(tab => tab.Id == tabId);
        if (index < 0)
        {
            return;
        }

        var wasActive = _activeSourceTabId == tabId;
        _sourceTabs.RemoveAt(index);
        if (!wasActive)
        {
            SaveSettings();
            NotifySourceTabsChanged();
            return;
        }

        if (_sourceTabs.Count == 0)
        {
            _activeSourceTabId = null;
            _selectedWorkspacePath = null;
            _fixedRequestedWorkspacePath = null;
            _workspaceName = null;
            _preferredProjectId = null;
            ResetSourceScopedViewState();
            SaveSettings();
            NotifySourceTabsChanged();
            OnPropertyChanged(nameof(HasWorkspace));
            OnPropertyChanged(nameof(WindowTitle));
            OnPropertyChanged(nameof(WorkspaceTabTitle));
            NotifyServerGateChanged();
            return;
        }

        var next = _sourceTabs[Math.Min(index, _sourceTabs.Count - 1)];
        _activeSourceTabId = next.Id;
        SaveSettings();
        await ActivateSourceTabAsync(next.Id);
    }

    private void ActivateLocalSourceTab(string fullPath)
    {
        if (_serverHub is null)
        {
            return;
        }

        var title = WorkspaceNameFromPath(fullPath);
        var index = _sourceTabs.FindIndex(tab =>
            tab.Kind == SourceTabKind.Local &&
            tab.LocalPath is not null &&
            PathEquals(tab.LocalPath, fullPath));
        SourceTabState tab;
        if (index >= 0)
        {
            tab = _sourceTabs[index] with { LocalPath = fullPath, Title = title };
            _sourceTabs[index] = tab;
        }
        else
        {
            tab = new SourceTabState
            {
                Id = NewTabId("local"),
                Kind = SourceTabKind.Local,
                Title = title,
                LocalPath = fullPath,
            };
            _sourceTabs.Add(tab);
        }

        _activeSourceTabId = tab.Id;
        _selectedWorkspacePath = fullPath;
        _fixedRequestedWorkspacePath = fullPath;
        _workspaceName = title;
        _preferredProjectId = null;
        _dismissedWorkspacePath = null;
        SaveSettings();
        ResetSourceScopedViewState();
        NotifySourceTabsChanged();
        OnPropertyChanged(nameof(HasWorkspace));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(WorkspaceTabTitle));
        NotifyServerGateChanged();
    }

    private void SyncActiveLocalTabFromSnapshot(string path, string title)
    {
        if (_serverHub is null || ActiveSourceTab is not { Kind: SourceTabKind.Local } tab)
        {
            return;
        }

        if (string.Equals(tab.LocalPath, path, StringComparison.Ordinal) &&
            string.Equals(tab.Title, title, StringComparison.Ordinal))
        {
            return;
        }

        var index = _sourceTabs.FindIndex(item => item.Id == tab.Id);
        if (index < 0)
        {
            return;
        }

        _sourceTabs[index] = tab with { LocalPath = path, Title = title };
        OnPropertyChanged(nameof(SourceTabs));
        OnPropertyChanged(nameof(WorkspaceTabTitle));
    }

    private void ResetSourceScopedViewState()
    {
        StopLiveUpdates();
        CloseTaskInternal();
        CancelBoardRequest();
        _boardData = null;
        _boardPhase = BoardPhase.Idle;
        _boardColumns = [];
        _boardChoices = [];
        _boardName = string.Empty;
        _boardWorkspaceKey = null;
        _boardProjectId = null;
        _selectedBoardId = null;
        _boardVocabulary = null;
        _boardVocabularyKey = null;
        _boardQuery = string.Empty;
        _boardQueryDraft = string.Empty;
        _boardExpandedColumnIds.Clear();
        _boardDirtyTaskIds.Clear();
        CancelSettingsRequest();
        _settingsData = null;
        _settingsSections = [];
        _settingsPhase = AdministrationPhase.Idle;
        _settingsError = string.Empty;
        _settingsWorkspaceKey = null;
        _settingsProjectId = null;
        ResetProjectMembersState();
        CancelAdminRequest();
        _adminData = null;
        _adminSections = [];
        _adminPhase = AdministrationPhase.Idle;
        _adminError = string.Empty;
        _adminWorkspaceKey = null;
        ResetProfileLoadedState();
        PrepareProfileForCurrentSource();
        NotifyProfileChanged();
        CancelListVocabularyRequest();
        _listVocabulary = null;
        _listVocabularyKey = null;
        CloseCreateTaskInternal();
        CancelTaskListLoadMoreRequest();
        CancelTaskListQueryRequests();
        CancelTaskSearchDebounce();
        _taskListProjectId = null;
        _taskListWorkspaceKey = null;
        _taskListEntities.Clear();
        _taskListUnfilteredData = null;
        _serverTaskListData = null;
        _taskListRows = [];
        _rowsSource = null;
        _selectedTask = null;
        _selectedTaskId = null;
        _taskCardProjectId = null;
        _taskCardWorkspaceKey = null;
        _snapshot = null;
        NotifyTaskListChanged();
        NotifyBoardChanged();
        NotifyCreateTaskChanged();
        NotifyAdministrationChanged();
        NotifyTaskCardChanged();
        OnPropertyChanged(nameof(ContentMessage));
        OnPropertyChanged(nameof(HasContentMessage));
        OnPropertyChanged(nameof(IsTaskListVisible));
        OnPropertyChanged(nameof(Projects));
        OnPropertyChanged(nameof(Boards));
        OnPropertyChanged(nameof(HasBoards));
        OnPropertyChanged(nameof(HasProjects));
        OnPropertyChanged(nameof(ProjectName));
        OnPropertyChanged(nameof(LogoLetter));
        OnPropertyChanged(nameof(TaskCountText));
        OnPropertyChanged(nameof(CurrentBreadcrumbTitle));
    }

    // ---- «+» menu --------------------------------------------------------------------

    public bool IsAddSourceMenuOpen
    {
        get => _isAddSourceMenuOpen;
        private set
        {
            if (_isAddSourceMenuOpen == value)
            {
                return;
            }

            _isAddSourceMenuOpen = value;
            OnPropertyChanged();
        }
    }

    public string SourcesOpenFolderLabel => T(L10nKeys.WorkspaceOpen);

    public string SourcesConnectServerLabel => T(L10nKeys.SourcesConnect);

    public string SourcesServersLabel => T(L10nKeys.SourcesServers);

    public string AddSourceHelp => T(L10nKeys.SourcesAddSource);

    [RelayCommand]
    private void ToggleAddSourceMenu() => IsAddSourceMenuOpen = !IsAddSourceMenuOpen;

    [RelayCommand]
    private void CloseAddSourceMenu() => IsAddSourceMenuOpen = false;

    [RelayCommand]
    private void ConnectServer()
    {
        IsAddSourceMenuOpen = false;
        BeginAddServer();
    }

    [RelayCommand]
    private void OpenServers()
    {
        IsAddSourceMenuOpen = false;
        OpenServersInternal();
    }

    // ---- server status helpers --------------------------------------------------------

    private bool IsServerSource =>
        _serverHub is not null && ActiveSourceTab is { Kind: SourceTabKind.Server };

    private ServerSessionState? ActiveServerSessionState
    {
        get
        {
            if (!IsServerSource || _serverHub is null || ActiveSourceTab?.ServerId is not { } serverId)
            {
                return null;
            }

            return _serverHub.Contains(serverId)
                ? _serverHub.GetOrCreateSession(serverId).State
                : null;
        }
    }

    private string ServerSourceStatusText
    {
        get
        {
            if (!IsServerSource)
            {
                return string.Empty;
            }

            return ActiveServerSessionState switch
            {
                ServerSessionState.Ready => T(L10nKeys.SourcesStatusOnline),
                ServerSessionState.Offline => T(L10nKeys.SourcesStatusUnavailable),
                _ => T(L10nKeys.SourcesStatusSignIn),
            };
        }
    }

    private static IBrush BrushForSession(ServerSessionState? state) => state switch
    {
        ServerSessionState.Ready => BrushForHex(ServerGreenHex),
        ServerSessionState.Offline => BrushForHex(ServerRedHex),
        _ => BrushForHex(ServerAmberHex),
    };

    private static IBrush BrushForHex(string hex) => new SolidColorBrush(Color.Parse(hex));

    private ServerProfile? FindServer(string serverId) =>
        _servers.FirstOrDefault(server => server.Id == serverId);

    // ---- Servers screen ---------------------------------------------------------------

    public IReadOnlyList<ServerListItem> ServerItems
    {
        get
        {
            if (_serverHub is null)
            {
                return [];
            }

            var items = new List<ServerListItem>(_servers.Count);
            foreach (var profile in _servers)
            {
                var session = _serverHub.GetOrCreateSession(profile.Id);
                var state = session.State;
                var status = state switch
                {
                    ServerSessionState.Ready => T(L10nKeys.SourcesStatusOnline),
                    ServerSessionState.Offline => T(L10nKeys.SourcesStatusUnavailable),
                    ServerSessionState.Expired => T(L10nKeys.SourcesStatusSignIn),
                    _ => T(L10nKeys.SourcesStatusSignIn),
                };
                var id = profile.Id;
                items.Add(new ServerListItem
                {
                    Id = id,
                    Name = profile.Name,
                    Url = profile.Url,
                    StatusText = status,
                    StatusBrush = BrushForSession(state),
                    UserText = profile.Email ?? profile.Login ?? string.Empty,
                    HasUser = !string.IsNullOrWhiteSpace(profile.Email ?? profile.Login),
                    IsSignedIn = state == ServerSessionState.Ready,
                    ShowLogin = state is ServerSessionState.SignedOut or ServerSessionState.Expired,
                    ShowLogout = session.HasStoredSession && state != ServerSessionState.Offline,
                    ShowRetry = state == ServerSessionState.Offline,
                    OpenCommand = new AsyncRelayCommand(() => OpenServerAsync(id)),
                    LoginCommand = new RelayCommand(() => BeginServerLogin(id)),
                    LogoutCommand = new AsyncRelayCommand(() => LogoutServerAsync(id)),
                    EditCommand = new RelayCommand(() => BeginEditServer(id)),
                    DeleteCommand = new AsyncRelayCommand(() => DeleteServerAsync(id)),
                    RetryCommand = new AsyncRelayCommand(() => RetryServerAsync(id)),
                    OpenLabel = T(L10nKeys.SourcesOpen),
                    LoginLabel = T(L10nKeys.SourcesLoginButton),
                    LogoutLabel = T(L10nKeys.AppSettingsServerSignOut),
                    EditLabel = T(L10nKeys.SourcesEdit),
                    DeleteLabel = T(L10nKeys.SourcesDelete),
                    RetryLabel = T(L10nKeys.AppSettingsServerRetry),
                    AutomationName = string.Format(T(L10nKeys.SourcesServerAutomation), profile.Name),
                });
            }

            return items;
        }
    }

    public bool HasServers => _servers.Count > 0;

    public bool HasNoServers => !HasServers;

    public bool IsServersOverlayOpen => _isServersOverlayOpen;

    public bool IsServersListMode => _serversOverlayMode == ServersOverlayMode.List;

    public bool IsServerAddressMode => _serversOverlayMode == ServersOverlayMode.Address;

    public bool IsServerLoginMode => _serversOverlayMode == ServersOverlayMode.Login;

    public bool IsServerRegisterMode => _serversOverlayMode == ServersOverlayMode.Register;

    public bool IsServerBusy => _isServerBusy;

    public bool IsServerWizardEnabled => !_isServerBusy;

    public string ServersTitle => T(L10nKeys.SourcesServersTitle);

    public string ServersLead => T(L10nKeys.SourcesServersLead);

    public string ServersAddLabel => T(L10nKeys.SourcesAddServer);

    public string ServersCloseLabel => T(L10nKeys.SourcesDone);

    public string ServersHint => T(L10nKeys.SourcesRemoveHint);

    public string ServersEmptyText => T(L10nKeys.SourcesEmpty);

    public string ServerListMessage => _serverListMessage;

    public bool HasServerListMessage => _serverListMessage.Length > 0;

    public bool IsServerListMessageError => _isServerListMessageError;

    public IBrush ServerListMessageBrush => BrushForHex(_isServerListMessageError ? ServerRedHex : ServerGreenHex);

    public string ServerWizardError => _serverWizardError;

    public bool HasServerWizardError => _serverWizardError.Length > 0;

    public string ServerAddressTitle => _wizardEditingExisting && _wizardServerId is not null
        ? T(L10nKeys.SourcesEditServer)
        : T(L10nKeys.SourcesConnectServer);

    public string ServerAddressLead => T(L10nKeys.SourcesAddressLead);

    public string ServerNameLabel => T(L10nKeys.SourcesName);

    public string ServerNamePlaceholder => T(L10nKeys.SourcesNamePlaceholder);

    public string ServerUrlLabel => T(L10nKeys.SourcesUrl);

    public string ServerUrlPlaceholder => "https://tasker.example.com";

    public string ServerAddressHint => T(L10nKeys.SourcesAddressHint);

    public string ServerCheckLabel => T(L10nKeys.AppSettingsServerCheck);

    public string ServerCancelLabel => T(L10nKeys.SourcesCancel);

    public string ServerBackLabel => T(L10nKeys.SourcesBack);

    public string ServerBackToListLabel => T(L10nKeys.SourcesServersTitle);

    public string ServerWizardBackLinkLabel => _serversOverlayMode == ServersOverlayMode.Address
        ? "← " + ServerBackToListLabel
        : "← " + ServerBackLabel;

    public string ServerLoginTitle
    {
        get
        {
            var name = _wizardServerId is not null ? FindServer(_wizardServerId)?.Name : null;
            return string.IsNullOrWhiteSpace(name)
                ? T(L10nKeys.SourcesLoginTitle)
                : string.Format(T(L10nKeys.SourcesLoginTitleWithName), name);
        }
    }

    public string ServerLoginLead => T(L10nKeys.SourcesLoginLead);

    public string ServerLoginFieldLabel => T(L10nKeys.AppSettingsServerLogin);

    public string ServerPasswordLabel => T(L10nKeys.AppSettingsServerPassword);

    public string ServerLoginButtonLabel => T(L10nKeys.SourcesLoginButton);

    public string ServerFirstAdminLinkLabel => T(L10nKeys.SourcesFirstAdminLink);

    public string ServerFirstAdminQuestion => T(L10nKeys.SourcesFirstRunQuestion);

    public string ServerRegisterTitle => T(L10nKeys.SourcesRegisterTitle);

    public string ServerRegisterLead
    {
        get
        {
            var name = _wizardServerId is not null ? FindServer(_wizardServerId)?.Name : null;
            return string.IsNullOrWhiteSpace(name)
                ? T(L10nKeys.SourcesRegisterLead)
                : string.Format(T(L10nKeys.SourcesRegisterLeadWithName), name);
        }
    }

    public string ServerRegisterUsernameLabel => T(L10nKeys.SourcesUsername);

    public string ServerRegisterEmailLabel => T(L10nKeys.SourcesEmail);

    public string ServerRegisterPasswordRepeatLabel => T(L10nKeys.SourcesPasswordRepeat);

    public string ServerRegisterButtonLabel => T(L10nKeys.SourcesRegisterButton);

    public string ServerHaveAccountQuestion => T(L10nKeys.SourcesHaveAccountQuestion);

    public string ServerHaveAccountLinkLabel => T(L10nKeys.SourcesLoginButton);

    public string ServerFirstAdminQuestionLabel => ServerFirstAdminQuestion;

    public string ServerFirstAdminActionLabel => ServerFirstAdminLinkLabel;

    public string ServerHaveAccountActionLabel => ServerHaveAccountLinkLabel;

    [RelayCommand]
    private void BeginAddServer()
    {
        if (_serverHub is null)
        {
            return;
        }

        _wizardEditingExisting = false;
        _wizardServerId = null;
        ClearServerWizardDrafts();
        _serverWizardError = string.Empty;
        _serversOverlayMode = ServersOverlayMode.Address;
        _isServersOverlayOpen = true;
        NotifyServersOverlayChanged();
        NotifyServerWizardChanged();
    }

    [RelayCommand]
    private void CloseServersOverlay()
    {
        _isServersOverlayOpen = false;
        _serversOverlayMode = ServersOverlayMode.List;
        NotifyServersOverlayChanged();
    }

    [RelayCommand]
    private void ServerWizardBack()
    {
        _serverWizardError = string.Empty;
        _serversOverlayMode = _serversOverlayMode switch
        {
            ServersOverlayMode.Login or ServersOverlayMode.Register => ServersOverlayMode.Address,
            _ => ServersOverlayMode.List,
        };
        NotifyServersOverlayChanged();
        NotifyServerWizardChanged();
    }

    [RelayCommand]
    private void ShowServerRegister()
    {
        if (_serverHub is null || _wizardServerId is null)
        {
            return;
        }

        _serverWizardError = string.Empty;
        if (string.IsNullOrWhiteSpace(ServerWizardEmail) && FindServer(_wizardServerId) is { } profile)
        {
            ServerWizardEmail = profile.Email ?? (profile.Login?.Contains('@', StringComparison.Ordinal) == true
                ? profile.Login
                : string.Empty);
        }

        _serversOverlayMode = ServersOverlayMode.Register;
        NotifyServersOverlayChanged();
        NotifyServerWizardChanged();
    }

    [RelayCommand]
    private void ShowServerLogin()
    {
        if (_serverHub is null || _wizardServerId is null)
        {
            return;
        }

        _serverWizardError = string.Empty;
        _serversOverlayMode = ServersOverlayMode.Login;
        NotifyServersOverlayChanged();
        NotifyServerWizardChanged();
    }

    [RelayCommand]
    private async Task SubmitServerAddressAsync()
    {
        if (_serverHub is null || _isServerBusy)
        {
            return;
        }

        var url = ServerAddress.Normalize(ServerWizardUrl);
        if (url is null)
        {
            SetServerWizardError(T(L10nKeys.SourcesInvalidAddress));
            return;
        }

        SetServerBusy(true);
        SetServerWizardError(string.Empty);
        try
        {
            var health = await _serverHub.ProbeAddressAsync(url);
            if (!health.IsReachable)
            {
                SetServerWizardError(T(L10nKeys.SourcesUnreachable));
                return;
            }

            if (!health.IsTaskerServer)
            {
                SetServerWizardError(T(L10nKeys.AppSettingsServerNotServer));
                return;
            }

            var name = ServerWizardName.Trim();
            ServerProfile profile;
            if (_wizardEditingExisting && _wizardServerId is { } editId && FindServer(editId) is { } existing)
            {
                profile = existing with
                {
                    Name = name.Length > 0 ? name : existing.Name,
                    Url = url,
                };
                var index = _servers.FindIndex(server => server.Id == editId);
                if (index >= 0)
                {
                    _servers[index] = profile;
                }

                _serverHub.Upsert(profile);
            }
            else
            {
                profile = new ServerProfile
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Name = name.Length > 0 ? name : ServerAddress.DisplayHost(url) ?? url,
                    Url = url,
                };
                _servers.Add(profile);
                _serverHub.Upsert(profile);
            }

            _wizardServerId = profile.Id;
            _wizardEditingExisting = true;
            SyncServerTabTitle(profile);
            SaveSettings();
            RebuildServerItems();

            var session = _serverHub.GetOrCreateSession(profile.Id);
            if (session.State == ServerSessionState.Ready)
            {
                _serversOverlayMode = ServersOverlayMode.List;
                SetServerListMessage(string.Empty, false);
                NotifyServersOverlayChanged();
                NotifyServerWizardChanged();
                return;
            }

            ServerWizardLogin = profile.Login ?? profile.Email ?? string.Empty;
            ServerWizardPassword = string.Empty;
            var registrationOpen = await session.GetRegistrationOpenAsync();
            _serversOverlayMode = registrationOpen == true
                ? ServersOverlayMode.Register
                : ServersOverlayMode.Login;
            NotifyServersOverlayChanged();
            NotifyServerWizardChanged();
        }
        finally
        {
            SetServerBusy(false);
        }
    }

    [RelayCommand]
    private async Task SubmitServerLoginAsync()
    {
        if (_serverHub is null || _isServerBusy || _wizardServerId is null)
        {
            return;
        }

        var login = ServerWizardLogin.Trim();
        if (login.Length == 0 || ServerWizardPassword.Length == 0)
        {
            SetServerWizardError(T(L10nKeys.AppSettingsServerLoginRequired));
            return;
        }

        var serverId = _wizardServerId;
        var password = ServerWizardPassword;
        SetServerBusy(true);
        SetServerWizardError(string.Empty);
        try
        {
            var session = _serverHub.GetOrCreateSession(serverId);
            var result = await session.SignInAsync(login, password);
            if (result.Outcome != ServerAuthOutcome.Success)
            {
                SetServerWizardError(DescribeServerAuthFailure(result));
                return;
            }

            ApplySignedInServer(result.Profile, serverId);
            ServerWizardPassword = string.Empty;
            await OpenServerTabAfterSignInAsync(serverId);
        }
        finally
        {
            SetServerBusy(false);
        }
    }

    [RelayCommand]
    private async Task SubmitServerRegisterAsync()
    {
        if (_serverHub is null || _isServerBusy || _wizardServerId is null)
        {
            return;
        }

        var username = ServerWizardUsername.Trim();
        var email = ServerWizardEmail.Trim();
        if (username.Length == 0 || email.Length == 0)
        {
            SetServerWizardError(T(L10nKeys.SourcesRegisterFieldsRequired));
            return;
        }

        if (ServerWizardPassword.Length < 8)
        {
            SetServerWizardError(T(L10nKeys.SourcesPasswordTooShort));
            return;
        }

        if (!string.Equals(ServerWizardPassword, ServerWizardPasswordRepeat, StringComparison.Ordinal))
        {
            SetServerWizardError(T(L10nKeys.SourcesPasswordMismatch));
            return;
        }

        var serverId = _wizardServerId;
        var password = ServerWizardPassword;
        SetServerBusy(true);
        SetServerWizardError(string.Empty);
        try
        {
            var session = _serverHub.GetOrCreateSession(serverId);
            var result = await session.RegisterAsync(username, email, password);
            if (result.Outcome != ServerAuthOutcome.Success)
            {
                SetServerWizardError(DescribeServerAuthFailure(result));
                return;
            }

            ApplySignedInServer(result.Profile, serverId);
            ServerWizardPassword = string.Empty;
            ServerWizardPasswordRepeat = string.Empty;
            await OpenServerTabAfterSignInAsync(serverId);
        }
        finally
        {
            SetServerBusy(false);
        }
    }

    private void ClearServerWizardDrafts()
    {
        ServerWizardName = string.Empty;
        ServerWizardUrl = string.Empty;
        ServerWizardLogin = string.Empty;
        ServerWizardPassword = string.Empty;
        ServerWizardUsername = string.Empty;
        ServerWizardEmail = string.Empty;
        ServerWizardPasswordRepeat = string.Empty;
    }

    private void SetServerWizardError(string message)
    {
        _serverWizardError = message;
        OnPropertyChanged(nameof(ServerWizardError));
        OnPropertyChanged(nameof(HasServerWizardError));
    }

    private void SetServerBusy(bool busy)
    {
        if (_isServerBusy == busy)
        {
            return;
        }

        _isServerBusy = busy;
        OnPropertyChanged(nameof(IsServerBusy));
        OnPropertyChanged(nameof(IsServerWizardEnabled));
    }

    private string DescribeServerAuthFailure(ServerAuthResult result) => result.Outcome switch
    {
        ServerAuthOutcome.InvalidCredentials => T(L10nKeys.ErrorAuthInvalidCredentials),
        ServerAuthOutcome.RegistrationClosed => T(L10nKeys.SourcesRegistrationClosed),
        ServerAuthOutcome.InvalidInput => T(L10nKeys.SourcesAuthInvalidInput) +
                                           (result.Message ?? string.Empty),
        ServerAuthOutcome.Offline => T(L10nKeys.SourcesAuthOffline),
        _ => T(L10nKeys.SourcesAuthFailed) + (result.Message ?? string.Empty),
    };

    private void SyncServerTabTitle(ServerProfile profile)
    {
        var index = _sourceTabs.FindIndex(tab =>
            tab.Kind == SourceTabKind.Server && tab.ServerId == profile.Id);
        if (index < 0 || string.Equals(_sourceTabs[index].Title, profile.Name, StringComparison.Ordinal))
        {
            return;
        }

        _sourceTabs[index] = _sourceTabs[index] with { Title = profile.Name };
        if (_activeSourceTabId == _sourceTabs[index].Id)
        {
            _workspaceName = profile.Name;
            OnPropertyChanged(nameof(WindowTitle));
            OnPropertyChanged(nameof(WorkspaceTabTitle));
        }

        OnPropertyChanged(nameof(SourceTabs));
    }

    private void ApplySignedInServer(ServerProfile? updated, string fallbackId)
    {
        if (_serverHub is null)
        {
            return;
        }

        var profile = updated ?? FindServer(fallbackId);
        if (profile is null)
        {
            return;
        }

        var index = _servers.FindIndex(server => server.Id == profile.Id);
        if (index >= 0)
        {
            _servers[index] = profile;
            _serverHub.Upsert(profile);
            SyncServerTabTitle(profile);
        }

        SaveSettings();
        RebuildServerItems();
        NotifySourceTabsChanged();
    }

    private async Task OpenServerTabAfterSignInAsync(string serverId)
    {
        if (_serverHub is null || FindServer(serverId) is not { } profile)
        {
            return;
        }

        var tab = EnsureServerTab(profile);
        _serversOverlayMode = ServersOverlayMode.List;
        _isServersOverlayOpen = false;
        SetServerListMessage(string.Empty, false);
        NotifyServersOverlayChanged();
        await ActivateSourceTabAsync(tab.Id);
    }

    private SourceTabState EnsureServerTab(ServerProfile profile)
    {
        var index = _sourceTabs.FindIndex(tab =>
            tab.Kind == SourceTabKind.Server && tab.ServerId == profile.Id);
        if (index >= 0)
        {
            var existing = _sourceTabs[index];
            if (!string.Equals(existing.Title, profile.Name, StringComparison.Ordinal))
            {
                existing = existing with { Title = profile.Name };
                _sourceTabs[index] = existing;
                OnPropertyChanged(nameof(SourceTabs));
            }

            return existing;
        }

        var tab = new SourceTabState
        {
            Id = NewTabId("server"),
            Kind = SourceTabKind.Server,
            Title = profile.Name,
            ServerId = profile.Id,
        };
        _sourceTabs.Add(tab);
        SaveSettings();
        NotifySourceTabsChanged();
        return tab;
    }

    [RelayCommand]
    private async Task OpenServerAsync(string serverId)
    {
        if (_serverHub is null || FindServer(serverId) is not { } profile)
        {
            return;
        }

        var tab = EnsureServerTab(profile);
        _serversOverlayMode = ServersOverlayMode.List;
        _isServersOverlayOpen = false;
        SetServerListMessage(string.Empty, false);
        NotifyServersOverlayChanged();
        await ActivateSourceTabAsync(tab.Id);
    }

    private void BeginEditServer(string serverId)
    {
        if (_serverHub is null || FindServer(serverId) is not { } profile)
        {
            return;
        }

        _wizardServerId = serverId;
        _wizardEditingExisting = true;
        _serverWizardError = string.Empty;
        ServerWizardName = profile.Name;
        ServerWizardUrl = profile.Url;
        ServerWizardLogin = profile.Login ?? profile.Email ?? string.Empty;
        ServerWizardPassword = string.Empty;
        ServerWizardUsername = string.Empty;
        ServerWizardEmail = profile.Email ?? string.Empty;
        ServerWizardPasswordRepeat = string.Empty;
        _serversOverlayMode = ServersOverlayMode.Address;
        _isServersOverlayOpen = true;
        NotifyServersOverlayChanged();
        NotifyServerWizardChanged();
    }

    private void BeginServerLogin(string serverId)
    {
        if (_serverHub is null || FindServer(serverId) is not { } profile)
        {
            return;
        }

        _wizardServerId = serverId;
        _wizardEditingExisting = true;
        _serverWizardError = string.Empty;
        ServerWizardName = profile.Name;
        ServerWizardUrl = profile.Url;
        ServerWizardLogin = profile.Login ?? profile.Email ?? string.Empty;
        ServerWizardPassword = string.Empty;
        ServerWizardUsername = string.Empty;
        ServerWizardEmail = profile.Email ?? string.Empty;
        ServerWizardPasswordRepeat = string.Empty;
        _serversOverlayMode = ServersOverlayMode.Login;
        _isServersOverlayOpen = true;
        NotifyServersOverlayChanged();
        NotifyServerWizardChanged();
    }

    [RelayCommand]
    private async Task LogoutServerAsync(string serverId)
    {
        if (_serverHub is null || !_serverHub.Contains(serverId))
        {
            return;
        }

        SetServerBusy(true);
        try
        {
            var session = _serverHub.GetOrCreateSession(serverId);
            await session.SignOutAsync();
            SetServerListMessage(T(L10nKeys.SourcesSignedOutMessage), false);
            RebuildServerItems();
            NotifySourceTabsChanged();
            if (ActiveSourceTab is { Kind: SourceTabKind.Server } tab && tab.ServerId == serverId)
            {
                await RefreshNowAsync();
            }
        }
        finally
        {
            SetServerBusy(false);
        }
    }

    [RelayCommand]
    private async Task DeleteServerAsync(string serverId)
    {
        if (_serverHub is null || FindServer(serverId) is null)
        {
            return;
        }

        _serverHub.Remove(serverId);
        _servers.RemoveAll(server => server.Id == serverId);
        var removedActive = false;
        for (var index = _sourceTabs.Count - 1; index >= 0; index--)
        {
            if (_sourceTabs[index].Kind == SourceTabKind.Server && _sourceTabs[index].ServerId == serverId)
            {
                if (_sourceTabs[index].Id == _activeSourceTabId)
                {
                    removedActive = true;
                }

                _sourceTabs.RemoveAt(index);
            }
        }

        SaveSettings();
        RebuildServerItems();
        SetServerListMessage(T(L10nKeys.SourcesDeletedMessage), false);
        NotifySourceTabsChanged();
        if (removedActive)
        {
            if (_sourceTabs.Count > 0)
            {
                await ActivateSourceTabAsync(_sourceTabs[0].Id);
            }
            else
            {
                _activeSourceTabId = null;
                _selectedWorkspacePath = null;
                _fixedRequestedWorkspacePath = null;
                _workspaceName = null;
                _preferredProjectId = null;
                ResetSourceScopedViewState();
                SaveSettings();
                NotifySourceTabsChanged();
                OnPropertyChanged(nameof(HasWorkspace));
                OnPropertyChanged(nameof(WindowTitle));
                OnPropertyChanged(nameof(WorkspaceTabTitle));
                NotifyServerGateChanged();
            }
        }
    }

    [RelayCommand]
    private async Task RetryServerAsync(string serverId)
    {
        if (_serverHub is null || !_serverHub.Contains(serverId))
        {
            return;
        }

        try
        {
            var health = await _serverHub.ProbeAsync(serverId);
            if (!health.IsReachable)
            {
                SetServerListMessage(T(L10nKeys.SourcesUnreachable), true);
            }
            else if (!health.IsTaskerServer)
            {
                SetServerListMessage(T(L10nKeys.AppSettingsServerNotServer), true);
            }
            else
            {
                SetServerListMessage(string.Empty, false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            SetServerListMessage(exception.Message, true);
        }

        RebuildServerItems();
        NotifySourceTabsChanged();
        if (ActiveSourceTab is { Kind: SourceTabKind.Server } tab && tab.ServerId == serverId)
        {
            await RefreshNowAsync();
        }
    }

    private async Task RefreshServerStatusesAsync()
    {
        if (_serverHub is null || _servers.Count == 0)
        {
            return;
        }

        var probes = _servers
            .Where(server => _serverHub.Contains(server.Id))
            .Select(server => _serverHub.ProbeAsync(server.Id))
            .ToArray();
        try
        {
            await Task.WhenAll(probes);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
        }

        RebuildServerItems();
        NotifySourceTabsChanged();
        NotifyServerGateChanged();
    }

    private void RebuildServerItems()
    {
        OnPropertyChanged(nameof(ServerItems));
        OnPropertyChanged(nameof(HasServers));
        OnPropertyChanged(nameof(HasNoServers));
        OnPropertyChanged(nameof(SourceTabs));
    }

    private void OpenServersInternal()
    {
        if (_serverHub is null)
        {
            return;
        }

        _serversOverlayMode = ServersOverlayMode.List;
        _isServersOverlayOpen = true;
        _serverWizardError = string.Empty;
        _serverListMessage = string.Empty;
        _isServerListMessageError = false;
        RebuildServerItems();
        NotifyServersOverlayChanged();
        _ = RefreshServerStatusesAsync();
    }

    private void SetServerListMessage(string message, bool error)
    {
        _serverListMessage = message;
        _isServerListMessageError = error;
        OnPropertyChanged(nameof(ServerListMessage));
        OnPropertyChanged(nameof(HasServerListMessage));
        OnPropertyChanged(nameof(IsServerListMessageError));
        OnPropertyChanged(nameof(ServerListMessageBrush));
    }

    private void NotifyServersOverlayChanged()
    {
        OnPropertyChanged(nameof(IsServersOverlayOpen));
        OnPropertyChanged(nameof(IsServersListMode));
        OnPropertyChanged(nameof(IsServerAddressMode));
        OnPropertyChanged(nameof(IsServerLoginMode));
        OnPropertyChanged(nameof(IsServerRegisterMode));
        OnPropertyChanged(nameof(ServerItems));
        OnPropertyChanged(nameof(HasServers));
        OnPropertyChanged(nameof(HasNoServers));
        OnPropertyChanged(nameof(IsServerBusy));
        OnPropertyChanged(nameof(IsServerWizardEnabled));
        OnPropertyChanged(nameof(ServersTitle));
        OnPropertyChanged(nameof(ServersLead));
        OnPropertyChanged(nameof(ServersAddLabel));
        OnPropertyChanged(nameof(ServersCloseLabel));
        OnPropertyChanged(nameof(ServersHint));
        OnPropertyChanged(nameof(ServersEmptyText));
        OnPropertyChanged(nameof(ServerListMessage));
        OnPropertyChanged(nameof(HasServerListMessage));
        OnPropertyChanged(nameof(IsServerListMessageError));
        OnPropertyChanged(nameof(ServerListMessageBrush));
        OnPropertyChanged(nameof(ServerAddressTitle));
        OnPropertyChanged(nameof(ServerAddressLead));
        OnPropertyChanged(nameof(ServerNameLabel));
        OnPropertyChanged(nameof(ServerNamePlaceholder));
        OnPropertyChanged(nameof(ServerUrlLabel));
        OnPropertyChanged(nameof(ServerUrlPlaceholder));
        OnPropertyChanged(nameof(ServerAddressHint));
        OnPropertyChanged(nameof(ServerCheckLabel));
        OnPropertyChanged(nameof(ServerCancelLabel));
        OnPropertyChanged(nameof(ServerBackLabel));
        OnPropertyChanged(nameof(ServerBackToListLabel));
        OnPropertyChanged(nameof(ServerWizardBackLinkLabel));
        OnPropertyChanged(nameof(ServerLoginTitle));
        OnPropertyChanged(nameof(ServerLoginLead));
        OnPropertyChanged(nameof(ServerLoginFieldLabel));
        OnPropertyChanged(nameof(ServerPasswordLabel));
        OnPropertyChanged(nameof(ServerLoginButtonLabel));
        OnPropertyChanged(nameof(ServerFirstAdminQuestion));
        OnPropertyChanged(nameof(ServerFirstAdminLinkLabel));
        OnPropertyChanged(nameof(ServerFirstAdminQuestionLabel));
        OnPropertyChanged(nameof(ServerFirstAdminActionLabel));
        OnPropertyChanged(nameof(ServerRegisterTitle));
        OnPropertyChanged(nameof(ServerRegisterLead));
        OnPropertyChanged(nameof(ServerRegisterUsernameLabel));
        OnPropertyChanged(nameof(ServerRegisterEmailLabel));
        OnPropertyChanged(nameof(ServerRegisterPasswordRepeatLabel));
        OnPropertyChanged(nameof(ServerRegisterButtonLabel));
        OnPropertyChanged(nameof(ServerHaveAccountQuestion));
        OnPropertyChanged(nameof(ServerHaveAccountLinkLabel));
        OnPropertyChanged(nameof(ServerHaveAccountActionLabel));
    }

    private void NotifyServerWizardChanged()
    {
        OnPropertyChanged(nameof(ServerWizardError));
        OnPropertyChanged(nameof(HasServerWizardError));
        OnPropertyChanged(nameof(IsServerBusy));
        OnPropertyChanged(nameof(IsServerWizardEnabled));
        OnPropertyChanged(nameof(ServerAddressTitle));
        OnPropertyChanged(nameof(ServerWizardBackLinkLabel));
        OnPropertyChanged(nameof(ServerLoginTitle));
        OnPropertyChanged(nameof(ServerRegisterLead));
        OnPropertyChanged(nameof(IsServersListMode));
        OnPropertyChanged(nameof(IsServerAddressMode));
        OnPropertyChanged(nameof(IsServerLoginMode));
        OnPropertyChanged(nameof(IsServerRegisterMode));
    }

    // ---- server tab gate --------------------------------------------------------------

    private TaskerServerGate SnapshotGate => _snapshot?.ServerGate ?? TaskerServerGate.None;

    private TaskerServerGate CurrentServerGate
    {
        get
        {
            if (_serverHub is null || ActiveSourceTab is not { Kind: SourceTabKind.Server })
            {
                return TaskerServerGate.None;
            }

            if (SnapshotGate != TaskerServerGate.None)
            {
                return SnapshotGate;
            }

            return ActiveServerSessionState switch
            {
                ServerSessionState.SignedOut => TaskerServerGate.LoginRequired,
                ServerSessionState.Expired => TaskerServerGate.SessionExpired,
                ServerSessionState.Offline => TaskerServerGate.Unavailable,
                _ => TaskerServerGate.None,
            };
        }
    }

    public bool IsServerGateVisible => CurrentServerGate != TaskerServerGate.None;

    public bool ServerGateNeedsLogin => CurrentServerGate is TaskerServerGate.LoginRequired or TaskerServerGate.SessionExpired;

    public string ServerGateTitle => CurrentServerGate switch
    {
        TaskerServerGate.LoginRequired => T(L10nKeys.SourcesGateLoginTitle),
        TaskerServerGate.SessionExpired => T(L10nKeys.SourcesGateExpiredTitle),
        TaskerServerGate.Unavailable => T(L10nKeys.SourcesGateOfflineTitle),
        _ => string.Empty,
    };

    public string ServerGateText
    {
        get
        {
            var server = ActiveSourceTab?.ServerId is { } id ? FindServer(id) : null;
            var name = server?.Name ?? T(L10nKeys.SourcesServerFallbackName);
            var url = server?.Url ?? string.Empty;
            return CurrentServerGate switch
            {
                TaskerServerGate.LoginRequired => string.Format(
                    T(L10nKeys.SourcesGateLoginText),
                    name),
                TaskerServerGate.SessionExpired => string.Format(
                    T(L10nKeys.SourcesGateExpiredText),
                    name),
                TaskerServerGate.Unavailable => string.Format(
                    T(L10nKeys.SourcesGateOfflineText),
                    url),
                _ => string.Empty,
            };
        }
    }

    public string ServerGateLoginLabel => T(L10nKeys.SourcesLoginButton);

    public string ServerGateRetryLabel => T(L10nKeys.AppSettingsServerRetry);

    public string ServerGateServersLabel => T(L10nKeys.SourcesServers);

    [RelayCommand]
    private void ServerGateLogin()
    {
        if (ActiveSourceTab is { Kind: SourceTabKind.Server, ServerId: { } serverId })
        {
            BeginServerLogin(serverId);
        }
    }

    [RelayCommand]
    private async Task ServerGateRetryAsync()
    {
        if (_workspaceSource is null)
        {
            return;
        }

        await RefreshNowAsync();
    }

    private void NotifyServerGateChanged()
    {
        OnPropertyChanged(nameof(IsServerGateVisible));
        OnPropertyChanged(nameof(ServerGateNeedsLogin));
        OnPropertyChanged(nameof(ServerGateTitle));
        OnPropertyChanged(nameof(ServerGateText));
        OnPropertyChanged(nameof(ServerGateLoginLabel));
        OnPropertyChanged(nameof(ServerGateRetryLabel));
        OnPropertyChanged(nameof(ServerGateServersLabel));
        OnPropertyChanged(nameof(DaemonTitle));
        OnPropertyChanged(nameof(DaemonStatusText));
        OnPropertyChanged(nameof(IsDaemonRunning));
        OnPropertyChanged(nameof(IsDaemonStarting));
        OnPropertyChanged(nameof(IsDaemonStopped));
        OnPropertyChanged(nameof(SourceTabs));
        OnPropertyChanged(nameof(HasSourceTabs));
        OnPropertyChanged(nameof(ShowLegacyWorkspaceTab));
        OnPropertyChanged(nameof(ContentMessage));
        OnPropertyChanged(nameof(HasContentMessage));
    }

    private void NotifyServerLocalizationChanged()
    {
        OnPropertyChanged(nameof(SourcesOpenFolderLabel));
        OnPropertyChanged(nameof(SourcesConnectServerLabel));
        OnPropertyChanged(nameof(SourcesServersLabel));
        OnPropertyChanged(nameof(AddSourceHelp));
        OnPropertyChanged(nameof(ServerItems));
        OnPropertyChanged(nameof(SourceTabs));
        NotifyServersOverlayChanged();
        NotifyServerGateChanged();
    }
}
