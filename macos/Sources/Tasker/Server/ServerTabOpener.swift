import Foundation

/// Opens a server as a source tab in a window. A server opened from the
/// Servers sheet gets its own tab (or selects the one already open there);
/// it never changes the source of another tab and never touches local folders.
@MainActor
struct ServerTabOpener {
    let layout: WorkspaceLayout

    @discardableResult
    func open(_ server: ServerConnectionModel, in window: UUID) -> UUID? {
        open(path: ServerProviderPath.make(baseURL: server.baseURL), in: window)
    }

    @discardableResult
    func open(path: String, in window: UUID) -> UUID? {
        let canonical = WorkspacePath.canonical(path)
        guard layout.window(window) != nil else { return nil }
        if let existing = layout.window(window)?.tabs.first(where: { $0.path == canonical }) {
            layout.select(existing.id)
            return existing.id
        }
        return layout.newTab(canonical, in: window)
    }
}
