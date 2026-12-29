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
/// Server sources: source tabs (local folder / server), the «Серверы» screen, the connection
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
                    AutomationName = string.Format(ServerText("Вкладка источника: {0}", "Source tab: {0}"), title),
                    CloseAutomationName = string.Format(ServerText("Закрыть вкладку {0}", "Close tab {0}"), title),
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

    public string SourcesConnectServerLabel => ServerText("Подключить сервер…", "Connect a server…");

    public string SourcesServersLabel => ServerText("Серверы…", "Servers…");

    public string AddSourceHelp => ServerText("Добавить источник", "Add a source");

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
                ServerSessionState.Ready => ServerText("на связи", "online"),
                ServerSessionState.Offline => ServerText("недоступен", "unavailable"),
                _ => ServerText("нужен вход", "sign in required"),
            };
        }
    }

    private string ServerText(string ru, string en) => CurrentLanguage == Language.Ru ? ru : en;

    private static IBrush BrushForSession(ServerSessionState? state) => state switch
    {
        ServerSessionState.Ready => BrushForHex(ServerGreenHex),
        ServerSessionState.Offline => BrushForHex(ServerRedHex),
        _ => BrushForHex(ServerAmberHex),
    };

    private static IBrush BrushForHex(string hex) => new SolidColorBrush(Color.Parse(hex));

    private ServerProfile? FindServer(string serverId) =>
        _servers.FirstOrDefault(server => server.Id == serverId);

    // ---- «Серверы» screen -------------------------------------------------------------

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
                    ServerSessionState.Ready => ServerText("на связи", "online"),
                    ServerSessionState.Offline => ServerText("недоступен", "unavailable"),
                    ServerSessionState.Expired => ServerText("нужен вход", "sign in required"),
                    _ => ServerText("нужен вход", "sign in required"),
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
                    OpenLabel = ServerText("Открыть", "Open"),
                    LoginLabel = ServerText("Войти", "Sign in"),
                    LogoutLabel = ServerText("Выйти", "Sign out"),
                    EditLabel = ServerText("Изменить", "Edit"),
                    DeleteLabel = ServerText("Удалить", "Delete"),
                    RetryLabel = ServerText("Повторить", "Retry"),
                    AutomationName = string.Format(ServerText("Сервер {0}", "Server {0}"), profile.Name),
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

    public string ServersTitle => ServerText("Серверы", "Servers");

    public string ServersLead => ServerText(
        "Сервер Tasker — ещё один источник проектов. Каждый сервер открывается своей вкладкой; локальные папки работают как раньше.",
        "A Tasker server is another project source. Every server opens in its own tab; local folders keep working as before.");

    public string ServersAddLabel => ServerText("Добавить сервер", "Add a server");

    public string ServersCloseLabel => ServerText("Готово", "Done");

    public string ServersHint => ServerText(
        "Удаление сервера убирает из приложения его адрес и сессию; данные на самом сервере не трогаются.",
        "Removing a server deletes its address and session from the app; data on the server is untouched.");

    public string ServersEmptyText => ServerText(
        "Серверов пока нет. Добавьте сервер Tasker, чтобы открыть его проекты отдельной вкладкой.",
        "No servers yet. Add a Tasker server to open its projects in a separate tab.");

    public string ServerListMessage => _serverListMessage;

    public bool HasServerListMessage => _serverListMessage.Length > 0;

    public bool IsServerListMessageError => _isServerListMessageError;

    public IBrush ServerListMessageBrush => BrushForHex(_isServerListMessageError ? ServerRedHex : ServerGreenHex);

    public string ServerWizardError => _serverWizardError;

    public bool HasServerWizardError => _serverWizardError.Length > 0;

    public string ServerAddressTitle => _wizardEditingExisting && _wizardServerId is not null
        ? ServerText("Изменить сервер", "Edit server")
        : ServerText("Подключить сервер", "Connect a server");

    public string ServerAddressLead => ServerText(
        "Сервер Tasker станет отдельным источником проектов и откроется новой вкладкой. Локальные папки не затрагиваются.",
        "The Tasker server becomes a separate project source and opens in a new tab. Local folders are not affected.");

    public string ServerNameLabel => ServerText("Название", "Name");

    public string ServerNamePlaceholder => ServerText("Например, Рабочий сервер", "For example, Work server");

    public string ServerUrlLabel => ServerText("Адрес сервера", "Server address");

    public string ServerUrlPlaceholder => "https://tasker.example.com";

    public string ServerAddressHint => ServerText(
        "Нужен Tasker Server с включённым входом. Адрес проверяется перед входом.",
        "A Tasker Server with sign-in enabled is required. The address is checked before signing in.");

    public string ServerCheckLabel => ServerText("Проверить сервер", "Check server");

    public string ServerCancelLabel => ServerText("Отмена", "Cancel");

    public string ServerBackLabel => ServerText("Назад", "Back");

    public string ServerBackToListLabel => ServerText("Серверы", "Servers");

    public string ServerWizardBackLinkLabel => _serversOverlayMode == ServersOverlayMode.Address
        ? "← " + ServerBackToListLabel
        : "← " + ServerBackLabel;

    public string ServerLoginTitle
    {
        get
        {
            var name = _wizardServerId is not null ? FindServer(_wizardServerId)?.Name : null;
            return string.IsNullOrWhiteSpace(name)
                ? ServerText("Вход на сервер", "Sign in to the server")
                : string.Format(ServerText("Вход на сервер «{0}»", "Sign in to server \"{0}\""), name);
        }
    }

    public string ServerLoginLead => ServerText(
        "Войдите в свой аккаунт на сервере Tasker.",
        "Sign in to your Tasker server account.");

    public string ServerLoginFieldLabel => ServerText("Имя для входа или почта", "Username or email");

    public string ServerPasswordLabel => ServerText("Пароль", "Password");

    public string ServerLoginButtonLabel => ServerText("Войти", "Sign in");

    public string ServerFirstAdminLinkLabel => ServerText("Создать первого администратора", "Create the first administrator");

    public string ServerFirstAdminQuestion => ServerText("Первый запуск?", "First run?");

    public string ServerRegisterTitle => ServerText("Первый администратор", "First administrator");

    public string ServerRegisterLead
    {
        get
        {
            var name = _wizardServerId is not null ? FindServer(_wizardServerId)?.Name : null;
            return string.IsNullOrWhiteSpace(name)
                ? ServerText(
                    "На сервере ещё нет пользователей. Первый аккаунт станет администратором.",
                    "The server has no users yet. The first account becomes the administrator.")
                : string.Format(
                    ServerText(
                        "На сервере «{0}» ещё нет пользователей. Первый аккаунт станет администратором.",
                        "Server \"{0}\" has no users yet. The first account becomes the administrator."),
                    name);
        }
    }

    public string ServerRegisterUsernameLabel => ServerText("Имя пользователя", "Username");

    public string ServerRegisterEmailLabel => ServerText("Почта", "Email");

    public string ServerRegisterPasswordRepeatLabel => ServerText("Повторите пароль", "Repeat the password");

    public string ServerRegisterButtonLabel => ServerText("Создать и войти", "Create and sign in");

    public string ServerHaveAccountQuestion => ServerText("Уже есть аккаунт?", "Already have an account?");

    public string ServerHaveAccountLinkLabel => ServerText("Войти", "Sign in");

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
            SetServerWizardError(ServerText(
                "Введите корректный адрес сервера — http:// или https://.",
                "Enter a valid server address — http:// or https://."));
            return;
        }

        SetServerBusy(true);
        SetServerWizardError(string.Empty);
        try
        {
            var health = await _serverHub.ProbeAddressAsync(url);
            if (!health.IsReachable)
            {
                SetServerWizardError(ServerText(
                    "Сервер не отвечает. Проверьте адрес и соединение.",
                    "The server does not respond. Check the address and connection."));
                return;
            }

            if (!health.IsTaskerServer)
            {
                SetServerWizardError(ServerText(
                    "По этому адресу нет сервера Tasker.",
                    "There is no Tasker server at this address."));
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
            SetServerWizardError(ServerText(
                "Введите имя для входа и пароль.",
                "Enter your login and password."));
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
            SetServerWizardError(ServerText(
                "Заполните имя пользователя и почту.",
                "Fill in the username and email."));
            return;
        }

        if (ServerWizardPassword.Length < 8)
        {
            SetServerWizardError(ServerText(
                "Пароль должен быть не короче 8 символов.",
                "The password must be at least 8 characters long."));
            return;
        }

        if (!string.Equals(ServerWizardPassword, ServerWizardPasswordRepeat, StringComparison.Ordinal))
        {
            SetServerWizardError(ServerText("Пароли не совпадают.", "The passwords do not match."));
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
        ServerAuthOutcome.InvalidCredentials => ServerText(
            "Неверное имя для входа или пароль.",
            "Incorrect login or password."),
        ServerAuthOutcome.RegistrationClosed => ServerText(
            "Регистрация на сервере уже закрыта. Войдите существующим аккаунтом.",
            "Registration on the server is already closed. Sign in with an existing account."),
        ServerAuthOutcome.InvalidInput => ServerText("Проверьте поля: ", "Check the fields: ") +
                                           (result.Message ?? string.Empty),
        ServerAuthOutcome.Offline => ServerText(
            "Сервер недоступен. Проверьте адрес и соединение.",
            "The server is unreachable. Check the address and connection."),
        _ => ServerText("Не удалось войти: ", "Sign-in failed: ") + (result.Message ?? string.Empty),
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
            SetServerListMessage(ServerText(
                "Вы вышли из аккаунта на этом сервере.",
                "Signed out of this server."), false);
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
        SetServerListMessage(ServerText(
            "Сервер удалён из приложения. Данные на сервере не тронуты.",
            "The server was removed from the app. Data on the server is untouched."), false);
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
                SetServerListMessage(ServerText(
                    "Сервер не отвечает. Проверьте адрес и соединение.",
                    "The server does not respond. Check the address and connection."), true);
            }
            else if (!health.IsTaskerServer)
            {
                SetServerListMessage(ServerText(
                    "По этому адресу нет сервера Tasker.",
                    "There is no Tasker server at this address."), true);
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
        TaskerServerGate.LoginRequired => ServerText("Нужен вход на сервер", "Sign in to the server"),
        TaskerServerGate.SessionExpired => ServerText("Сессия истекла", "Session expired"),
        TaskerServerGate.Unavailable => ServerText("Сервер недоступен", "Server unavailable"),
        _ => string.Empty,
    };

    public string ServerGateText
    {
        get
        {
            var server = ActiveSourceTab?.ServerId is { } id ? FindServer(id) : null;
            var name = server?.Name ?? ServerText("сервер", "server");
            var url = server?.Url ?? string.Empty;
            return CurrentServerGate switch
            {
                TaskerServerGate.LoginRequired => string.Format(
                    ServerText(
                        "Войдите на сервер «{0}», чтобы открыть его проекты. Локальные вкладки продолжают работать.",
                        "Sign in to server \"{0}\" to open its projects. Local tabs keep working."),
                    name),
                TaskerServerGate.SessionExpired => string.Format(
                    ServerText(
                        "Сессия на сервере «{0}» истекла. Войдите снова — локальные вкладки продолжат работать.",
                        "The session on server \"{0}\" expired. Sign in again — local tabs keep working."),
                    name),
                TaskerServerGate.Unavailable => string.Format(
                    ServerText(
                        "Не удалось подключиться к {0}. Сервер не отвечает; локальные вкладки остаются доступны.",
                        "Could not connect to {0}. The server does not respond; local tabs remain available."),
                    url),
                _ => string.Empty,
            };
        }
    }

    public string ServerGateLoginLabel => ServerText("Войти", "Sign in");

    public string ServerGateRetryLabel => ServerText("Повторить", "Retry");

    public string ServerGateServersLabel => ServerText("Серверы…", "Servers…");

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
