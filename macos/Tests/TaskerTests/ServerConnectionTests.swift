import Foundation
import Testing
import TaskerAPI
@testable import Tasker

private let serverAccountID = "abcdef01-1111-1111-1111-111111111111"
private let serverSecondAccountID = "bbbbbbbb-2222-2222-2222-222222222222"
private let serverProjectID = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"
private let serverTestBase = URL(string: "https://tasker.example.com")!
private let serverSecondBase = URL(string: "https://staging.example.com")!

private func serverTestDefaults() -> UserDefaults {
    let defaults = UserDefaults(suiteName: "tasker-server-tests-\(UUID().uuidString)")!
    defaults.set(AppLanguage.en.rawValue, forKey: AppLanguage.storageKey)
    return defaults
}

private func serverEnglish() -> Localizer { Localizer(language: .en) }

private final class MemoryServerCredentialStore: ServerCredentialStore, @unchecked Sendable {
    private let lock = NSLock()
    private var storage: [String: Data] = [:]

    func data(for server: String) -> Data? {
        lock.lock()
        defer { lock.unlock() }
        return storage[server]
    }

    @discardableResult
    func save(_ data: Data, for server: String) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        storage[server] = data
        return true
    }

    func remove(for server: String) {
        lock.lock()
        defer { lock.unlock() }
        storage.removeValue(forKey: server)
    }
}

private func makeServerCatalog(
    providerName: String = "Server",
    projectName: String = "Server project",
    projectID: String = serverProjectID
) -> CatalogResponse {
    let provider = CatalogProvider(
        id: "server", name: providerName, kind: .server, path: nil, pathSegments: [], basePath: "",
        state: .ready, error: nil, key: nil)
    let project = CatalogProject(
        id: projectID, name: projectName, createdAt: Date(timeIntervalSince1970: 0),
        version: "1", providerId: "server")
    return CatalogResponse(providers: [provider], projects: [project])
}

/// A network-free Tasker Server: health, registration, login/registration,
/// me, catalog and logout, with injectable failures. Tokens encode the login
/// so two servers keep distinguishable sessions.
private final class FakeServerTransport: ServerConnectionTransport, @unchecked Sendable {
    private let lock = NSLock()
    private var recorded: [String] = []

    var healthMode = "Server"
    var healthError: (any Error)?
    var registrationValue = false
    var registrationError: (any Error)?
    var signInError: (any Error)?
    var registerError: (any Error)?
    var meError: (any Error)?
    var catalogError: (any Error)?
    var catalogResponse = makeServerCatalog()
    private(set) var lastLogin: String?
    private(set) var lastPassword: String?
    private(set) var lastRegister: (username: String, email: String, password: String)?

    var calls: [String] {
        lock.lock()
        defer { lock.unlock() }
        return recorded
    }

    private func record(_ name: String) {
        lock.lock()
        recorded.append(name)
        lock.unlock()
    }

    private func tokens(for login: String) -> ServerSession.Tokens {
        ServerSession.Tokens(
            accessToken: "access-\(login)", accessTokenExpiresAt: nil,
            refreshToken: "refresh-\(login)", refreshTokenExpiresAt: nil)
    }

    private func session(
        for login: String, onChange: @escaping @Sendable (ServerSession.Tokens?) -> Void
    ) -> ServerSession {
        let tokens = tokens(for: login)
        onChange(tokens)
        return ServerSession(tokens: tokens, refresher: { _ in
            throw TaskerAPIError.unauthenticated(Refusal(message: "expired"))
        }, onChange: onChange)
    }

    func health(baseURL: URL) async throws -> String {
        record("health")
        if let healthError { throw healthError }
        return healthMode
    }

    func registrationOpen(baseURL: URL) async throws -> Bool {
        record("registration")
        if let registrationError { throw registrationError }
        return registrationValue
    }

    func signIn(
        baseURL: URL, login: String, password: String,
        onChange: @escaping @Sendable (ServerSession.Tokens?) -> Void
    ) async throws -> ServerSession {
        record("signIn")
        if let signInError { throw signInError }
        lastLogin = login
        lastPassword = password
        return session(for: login, onChange: onChange)
    }

    func register(
        baseURL: URL, username: String, email: String, password: String,
        onChange: @escaping @Sendable (ServerSession.Tokens?) -> Void
    ) async throws -> ServerSession {
        record("register")
        if let registerError { throw registerError }
        lastRegister = (username: username, email: email, password: password)
        return session(for: username, onChange: onChange)
    }

    func me(baseURL: URL, session: ServerSession) async throws -> ServerAccount {
        record("me")
        if let meError { throw meError }
        let token = await session.current?.accessToken ?? "access"
        let login = token.hasPrefix("access-") ? String(token.dropFirst("access-".count)) : token
        let id = login == "alice" ? serverAccountID : serverSecondAccountID
        return ServerAccount(id: id, username: login, email: "\(login)@example.com", isAdmin: false)
    }

    func catalog(baseURL: URL, session: ServerSession) async throws -> CatalogResponse {
        record("catalog")
        if let catalogError { throw catalogError }
        return catalogResponse
    }

    func logout(baseURL: URL, session: ServerSession) async {
        record("logout")
    }
}

@MainActor
private func settle(_ condition: @MainActor () -> Bool) async {
    for _ in 0..<300 {
        if condition() { return }
        try? await Task.sleep(for: .milliseconds(1))
    }
}

