import Foundation
import Observation
import TaskerAPI

/// The optional native connection to a Tasker server. Local folders stay the
/// job of the daemon; this model only owns the server URL, its signed-in
/// account, tokens (through `ServerCredentialStore`) and the server catalog.
@MainActor
@Observable
final class ServerConnectionModel {
    static let urlKey = "server.url"
    static let accountKey = "server.account"

    private(set) var baseURL: URL?
    private(set) var account: ServerAccount?
    private(set) var phase: ServerConnectionPhase = .notConfigured
    private(set) var isBusy = false
    private(set) var catalog: CatalogResponse?
    private(set) var errorMessage: String?
    private(set) var client: TaskerAPIClient?
    private(set) var session: ServerSession?

    /// ProjectCatalogModel asks for a rebuild after this fires.
    @ObservationIgnored var onCatalogChange: (() -> Void)?

    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private let credentials: any ServerCredentialStore
    @ObservationIgnored private let transport: any ServerConnectionTransport
    @ObservationIgnored private var currentSessionID: UUID?

    init(
        defaults: UserDefaults = .standard,
        credentials: any ServerCredentialStore = KeychainServerCredentialStore(),
        transport: any ServerConnectionTransport = LiveServerConnectionTransport()
    ) {
        self.defaults = defaults
        self.credentials = credentials
        self.transport = transport
        if let stored = defaults.string(forKey: Self.urlKey), let url = ServerAddress.normalize(stored) {
            baseURL = url
        }
        if let data = defaults.data(forKey: Self.accountKey),
           let saved = try? JSONDecoder().decode(ServerAccount.self, from: data) {
            account = saved
        }
        restoreSession()
        settle()
    }

    var isSignedIn: Bool { baseURL != nil && account != nil && session != nil }

    var localizer: Localizer {
        Localizer(choice: AppLanguage(storedValue: defaults.string(forKey: AppLanguage.storageKey) ?? ""))
    }

    // MARK: - Operations

    /// Validates the server URL (`/api/health` must say `Server`) and stores it.
    /// It does not sign in: the address stays configured and signed out until
    /// the user enters their account.
    @discardableResult
    func connect(urlText: String) async -> Bool {
        guard !isBusy else { return false }
        guard let url = ServerAddress.normalize(urlText) else {
            errorMessage = localizer.string(.appSettingsServerInvalidURL)
            return false
        }
        errorMessage = nil
        setBusy(true)
        defer { setBusy(false) }
        do {
            let mode = try await transport.health(baseURL: url)
            guard mode.lowercased() == "server" else {
                errorMessage = localizer.string(.appSettingsServerNotServer)
                return false
            }
            adopt(url)
            if session != nil { await loadCatalog() }
            return true
        } catch {
            errorMessage = localizer.message(for: error)
            return false
        }
    }

