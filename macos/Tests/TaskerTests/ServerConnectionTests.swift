import Foundation
import Testing
import TaskerAPI
@testable import Tasker

private let serverAccountID = "abcdef01-1111-1111-1111-111111111111"
private let serverProjectID = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"

private func serverTestDefaults() -> UserDefaults {
    let defaults = UserDefaults(suiteName: "tasker-server-tests-\(UUID().uuidString)")!
    defaults.set(AppLanguage.en.rawValue, forKey: AppLanguage.storageKey)
    return defaults
}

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

private func makeServerCatalog(projectName: String = "Server project") -> CatalogResponse {
    let provider = CatalogProvider(
        id: "server", name: "Server", kind: .server, path: nil, pathSegments: [], basePath: "",
        state: .ready, error: nil, key: nil)
    let project = CatalogProject(
        id: serverProjectID, name: projectName, createdAt: Date(timeIntervalSince1970: 0),
        version: "1", providerId: "server")
    return CatalogResponse(providers: [provider], projects: [project])
}

private final class FakeServerTransport: ServerConnectionTransport, @unchecked Sendable {
    private let lock = NSLock()
    private var recorded: [String] = []

    var healthMode = "Server"
    var healthError: (any Error)?
    var signInError: (any Error)?
    var meError: (any Error)?
    var catalogError: (any Error)?
    var account = ServerAccount(id: serverAccountID, username: "alice", email: "alice@example.com", isAdmin: false)
    var catalogResponse = makeServerCatalog()
    private(set) var lastLogin: String?
    private(set) var lastPassword: String?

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

    func health(baseURL: URL) async throws -> String {
        record("health")
        if let healthError { throw healthError }
        return healthMode
    }

    func signIn(
        baseURL: URL, login: String, password: String,
        onChange: @escaping @Sendable (ServerSession.Tokens?) -> Void
    ) async throws -> ServerSession {
        record("signIn")
        if let signInError { throw signInError }
        lastLogin = login
        lastPassword = password
        let tokens = ServerSession.Tokens(
            accessToken: "access-1", accessTokenExpiresAt: nil, refreshToken: "refresh-1", refreshTokenExpiresAt: nil)
        onChange(tokens)
        return ServerSession(tokens: tokens, refresher: { _ in
            throw TaskerAPIError.unauthenticated(Refusal(message: "expired"))
        }, onChange: onChange)
    }

    func me(baseURL: URL, session: ServerSession) async throws -> ServerAccount {
        record("me")
        if let meError { throw meError }
        return account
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

private let serverTestBase = URL(string: "https://tasker.example.com")!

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
}

@MainActor
@Suite struct ServerConnectionModelTests {
    private func makeModel(
        transport: FakeServerTransport,
        store: MemoryServerCredentialStore = MemoryServerCredentialStore(),
        defaults: UserDefaults = serverTestDefaults()
    ) -> ServerConnectionModel {
        ServerConnectionModel(defaults: defaults, credentials: store, transport: transport)
    }

    private func connectAndSignIn(
        _ model: ServerConnectionModel, transport: FakeServerTransport
    ) async {
        #expect(await model.connect(urlText: serverTestBase.absoluteString))
        #expect(await model.signIn(login: " alice ", password: "secret"))
    }

    private func settle(_ condition: @MainActor () -> Bool) async {
        for _ in 0..<300 {
            if condition() { return }
            try? await Task.sleep(for: .milliseconds(1))
        }
    }

    @Test func connectValidatesHealthBeforePersistingTheAddress() async {
        let defaults = serverTestDefaults()
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let model = makeModel(transport: transport, store: store, defaults: defaults)

        #expect(model.phase == .notConfigured)
        #expect(await model.connect(urlText: "not a url") == false)
        #expect(model.errorMessage == Localizer(language: .en).string(.appSettingsServerInvalidURL))
        #expect(transport.calls.isEmpty)

        transport.healthMode = "Local"
        #expect(await model.connect(urlText: "http://127.0.0.1:5719") == false)
        #expect(model.baseURL == nil)
        #expect(model.errorMessage == Localizer(language: .en).string(.appSettingsServerNotServer))
        #expect(defaults.string(forKey: ServerConnectionModel.urlKey) == nil)

        transport.healthMode = "Server"
        #expect(await model.connect(urlText: "https://tasker.example.com/") == true)
        #expect(model.baseURL == serverTestBase)
        #expect(model.phase == .signedOut)
        #expect(model.catalog == nil)
        #expect(defaults.string(forKey: ServerConnectionModel.urlKey) == serverTestBase.absoluteString)
        #expect(store.data(for: serverTestBase.absoluteString) == nil)
    }