@Suite struct ServerAddressTests {
    @Test func normalizesOnlyHTTPAddresses() {
        #expect(ServerAddress.normalize("  HTTPS://Tasker.Example.COM/  ")?.absoluteString == "https://tasker.example.com")
        #expect(ServerAddress.normalize("http://localhost:8080/base/")?.absoluteString == "http://localhost:8080/base")
        #expect(ServerAddress.normalize("https://tasker.example.com/?x=1#fragment")?.absoluteString == "https://tasker.example.com")
        #expect(ServerAddress.normalize("tasker.example.com") == nil)
        #expect(ServerAddress.normalize("ftp://tasker.example.com") == nil)
        #expect(ServerAddress.normalize("https://user:secret@tasker.example.com") == nil)
        #expect(ServerAddress.normalize("   ") == nil)
    }

    @Test func describesServerProviderPathAndAuthor() {
        let path = ServerProviderPath.make(baseURL: serverTestBase)
        #expect(path == "tasker-server://https://tasker.example.com")
        #expect(ServerProviderPath.isServer(path))
        #expect(ServerProviderPath.baseURL(of: path) == serverTestBase)
        #expect(ServerProviderPath.matches(path, baseURL: serverTestBase))
        #expect(WorkspacePath.canonical(path) == path)
        #expect(WorkspacePath.name(path) == "tasker.example.com")
        #expect(ServerAddress.pathSegments(serverTestBase) == ["tasker.example.com"])
        #expect(LiveWorkspaceAddress(server: serverTestBase, accountID: "ABCDEF01", name: "x").ownAuthorKey == "user:abcdef01")
        #expect(ServerAccount(id: "ABCDEF01", username: "alice", email: nil, isAdmin: false).authorKey == "user:abcdef01")
    }

    @Test func namespacesServerCatalogsPerServer() {
        let firstID = UUID()
        let secondID = UUID()
        let first = ServerConnectionModel.normalized(
            makeServerCatalog(projectName: "Alpha"), baseURL: serverTestBase, serverID: firstID, name: "Work")
        let second = ServerConnectionModel.normalized(
            makeServerCatalog(projectName: "Alpha"), baseURL: serverSecondBase, serverID: secondID, name: "Staging")
        let firstProvider = first.providers[0]
        let secondProvider = second.providers[0]
        #expect(firstProvider.id == ServerConnectionModel.providerID(for: firstID))
        #expect(secondProvider.id == ServerConnectionModel.providerID(for: secondID))
        #expect(firstProvider.id != secondProvider.id)
        #expect(firstProvider.name == "Work")
        #expect(secondProvider.name == "Staging")
        #expect(firstProvider.path == serverTestBase.absoluteString)
        #expect(secondProvider.path == serverSecondBase.absoluteString)
        #expect(firstProvider.pathSegments == ["tasker.example.com"])
        #expect(secondProvider.pathSegments == ["staging.example.com"])
        #expect(first.projects[0].providerId == firstProvider.id)
        #expect(second.projects[0].providerId == secondProvider.id)
    }
}

@MainActor
@Suite struct ServersModelTests {
    private func makeModel(
        defaults: UserDefaults = serverTestDefaults(),
        store: MemoryServerCredentialStore = MemoryServerCredentialStore(),
        transport: FakeServerTransport = FakeServerTransport()
    ) -> ServersModel {
        ServersModel(defaults: defaults, credentials: store, transport: transport)
    }

    @discardableResult
    private func addSignedIn(
        _ servers: ServersModel, transport: FakeServerTransport,
        name: String, url: URL, login: String
    ) async -> ServerConnectionModel {
        let server = servers.add(name: name, url: url)
        #expect(await servers.signIn(id: server.id, login: login, password: "secret"))
        return server
    }

    @Test func checkAddressValidatesHealthAndStoresNothing() async {
        let defaults = serverTestDefaults()
        let transport = FakeServerTransport()
        let servers = makeModel(defaults: defaults, transport: transport)

        #expect(servers.connections.isEmpty)
        let invalid = await servers.checkAddress("not a url")
        #expect(invalid == .invalid(serverEnglish().string(.appSettingsServerInvalidURL)))
        #expect(transport.calls.isEmpty)

        transport.healthMode = "Local"
        let notServer = await servers.checkAddress("http://127.0.0.1:5719")
        #expect(notServer == .invalid(serverEnglish().string(.appSettingsServerNotServer)))

        transport.healthMode = "Server"
        let ok = await servers.checkAddress("https://tasker.example.com/")
        #expect(ok == .ok(serverTestBase))
        #expect(servers.connections.isEmpty)
        #expect(defaults.data(forKey: ServersModel.storageKey) == nil)
    }

    @Test func storesSeveralServersWithNamesAccountsAndIndependentSessions() async {
        let transport = FakeServerTransport()
        let servers = makeModel(transport: transport)

        let first = await addSignedIn(servers, transport: transport, name: "Work", url: serverTestBase, login: "alice")
        let second = await addSignedIn(servers, transport: transport, name: "", url: serverSecondBase, login: "bob")

        #expect(first.id != second.id)
        #expect(servers.connections.map(\.name) == ["Work", "staging.example.com"])
        #expect(servers.connections.map(\.baseURL) == [serverTestBase, serverSecondBase])
        #expect(servers.connections.map(\.status) == [.signedIn, .signedIn])
        #expect(servers.connections.map { $0.account?.username } == ["alice", "bob"])
        #expect(servers.connections.map { $0.account?.email } == ["alice@example.com", "bob@example.com"])
        #expect(servers.connections.map { $0.account?.id } == [serverAccountID, serverSecondAccountID])
        #expect(servers.catalogs.count == 2)
        #expect(servers.signedInCount == 2)

        let firstPath = ServerProviderPath.make(baseURL: serverTestBase)
        let secondPath = ServerProviderPath.make(baseURL: serverSecondBase)
        #expect(servers.server(forPath: firstPath)?.id == first.id)
        #expect(servers.server(forPath: secondPath)?.id == second.id)
        #expect(servers.tabState(for: firstPath) == .connected)
        #expect(servers.tabState(for: secondPath) == .connected)
        #expect(servers.tabState(for: "/tmp/local") == .absent)
        #expect(servers.tabState(for: ServerProviderPath.make(baseURL: URL(string: "https://gone.example.com")!)) == .unavailable(""))
    }

