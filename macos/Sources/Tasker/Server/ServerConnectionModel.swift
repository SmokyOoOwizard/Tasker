import Foundation
import Observation
import TaskerAPI

/// One Tasker server as a source of projects. Owns its address, display name,
/// the signed-in account, tokens (through `ServerCredentialStore`) and the
/// server catalog. `ServersModel` owns the ordered list of these entries and
/// persists their records; local folders stay the job of the daemon.
@MainActor
@Observable
final class ServerConnectionModel {
    /// Why a server needs attention when it is not signed in or its catalog
    /// could not be loaded. `nil` means the ordinary "needs sign-in" state.
    enum Failure: Equatable, Sendable {
        case expired
        case unavailable
    }

    let id: UUID
    private(set) var name: String
    private(set) var baseURL: URL
    private(set) var account: ServerAccount?
    private(set) var isBusy = false
    private(set) var catalog: CatalogResponse?
    private(set) var errorMessage: String?
    private(set) var client: TaskerAPIClient?
    private(set) var session: ServerSession?
    private(set) var failure: Failure?

    /// The owning registry listens here to persist the record and to refresh
    /// the merged catalog.
    @ObservationIgnored var onChange: (() -> Void)?

    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private let credentials: any ServerCredentialStore
    @ObservationIgnored private let transport: any ServerConnectionTransport
    @ObservationIgnored private var currentSessionID: UUID?
    @ObservationIgnored private var rawCatalog: CatalogResponse?

    init(
        record: ServerRecord,
        defaults: UserDefaults = .standard,
        credentials: any ServerCredentialStore = KeychainServerCredentialStore(),
        transport: any ServerConnectionTransport = LiveServerConnectionTransport()
    ) {
        id = record.id
        name = record.name
        baseURL = record.url
        account = record.account
        self.defaults = defaults
        self.credentials = credentials
        self.transport = transport
        restoreSession()
    }

    var isSignedIn: Bool { account != nil && session != nil }

    var phase: ServerConnectionPhase {
        if isSignedIn { return .signedIn }
        if isBusy { return .connecting }
        return .signedOut
    }

    /// How this server is doing for the tab, its gate and the servers list.
    var status: ServerStatus {
        if isSignedIn {
            return errorMessage == nil ? .signedIn : .unavailable
        }
        if isBusy { return .connecting }
        switch failure {
        case .expired: return .expired
        case .unavailable: return .unavailable
        case nil: return .needsSignIn
        }
    }

    var localizer: Localizer {
        Localizer(choice: AppLanguage(storedValue: defaults.string(forKey: AppLanguage.storageKey) ?? ""))
    }

    /// The Keychain item account for this server: the stable server id, so a
    /// renamed or moved server never picks up another server's tokens.
    var credentialKey: String { Self.credentialKey(for: id) }

    nonisolated static func credentialKey(for id: UUID) -> String { id.uuidString.lowercased() }

    // MARK: - Account operations

    /// Signs in with the server's login (username or email) and password and
    /// loads the catalog. Tokens are written to the Keychain by the session's
    /// change callback, including later refreshes.
    @discardableResult
    func signIn(login: String, password: String) async -> Bool {
        guard !isBusy else { return false }
        let login = login.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !login.isEmpty, !password.isEmpty else {
            errorMessage = localizer.string(.appSettingsServerLoginRequired)
            failure = nil
            onChange?()
            return false
        }
        errorMessage = nil
        failure = nil
        setBusy(true)
        defer { setBusy(false) }
        let sessionID = UUID()
        currentSessionID = sessionID
        let key = credentialKey
        let credentials = self.credentials
        do {
            let session = try await transport.signIn(baseURL: baseURL, login: login, password: password) { tokens in
                Self.store(tokens, in: credentials, for: key)
                Task { @MainActor [weak self] in
                    self?.tokensChanged(sessionID: sessionID, tokens: tokens)
                }
            }
            self.session = session
            client = TaskerAPIClient(endpoint: .server(baseURL, session: session))
            let account = try await transport.me(baseURL: baseURL, session: session)
            self.account = account
            errorMessage = nil
            failure = nil
            onChange?()
            _ = await loadCatalog()
            return isSignedIn
        } catch {
            failSignIn(error)
            return false
        }
    }