    @Test func signInStoresTokensAndPublishesTheNormalizedServerCatalog() async throws {
        let defaults = serverTestDefaults()
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let model = makeModel(transport: transport, store: store, defaults: defaults)

        await connectAndSignIn(model, transport: transport)
        #expect(transport.lastLogin == "alice")
        #expect(transport.lastPassword == "secret")
        #expect(model.phase == .signedIn)
        #expect(model.account?.username == "alice")
        #expect(model.account?.authorKey == "user:\(serverAccountID)")
        #expect(model.client != nil)

        let provider = try #require(model.catalog?.providers.first)
        #expect(provider.kind == .server)
        #expect(provider.path == serverTestBase.absoluteString)
        #expect(provider.pathSegments == ["tasker.example.com"])
        #expect(model.catalog?.projects.map(\.name) == ["Server project"])

        let data = try #require(store.data(for: serverTestBase.absoluteString))
        let credential = try JSONDecoder().decode(ServerCredential.self, from: data)
        #expect(credential.accessToken == "access-1")
        #expect(credential.refreshToken == "refresh-1")

        let saved = try #require(defaults.data(forKey: ServerConnectionModel.accountKey))
        #expect(try JSONDecoder().decode(ServerAccount.self, from: saved) == model.account)
        #expect(transport.calls == ["health", "signIn", "me", "catalog"])
    }

    @Test func rotatingTokensAreWrittenBackToTheKeychainStore() async throws {
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let model = makeModel(transport: transport, store: store)
        await connectAndSignIn(model, transport: transport)

        let session = try #require(model.session)
        await session.update(.init(
            accessToken: "access-2", accessTokenExpiresAt: Date().addingTimeInterval(600),
            refreshToken: "refresh-2", refreshTokenExpiresAt: Date().addingTimeInterval(3600)))
        let data = try #require(store.data(for: serverTestBase.absoluteString))
        let credential = try JSONDecoder().decode(ServerCredential.self, from: data)
        #expect(credential.accessToken == "access-2")
        #expect(credential.refreshToken == "refresh-2")
        #expect(model.phase == .signedIn)
    }

    @Test func restoresTheSavedSessionAndReloadsTheCatalogOnResume() async {
        let defaults = serverTestDefaults()
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let first = makeModel(transport: transport, store: store, defaults: defaults)
        await connectAndSignIn(first, transport: transport)

        let secondTransport = FakeServerTransport()
        let restored = makeModel(transport: secondTransport, store: store, defaults: defaults)
        #expect(restored.phase == .signedIn)
        #expect(restored.account?.username == "alice")
        #expect(restored.catalog == nil)
        await restored.resume()
        #expect(restored.catalog?.projects.map(\.name) == ["Server project"])
        #expect(secondTransport.calls == ["catalog"])
    }

    @Test func rejectedRefreshSignsOutAndClearsTokens() async throws {
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let model = makeModel(transport: transport, store: store)
        await connectAndSignIn(model, transport: transport)

        let session = try #require(model.session)
        await session.update(nil)
        await settle { model.phase == .signedOut }

        #expect(model.account == nil)
        #expect(model.catalog == nil)
        #expect(model.client == nil)
        #expect(store.data(for: serverTestBase.absoluteString) == nil)
        #expect(model.errorMessage == Localizer(language: .en).string(.errorAuthSessionExpired))

        await model.retry()
        #expect(model.phase == .signedOut)
        #expect(model.errorMessage == nil)
    }

    @Test func signOutRevokesTheSessionAndKeepsTheAddress() async {
        let defaults = serverTestDefaults()
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let model = makeModel(transport: transport, store: store, defaults: defaults)
        await connectAndSignIn(model, transport: transport)

        await model.signOut()
        #expect(transport.calls.contains("logout"))
        #expect(model.baseURL == serverTestBase)
        #expect(model.phase == .signedOut)
        #expect(model.account == nil)
        #expect(model.catalog == nil)
        #expect(store.data(for: serverTestBase.absoluteString) == nil)
        #expect(defaults.string(forKey: ServerConnectionModel.urlKey) == serverTestBase.absoluteString)

        await model.forgetServer()
        #expect(model.baseURL == nil)
        #expect(model.phase == .notConfigured)
        #expect(defaults.string(forKey: ServerConnectionModel.urlKey) == nil)
    }