    @Test func addingTheSameAddressReusesTheRecord() {
        let servers = makeModel()
        let first = servers.add(name: "Work", url: serverTestBase)
        let second = servers.add(name: "", url: serverTestBase)
        #expect(first === second)
        #expect(servers.connections.count == 1)
        #expect(first.name == "Work")
        let renamed = servers.add(name: "Renamed", url: serverTestBase)
        #expect(renamed === first)
        #expect(first.name == "Renamed")
    }

    @Test func persistsServersWithoutSecretsAndRestoresSessions() async {
        let defaults = serverTestDefaults()
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let servers = makeModel(defaults: defaults, store: store, transport: transport)
        let first = await addSignedIn(servers, transport: transport, name: "Work", url: serverTestBase, login: "alice")
        let second = await addSignedIn(servers, transport: transport, name: "Staging", url: serverSecondBase, login: "bob")

        let firstKey = ServerConnectionModel.credentialKey(for: first.id)
        let secondKey = ServerConnectionModel.credentialKey(for: second.id)
        #expect(firstKey != secondKey)
        #expect(firstKey != serverTestBase.absoluteString)
        let firstCredential = store.data(for: firstKey).flatMap { try? JSONDecoder().decode(ServerCredential.self, from: $0) }
        let secondCredential = store.data(for: secondKey).flatMap { try? JSONDecoder().decode(ServerCredential.self, from: $0) }
        #expect(firstCredential?.accessToken == "access-alice")
        #expect(firstCredential?.refreshToken == "refresh-alice")
        #expect(secondCredential?.accessToken == "access-bob")
        #expect(secondCredential?.refreshToken == "refresh-bob")
        // The persisted list never carries secrets.
        let raw = String(decoding: defaults.data(forKey: ServersModel.storageKey) ?? Data(), as: UTF8.self)
        #expect(!raw.contains("access-alice"))
        #expect(!raw.contains("refresh-alice"))
        #expect(!raw.contains("access-bob"))

        let restoredTransport = FakeServerTransport()
        let restored = ServersModel(defaults: defaults, credentials: store, transport: restoredTransport)
        #expect(restored.connections.map(\.id) == [first.id, second.id])
        #expect(restored.connections.map(\.name) == ["Work", "Staging"])
        #expect(restored.connections.map(\.baseURL) == [serverTestBase, serverSecondBase])
        #expect(restored.connections.map(\.phase) == [.signedIn, .signedIn])
        #expect(restored.connections.map { $0.account?.username } == ["alice", "bob"])
        #expect(restored.connections.allSatisfy { $0.catalog == nil })
        #expect(restored.catalogs.isEmpty)

        await restored.resume()
        #expect(restored.connections.map(\.status) == [.signedIn, .signedIn])
        #expect(restored.catalogs.count == 2)
        #expect(restoredTransport.calls.filter { $0 == "catalog" }.count == 2)
    }

    @Test func migratesTheLegacySingleServerSettingAndItsKeychainItem() throws {
        let defaults = serverTestDefaults()
        let store = MemoryServerCredentialStore()
        defaults.set(serverTestBase.absoluteString, forKey: ServersModel.legacyURLKey)
        let legacyAccount = ServerAccount(id: serverAccountID, username: "alice", email: "alice@example.com", isAdmin: true)
        defaults.set(try JSONEncoder().encode(legacyAccount), forKey: ServersModel.legacyAccountKey)
        let legacyCredential = ServerCredential(ServerSession.Tokens(
            accessToken: "legacy-access", accessTokenExpiresAt: nil,
            refreshToken: "legacy-refresh", refreshTokenExpiresAt: nil))
        #expect(store.save(try JSONEncoder().encode(legacyCredential), for: serverTestBase.absoluteString))

        let transport = FakeServerTransport()
        let servers = ServersModel(defaults: defaults, credentials: store, transport: transport)
        #expect(servers.connections.count == 1)
        let server = try #require(servers.connections.first)
        #expect(server.name == "tasker.example.com")
        #expect(server.baseURL == serverTestBase)
        #expect(server.account == legacyAccount)
        #expect(server.phase == .signedIn)
        #expect(server.status == .signedIn)
        #expect(defaults.string(forKey: ServersModel.legacyURLKey) == nil)
        #expect(defaults.data(forKey: ServersModel.legacyAccountKey) == nil)
        #expect(store.data(for: serverTestBase.absoluteString) == nil)
        let movedKey = ServerConnectionModel.credentialKey(for: server.id)
        let moved = store.data(for: movedKey).flatMap { try? JSONDecoder().decode(ServerCredential.self, from: $0) }
        #expect(moved == legacyCredential)

        // The next launch reads the list, not the legacy keys.
        let restored = ServersModel(defaults: defaults, credentials: store, transport: transport)
        #expect(restored.connections.map(\.id) == [server.id])
        #expect(restored.connections.first?.name == "tasker.example.com")
        #expect(restored.connections.first?.phase == .signedIn)
    }

