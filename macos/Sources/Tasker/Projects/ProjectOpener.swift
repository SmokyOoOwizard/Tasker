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

    /// Selecting a project follows the old workspace-tab semantics: a tab that
    /// already shows this project in this window is selected. Otherwise the
    /// current tab is retargeted to the project's provider (other tabs and
    /// their drafts stay); an empty window gets its first tab.
    @discardableResult
    func open(provider: CatalogProvider, projectID: UUID?, in window: UUID, section: AppSection?) -> UUID? {
        guard provider.kind == .localFolder, let path = catalog.localPath(for: provider) else { return nil }
        let canonical = WorkspacePath.canonical(path)
        guard let target = layout.window(window) else { return nil }
        if let existing = target.tabs.first(where: { $0.path == canonical && $0.project == projectID }) {
            layout.select(existing.id)
            return existing.id
        }
        // A restored path-only tab is the legacy identity of this provider.
        if let existing = target.tabs.first(where: { $0.path == canonical && $0.project == nil }) {
            layout.select(existing.id)
            if let projectID { layout.setProject(projectID, tab: existing.id) }
            return existing.id
        }
        if let current = target.selectedTab {
            layout.retarget(current.id, path: canonical, project: projectID, section: section)
            sessions?.projectDidSwitch(tab: current.id)
            return current.id
        }
        return layout.newTab(canonical, project: projectID, section: section, in: window)
    }

    /// Opens the globally remembered project in a brand-new window, when the
    /// catalog still has it. Returns false if the memory cannot be resolved.
    @discardableResult
    func openRemembered(in window: UUID) -> Bool {
        guard let memory = catalog.memory, let project = catalog.project(memory) else { return false }
        return open(project, in: window, section: .tasks) != nil
    }
}
