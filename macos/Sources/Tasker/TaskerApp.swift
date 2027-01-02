import SwiftUI

@main
struct TaskerApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    @State private var connection: DaemonConnection
    @State private var workspaces: WorkspaceController
    @State private var sessions: WorkspaceSessions
    @State private var catalog: ProjectCatalogModel
    @State private var servers: ServersModel
    @State private var serverUI: ServerUIModel
    @State private var palette: CommandPalette
    @State private var runner: CommandRunner
    @State private var opener: LinkOpener
    @State private var notifier: TaskNotifier
    @State private var updates: AppUpdateModel
    @AppStorage(AppLanguage.storageKey) private var storedLanguage = AppLanguage.system.rawValue

    init() {
        UserDefaults.standard.register(defaults: ["NSQuitAlwaysKeepsWindows": false])
        let workspaces = WorkspaceController.live()
        _workspaces = State(initialValue: workspaces)
        let catalog = ProjectCatalogModel()
        _catalog = State(initialValue: catalog)
        let servers = ServersModel()
        _servers = State(initialValue: servers)
        let serverUI = ServerUIModel()
        _serverUI = State(initialValue: serverUI)
        catalog.attach(servers: servers)
        let sessions = WorkspaceSessions(layout: workspaces.layout)
        sessions.servers = servers
        _sessions = State(initialValue: sessions)
        workspaces.layout.onProjectChanged = { [weak catalog] tab in
            guard let catalog, let project = tab.project?.uuidString,
                  let provider = catalog.provider(forPath: tab.path) else { return }
            catalog.remember(providerId: provider.id, projectId: project)
        }
        let integration = AppIntegrationController.live()
        let connection = DaemonConnection.live(integration: integration)
        integration.stopConnection = { [weak connection] in connection?.stop() }
        _connection = State(initialValue: connection)
        let runner = CommandRunner(layout: workspaces.layout, sessions: sessions, workspaces: workspaces, catalog: catalog)
        _runner = State(initialValue: runner)
        let palette = CommandPalette(
            layout: workspaces.layout, sessions: sessions, catalog: catalog,
            connection: connection, runner: runner)
        runner.palette = palette
        runner.integration = integration
        _palette = State(initialValue: palette)
        let opener = LinkOpener(layout: workspaces.layout, sessions: sessions, workspaces: workspaces, connection: connection, runner: runner)
        _opener = State(initialValue: opener)
        let notifier = TaskNotifier.live()
        notifier.onOpen = { [weak opener] link in opener?.open(link) }
        sessions.onUpdate = { [weak notifier] path, update in
            guard let notifier else { return }
            Task { await notifier.handle(update, path: path) }
        }
        _notifier = State(initialValue: notifier)
        _updates = State(initialValue: AppUpdateModel.live())
        AppTheme.current().apply()
        Task { await servers.resume() }
    }

    var body: some Scene {
        WindowGroup(Localizer(choice: AppLanguage(storedValue: storedLanguage)).string(.appName), id: "main", for: UUID.self) { $window in
            WorkspaceWindowRoot(requested: $window)
                .localized()
                .environment(connection)
                .environment(workspaces)
                .environment(sessions)
                .environment(catalog)
                .environment(servers)
                .environment(serverUI)
                .environment(\.commandPalette, palette)
                .environment(\.commandRunner, runner)
                .environment(\.taskNotifier, notifier)
                .onAppear {
                    appDelegate.openLinks = { [opener] urls in opener.open(urls) }
                    Task { await notifier.prepare() }
                    appDelegate.layout = workspaces.layout
                    LatinKeys.dispatch = { [runner] command, window in runner.perform(command, window: window) }
                    appDelegate.releaseLocks = { [sessions] in sessions.releaseEditorLocks() }
                }
        }
        .handlesExternalEvents(matching: [])
        .windowStyle(.hiddenTitleBar)
        .defaultSize(width: 960, height: 640)
        .windowResizability(.contentMinSize)
        .commands {
            NavigationCommands(runner: runner)
        }
        Settings {
            AppSettingsView()
                .localized()
                .environment(\.taskNotifier, notifier)
                .environment(servers)
                .environment(updates)
                .environment(sessions)
        }
    }
}