    /// Creates the first administrator on a server whose registration is open
    /// (`POST /api/auth/register`) and signs in with the returned session.
    @discardableResult
    func register(username: String, email: String, password: String) async -> Bool {
        guard !isBusy else { return false }
        errorMessage = nil
        failure = nil
        setBusy(true)
        defer { setBusy(false) }
        let sessionID = UUID()
        currentSessionID = sessionID
        let key = credentialKey
        let credentials = self.credentials
        do {
            let session = try await transport.register(
                baseURL: baseURL, username: username, email: email, password: password
            ) { tokens in
                Self.store(tokens, in: credentials, for: key)
                Task { @MainActor [weak self] in
                    self?.tokensChanged(sessionID: sessionID, tokens: tokens)
                }
            }
            self.session = session
            client = TaskerAPIClient(endpoint: .server(baseURL, session: session))
            let account = try await transport.me(baseURL: baseURL, session: session)
            self.account = account
            errorMessage = nil
            failure = nil
            onChange?()
            _ = await loadCatalog()
            return isSignedIn
        } catch {
            failSignIn(error)
            return false
        }
    }

    private func failSignIn(_ error: any Error) {
        currentSessionID = nil
        session = nil
        client = nil
        account = nil
        catalog = nil
        rawCatalog = nil
        credentials.remove(for: credentialKey)
        errorMessage = localizer.message(for: error)
        failure = Self.isCredentialFailure(error) ? nil : .unavailable
        onChange?()
    }

    /// Signs the account out, best-effort revoking the server session, and
    /// clears the Keychain record. The server itself stays registered.
    func signOut() async {
        let current = session
        if let current { await transport.logout(baseURL: baseURL, session: current) }
        currentSessionID = nil
        if let current { await current.update(nil) }
        session = nil
        client = nil
        account = nil
        catalog = nil
        rawCatalog = nil
        errorMessage = nil
        failure = nil
        credentials.remove(for: credentialKey)
        onChange?()
    }

    // MARK: - Catalog

    /// The server catalog gets a provider id unique to this server, its host
    /// and path parts that make same-named projects distinguishable and its
    /// address as the provider path. Without the unique id two servers could
    /// not be merged into one catalog.
    nonisolated static func normalized(_ response: CatalogResponse, baseURL: URL, serverID: UUID, name: String) -> CatalogResponse {
        let providerID = Self.providerID(for: serverID)
        let serverProviders = Set(response.providers.filter { $0.kind == .server }.map(\.id))
        var providers = response.providers
        let segments = ServerAddress.pathSegments(baseURL)
        for index in providers.indices where providers[index].kind == .server {
            providers[index].id = providerID
            if !name.isEmpty { providers[index].name = name }
            providers[index].path = baseURL.absoluteString
            providers[index].pathSegments = segments
        }
        var projects = response.projects
        for index in projects.indices where serverProviders.contains(projects[index].providerId) {
            projects[index].providerId = providerID
        }
        return CatalogResponse(providers: providers, projects: projects)
    }

    nonisolated static func providerID(for serverID: UUID) -> String {
        "server-" + serverID.uuidString.lowercased()
    }

    /// Reloads the server catalog, for example after creating a project.
    @discardableResult
    func refreshCatalog() async -> Bool {
        guard !isBusy, session != nil else { return false }
        setBusy(true)
        defer { setBusy(false) }
        return await loadCatalog()
    }

    /// Runs once at launch (and from Retry): restores the saved session and
    /// reloads the server catalog.
    func resume() async {
        guard !isBusy else { return }
        if session == nil { restoreSession() }
        guard session != nil, account != nil else { return }
        setBusy(true)
        defer { setBusy(false) }
        _ = await loadCatalog()
    }

    /// Retries a failed connection without asking for the address again.
    /// Without a session this drops the old error so the gate shows the
    /// sign-in hint instead of a stale failure.
    func retry() async {
        if session != nil {
            await resume()
        } else {
            errorMessage = nil
            failure = nil
            onChange?()
        }
    }

