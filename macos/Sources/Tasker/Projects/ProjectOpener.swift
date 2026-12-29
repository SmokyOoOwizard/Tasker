import Foundation
import TaskerAPI

/// Opens a catalog project in a window. A tab represents the project it shows,
/// while the provider folder path stays its internal implementation detail.
/// The tab keeps its own `WorkspaceTabSession` so drafts, editors and
/// navigation state survive switching the same tab to another provider.
@MainActor
struct ProjectOpener {
    let layout: WorkspaceLayout
    let catalog: ProjectCatalogModel
    var sessions: WorkspaceSessions?

    /// The section to show after the switch. Web keeps the project-scoped
    /// section on a project switch and goes to tasks when there was no project.
    static func targetSection(current: AppSection?, hasProject: Bool) -> AppSection {
        guard hasProject, let current, current != .admin else { return .tasks }
        return current
    }

    @discardableResult
    func open(_ project: CatalogProject, in window: UUID, section: AppSection?) -> UUID? {
        guard let provider = catalog.provider(id: project.providerId) else { return nil }
        return open(provider: provider, projectID: UUID(uuidString: project.id), in: window, section: section)
    }

    /// A tab is a source: its path never changes because a project was picked.
    /// Within the current source picking a project only changes the project.
    /// A project of another source is shown in that source's tab: an already
    /// open one is selected, otherwise a new tab for the source is opened.
    /// Other tabs and their drafts stay; an empty window gets its first tab.
    @discardableResult
    func open(provider: CatalogProvider, projectID: UUID?, in window: UUID, section: AppSection?) -> UUID? {
        guard let canonical = providerPath(provider) else { return nil }
        guard let target = layout.window(window) else { return nil }
        if let current = target.selectedTab, current.path == canonical {
            if layout.retarget(current.id, path: canonical, project: projectID, section: section) {
                sessions?.projectDidSwitch(tab: current.id)
            }
            return current.id
        }
        if let open = target.tabs.first(where: { $0.path == canonical }) {
            if layout.retarget(open.id, path: canonical, project: projectID, section: section) {
                sessions?.projectDidSwitch(tab: open.id)
            }
            layout.select(open.id)
            return open.id
        }
        return layout.newTab(canonical, project: projectID, section: section, in: window)
    }

    /// Opens a source itself (a folder or a server) in the window, selecting
    /// its tab when it is already open. The project of that tab is kept.
    @discardableResult
    func openSource(path: String, in window: UUID) -> UUID? {
        let canonical = WorkspacePath.canonical(path)
        guard layout.window(window) != nil else { return nil }
        if let existing = layout.window(window)?.tabs.first(where: { $0.path == canonical }) {
            layout.select(existing.id)
            return existing.id
        }
        return layout.newTab(canonical, in: window)
    }

    /// A local folder keeps its filesystem path; a server gets a synthetic
    /// provider path that names its address. A tab can then retarget between
    /// both kinds of providers with the usual current-tab rules.
    private func providerPath(_ provider: CatalogProvider) -> String? {
        switch provider.kind {
        case .localFolder:
            guard let path = catalog.localPath(for: provider) else { return nil }
            return WorkspacePath.canonical(path)
        case .server:
            guard let baseURL = catalog.serverBaseURL(for: provider) else { return nil }
            return ServerProviderPath.make(baseURL: baseURL)
        }
    }

    /// Opens the globally remembered project in a brand-new window, when the
    /// catalog still has it. Returns false if the memory cannot be resolved.
    @discardableResult
    func openRemembered(in window: UUID) -> Bool {
        guard let memory = catalog.memory, let project = catalog.project(memory) else { return false }
        return open(project, in: window, section: .tasks) != nil
    }
}