    @Test func signOutAndRemoveOnlyTouchThatServer() async {
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let servers = makeModel(store: store, transport: transport)
        let first = await addSignedIn(servers, transport: transport, name: "Work", url: serverTestBase, login: "alice")
        let second = await addSignedIn(servers, transport: transport, name: "Staging", url: serverSecondBase, login: "bob")
        let firstKey = ServerConnectionModel.credentialKey(for: first.id)
        let secondKey = ServerConnectionModel.credentialKey(for: second.id)

        await servers.signOut(id: first.id)
        #expect(first.status == .needsSignIn)
        #expect(second.status == .signedIn)
        #expect(first.baseURL == serverTestBase)
        #expect(store.data(for: firstKey) == nil)
        #expect(store.data(for: secondKey) != nil)
        #expect(servers.connections.count == 2)

        #expect(await servers.signIn(id: first.id, login: "alice", password: "secret"))
        #expect(store.data(for: firstKey) != nil)
        let logoutCount = transport.calls.filter { $0 == "logout" }.count
        await servers.remove(id: first.id)
        #expect(servers.connections.map(\.id) == [second.id])
        #expect(store.data(for: firstKey) == nil)
        #expect(store.data(for: secondKey) != nil)
        #expect(transport.calls.filter { $0 == "logout" }.count == logoutCount + 1)
        // Removing a server only revokes its session; it never deletes data on
        // the server (no catalog/project mutation is issued).
        #expect(Set(transport.calls).isSubset(of: Set(["health", "registration", "signIn", "me", "catalog", "logout"])))
    }

    @Test func invalidCredentialsKeepTheServerSignedOut() async {
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let servers = makeModel(store: store, transport: transport)
        let server = servers.add(name: "Work", url: serverTestBase)
        transport.signInError = TaskerAPIError.unauthenticated(
            Refusal(code: "auth.invalidCredentials", message: "bad credentials"))

        #expect(await servers.signIn(id: server.id, login: "alice", password: "wrong") == false)
        #expect(server.status == .needsSignIn)
        #expect(server.errorMessage == serverEnglish().string(.errorAuthInvalidCredentials))
        #expect(server.account == nil)
        #expect(server.catalog == nil)
        #expect(store.data(for: ServerConnectionModel.credentialKey(for: server.id)) == nil)
    }

    @Test func unreachableServerDuringSignInIsMarkedUnavailable() async {
        let transport = FakeServerTransport()
        let servers = makeModel(transport: transport)
        let server = servers.add(name: "Work", url: serverTestBase)
        transport.signInError = TaskerAPIError.network(.cannotConnectToHost, "offline")

        #expect(await servers.signIn(id: server.id, login: "alice", password: "secret") == false)
        #expect(server.status == .unavailable)
        #expect(servers.tabState(for: ServerProviderPath.make(baseURL: serverTestBase)) == .unavailable(server.errorMessage ?? ""))
        #expect(server.account == nil)
    }

    @Test func rejectedRefreshExpiresOnlyThatServer() async throws {
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let servers = makeModel(store: store, transport: transport)
        let first = await addSignedIn(servers, transport: transport, name: "Work", url: serverTestBase, login: "alice")
        let second = await addSignedIn(servers, transport: transport, name: "Staging", url: serverSecondBase, login: "bob")
        let firstKey = ServerConnectionModel.credentialKey(for: first.id)
        let secondKey = ServerConnectionModel.credentialKey(for: second.id)
        let firstPath = ServerProviderPath.make(baseURL: serverTestBase)
        let secondPath = ServerProviderPath.make(baseURL: serverSecondBase)

        let firstSession = try #require(first.session)
        await firstSession.update(nil)
        await settle { first.status == .expired }

        #expect(first.account == nil)
        #expect(first.catalog == nil)
        #expect(first.client == nil)
        #expect(first.errorMessage == serverEnglish().string(.errorAuthSessionExpired))
        #expect(store.data(for: firstKey) == nil)
        #expect(servers.tabState(for: firstPath) == .expired)
        // The other server keeps its account, tokens, catalog and client.
        #expect(second.status == .signedIn)
        #expect(second.account?.username == "bob")
        #expect(second.client != nil)
        #expect(second.catalog != nil)
        #expect(store.data(for: secondKey) != nil)
        #expect(servers.tabState(for: secondPath) == .connected)

        // Retry without a session drops the expired hint and asks for sign-in.
        await servers.retry(id: first.id)
        #expect(first.status == .needsSignIn)
        #expect(first.errorMessage == nil)
        #expect(servers.tabState(for: firstPath) == .needsSignIn)
    }

    @Test func unauthorizedCatalogRequestExpiresTheServerThatGot401() async {
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let servers = makeModel(store: store, transport: transport)
        let first = await addSignedIn(servers, transport: transport, name: "Work", url: serverTestBase, login: "alice")
        let second = await addSignedIn(servers, transport: transport, name: "Staging", url: serverSecondBase, login: "bob")
        let firstKey = ServerConnectionModel.credentialKey(for: first.id)
        let secondKey = ServerConnectionModel.credentialKey(for: second.id)

        transport.catalogError = TaskerAPIError.unauthenticated(Refusal(code: "auth.sessionExpired", message: "expired"))
        #expect(await servers.refreshCatalog(id: first.id) == false)
        #expect(first.status == .expired)
        #expect(first.isSignedIn == false)
        #expect(store.data(for: firstKey) == nil)
        #expect(second.status == .signedIn)
        #expect(store.data(for: secondKey) != nil)
        #expect(servers.tabState(for: ServerProviderPath.make(baseURL: serverTestBase)) == .expired)
        #expect(servers.tabState(for: ServerProviderPath.make(baseURL: serverSecondBase)) == .connected)
    }