    @Test func changingTheAddressDropsThePreviousAccountAndCredential() async {
        let defaults = serverTestDefaults()
        let store = MemoryServerCredentialStore()
        let transport = FakeServerTransport()
        let model = makeModel(transport: transport, store: store, defaults: defaults)
        await connectAndSignIn(model, transport: transport)

        #expect(await model.connect(urlText: "https://other.example.com") == true)
        #expect(model.baseURL?.absoluteString == "https://other.example.com")
        #expect(model.phase == .signedOut)
        #expect(model.account == nil)
        #expect(model.catalog == nil)
        #expect(store.data(for: serverTestBase.absoluteString) == nil)
        #expect(defaults.data(forKey: ServerConnectionModel.accountKey) == nil)
    }

    @Test func aFailedSignInLeavesTheAddressConfiguredAndReportsTheError() async {
        let transport = FakeServerTransport()
        let model = makeModel(transport: transport)
        #expect(await model.connect(urlText: serverTestBase.absoluteString))
        transport.signInError = TaskerAPIError.unauthenticated(Refusal(code: "auth.invalidCredentials", message: "bad credentials"))

        #expect(await model.signIn(login: "alice", password: "wrong") == false)
        #expect(model.baseURL == serverTestBase)
        #expect(model.phase == .signedOut)
        #expect(model.errorMessage == Localizer(language: .en).string(.errorAuthInvalidCredentials))
        #expect(model.account == nil)
        #expect(model.catalog == nil)
    }

    @Test func tabStatusReflectsTheConnectionLifecycle() async {
        let transport = FakeServerTransport()
        let model = makeModel(transport: transport)
        let path = ServerProviderPath.make(baseURL: serverTestBase)
        #expect(model.tabStatus(for: path) == .absent)

        #expect(await model.connect(urlText: serverTestBase.absoluteString))
        #expect(model.tabStatus(for: path) == .absent)
        #expect(await model.signIn(login: "alice", password: "secret"))
        #expect(model.tabStatus(for: path) == .open(key: ""))
        #expect(model.tabStatus(for: ServerProviderPath.make(baseURL: URL(string: "https://other.example.com")!)) == .absent)

        await model.signOut()
        #expect(model.tabStatus(for: path) == .absent)
    }
}

@MainActor
@Suite struct ServerCatalogMergeTests {
    private let localProvider = CatalogProvider(
        id: "p1", name: "p1", kind: .localFolder,
        path: "/tmp/one", pathSegments: ["tmp", "one"], basePath: "/w/one",
        state: .ready, error: nil, key: "one")
    private let localProject = CatalogProject(
        id: "11111111-1111-1111-1111-111111111111", name: "Alpha",
        createdAt: Date(timeIntervalSince1970: 0), version: "1", providerId: "p1")
    private let serverPath = ServerProviderPath.make(baseURL: serverTestBase)

    private func makeModel() async -> ProjectCatalogModel {
        let local = CatalogResponse(providers: [localProvider], projects: [localProject])
        let model = ProjectCatalogModel(defaults: serverTestDefaults(), fetch: { _ in local })
        model.follow(.running(DaemonStatus(
            pid: 1, port: 5719, version: "1", build: "b",
            workspaces: [DaemonWorkspace(path: "/tmp/one", state: "open", key: "one", error: nil)])))
        #expect(await model.refreshNow())
        return model
    }

    @Test func mergesTheServerProviderWithLocalFolders() async throws {
        let model = await makeModel()
        model.setServerCatalog(ServerConnectionModel.normalized(makeServerCatalog(), baseURL: serverTestBase))

        #expect(model.providers.map(\.id) == ["p1", "server"])
        #expect(model.projects.map(\.name) == ["Alpha", "Server project"])
        #expect(model.readyProviders.map(\.id) == ["p1", "server"])
        #expect(model.provider(forPath: serverPath)?.id == "server")
        #expect(model.provider(forPath: "/tmp/one")?.id == "p1")
        #expect(model.localPath(for: try #require(model.provider(forPath: serverPath))) == serverTestBase.absoluteString)
        #expect(model.project(providerId: "server", projectId: serverProjectID)?.name == "Server project")
        #expect(model.tabTitle(path: serverPath, project: UUID(uuidString: serverProjectID)) == "Server project")
        #expect(model.label(forTabPath: serverPath, project: UUID(uuidString: serverProjectID))?.fullPath == "https://tasker.example.com/Server project")

        model.setServerCatalog(nil)
        #expect(model.providers.map(\.id) == ["p1"])
        #expect(model.projects.map(\.name) == ["Alpha"])
        #expect(model.provider(forPath: serverPath) == nil)
        #expect(model.tabTitle(path: "/tmp/one", project: UUID(uuidString: localProject.id)) == "Alpha")
    }

