import Foundation
import Observation
import TaskerAPI

/// The ordered list of Tasker servers the app knows about. Every server is a
/// separate source with its own address, account and Keychain session; the
/// registry persists the list (without secrets), merges their catalogs and
/// checks addresses / registration before the wizard stores a server.
@MainActor
@Observable
final class ServersModel {
    static let storageKey = "servers.list"
    /// Keys of the single-server connection from the first slice (PR #221).
    static let legacyURLKey = "server.url"
    static let legacyAccountKey = "server.account"

    private(set) var connections: [ServerConnectionModel] = []
    /// Bumped on every change so the window can resync tab live subscriptions.
    private(set) var revision = 0

    /// `ProjectCatalogModel` rebuilds when this fires.
    @ObservationIgnored var onCatalogChange: (() -> Void)?

    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private let credentials: any ServerCredentialStore
    @ObservationIgnored private let transport: any ServerConnectionTransport

    init(
        defaults: UserDefaults = .standard,
        credentials: any ServerCredentialStore = KeychainServerCredentialStore(),
        transport: any ServerConnectionTransport = LiveServerConnectionTransport()
    ) {
        self.defaults = defaults
        self.credentials = credentials
        self.transport = transport
        if let data = defaults.data(forKey: Self.storageKey),
           let records = try? JSONDecoder().decode([ServerRecord].self, from: data) {
            connections = records.map(makeConnection)
        } else {
            migrateLegacy()
        }
    }

    // MARK: - Lookup

    func server(id: UUID) -> ServerConnectionModel? {
        connections.first { $0.id == id }
    }

    func server(forPath path: String) -> ServerConnectionModel? {
        guard ServerProviderPath.isServer(path), let url = ServerProviderPath.baseURL(of: path) else { return nil }
        return connections.first { $0.baseURL == url }
    }

    func server(forURL url: URL) -> ServerConnectionModel? {
        connections.first { $0.baseURL == url }
    }

    /// The client of the server whose provider path is its address.
    func client(forProviderPath path: String?) -> TaskerAPIClient? {
        guard let path, let url = URL(string: path) else { return nil }
        return connections.first { $0.baseURL == url }?.client
    }

    var catalogs: [CatalogResponse] { connections.compactMap(\.catalog) }

    var signedInCount: Int { connections.filter(\.isSignedIn).count }

    var localizer: Localizer {
        Localizer(choice: AppLanguage(storedValue: defaults.string(forKey: AppLanguage.storageKey) ?? ""))
    }

    // MARK: - Operations

    /// Validates a typed address (`/api/health` must say `Server`). The server
    /// is only stored by `add(name:url:)` once the check passed.
    func checkAddress(_ text: String) async -> ServerAddressCheck {
        guard let url = ServerAddress.normalize(text) else {
            return .invalid(localizer.string(.appSettingsServerInvalidURL))
        }
        do {
            let mode = try await transport.health(baseURL: url)
            guard mode.lowercased() == "server" else {
                return .invalid(localizer.string(.appSettingsServerNotServer))
            }
            return .ok(url)
        } catch {
            return .failed(localizer.message(for: error))
        }
    }

    /// Whether the server still lets the first administrator register. `nil`
    /// when the server could not be asked; the wizard then falls back to the
    /// ordinary sign-in step.
    func registrationOpen(for url: URL) async -> Bool? {
        try? await transport.registrationOpen(baseURL: url)
    }

    /// Stores a confirmed address, or returns the existing entry for it. The
    /// name is optional and falls back to the host.
    @discardableResult
    func add(name: String, url: URL) -> ServerConnectionModel {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        if let existing = server(forURL: url) {
            if !trimmed.isEmpty {
                existing.rename(trimmed)
                recordDidChange()
            }
            return existing
        }
        let display = trimmed.isEmpty ? ServerAddress.displayName(url) : trimmed
        let record = ServerRecord(id: UUID(), name: display, url: url, account: nil)
        let connection = makeConnection(record)
        connections.append(connection)
        recordDidChange()
        return connection
    }