    @Test func unreachableCatalogKeepsTheSessionAndRecoversOnRetry() async {
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let servers = makeModel(store: store, transport: transport)
        let server = await addSignedIn(servers, transport: transport, name: "Work", url: serverTestBase, login: "alice")
        let key = ServerConnectionModel.credentialKey(for: server.id)
        let path = ServerProviderPath.make(baseURL: serverTestBase)

        transport.catalogError = TaskerAPIError.network(.cannotConnectToHost, "offline")
        #expect(await servers.refreshCatalog(id: server.id) == false)
        #expect(server.status == .unavailable)
        #expect(server.isSignedIn)
        #expect(store.data(for: key) != nil)
        #expect(servers.tabState(for: path) == .unavailable(server.errorMessage ?? ""))

        transport.catalogError = nil
        await servers.retry(id: server.id)
        #expect(server.status == .signedIn)
        #expect(server.errorMessage == nil)
        #expect(servers.tabState(for: path) == .connected)
    }

    @Test func registrationCreatesSessionAndAccountForThatServer() async {
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let servers = makeModel(store: store, transport: transport)
        let server = servers.add(name: "Fresh", url: serverTestBase)
        transport.registrationValue = true
        let open = await servers.registrationOpen(for: serverTestBase)
        #expect(open == true)

        #expect(await servers.register(id: server.id, username: "root", email: "root@example.com", password: "secret123"))
        #expect(server.status == .signedIn)
        #expect(server.account?.username == "root")
        #expect(server.account?.email == "root@example.com")
        #expect(transport.lastRegister?.username == "root")
        #expect(transport.lastRegister?.email == "root@example.com")
        #expect(store.data(for: ServerConnectionModel.credentialKey(for: server.id)) != nil)
    }
}

@MainActor
@Suite struct ServerWizardTests {
    private func makeWizard(
        _ route: ServerSheetRoute, servers: ServersModel
    ) -> ServerWizardModel {
        ServerWizardModel(servers: servers, localizer: { serverEnglish() }, route: route)
    }

    private func makeServers(
        transport: FakeServerTransport,
        store: MemoryServerCredentialStore = MemoryServerCredentialStore(),
        defaults: UserDefaults = serverTestDefaults()
    ) -> ServersModel {
        ServersModel(defaults: defaults, credentials: store, transport: transport)
    }

    @Test func healthCheckMovesToLoginAndSignInCompletesTheWizard() async {
        let transport = FakeServerTransport()
        let servers = makeServers(transport: transport)
        let wizard = makeWizard(.add, servers: servers)
        wizard.name = "Work"
        wizard.address = "https://tasker.example.com/"

        #expect(wizard.step == .address)
        #expect(await wizard.submitAddress())
        #expect(wizard.step == .login)
        #expect(wizard.serverID != nil)
        #expect(transport.calls.contains("health"))
        #expect(transport.calls.contains("registration"))
        #expect(servers.connections.count == 1)
        #expect(servers.connections.first?.name == "Work")
        #expect(servers.connections.first?.baseURL == serverTestBase)
        #expect(servers.connections.first?.status == .needsSignIn)

        wizard.login = " alice "
        wizard.password = "secret"
        #expect(await wizard.submitLogin())
        #expect(wizard.errorMessage == nil)
        #expect(servers.connections.first?.status == .signedIn)
        #expect(servers.connections.first?.account?.username == "alice")
        #expect(transport.lastLogin == "alice")
        #expect(transport.lastPassword == "secret")
    }

    @Test func invalidAddressAndNonServerDoNotStoreTheServer() async {
        let transport = FakeServerTransport()
        let servers = makeServers(transport: transport)
        let wizard = makeWizard(.add, servers: servers)
        wizard.address = "tasker.example.com"
        #expect(await wizard.submitAddress() == false)
        #expect(wizard.errorMessage == serverEnglish().string(.appSettingsServerInvalidURL))
        #expect(wizard.step == .address)
        #expect(servers.connections.isEmpty)
        #expect(transport.calls.isEmpty)

        transport.healthMode = "Local"
        wizard.address = "http://127.0.0.1:5719"
        #expect(await wizard.submitAddress() == false)
        #expect(wizard.errorMessage == serverEnglish().string(.appSettingsServerNotServer))
        #expect(servers.connections.isEmpty)

        transport.healthMode = "Server"
        transport.healthError = TaskerAPIError.network(.cannotConnectToHost, "offline")
        wizard.address = serverTestBase.absoluteString
        #expect(await wizard.submitAddress() == false)
        #expect(wizard.errorMessage?.isEmpty == false)
        #expect(wizard.step == .address)
        #expect(servers.connections.isEmpty)
    }

    @Test func openRegistrationCreatesTheFirstAdministratorAndSignsIn() async {
        let transport = FakeServerTransport()
        transport.registrationValue = true
        let store = MemoryServerCredentialStore()
        let servers = makeServers(transport: transport, store: store)
        let wizard = makeWizard(.add, servers: servers)
        wizard.name = "Fresh"
        wizard.address = serverTestBase.absoluteString

        #expect(await wizard.submitAddress())
        #expect(wizard.step == .register)
        #expect(wizard.registrationOpen)
        let server = servers.connections.first
        #expect(server?.status == .needsSignIn)

        wizard.username = "root"
        wizard.email = "root@example.com"
        wizard.password = "secret123"
        wizard.passwordRepeat = "different"
        #expect(await wizard.submitRegistration() == false)
        #expect(wizard.errorMessage == serverEnglish().string(.serversPasswordMismatch))
        #expect(transport.calls.filter { $0 == "register" }.isEmpty)

        wizard.passwordRepeat = "secret123"
        #expect(await wizard.submitRegistration())
        #expect(wizard.errorMessage == nil)
        #expect(transport.lastRegister?.username == "root")
        #expect(transport.lastRegister?.email == "root@example.com")
        #expect(transport.lastRegister?.password == "secret123")
        #expect(server?.status == .signedIn)
        #expect(server?.account?.username == "root")
        #expect(store.data(for: ServerConnectionModel.credentialKey(for: server?.id ?? UUID())) != nil)
    }