    @Test func duplicateNamesDisambiguateWithTheServerHost() async throws {
        let model = await makeModel()
        model.setServerCatalog(ServerConnectionModel.normalized(makeServerCatalog(projectName: "Alpha"), baseURL: serverTestBase))
        let labels = model.labels
        #expect(labels.count == 2)
        let local = try #require(labels.first { $0.providerId == "p1" })
        let server = try #require(labels.first { $0.providerId == "server" })
        #expect(local.label == "Alpha — one")
        #expect(server.label == "Alpha — tasker.example.com")
        #expect(server.basis == .path)
        #expect(server.fullPath == "https://tasker.example.com/Alpha")
    }

    @Test func attachingTheServerModelDrivesTheMergedCatalog() async throws {
        let transport = FakeServerTransport()
        let server = ServerConnectionModel(defaults: serverTestDefaults(), credentials: MemoryServerCredentialStore(), transport: transport)
        let local = CatalogResponse(providers: [localProvider], projects: [localProject])
        let model = ProjectCatalogModel(defaults: serverTestDefaults(), fetch: { _ in local })
        model.follow(.running(DaemonStatus(
            pid: 1, port: 5719, version: "1", build: "b",
            workspaces: [DaemonWorkspace(path: "/tmp/one", state: "open", key: "one", error: nil)])))
        #expect(await model.refreshNow())
        model.attach(server: server)
        #expect(model.providers.map(\.id) == ["p1"])

        #expect(await server.connect(urlText: serverTestBase.absoluteString))
        #expect(await server.signIn(login: "alice", password: "secret"))
        #expect(model.providers.map(\.id) == ["p1", "server"])
        let serverProvider = try #require(model.provider(id: "server"))
        #expect(model.client(for: serverProvider) != nil)
        #expect(model.client(for: localProvider) != nil)

        await server.signOut()
        #expect(model.providers.map(\.id) == ["p1"])
    }
}

@MainActor
@Suite struct ServerProjectOpenerTests {
    private let localProvider = CatalogProvider(
        id: "p1", name: "p1", kind: .localFolder,
        path: "/tmp/one", pathSegments: ["tmp", "one"], basePath: "/w/one",
        state: .ready, error: nil, key: "one")
    private let localProject = CatalogProject(
        id: "11111111-1111-1111-1111-111111111111", name: "Alpha",
        createdAt: Date(timeIntervalSince1970: 0), version: "1", providerId: "p1")
    private let serverPath = ServerProviderPath.make(baseURL: serverTestBase)

    private func fixture() async -> (WorkspaceLayout, ProjectCatalogModel, UUID) {
        let defaults = serverTestDefaults()
        let layout = WorkspaceLayout(defaults: defaults)
        let window = layout.claimWindow(requested: nil)
        let local = CatalogResponse(providers: [localProvider], projects: [localProject])
        let model = ProjectCatalogModel(defaults: defaults, fetch: { _ in local })
        model.follow(.running(DaemonStatus(
            pid: 1, port: 5719, version: "1", build: "b",
            workspaces: [DaemonWorkspace(path: "/tmp/one", state: "open", key: "one", error: nil)])))
        #expect(await model.refreshNow())
        model.setServerCatalog(ServerConnectionModel.normalized(makeServerCatalog(), baseURL: serverTestBase))
        return (layout, model, window)
    }

    @Test func selectingAServerProjectRetargetsTheCurrentTab() async throws {
        let (layout, catalog, window) = await fixture()
        let opener = ProjectOpener(layout: layout, catalog: catalog)
        let localTab = try #require(opener.open(localProject, in: window, section: .tasks))
        let server = try #require(catalog.project(providerId: "server", projectId: serverProjectID))

        let serverTab = opener.open(server, in: window, section: .boards)
        #expect(serverTab == localTab)
        #expect(layout.window(window)?.tabs.count == 1)
        #expect(layout.window(window)?.selectedTab?.path == serverPath)
        #expect(layout.window(window)?.selectedTab?.project == UUID(uuidString: serverProjectID))
        #expect(layout.window(window)?.selectedTab?.section == AppSection.boards.rawValue)

        let back = opener.open(localProject, in: window, section: .tasks)
        #expect(back == localTab)
        #expect(layout.window(window)?.tabs.count == 1)
        #expect(layout.window(window)?.selectedTab?.path == "/tmp/one")
        #expect(layout.window(window)?.selectedTab?.project?.uuidString == localProject.id)
    }

