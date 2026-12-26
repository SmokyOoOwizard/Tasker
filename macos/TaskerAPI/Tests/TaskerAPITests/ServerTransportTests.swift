import Foundation
import Testing
@testable import TaskerAPI

@Suite struct ServerTransportTests {
    static func session(access: String = "access-1") -> ServerSession {
        ServerSession(
            tokens: .init(
                accessToken: access, accessTokenExpiresAt: nil,
                refreshToken: "refresh-1", refreshTokenExpiresAt: nil),
            refresher: { _ in throw TaskerAPIError.unauthenticated(Refusal(message: "expired")) })
    }

    @Test func addressesServerAPIsAtTheRoot() {
        let url = URL(string: "https://tasker.example.com")!
        let endpoint = TaskerEndpoint.server(url, session: Self.session())
        #expect(endpoint.baseURL == url)
        #expect(endpoint.graphQLURL.absoluteString == "https://tasker.example.com/api/graphql")
    }

    @Test func sendsBearerToRootREST() async throws {
        let server = StubServer { request, _ in
            guard request.authorization == "Bearer access-1" else {
                return .json("{\"error\":\"Unauthorized\",\"code\":\"auth.required\",\"params\":{}}", status: 401)
            }
            return .json("{\"status\":\"ok\",\"mode\":\"Server\"}")
        }
        let api = server.serverClient(authorization: Self.session())
        let health = try await api.rest.perform { try await $0.getHealth().ok.body.json }
        #expect(health.mode == "Server")
        #expect(server.requests.first?.url.path == "/api/health")
        #expect(server.requests.first?.authorization == "Bearer access-1")
    }

    @Test func sendsBearerToRootGraphQL() async throws {
        let server = StubServer { request, _ in
            guard request.authorization == "Bearer access-1" else {
                return .fixture("graphql-unauthenticated.json", status: 401)
            }
            return .fixture("projects.json")
        }
        let api = server.serverClient(authorization: Self.session())
        let data = try await api.graphQL.fetch(ProjectsQuery())
        #expect(data.projects.totalCount == 2)
        #expect(server.requests.count == 1)
        #expect(server.requests.first?.url.path == "/api/graphql")
        #expect(server.requests.first?.authorization == "Bearer access-1")
    }

    @Test func sendsBearerToRootWorkspaceChangesSSE() async throws {
        let server = StubServer { request, _ in
            guard request.authorization == "Bearer access-1" else {
                return .fixture("graphql-unauthenticated.json", status: 401)
            }
            return .fixture("workspace-changes.sse")
        }
        let api = server.serverClient(authorization: Self.session())
        var entities: [String] = []
        for try await event in api.graphQL.subscribe(WorkspaceChangesSubscription(), reconnect: .never) {
            if case .value(let data) = event { entities.append(data.workspaceChanges.entity) }
        }
        #expect(entities == ["task", "unknown"])
        #expect(server.requests.first?.url.path == "/api/graphql")
        #expect(server.requests.first?.authorization == "Bearer access-1")
        #expect(server.requests.first?.headers["Accept"] == "text/event-stream")
    }
}
