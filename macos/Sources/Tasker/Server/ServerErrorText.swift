import Foundation
import TaskerAPI

/// Shared wording for server requests: 401, 403 and 429 always get an explicit
/// message (the draft in the form stays untouched), conflicts use the caller's
/// wording for "someone else changed it" and otherwise fall back to the
/// server's localised refusal (for example "email is taken").
enum ServerErrorText {
    static func describe(
        _ error: any Error,
        l: Localizer,
        forbidden: L10nKey? = nil,
        conflict: L10nKey? = nil,
        allConflicts: Bool = false
    ) -> String {
        guard let api = error as? TaskerAPIError else { return l.message(for: error) }
        switch api {
        case .unauthenticated:
            return l.string(.serverErrorUnauthorized)
        case .forbidden:
            return l.string(forbidden ?? .serverErrorForbidden)
        case .conflict(let value):
            if let conflict, allConflicts || value.kind == .modified || value.kind == .locked {
                return l.string(conflict)
            }
            return l.message(for: error)
        case .server(let status, _) where status == 429:
            return l.string(.serverErrorTooMany)
        default:
            return l.message(for: error)
        }
    }

    static func isConflict(_ error: any Error) -> Bool {
        if case TaskerAPIError.conflict = error { return true }
        return false
    }
}
