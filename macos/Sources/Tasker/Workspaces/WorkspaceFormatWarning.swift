import Foundation

enum WorkspaceFormatWarning: Equatable, Sendable {
    case old(count: Int)
    case newer(count: Int)

    init?(oldFormatCount: Int, newerFormatCount: Int) {
        if newerFormatCount > 0 {
            self = .newer(count: newerFormatCount)
        } else if oldFormatCount > 0 {
            self = .old(count: oldFormatCount)
        } else {
            return nil
        }
    }

    var count: Int {
        switch self {
        case let .old(count), let .newer(count): count
        }
    }
}
