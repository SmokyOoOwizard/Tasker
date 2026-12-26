import SwiftUI
import TaskerAPI

@MainActor
@Observable
final class ProjectSelection {
    private let tab: UUID
    private let layout: WorkspaceLayout
    private var live: LiveWorkspace

    init(tab: UUID, layout: WorkspaceLayout, live: LiveWorkspace) {
        self.tab = tab
        self.layout = layout
        self.live = live
    }

    var current: ProjectFields? {
        guard let projects = live.projects, let stored = layout.tab(tab) else { return nil }
        return ProjectChoice.resolve(projects, stored: stored.project)
    }

    func choose(_ id: UUID) {
        layout.setProject(id, tab: tab)
    }

    func bind(_ live: LiveWorkspace) {
        self.live = live
    }
}

struct ProjectSwitcher: View {
    @Environment(ProjectCatalogModel.self) private var catalog
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(WorkspaceSessions.self) private var sessions
    @Environment(WorkspaceTabSession.self) private var session
    @Environment(ProjectSelection.self) private var selection
    @Environment(\.workspaceWindow) private var window
    @Environment(\.openSettings) private var openSettings
    @Environment(\.localizer) private var l
    @State private var hovering = false
    @State private var creating = false

    private var currentProvider: CatalogProvider? {
        session.path.flatMap { catalog.provider(forPath: $0) }
    }

    private var currentIdentity: ProjectIdentity? {
        let projectID = selection.current?.id ?? workspaces.layout.tab(session.id)?.project
        guard let provider = currentProvider, let projectID else { return nil }
        return ProjectIdentity(providerId: provider.id, projectId: projectID.uuidString)
    }

    private var currentLabel: ProjectLabel? {
        currentIdentity.flatMap { catalog.label(for: $0) }
    }

    private var currentName: String {
        if let currentLabel { return currentLabel.label }
        if let current = selection.current { return current.name }
        return catalog.projects.isEmpty ? l.string(.projectNone) : l.string(.projectChoose)
    }

    private var currentHelp: String {
        currentLabel?.fullPath ?? l.string(.sidebarProject)
    }

    var body: some View {
        Menu {
            let openTabs = workspaces.layout.window(window)?.tabs ?? []
            let recents = catalog.recentLabels
            if !openTabs.isEmpty {
                Section(l.string(.workspaceOpenTabs)) {
                    ForEach(openTabs) { tab in
                        Button {
                            workspaces.layout.select(tab.id)
                        } label: {
                            if tab.id == workspaces.layout.window(window)?.selected {
                                Label(catalog.tabTitle(path: tab.path, project: tab.project), systemImage: "checkmark")
                            } else {
                                Text(catalog.tabTitle(path: tab.path, project: tab.project))
                            }
                        }
                    }
                }
                Divider()
            }
            if !recents.isEmpty {
                Section(l.string(.workspaceRecent)) {
                    ForEach(recents, id: \.self) { label in
                        Button(label.label) { select(label) }
                            .help(label.fullPath)
                    }
                }
                Divider()
            }
            ForEach(catalog.labels, id: \.self) { label in
                Button {
                    select(label)
                } label: {
                    if isCurrent(label) {
                        Label(label.label, systemImage: "checkmark")
                    } else {
                        Text(label.label)
                    }
                }
                .help(label.fullPath)
            }
            if !catalog.labels.isEmpty { Divider() }
            Button(l.string(.projectNew)) { creating = true }
                .disabled(catalog.readyProviders.isEmpty)
            Button(l.string(.appSettingsServer)) { openSettings() }
        } label: {
            HStack(spacing: DesignSpacing.gap8) {
                Text(String((currentLabel?.name ?? selection.current?.name ?? l.string(.appLogoLetter)).prefix(1)).uppercased())
                    .font(.design(DesignTypography.logoSize, weight: DesignTypography.boldWeight))
                    .foregroundStyle(DesignColor.onAcc.color)
                    .frame(width: DesignLayout.logoSize, height: DesignLayout.logoSize)
                    .background(DesignColor.acc.color, in: RoundedRectangle(cornerRadius: DesignRadius.chip))
                Text(currentName)
                    .font(.designEmphasis(DesignTypography.baseSize))
                    .lineLimit(1)
                Spacer(minLength: 0)
                Image(systemName: "chevron.up.chevron.down")
                    .font(.system(size: 9))
                    .foregroundStyle(DesignColor.mut.color)
            }
            .padding(.horizontal, DesignSpacing.rowPadX)
            .padding(.vertical, DesignLayout.searchPadY)
            .background(RoundedRectangle(cornerRadius: DesignRadius.control).fill(hovering ? DesignColor.hov.color : .clear))
            .contentShape(Rectangle())
        }
        .menuStyle(.button)
        .buttonStyle(.plain)
        .menuIndicator(.hidden)
        .onHover { hovering = $0 }
        .help(currentHelp)
        .padding(.top, DesignSpacing.gap6)
        .padding(.bottom, DesignSpacing.gap6)
        .sheet(isPresented: $creating) {
            NewProjectSheet()
        }
    }