    @discardableResult
    private func loadCatalog() async -> Bool {
        guard let session else { return false }
        do {
            let response = try await transport.catalog(baseURL: baseURL, session: session)
            rawCatalog = response
            catalog = Self.normalized(response, baseURL: baseURL, serverID: id, name: name)
            errorMessage = nil
            failure = nil
            onChange?()
            return true
        } catch {
            if Self.isUnauthenticated(error) {
                expireSession()
            } else {
                errorMessage = localizer.message(for: error)
                failure = .unavailable
                onChange?()
            }
            return false
        }
    }

    /// A display-name change is local: the address and its session stay.
    func rename(_ newName: String) {
        guard newName != name else { return }
        name = newName
        if let rawCatalog {
            catalog = Self.normalized(rawCatalog, baseURL: baseURL, serverID: id, name: name)
        }
    }

    /// Applies a profile saved through `PATCH /api/users/{id}`: the stored
    /// account keeps the same id (the Keychain key) and gets the new name,
    /// email and admin flag so the rest of the app shows them at once.
    func updateAccount(username: String, email: String?, isAdmin: Bool) {
        guard let current = account else { return }
        let updated = ServerAccount(id: current.id, username: username, email: email, isAdmin: isAdmin)
        guard updated != current else { return }
        account = updated
        onChange?()
    }

    /// Points the record at another address. A previous session belongs to the
    /// old server, so it is revoked best-effort and dropped together with the
    /// catalog. The wizard confirms the new address before this is called.
    func changeURL(to url: URL) async {
        guard url != baseURL else { return }
        if let current = session { await transport.logout(baseURL: baseURL, session: current) }
        currentSessionID = nil
        if let current = session { await current.update(nil) }
        session = nil
        client = nil
        account = nil
        catalog = nil
        rawCatalog = nil
        errorMessage = nil
        failure = nil
        credentials.remove(for: credentialKey)
        baseURL = url
    }

    // MARK: - Session plumbing

    private func restoreSession() {
        guard account != nil,
              let data = credentials.data(for: credentialKey),
              let credential = try? JSONDecoder().decode(ServerCredential.self, from: data) else { return }
        install(credential)
    }

    private func install(_ credential: ServerCredential) {
        let sessionID = UUID()
        currentSessionID = sessionID
        let credentials = self.credentials
        let key = credentialKey
        let session = ServerSession(
            tokens: credential.tokens,
            refresher: RESTClient.refresher(baseURL: baseURL),
            onChange: { [weak self] tokens in
                Self.store(tokens, in: credentials, for: key)
                Task { @MainActor [weak self] in
                    self?.tokensChanged(sessionID: sessionID, tokens: tokens)
                }
            })
        self.session = session
        client = TaskerAPIClient(endpoint: .server(baseURL, session: session))
    }

    nonisolated private static func store(_ tokens: ServerSession.Tokens?, in store: any ServerCredentialStore, for key: String) {
        if let tokens {
            if let data = try? JSONEncoder().encode(ServerCredential(tokens)) {
                _ = store.save(data, for: key)
            }
        } else {
            store.remove(for: key)
        }
    }

    private func tokensChanged(sessionID: UUID, tokens: ServerSession.Tokens?) {
        guard sessionID == currentSessionID else { return }
        guard tokens == nil else { return }
        expireSession()
    }

    /// The refresh token was rejected (or an authenticated request got 401):
    /// forget the account, keep the address and report the expired session.
    private func expireSession() {
        currentSessionID = nil
        session = nil
        client = nil
        account = nil
        catalog = nil
        rawCatalog = nil
        credentials.remove(for: credentialKey)
        errorMessage = localizer.string(.errorAuthSessionExpired)
        failure = .expired
        onChange?()
    }

    private func setBusy(_ value: Bool) {
        isBusy = value
    }

    private static func isUnauthenticated(_ error: any Error) -> Bool {
        guard let error = error as? TaskerAPIError else { return false }
        if case .unauthenticated = error { return true }
        return false
    }

    /// Wrong credentials or a refused registration are things the wizard shows
    /// in place; they leave the server in the ordinary signed-out state rather
    /// than marking it unreachable.
    private static func isCredentialFailure(_ error: any Error) -> Bool {
        guard let error = error as? TaskerAPIError else { return false }
        switch error {
        case .unauthenticated, .forbidden, .badRequest, .conflict: return true
        default: return false
        }
    }
}
