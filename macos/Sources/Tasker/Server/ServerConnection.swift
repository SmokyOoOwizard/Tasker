import Foundation
import TaskerAPI

/// The signed-in account of a Tasker server. Stored (without secrets) in
/// UserDefaults so a restored session can name its author before the first
/// request finishes.
struct ServerAccount: Codable, Equatable, Sendable {
    var id: String
    var username: String
    var email: String?
    var isAdmin: Bool

    /// The server names authors `user:<lowercase uuid>`. Keep the same spelling
    /// so our own SSE updates are recognised and stay quiet.
    var authorKey: String { "user:\(id.lowercased())" }
}

/// A server's access and refresh tokens. The whole record lives in the
/// Keychain, never in UserDefaults.
struct ServerCredential: Codable, Equatable, Sendable {
    var accessToken: String
    var accessTokenExpiresAt: Date?
    var refreshToken: String
    var refreshTokenExpiresAt: Date?

    init(_ tokens: ServerSession.Tokens) {
        accessToken = tokens.accessToken
        accessTokenExpiresAt = tokens.accessTokenExpiresAt
        refreshToken = tokens.refreshToken
        refreshTokenExpiresAt = tokens.refreshTokenExpiresAt
    }

    var tokens: ServerSession.Tokens {
        ServerSession.Tokens(
            accessToken: accessToken, accessTokenExpiresAt: accessTokenExpiresAt,
            refreshToken: refreshToken, refreshTokenExpiresAt: refreshTokenExpiresAt)
    }
}

/// One known Tasker server: its local identity, display name, address and the
/// last signed-in account (no tokens). The list of these records is what lives
/// in UserDefaults; tokens live in the Keychain under the server id.
struct ServerRecord: Codable, Equatable, Identifiable, Sendable {
    var id: UUID
    var name: String
    var url: URL
    var account: ServerAccount?
}

enum ServerConnectionPhase: Equatable, Sendable {
    case signedOut
    case connecting
    case signedIn
}

/// What the servers list, the server tab and its gate show for one server.
enum ServerStatus: Equatable, Sendable {
    case needsSignIn
    case connecting
    case signedIn
    case expired
    case unavailable
}

/// Server-tab appearance, independent of the local daemon tab states.
enum ServerTabState: Equatable, Sendable {
    case connected
    case connecting
    case needsSignIn
    case expired
    case unavailable(String)
    case absent
}

/// The outcome of checking a typed address before it is stored.
enum ServerAddressCheck: Equatable, Sendable {
    case ok(URL)
    case invalid(String)
    case failed(String)
}

/// Normalises what the user types into a server address and describes the
/// address in labels. The server API always lives at the root of this URL.
enum ServerAddress {
    static func normalize(_ text: String) -> URL? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, var components = URLComponents(string: trimmed),
              let scheme = components.scheme?.lowercased(), scheme == "http" || scheme == "https",
              let host = components.host, !host.isEmpty,
              components.user == nil, components.password == nil else { return nil }
        components.scheme = scheme
        components.host = host.lowercased()
        components.fragment = nil
        components.query = nil
        var path = components.percentEncodedPath
        while path.count > 1, path.hasSuffix("/") { path.removeLast() }
        if path == "/" { path = "" }
        components.percentEncodedPath = path
        return components.url
    }

    /// Short parts used to tell same-named projects of different providers
    /// apart: the host (with its port) and any base path of the server URL.
    static func pathSegments(_ baseURL: URL) -> [String] {
        var parts: [String] = []
        if let host = baseURL.host {
            parts.append(baseURL.port.map { "\(host):\($0)" } ?? host)
        }
        for part in baseURL.path.split(separator: "/", omittingEmptySubsequences: true) {
            parts.append(String(part))
        }
        return parts
    }

    static func displayName(_ baseURL: URL) -> String {
        guard let host = baseURL.host else { return baseURL.absoluteString }
        return baseURL.port.map { "\(host):\($0)" } ?? host
    }
}

/// A tab's provider path for a server. It intentionally does not look like a
/// filesystem path: `WorkspacePath.canonical` leaves it alone.
enum ServerProviderPath {
    static let prefix = "tasker-server://"

    static func make(baseURL: URL) -> String { prefix + baseURL.absoluteString }

    static func baseURL(of path: String) -> URL? {
        guard path.hasPrefix(prefix) else { return nil }
        return URL(string: String(path.dropFirst(prefix.count)))
    }

    static func isServer(_ path: String) -> Bool { path.hasPrefix(prefix) }

    static func matches(_ path: String, baseURL: URL) -> Bool { path == make(baseURL: baseURL) }

    static func displayName(_ path: String) -> String? {
        baseURL(of: path).map(ServerAddress.displayName)
    }
}