    @Test func refusedRegistrationIsShownAndLeavesTheServerSignedOut() async {
        let transport = FakeServerTransport()
        transport.registrationValue = true
        transport.registerError = TaskerAPIError.forbidden(
            Refusal(code: "user.registrationClosed", message: "closed"))
        let store = MemoryServerCredentialStore()
        let servers = makeServers(transport: transport, store: store)
        let wizard = makeWizard(.add, servers: servers)
        wizard.address = serverTestBase.absoluteString
        #expect(await wizard.submitAddress())
        #expect(wizard.step == .register)
        wizard.username = "root"
        wizard.email = "root@example.com"
        wizard.password = "secret123"
        wizard.passwordRepeat = "secret123"

        #expect(await wizard.submitRegistration() == false)
        #expect(wizard.errorMessage == serverEnglish().string(.errorUserRegistrationClosed))
        let server = servers.connections.first
        #expect(server?.status == .needsSignIn)
        #expect(server?.account == nil)
        #expect(store.data(for: ServerConnectionModel.credentialKey(for: server?.id ?? UUID())) == nil)
    }

    @Test func signInFromTheServersListSkipsTheAddressStep() async {
        let transport = FakeServerTransport()
        let servers = makeServers(transport: transport)
        let server = servers.add(name: "Work", url: serverTestBase)
        let wizard = makeWizard(.signIn(server.id), servers: servers)
        #expect(wizard.step == .login)
        #expect(wizard.serverName == "Work")
        #expect(wizard.address == serverTestBase.absoluteString)
        wizard.login = "alice"
        wizard.password = "secret"
        #expect(await wizard.submitLogin())
        #expect(server.status == .signedIn)
        #expect(transport.calls.contains("signIn"))
        #expect(transport.calls.contains("health") == false)
    }

    @Test func editKeepsTheSessionForTheSameAddressAndDropsItForANewOne() async {
        let transport = FakeServerTransport()
        let store = MemoryServerCredentialStore()
        let servers = makeServers(transport: transport, store: store)
        let server = servers.add(name: "Old", url: serverTestBase)
        #expect(await servers.signIn(id: server.id, login: "alice", password: "secret"))
        let key = ServerConnectionModel.credentialKey(for: server.id)

        let rename = makeWizard(.edit(server.id), servers: servers)
        #expect(rename.step == .address)
        #expect(rename.name == "Old")
        #expect(rename.address == serverTestBase.absoluteString)
        rename.name = "Renamed"
        #expect(await rename.submitAddress())
        #expect(rename.step == .address)
        #expect(server.name == "Renamed")
        #expect(server.status == .signedIn)
        #expect(server.baseURL == serverTestBase)
        #expect(store.data(for: key) != nil)
        #expect(transport.calls.filter { $0 == "signIn" }.count == 1)

        let other = URL(string: "https://other.example.com")!
        let move = makeWizard(.edit(server.id), servers: servers)
        move.address = other.absoluteString
        #expect(await move.submitAddress())
        #expect(move.step == .login)
        #expect(server.baseURL == other)
        #expect(server.status == .needsSignIn)
        #expect(server.account == nil)
        #expect(server.catalog == nil)
        #expect(store.data(for: key) == nil)
        #expect(transport.calls.contains("logout"))
        #expect(transport.calls.contains("health"))

        // Signing in again after the move works against the new address and
        // writes the session under the same stable server id.
        move.login = "alice"
        move.password = "secret"
        #expect(await move.submitLogin())
        #expect(server.status == .signedIn)
        #expect(store.data(for: key) != nil)
    }

    @Test func registrationAndLoginSwitchKeepsTheWizardUsable() async {
        let transport = FakeServerTransport()
        let servers = makeServers(transport: transport)
        let wizard = makeWizard(.add, servers: servers)
        wizard.address = serverTestBase.absoluteString
        #expect(await wizard.submitAddress())
        #expect(wizard.step == .login)

        wizard.switchToRegister()
        #expect(wizard.step == .register)
        wizard.switchToLogin()
        #expect(wizard.step == .login)
        wizard.backToAddress()
        #expect(wizard.step == .address)
    }
}

@MainActor
@Suite struct ServerSourceTabTests {
    private let localProvider = CatalogProvider(
        id: "p1", name: "p1", kind: .localFolder,
        path: "/tmp/one", pathSegments: ["tmp", "one"], basePath: "/w/one",
        state: .ready, error: nil, key: "one")
    private let localProject = CatalogProject(
        id: "11111111-1111-1111-1111-111111111111", name: "Alpha",
        createdAt: Date(timeIntervalSince1970: 0), version: "1", providerId: "p1")

    private struct Fixture {
        let layout: WorkspaceLayout
        let sessions: WorkspaceSessions
        let catalog: ProjectCatalogModel
        let servers: ServersModel
        let transport: FakeServerTransport
        let window: UUID
    }

    private func fixture() async -> Fixture {
        let defaults = serverTestDefaults()
        let transport = FakeServerTransport()
        let servers = ServersModel(
            defaults: defaults, credentials: MemoryServerCredentialStore(), transport: transport)
        let first = servers.add(name: "Work", url: serverTestBase)
        let second = servers.add(name: "Staging", url: serverSecondBase)
        #expect(await servers.signIn(id: first.id, login: "alice", password: "secret"))
        #expect(await servers.signIn(id: second.id, login: "bob", password: "secret"))

        let layout = WorkspaceLayout(defaults: defaults)
        let sessions = WorkspaceSessions(layout: layout, defaults: defaults)
        sessions.servers = servers
        let window = layout.claimWindow(requested: nil)
        let local = CatalogResponse(providers: [localProvider], projects: [localProject])
        let catalog = ProjectCatalogModel(defaults: defaults, fetch: { _ in local })
        catalog.follow(.running(DaemonStatus(
            pid: 1, port: 5719, version: "1", build: "b",
            workspaces: [DaemonWorkspace(path: "/tmp/one", state: "open", key: "one", error: nil)])))
        #expect(await catalog.refreshNow())
        catalog.attach(servers: servers)
        return Fixture(
            layout: layout, sessions: sessions, catalog: catalog, servers: servers,
            transport: transport, window: window)
    }