    @Test func serverProjectOpensInAnEmptyWindow() async throws {
        let (layout, catalog, window) = await fixture()
        let server = try #require(catalog.project(providerId: "server", projectId: serverProjectID))
        let tab = try #require(ProjectOpener(layout: layout, catalog: catalog).open(server, in: window, section: .tasks))
        let opened = try #require(layout.tab(tab))
        #expect(opened.path == serverPath)
        #expect(opened.project == UUID(uuidString: serverProjectID))
    }

    @Test func serverTabFollowsTheServerClientAndUsesTheUserAuthor() async throws {
        let defaults = serverTestDefaults()
        let transport = FakeServerTransport()
        let server = ServerConnectionModel(defaults: defaults, credentials: MemoryServerCredentialStore(), transport: transport)
        let base = URL(string: "http://127.0.0.1:1")!
        #expect(await server.connect(urlText: base.absoluteString))
        #expect(await server.signIn(login: "alice", password: "secret"))

        let layout = WorkspaceLayout(defaults: defaults)
        let sessions = WorkspaceSessions(layout: layout, defaults: defaults)
        sessions.server = server
        let window = layout.claimWindow(requested: nil)
        let path = ServerProviderPath.make(baseURL: base)
        let tabID = try #require(layout.newTab(path, project: UUID(uuidString: serverProjectID), section: .tasks, in: window))
        sessions.sync(with: .stopped(.notResponding))
        let tab = try #require(layout.tab(tabID))
        let session = sessions.session(for: tab)
        defer { session.live.stop() }
        #expect(session.live.address?.ownAuthorKey == "user:\(serverAccountID)")
        #expect(session.live.address?.name == "127.0.0.1:1")
        #expect(session.live.client === server.client)
    }

    @Test func serverLiveSuppressesOwnAuthorAndShowsOtherAuthors() {
        let address = LiveWorkspaceAddress(server: serverTestBase, accountID: serverAccountID, name: "tasker.example.com")
        let update = LiveUpdate(
            change: .taskCreated(TaskSnapshot(
                id: UUID(), projectId: UUID(uuidString: serverProjectID)!, title: "Server task",
                statusId: UUID(), version: "1")),
            author: ChangeAuthor(key: "user:\(serverAccountID)", name: "alice"),
            receivedAt: Date(timeIntervalSince1970: 0))
        #expect(LiveToastMessage(update, ownAuthorKey: address.ownAuthorKey) == nil)

        let other = LiveUpdate(
            change: update.change,
            author: ChangeAuthor(key: "user:22222222-2222-2222-2222-222222222222", name: "bob"),
            receivedAt: Date(timeIntervalSince1970: 0))
        #expect(LiveToastMessage(other, ownAuthorKey: address.ownAuthorKey) != nil)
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
        let model = ServerConnectionModel(
            defaults: defaults, credentials: store, transport: LiveServerConnectionTransport())

        #expect(await model.connect(urlText: environment.url.absoluteString))
        #expect(model.phase == .signedOut)
        #expect(model.errorMessage == nil)

        #expect(await model.signIn(login: environment.login, password: environment.password))
        #expect(model.phase == .signedIn)
        #expect(model.account?.username.isEmpty == false)
        #expect(model.account?.authorKey == "user:\(model.account?.id.lowercased() ?? "")")
        #expect(model.catalog?.providers.contains { $0.kind == .server } == true)
        let path = ServerProviderPath.make(baseURL: environment.url)
        #expect(model.tabStatus(for: path) == .open(key: ""))
        #expect(store.data(for: environment.url.absoluteString) != nil)

        await model.signOut()
        #expect(model.phase == .signedOut)
        #expect(model.catalog == nil)
        #expect(store.data(for: environment.url.absoluteString) == nil)

        await model.forgetServer()
        #expect(model.phase == .notConfigured)
        #expect(model.baseURL == nil)
    }
}

