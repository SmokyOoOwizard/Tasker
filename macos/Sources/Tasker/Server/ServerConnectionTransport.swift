import Foundation
import TaskerAPI

/// Everything the server connection and the setup wizard need from a Tasker
/// server. A protocol so the models can be exercised without the network.
protocol ServerConnectionTransport: Sendable {
    func health(baseURL: URL) async throws -> String
    func registrationOpen(baseURL: URL) async throws -> Bool
    func signIn(
        baseURL: URL, login: String, password: String,
        onChange: @escaping @Sendable (ServerSession.Tokens?) -> Void
    ) async throws -> ServerSession
    func register(
        baseURL: URL, username: String, email: String, password: String,
        onChange: @escaping @Sendable (ServerSession.Tokens?) -> Void
    ) async throws -> ServerSession
    func me(baseURL: URL, session: ServerSession) async throws -> ServerAccount
    func catalog(baseURL: URL, session: ServerSession) async throws -> CatalogResponse
    func logout(baseURL: URL, session: ServerSession) async
}

/// The real transport. All requests go to the server root (`/api/...`), not to
/// the local daemon's `/w/{key}` address, and carry the Bearer token through
/// `ServerSession` / `TaskerEndpoint.server`.
struct LiveServerConnectionTransport: ServerConnectionTransport {
    func health(baseURL: URL) async throws -> String {
        let client = TaskerAPIClient(endpoint: TaskerEndpoint(baseURL: baseURL))
        let health = try await client.rest.perform { try await $0.getHealth().ok.body.json }
        return health.mode
    }

    func registrationOpen(baseURL: URL) async throws -> Bool {
        let client = TaskerAPIClient(endpoint: TaskerEndpoint(baseURL: baseURL))
        return try await client.graphQL.fetch(RegistrationQuery()).registration.open
    }

    func signIn(
        baseURL: URL, login: String, password: String,
        onChange: @escaping @Sendable (ServerSession.Tokens?) -> Void
    ) async throws -> ServerSession {
        try await RESTClient.signIn(baseURL: baseURL, login: login, password: password, onChange: onChange)
    }

    func register(
        baseURL: URL, username: String, email: String, password: String,
        onChange: @escaping @Sendable (ServerSession.Tokens?) -> Void
    ) async throws -> ServerSession {
        try await RESTClient.register(
            baseURL: baseURL, username: username, email: email, password: password, onChange: onChange)
    }

    func me(baseURL: URL, session: ServerSession) async throws -> ServerAccount {
        let client = TaskerAPIClient(endpoint: .server(baseURL, session: session))
        let me = try await client.graphQL.fetch(MeQuery()).me
        return ServerAccount(id: me.id.uuidString.lowercased(), username: me.username, email: me.email, isAdmin: me.isAdmin)
    }

    func catalog(baseURL: URL, session: ServerSession) async throws -> CatalogResponse {
        let client = TaskerAPIClient(endpoint: .server(baseURL, session: session))
        return try await client.rest.perform { try await $0.getProjectCatalog(.init()).ok.body.json }
    }

    func logout(baseURL: URL, session: ServerSession) async {
        guard let tokens = await session.current else { return }
        let client = TaskerAPIClient(endpoint: TaskerEndpoint(baseURL: baseURL, requestTimeout: 5))
        _ = try? await client.rest.perform {
            try await $0.logout(body: .json(.init(refreshToken: tokens.refreshToken))).noContent
        }
    }
}
