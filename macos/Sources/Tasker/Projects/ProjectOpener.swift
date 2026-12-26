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

    /// Selecting a project retargets the window's current tab to the project's
    /// provider. It never switches to another tab: tab titles are projects, so
    /// two tabs may show the same provider+project. Switching to an already
    /// open tab is an explicit tab selection (`WorkspaceLayout.select`, used by
    /// the "Open tabs" menu). Other tabs and their drafts stay; an empty
    /// window gets its first tab.
    @discardableResult
    func open(provider: CatalogProvider, projectID: UUID?, in window: UUID, section: AppSection?) -> UUID? {
        guard let canonical = providerPath(provider) else { return nil }
        guard let target = layout.window(window) else { return nil }
        if let current = target.selectedTab {
            if layout.retarget(current.id, path: canonical, project: projectID, section: section) {
                sessions?.projectDidSwitch(tab: current.id)
            }
            return current.id
        }
        return layout.newTab(canonical, project: projectID, section: section, in: window)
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
