import SwiftUI

struct WorkspaceWindowRoot: View {
    @Binding var requested: UUID?
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(WorkspaceSessions.self) private var sessions
    @Environment(\.localizer) private var l
    @Environment(\.openWindow) private var openWindow
    @State private var id: UUID?

    private var layout: WorkspaceLayout { workspaces.layout }

    var body: some View {
        Group {
            if let id, let window = layout.window(id) {
                MainView(window: window)
            } else {
                DesignColor.bg.color
                    .frame(minWidth: 640, minHeight: 420)
            }
        }
        .background {
            if let id {
                WorkspaceWindowBinder(id: id, layout: layout, close: layout.window(id) == nil) {
                    sessions.confirmClosing(window: id, l)
                }
            }
        }
        .onAppear(perform: claim)
    }

    private func claim() {
        guard id == nil else { return }
        let claimed = layout.claimWindow(requested: requested)
        id = claimed
        if requested != claimed { requested = claimed }
        for pending in layout.takePendingWindows() {
            openWindow(value: pending)
        }
    }
}

struct MainView: View {
    let window: WorkspaceWindow
    @Environment(DaemonConnection.self) private var connection
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(WorkspaceSessions.self) private var sessions
    @Environment(ProjectCatalogModel.self) private var catalog
    @Environment(ServersModel.self) private var servers
    @Environment(ServerUIModel.self) private var serverUI
    @Environment(\.localizer) private var l
    @Environment(\.commandRunner) private var runner

    private var layout: WorkspaceLayout { workspaces.layout }

    private var session: WorkspaceTabSession {
        window.selectedTab.map(sessions.session(for:)) ?? sessions.idle
    }

    private var selection: Binding<AppSection> {
        let session = session
        return Binding(
            get: { session.section },
            set: { session.setSection($0) }
        )
    }

    private var active: ActiveWorkspaceWindow {
        ActiveWorkspaceWindow(
            id: window.id,
            tab: window.selected,
            sidebarVisible: window.sidebarVisible,
            commands: runner.map { $0.state(window: window.id) } ?? .none,
            others: layout.windows.filter { $0.id != window.id }.map {
                .init(id: $0.id, title: catalog.windowTitle($0, fallback: l.string(.appName)))
            }
        )
    }

    private var windowTitle: String {
        catalog.windowTitle(window, fallback: l.string(.appName))
    }

    private func toggleSidebar() {
        layout.setSidebar(!window.sidebarVisible, in: window.id)
    }

    var body: some View {
        let session = session
        let showingServers = serverUI.sheet != nil && serverUI.window == window.id
        VStack(spacing: 0) {
            WorkspaceTabBar(window: window)
            WorkspaceFailureBanner()
            HStack(spacing: 0) {
            if window.sidebarVisible {
                SidebarView(selection: selection)
                    .transition(.move(edge: .leading))
            }
            VStack(spacing: 0) {
                TopBarView(section: selection.wrappedValue, sidebarVisible: window.sidebarVisible, toggleSidebar: toggleSidebar)
                Group {
                    if let path = session.path, ServerProviderPath.isServer(path) {
                        WorkspaceGate { SectionContentView(section: selection.wrappedValue) }
                    } else if selection.wrappedValue == .admin || selection.wrappedValue == .profile {
                        // Local admin manages the daemon itself and the local
                        // profile only edits settings.json: neither waits for
                        // a running daemon.
                        SectionContentView(section: selection.wrappedValue)
                    } else {
                        DaemonGate {
                            WorkspaceGate {
                                SectionContentView(section: selection.wrappedValue)
                            }
                        }
                    }
                }
                .overlay(alignment: .bottom) {
                    LiveToastStack()
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(DesignColor.bg.color)
            }
        }
        .overlay {
            if let runner, runner.shortcuts.window == window.id {
                ShortcutsDialog { runner.shortcuts.hide() }
            }
        }
        .overlay {
            if let warning = session.live.formatWarning {
                WorkspaceFormatWarningDialog(warning: warning) { session.live.dismissFormatWarning() }
            }
        }
        .sheet(isPresented: Binding(
            get: { showingServers },
            set: { presented in if !presented { serverUI.close() } }
        )) {
            ServerSheetView()
                .environment(servers)
                .environment(serverUI)
                .environment(workspaces)
                .environment(\.workspaceWindow, window.id)
                .localized()
        }
        .environment(\.workspaceWindow, window.id)
        .environment(session)
        .environment(session.live)
        .environment(session.selection)
        .environment(session.settings)
        .environment(session.creation)
        .ignoresSafeArea()
        .animation(.easeInOut(duration: 0.18), value: window.sidebarVisible)
        .frame(minWidth: 640, minHeight: 420)
        .font(.design(DesignTypography.baseSize))
        .foregroundStyle(DesignColor.tx.color)
        .tint(DesignColor.acc.color)
        .navigationTitle(windowTitle)
        .focusedSceneValue(\.activeWorkspaceWindow, active)
        .task {
            connection.start()
            while !Task.isCancelled {
                sessions.sync(with: connection)
                catalog.follow(connection.state)
                catalog.migrateMemory(from: layout)
                catalog.refreshIfStale()
                try? await Task.sleep(for: .seconds(2))
            }
        }
        .onChange(of: connection.state, initial: true) {
            workspaces.sync(with: connection.state)
            sessions.sync(with: connection)
            catalog.follow(connection.state)
        }
        .onChange(of: layout.openPaths) {
            sessions.sync(with: connection)
        }
        .onChange(of: servers.revision) {
            sessions.sync(with: connection)
        }
    }
}