    /// Signs in with the server's login (username or email) and password and
    /// loads the catalog. Tokens are written to the Keychain by the session's
    /// change callback, including later refreshes.
    @discardableResult
    func signIn(login: String, password: String) async -> Bool {
        guard let baseURL, !isBusy else { return false }
        let login = login.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !login.isEmpty, !password.isEmpty else {
            errorMessage = localizer.string(.appSettingsServerLoginRequired)
            return false
        }
        errorMessage = nil
        setBusy(true)
        defer { setBusy(false) }

        let sessionID = UUID()
        currentSessionID = sessionID
        let credentials = self.credentials
        let key = baseURL.absoluteString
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
            if let data = try? JSONEncoder().encode(account) {
                defaults.set(data, forKey: Self.accountKey)
            }
            settle()
            _ = await loadCatalog()
            return true
        } catch {
            currentSessionID = nil
            session = nil
            client = nil
            account = nil
            catalog = nil
            defaults.removeObject(forKey: Self.accountKey)
            credentials.remove(for: key)
            errorMessage = localizer.message(for: error)
            settle()
            onCatalogChange?()
            return false
        }
    }

    /// Signs the account out, best-effort revoking the server session, and
    /// clears the Keychain record. The server URL stays configured.
    func signOut() async {
        guard let baseURL else { return }
        let current = session
        if let current { await transport.logout(baseURL: baseURL, session: current) }
        currentSessionID = nil
        if let current { await current.update(nil) }
        session = nil
        client = nil
        account = nil
        catalog = nil
        errorMessage = nil
        defaults.removeObject(forKey: Self.accountKey)
        credentials.remove(for: baseURL.absoluteString)
        settle()
        onCatalogChange?()
    }

    /// Removes the server address as well as the account and tokens.
    func forgetServer() async {
        await signOut()
        if let baseURL { credentials.remove(for: baseURL.absoluteString) }
        baseURL = nil
        defaults.removeObject(forKey: Self.urlKey)
        defaults.removeObject(forKey: Self.accountKey)
        account = nil
        catalog = nil
        errorMessage = nil
        settle()
        onCatalogChange?()
    }

    /// Runs once at launch (and from Retry): restores the saved session and
    /// reloads the server catalog.
    func resume() async {
        guard !isBusy, baseURL != nil else { settle(); return }
        setBusy(true)
        defer { setBusy(false) }
        if session == nil { restoreSession() }
        guard session != nil, account != nil else { settle(); return }
        _ = await loadCatalog()
    }

    /// Reloads the server catalog, for example after creating a project.
    @discardableResult
    func refreshCatalog() async -> Bool {
        guard !isBusy, session != nil else { return false }
        setBusy(true)
        defer { setBusy(false) }
        return await loadCatalog()
    }

    /// Retries a failed connection without asking for the URL again. Without
    /// a session this drops the old error so the gate shows the sign-in hint.
    func retry() async {
        if session != nil {
            await resume()
        } else {
            errorMessage = nil
            settle()
            onCatalogChange?()
        }
    }

    /// How a server-path tab appears in the tab strip and its tooltip.
    func tabStatus(for path: String) -> WorkspaceTabStatus {
        guard ServerProviderPath.isServer(path), let baseURL, ServerProviderPath.matches(path, baseURL: baseURL) else {
            return .absent
        }
        if isSignedIn { return .open(key: "") }
        if isBusy || phase == .connecting { return .opening }
        if let errorMessage, !errorMessage.isEmpty { return .failed(errorMessage) }
        return .absent
    }

    // MARK: - Catalog

    /// The server catalog gets a native provider path and the host/path parts
    /// that make same-named projects distinguishable in the switcher.
    static func normalized(_ response: CatalogResponse, baseURL: URL) -> CatalogResponse {
        var providers = response.providers
        let segments = ServerAddress.pathSegments(baseURL)
        for index in providers.indices where providers[index].kind == .server {
            providers[index].path = baseURL.absoluteString
            providers[index].pathSegments = segments
        }
        return CatalogResponse(providers: providers, projects: response.projects)
    }

    @discardableResult
    private func loadCatalog() async -> Bool {
        guard let baseURL, let session else { return false }
        do {
            let response = try await transport.catalog(baseURL: baseURL, session: session)
            catalog = Self.normalized(response, baseURL: baseURL)
            errorMessage = nil
            settle()
            onCatalogChange?()
            return true
        } catch {
            if Self.isUnauthenticated(error) {
                expireSession()
            } else {
                errorMessage = localizer.message(for: error)
                settle()
            }
            onCatalogChange?()
            return false
        }
    }

    // MARK: - Session plumbing

    private func adopt(_ url: URL) {
        guard baseURL != url else { return }
        if let baseURL { credentials.remove(for: baseURL.absoluteString) }
        currentSessionID = nil
        session = nil
        client = nil
        account = nil
        catalog = nil
        errorMessage = nil
        baseURL = url
        defaults.set(url.absoluteString, forKey: Self.urlKey)
        defaults.removeObject(forKey: Self.accountKey)
        restoreSession()
        settle()
        onCatalogChange?()
    }

    private func restoreSession() {
        guard let baseURL, account != nil,
              let data = credentials.data(for: baseURL.absoluteString),
              let credential = try? JSONDecoder().decode(ServerCredential.self, from: data) else { return }
        install(credential, baseURL: baseURL)
    }

    private func install(_ credential: ServerCredential, baseURL: URL) {
        let sessionID = UUID()
        currentSessionID = sessionID
        let credentials = self.credentials
        let key = baseURL.absoluteString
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
    /// forget the account, keep the URL and report the expired session.
    private func expireSession() {
        guard let baseURL else { return }
        currentSessionID = nil
        session = nil
        client = nil
        account = nil
        catalog = nil
        defaults.removeObject(forKey: Self.accountKey)
        credentials.remove(for: baseURL.absoluteString)
        errorMessage = localizer.string(.errorAuthSessionExpired)
        settle()
        onCatalogChange?()
    }

    private func setBusy(_ value: Bool) {
        isBusy = value
        settle()
    }

    private func settle() {
        phase = baseURL == nil ? .notConfigured : isSignedIn ? .signedIn : isBusy ? .connecting : .signedOut
    }

    private static func isUnauthenticated(_ error: any Error) -> Bool {
        guard let error = error as? TaskerAPIError else { return false }
        if case .unauthenticated = error { return true }
        return false
    }
}
