import Foundation
import Observation

/// Which page the Servers sheet shows. The sheet is presented from the "+"
/// button in the tab strip, the project menu and the server tab's gate; it is
/// deliberately not part of App Settings.
enum ServerSheetRoute: Equatable, Identifiable, Sendable {
    case list
    case add
    case edit(UUID)
    case signIn(UUID)

    var id: String {
        switch self {
        case .list: "list"
        case .add: "add"
        case .edit(let id): "edit-\(id.uuidString)"
        case .signIn(let id): "signIn-\(id.uuidString)"
        }
    }
}

/// App-wide presentation state of the servers sheet. Kept separate from the
/// models so every window, the tab strip and the sidebar project menu open the
/// same sheet; the requesting window is remembered so only it presents it.
@MainActor
@Observable
final class ServerUIModel {
    private(set) var sheet: ServerSheetRoute?
    private(set) var window: UUID?

    func showServers(in window: UUID) {
        self.window = window
        sheet = .list
    }

    func addServer(in window: UUID) {
        self.window = window
        sheet = .add
    }

    func edit(_ id: UUID, in window: UUID) {
        self.window = window
        sheet = .edit(id)
    }

    func signIn(_ id: UUID, in window: UUID) {
        self.window = window
        sheet = .signIn(id)
    }

    func close() {
        sheet = nil
        window = nil
    }

    func backToList() {
        sheet = .list
    }
}