    private func isCurrent(_ label: ProjectLabel) -> Bool {
        currentIdentity == ProjectIdentity(providerId: label.providerId, projectId: label.projectId)
    }

    private func select(_ label: ProjectLabel) {
        guard let project = catalog.project(providerId: label.providerId, projectId: label.projectId) else { return }
        let section = ProjectOpener.targetSection(current: session.section, hasProject: selection.current != nil)
        ProjectOpener(layout: workspaces.layout, catalog: catalog, sessions: sessions)
            .open(project, in: window, section: section)
    }
}

struct NewProjectSheet: View {
    @Environment(ProjectCatalogModel.self) private var catalog
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(WorkspaceSessions.self) private var sessions
    @Environment(WorkspaceTabSession.self) private var session
    @Environment(\.workspaceWindow) private var window
    @Environment(\.localizer) private var l
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    @State private var error: String?
    @State private var busy = false
    @State private var providerId: String?
    @FocusState private var focused: Bool

    private var providers: [CatalogProvider] { catalog.readyProviders }

    private var chosenProvider: CatalogProvider? {
        providers.first { $0.id == providerId } ?? providers.first
    }

    private func providerTitle(_ provider: CatalogProvider) -> String {
        guard let path = catalog.localPath(for: provider) else { return provider.name }
        return "\(provider.name) — \(path)"
    }

    var body: some View {
        VStack(alignment: .leading, spacing: DesignSpacing.gap10) {
            Text(l.string(.projectNewTitle))
                .font(.design(DesignTypography.titleSize, weight: DesignTypography.semiboldWeight))
            if providers.isEmpty {
                Text(l.string(.projectFolderRequired))
                    .foregroundStyle(DesignColor.mut.color)
            } else {
                if providers.count > 1 {
                    Picker(l.string(.projectProvider), selection: Binding(
                        get: { chosenProvider?.id ?? "" },
                        set: { providerId = $0 }
                    )) {
                        ForEach(providers, id: \.id) { provider in
                            Text(providerTitle(provider)).tag(provider.id)
                        }
                    }
                    .pickerStyle(.menu)
                }
                TextField(l.string(.projectName), text: $name)
                    .textFieldStyle(.roundedBorder)
                    .focused($focused)
                    .onSubmit(submit)
            }
            if let error {
                Text(error)
                    .font(.design(DesignTypography.smallSize))
                    .foregroundStyle(DesignColor.red.color)
            }
            HStack {
                Spacer()
                Button(l.string(.commonCancel)) { dismiss() }
                    .keyboardShortcut(.cancelAction)
                Button(l.string(.onboardingCreate), action: submit)
                    .keyboardShortcut(.defaultAction)
                    .disabled(busy || providers.isEmpty)
            }
        }
        .padding(DesignSpacing.pagePadX)
        .frame(width: 420)
        .onAppear {
            focused = true
            if providerId == nil {
                let current = session.path.flatMap { catalog.provider(forPath: $0) }
                providerId = current.flatMap { value in providers.contains { $0.id == value.id } ? value.id : nil }
                if providerId == nil { providerId = providers.first?.id }
            }
        }
    }

    private func submit() {
        guard let provider = chosenProvider, let client = catalog.client(for: provider), !busy else { return }
        let existing = catalog.projects.filter { $0.providerId == provider.id }.map(\.name)
        switch ProjectNameCheck(name, existing: existing) {
        case .empty:
            error = l.string(.projectNameEmpty)
        case .duplicate:
            error = l.string(.projectExists)
        case .ok(let value):
            busy = true
            error = nil
            Task {
                do {
                    let id = try await ProjectService(client: client).create(name: value)
                    await catalog.refreshNow()
                    let section = ProjectOpener.targetSection(current: session.section, hasProject: session.selection.current != nil)
                    let opener = ProjectOpener(layout: workspaces.layout, catalog: catalog, sessions: sessions)
                    if let project = catalog.project(providerId: provider.id, projectId: id.uuidString.lowercased()) {
                        opener.open(project, in: window, section: section)
                    } else {
                        opener.open(provider: provider, projectID: id, in: window, section: section)
                    }
                    dismiss()
                } catch {
                    self.error = l.string(.projectCreateFailed, l.message(for: error))
                    busy = false
                }
            }
        }
    }
}
