import AppKit
import SwiftUI
import TaskerAPI

final class PalettePanel: NSPanel {
    var onCancel: (() -> Void)?
    var onResign: (() -> Void)?

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }

    override func cancelOperation(_ sender: Any?) {
        onCancel?()
    }

    override func resignKey() {
        super.resignKey()
        onResign?()
    }
}

@MainActor
final class CommandPalette {
    static let topOffset: CGFloat = 96

    private let layout: WorkspaceLayout
    private let sessions: WorkspaceSessions
    private let catalog: ProjectCatalogModel
    private let connection: DaemonConnection
    private let defaults: UserDefaults
    private let runner: CommandRunner
    private var panel: PalettePanel?
    private var model: PaletteModel?
    private var hosting: NSHostingView<PaletteView>?
    private var anchor: NSWindow?
    private var resizing: Task<Void, Never>?

    init(
        layout: WorkspaceLayout, sessions: WorkspaceSessions, catalog: ProjectCatalogModel,
        connection: DaemonConnection, runner: CommandRunner,
        defaults: UserDefaults = .standard
    ) {
        self.runner = runner
        self.layout = layout
        self.sessions = sessions
        self.catalog = catalog
        self.connection = connection
        self.defaults = defaults
    }

    var isShown: Bool { panel?.isVisible == true }

    func toggle(window id: UUID?) {
        if isShown { close() } else { present(window: id) }
    }

    func present(window id: UUID?) {
        close()
        let window = id.flatMap { layout.window($0) }
        let tab = window?.selectedTab
        let session = tab.map { sessions.session(for: $0) }
        let l = Localizer(choice: AppLanguage(storedValue: defaults.string(forKey: AppLanguage.storageKey) ?? ""))
        let source = session?.live.client.map { GraphQLPaletteSource(client: $0) }
        let project = session?.selection.current?.id
        let windowId = window?.id

        let model = PaletteModel(
            localizer: l,
            source: source,
            project: project,
            makeCommands: { [weak self] vocabulary in
                guard let self else { return [] }
                return PaletteCommands.build(
                    self.context(session: session, tab: tab, window: windowId), vocabulary: vocabulary,
                    actions: self.actions(session: session, window: windowId, l: l), l: l)
            },
            openTask: { [weak self] task in
                guard let session else { return }
                session.setSection(.tasks)
                session.navigator.open(task)
                self?.refocus()
            },
            close: { [weak self] in self?.close() })
        self.model = model

        let view = PaletteView(model: model) { [weak self] in self?.close() }
        let hosting = NSHostingView(rootView: view)
        hosting.sizingOptions = []
        self.hosting = hosting
        let size = NSSize(width: PaletteMetrics.width, height: PaletteMetrics.height(model.sections))
        let panel = PalettePanel(contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.contentView = hosting
        panel.isFloatingPanel = true
        panel.level = .floating
        panel.hasShadow = true
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hidesOnDeactivate = true
        panel.isReleasedWhenClosed = false
        panel.becomesKeyOnlyIfNeeded = false
        panel.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]
        panel.onCancel = { [weak self] in self?.close() }
        panel.onResign = { [weak self] in
            DispatchQueue.main.async { self?.close() }
        }
        anchor = NSApp.keyWindow ?? NSApp.mainWindow
        self.panel = panel
        position(panel, size: size)
        panel.makeKeyAndOrderFront(nil)
        model.start()
        track(model)
    }

    func close() {
        resizing?.cancel()
        resizing = nil
        model?.stop()
        model = nil
        let panel = self.panel
        self.panel = nil
        hosting = nil
        panel?.onResign = nil
        panel?.onCancel = nil
        panel?.orderOut(nil)
        panel?.contentView = nil
        if let anchor, anchor.isVisible { anchor.makeKeyAndOrderFront(nil) }
        anchor = nil
    }

    private func refocus() {
        anchor?.makeKeyAndOrderFront(nil)
    }

    private func track(_ model: PaletteModel) {
        withObservationTracking {
            _ = model.sections
        } onChange: { [weak self, weak model] in
            Task { @MainActor in
                guard let self, let model, self.model === model, let panel = self.panel else { return }
                self.position(panel, size: NSSize(width: PaletteMetrics.width, height: PaletteMetrics.height(model.sections)))
                self.track(model)
            }
        }
    }

    private func position(_ panel: NSPanel, size: NSSize) {
        let reference = anchor?.frame ?? NSScreen.main?.visibleFrame ?? .zero
        let top = reference.maxY - Self.topOffset
        let x = reference.midX - size.width / 2
        panel.setFrame(NSRect(x: x, y: top - size.height, width: size.width, height: size.height), display: true)
    }

    private func context(session: WorkspaceTabSession?, tab: WorkspaceTab?, window: UUID?) -> PaletteContext {
        var provider: CatalogProvider?
        if let path = tab?.path { provider = catalog.provider(forPath: path) }
        var current: ProjectIdentity?
        if let provider, let projectID = session?.selection.current?.id ?? tab?.project {
            current = ProjectIdentity(providerId: provider.id, projectId: projectID.uuidString)
        }
        let projects = catalog.labels.map { label in
            PaletteProject(
                providerId: label.providerId, projectId: label.projectId, label: label.label,
                fullPath: label.fullPath,
                current: current == ProjectIdentity(providerId: label.providerId, projectId: label.projectId))
        }
        return PaletteContext(
            hasTab: session != nil,
            hasProject: session?.selection.current != nil && session?.live.client != nil,
            projects: projects,
            theme: AppTheme.current(defaults: defaults),
            isDark: AppTheme.effectiveIsDark,
            language: AppLanguage(storedValue: defaults.string(forKey: AppLanguage.storageKey) ?? ""),
            settingsPages: session?.settingsModel?.pages ?? SettingsPage.pages(in: .local),
            commands: runner.state(window: window))
    }

    private func actions(session: WorkspaceTabSession?, window: UUID?, l: Localizer) -> PaletteActions {
        PaletteActions(
            goTo: { [runner] section in runner.perform(.go(section), window: window) },
            createTask: { [runner] in runner.perform(.newTask, window: window) },
            createBoard: { [runner] in runner.perform(.newBoard, window: window) },
            editBoard: { [sessions] id in
                guard let session, let project = session.selection.current?.id,
                      sessions.confirmDiscardingBoardEditor(in: session, replacing: BoardEditorTarget(project: project, board: id), l) else { return }
                session.openBoardEditor(project: project, board: id, localizer: l)
            },
            openBoard: { [sessions] id in
                guard let session, sessions.confirmDiscardingBoardEditor(in: session, replacing: nil, l) else { return }
                session.closeBoardEditor()
                session.showBoard(id)
            },
            showSeries: { id in session?.showSeries(id) },
            openSettings: { page in session?.openSettings(page) },
            chooseProject: { [catalog] project in
                guard let window,
                      let target = catalog.project(providerId: project.providerId, projectId: project.projectId) else { return }
                let section = ProjectOpener.targetSection(
                    current: session?.section, hasProject: session?.selection.current != nil)
                ProjectOpener(layout: self.layout, catalog: catalog, sessions: self.sessions)
                    .open(target, in: window, section: section)
            },
            openFolder: { [runner] in runner.perform(.openFolder, window: window) },
            setTheme: { [runner] theme in runner.perform(.theme(theme), window: window) },
            setLanguage: { [defaults] option in defaults.set(option.rawValue, forKey: AppLanguage.storageKey) },
            perform: { [runner] command in runner.perform(command, window: window) })
    }
}

extension EnvironmentValues {
    @Entry var commandPalette: CommandPalette?
}