    @Test func mergesEveryServerCatalogWithUniqueProvidersAndKeepsLocal() async throws {
        let f = await fixture()
        let serverProviders = f.catalog.providers.filter { $0.kind == .server }
        #expect(serverProviders.map(\.name) == ["Work", "Staging"])
        #expect(Set(serverProviders.map(\.id)).count == 2)
        #expect(f.catalog.providers.contains { $0.id == "p1" })
        #expect(f.catalog.projects.contains { $0.name == "Alpha" })
        let firstHostPath = try #require(serverProviders[0].path)
        let secondHostPath = try #require(serverProviders[1].path)
        let firstURL = try #require(URL(string: firstHostPath))
        let secondURL = try #require(URL(string: secondHostPath))
        #expect(firstURL == serverTestBase)
        #expect(secondURL == serverSecondBase)
        #expect(f.catalog.client(for: serverProviders[0]) != nil)
        #expect(f.catalog.client(for: serverProviders[1]) != nil)
        #expect(f.catalog.client(for: serverProviders[0]) !== f.catalog.client(for: serverProviders[1]))

        let firstPath = ServerProviderPath.make(baseURL: serverTestBase)
        let secondPath = ServerProviderPath.make(baseURL: serverSecondBase)
        #expect(f.catalog.sourceTitle(path: firstPath) == "Work")
        #expect(f.catalog.sourceTitle(path: secondPath) == "Staging")
        #expect(f.catalog.tabTitle(path: firstPath, project: nil) == "Work")
        #expect(f.catalog.provider(forPath: firstPath)?.id == serverProviders[0].id)
        #expect(f.catalog.provider(forPath: secondPath)?.id == serverProviders[1].id)
        // Each server keeps its own projects: provider ids were rewritten.
        let firstProjects = f.catalog.projects.filter { $0.providerId == serverProviders[0].id }
        let secondProjects = f.catalog.projects.filter { $0.providerId == serverProviders[1].id }
        #expect(firstProjects.count == 1)
        #expect(secondProjects.count == 1)
        #expect(firstProjects.first?.name == "Server project")
        #expect(secondProjects.first?.name == "Server project")
    }