    /// Applies an edited name and address. A changed address drops the old
    /// session and catalog; the new address was already confirmed by the
    /// wizard's health check.
    @discardableResult
    func update(id: UUID, name: String, url: URL) async -> Bool {
        guard let connection = server(id: id) else { return false }
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        if connection.baseURL != url { await connection.changeURL(to: url) }
        connection.rename(trimmed.isEmpty ? ServerAddress.displayName(url) : trimmed)
        recordDidChange()
        return true
    }

    func resume() async {
        for connection in connections { await connection.resume() }
    }

    @discardableResult
    func signIn(id: UUID, login: String, password: String) async -> Bool {
        guard let connection = server(id: id) else { return false }
        return await connection.signIn(login: login, password: password)
    }

    @discardableResult
    func register(id: UUID, username: String, email: String, password: String) async -> Bool {
        guard let connection = server(id: id) else { return false }
        return await connection.register(username: username, email: email, password: password)
    }

    func signOut(id: UUID) async {
        await server(id: id)?.signOut()
    }

    /// Removes the address and its session from the app. Nothing is deleted on
    /// the server itself; the session is revoked best-effort like sign-out.
    func remove(id: UUID) async {
        guard let connection = server(id: id) else { return }
        await connection.signOut()
        connections.removeAll { $0.id == id }
        credentials.remove(for: ServerConnectionModel.credentialKey(for: id))
        recordDidChange()
    }

    func retry(id: UUID) async {
        await server(id: id)?.retry()
    }

    @discardableResult
    func refreshCatalog(id: UUID) async -> Bool {
        guard let connection = server(id: id) else { return false }
        return await connection.refreshCatalog()
    }

    /// How a server-path tab should appear. A tab whose server was removed
    /// looks unavailable rather than disappearing: closing a tab never deletes
    /// a server and deleting a server never silently closes tabs.
    func tabState(for path: String) -> ServerTabState {
        guard ServerProviderPath.isServer(path) else { return .absent }
        guard let connection = server(forPath: path) else { return .unavailable("") }
        switch connection.status {
        case .signedIn: return .connected
        case .connecting: return .connecting
        case .needsSignIn: return .needsSignIn
        case .expired: return .expired
        case .unavailable: return .unavailable(connection.errorMessage ?? "")
        }
    }

    // MARK: - Persistence

    private func makeConnection(_ record: ServerRecord) -> ServerConnectionModel {
        let connection = ServerConnectionModel(
            record: record, defaults: defaults, credentials: credentials, transport: transport)
        connection.onChange = { [weak self] in self?.recordDidChange() }
        return connection
    }

    private func recordDidChange() {
        persist()
        revision += 1
        onCatalogChange?()
    }

    private func persist() {
        let records = connections.map {
            ServerRecord(id: $0.id, name: $0.name, url: $0.baseURL, account: $0.account)
        }
        if let data = try? JSONEncoder().encode(records) {
            defaults.set(data, forKey: Self.storageKey)
        }
    }

    /// The first slice stored exactly one `server.url` / `server.account` and
    /// the Keychain item under the address. Move that record (and its tokens)
    /// to the list keyed by a new stable server id.
    private func migrateLegacy() {
        guard let urlText = defaults.string(forKey: Self.legacyURLKey),
              let url = ServerAddress.normalize(urlText) else { return }
        let account = defaults.data(forKey: Self.legacyAccountKey)
            .flatMap { try? JSONDecoder().decode(ServerAccount.self, from: $0) }
        let id = UUID()
        let key = ServerConnectionModel.credentialKey(for: id)
        if let data = credentials.data(for: url.absoluteString) {
            _ = credentials.save(data, for: key)
            credentials.remove(for: url.absoluteString)
        }
        let record = ServerRecord(id: id, name: ServerAddress.displayName(url), url: url, account: account)
        connections.append(makeConnection(record))
        defaults.removeObject(forKey: Self.legacyURLKey)
        defaults.removeObject(forKey: Self.legacyAccountKey)
        persist()
    }
}
