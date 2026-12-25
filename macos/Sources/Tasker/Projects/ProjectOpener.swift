import Foundation
import TaskerAPI

/// Opens a catalog project in a window by switching to the hidden provider
/// tab (one local folder per tab). The tab keeps its own `WorkspaceTabSession`
/// so drafts, editors and navigation state survive provider switches.
@MainActor
struct ProjectOpener {
    let layout: WorkspaceLayout
    let catalog: ProjectCatalogModel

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

    @discardableResult
    func open(provider: CatalogProvider, projectID: UUID?, in window: UUID, section: AppSection?) -> UUID? {
        guard provider.kind == .localFolder, let path = catalog.localPath(for: provider) else { return nil }
        let canonical = WorkspacePath.canonical(path)
        layout.open(canonical, in: window)
        guard let tab = layout.window(window)?.tabs.first(where: { $0.path == canonical }) else { return nil }
        if let section {
            layout.setSection(section, tab: tab.id)
        }
        if let projectID {
            layout.setProject(projectID, tab: tab.id)
        }
        return tab.id
    }

    /// Opens the globally remembered project in a brand-new window, when the
    /// catalog still has it. Returns false if the memory cannot be resolved.
    @discardableResult
    func openRemembered(in window: UUID) -> Bool {
        guard let memory = catalog.memory, let project = catalog.project(memory) else { return false }
        return open(project, in: window, section: .tasks) != nil
    }
}