    @Test func selectingAProjectNeverChangesTheSourceAndTabsStaySeparate() async throws {
        let f = await fixture()
        let firstServer = f.servers.connections[0]
        let secondServer = f.servers.connections[1]
        let opener = ServerTabOpener(layout: f.layout)
        let firstTab = try #require(opener.open(firstServer, in: f.window))
        let secondTab = try #require(opener.open(secondServer, in: f.window))
        #expect(firstTab != secondTab)
        let firstPath = ServerProviderPath.make(baseURL: serverTestBase)
        let secondPath = ServerProviderPath.make(baseURL: serverSecondBase)
        #expect(f.layout.window(f.window)?.tabs.map(\.path) == [firstPath, secondPath])
        #expect(f.layout.window(f.window)?.selected == secondTab)

        // Opening a folder adds a source tab; local work still works.
        f.layout.open("/tmp/one", in: f.window)
        let localTab = try #require(f.layout.window(f.window)?.selected)
        #expect(f.layout.window(f.window)?.tabs.count == 3)
        #expect(f.layout.tab(localTab)?.path == "/tmp/one")

        // Picking a project of the current (local) source changes only that.
        let alpha = try #require(f.catalog.project(providerId: "p1", projectId: localProject.id))
        let projectOpener = ProjectOpener(layout: f.layout, catalog: f.catalog, sessions: f.sessions)
        let picked = projectOpener.open(alpha, in: f.window, section: .boards)
        #expect(picked == localTab)
        #expect(f.layout.tab(localTab)?.path == "/tmp/one")
        #expect(f.layout.tab(localTab)?.project?.uuidString == localProject.id)
        #expect(f.layout.tab(localTab)?.section == AppSection.boards.rawValue)

        // Picking a project of another source selects that source's own tab;
        // the current tab keeps its source.
        let serverProject = try #require(f.catalog.projects.first {
            $0.providerId == ServerConnectionModel.providerID(for: firstServer.id)
        })
        let switched = projectOpener.open(serverProject, in: f.window, section: .tasks)
        #expect(switched == firstTab)
        #expect(f.layout.window(f.window)?.selected == firstTab)
        #expect(f.layout.tab(firstTab)?.path == firstPath)
        #expect(f.layout.tab(firstTab)?.project == UUID(uuidString: serverProject.id))
        #expect(f.layout.tab(localTab)?.path == "/tmp/one")
        #expect(f.layout.tab(localTab)?.project?.uuidString == localProject.id)

        // Closing a server tab deletes neither the server nor local tabs.
        f.layout.close(firstTab)
        #expect(f.servers.connections.count == 2)
        #expect(f.servers.server(id: firstServer.id) != nil)
        #expect(f.layout.tab(localTab)?.path == "/tmp/one")
        let reopened = opener.open(firstServer, in: f.window)
        #expect(reopened != nil)
        #expect(f.layout.window(f.window)?.tabs.count == 3)
    }

    @Test func signedOutServerKeepsLocalTabsAndItsOwnGateState() async throws {
        let f = await fixture()
        let firstServer = f.servers.connections[0]
        let secondServer = f.servers.connections[1]
        let localTab = f.layout.newTab("/tmp/one", in: f.window)!
        let firstPath = ServerProviderPath.make(baseURL: serverTestBase)
        let secondPath = ServerProviderPath.make(baseURL: serverSecondBase)
        let firstTab = f.layout.newTab(firstPath, in: f.window)!
        let secondTab = f.layout.newTab(secondPath, in: f.window)!

        await f.servers.signOut(id: firstServer.id)
        #expect(f.servers.tabState(for: firstPath) == .needsSignIn)
        #expect(f.servers.tabState(for: secondPath) == .connected)
        // The first server's provider disappears from the merged catalog, the
        // second server and the local folder stay available.
        #expect(f.catalog.providers.filter { $0.kind == .server }.map(\.name) == ["Staging"])
        #expect(f.catalog.provider(id: "p1") != nil)
        #expect(f.catalog.project(providerId: "p1", projectId: localProject.id)?.name == "Alpha")
        #expect(f.sessions.session(for: f.layout.tab(localTab)!).path == "/tmp/one")
        #expect(f.sessions.session(for: f.layout.tab(secondTab)!).path == secondPath)

        await f.servers.signOut(id: secondServer.id)
        #expect(f.servers.tabState(for: secondPath) == .needsSignIn)
        #expect(f.catalog.providers.filter { $0.kind == .server }.isEmpty)
        #expect(f.catalog.provider(id: "p1") != nil)

        #expect(await f.servers.signIn(id: firstServer.id, login: "alice", password: "secret"))
        #expect(f.servers.tabState(for: firstPath) == .connected)
        #expect(f.catalog.providers.filter { $0.kind == .server }.map(\.name) == ["Work"])
        _ = firstTab
    }

    @Test func serverTabsFollowTheirOwnServerClientAndAuthor() async throws {
        let f = await fixture()
        let firstServer = f.servers.connections[0]
        let secondServer = f.servers.connections[1]
        let firstPath = ServerProviderPath.make(baseURL: serverTestBase)
        let secondPath = ServerProviderPath.make(baseURL: serverSecondBase)
        let firstTabID = f.layout.newTab(firstPath, in: f.window)!
        let secondTabID = f.layout.newTab(secondPath, in: f.window)!
        f.sessions.sync(with: .stopped(.notResponding))
        let firstSession = f.sessions.session(for: f.layout.tab(firstTabID)!)
        let secondSession = f.sessions.session(for: f.layout.tab(secondTabID)!)
        defer {
            firstSession.live.stop()
            secondSession.live.stop()
        }
        #expect(firstSession.live.client === firstServer.client)
        #expect(secondSession.live.client === secondServer.client)
        #expect(firstSession.live.client !== secondSession.live.client)
        #expect(firstSession.live.address?.ownAuthorKey == "user:\(serverAccountID)")
        #expect(secondSession.live.address?.ownAuthorKey == "user:\(serverSecondAccountID)")
        #expect(firstSession.live.address?.name == "Work")
        #expect(secondSession.live.address?.name == "Staging")

        // Signing the first server out stops only its live workspace; the
        // second server's tab keeps its subscription.
        await f.servers.signOut(id: firstServer.id)
        f.sessions.sync(with: .stopped(.notResponding))
        #expect(firstSession.live.client == nil)
        #expect(secondSession.live.client === secondServer.client)
    }
}

enum LiveServerTestEnvironment {
    struct Values {
        let url: URL
        let login: String
        let password: String
    }

    static var values: Values? {
        let environment = ProcessInfo.processInfo.environment
        guard let text = environment["TASKER_SERVER_URL"], let url = URL(string: text),
              let login = environment["TASKER_SERVER_LOGIN"],
              let password = environment["TASKER_SERVER_PASSWORD"] else { return nil }
        return Values(url: url, login: login, password: password)
    }
}

@MainActor
@Suite(.enabled(
    if: LiveServerTestEnvironment.values != nil,
    "TASKER_SERVER_URL, TASKER_SERVER_LOGIN and TASKER_SERVER_PASSWORD point to a running server"))
struct LiveServerConnectionTests {
    @Test(.timeLimit(.minutes(1))) func connectsSignsInAndLoadsTheServerCatalog() async throws {
        let environment = try #require(LiveServerTestEnvironment.values)
        let defaults = serverTestDefaults()
        let store = MemoryServerCredentialStore()
        let servers = ServersModel(
            defaults: defaults, credentials: store, transport: LiveServerConnectionTransport())

        let normalized = try #require(ServerAddress.normalize(environment.url.absoluteString))
        #expect(await servers.checkAddress(environment.url.absoluteString) == .ok(normalized))
        let model = servers.add(name: "", url: normalized)
        #expect(model.phase == .signedOut)
        #expect(model.errorMessage == nil)

        #expect(await servers.signIn(id: model.id, login: environment.login, password: environment.password))
        #expect(model.status == .signedIn)
        #expect(model.account?.username.isEmpty == false)
        #expect(model.account?.authorKey == "user:\(model.account?.id.lowercased() ?? "")")
        #expect(model.catalog?.providers.contains { $0.kind == .server } == true)
        let path = ServerProviderPath.make(baseURL: normalized)
        #expect(servers.tabState(for: path) == .connected)
        let key = ServerConnectionModel.credentialKey(for: model.id)
        #expect(store.data(for: key) != nil)

        await servers.signOut(id: model.id)
        #expect(model.status == .needsSignIn)
        #expect(model.catalog == nil)
        #expect(store.data(for: key) == nil)

        await servers.remove(id: model.id)
        #expect(servers.connections.isEmpty)
        #expect(store.data(for: key) == nil)
    }
}
