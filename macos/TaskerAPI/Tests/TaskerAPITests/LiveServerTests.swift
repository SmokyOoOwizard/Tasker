import Foundation
import Testing
@testable import TaskerAPI

enum LiveServer {
    struct Environment {
        let url: URL
        let login: String
        let password: String
    }

    static var environment: Environment? {
        let environment = ProcessInfo.processInfo.environment
        guard let text = environment["TASKER_SERVER_URL"], let url = URL(string: text),
              let login = environment["TASKER_SERVER_LOGIN"],
              let password = environment["TASKER_SERVER_PASSWORD"] else { return nil }
        return Environment(url: url, login: login, password: password)
    }
}

@Suite(.enabled(
    if: LiveServer.environment != nil,
    "TASKER_SERVER_URL, TASKER_SERVER_LOGIN and TASKER_SERVER_PASSWORD point to a running server"))
struct LiveServerTests {
    @Test(.timeLimit(.minutes(1))) func signsInLoadsCatalogAndReceivesAuthorizedChanges() async throws {
        let environment = try #require(LiveServer.environment)
        let session = try await RESTClient.signIn(
            baseURL: environment.url, login: environment.login, password: environment.password)
        let api = TaskerAPIClient(endpoint: .server(environment.url, session: session))

        let me = try await api.graphQL.fetch(MeQuery()).me
        #expect(!me.username.isEmpty)

        let catalog = try await api.rest.perform { try await $0.getProjectCatalog(.init()).ok.body.json }
        #expect(catalog.providers.contains { $0.kind == .server })
        #expect(catalog.projects.allSatisfy { $0.providerId == "server" })

        var subscription = api.graphQL.subscribe(WorkspaceChangesSubscription(), reconnect: .never).makeAsyncIterator()
        guard case .connected = try await subscription.next() else {
            Issue.record("expected the server subscription to connect")
            return
        }

        let name = "Native live " + UUID().uuidString.prefix(8)
        let created = try await api.rest.perform {
            try await $0.createProject(body: .json(.init(name: name))).created.body.json
        }
        #expect(created.name == name)

        do {
            var sawOwnProject = false
            while let event = try await subscription.next() {
                guard case .value(let data) = event else { continue }
                let change = data.workspaceChanges
                guard change.entity == "project", change.id == UUID(uuidString: created.id) else { continue }
                #expect(change.author?.key == "user:\(me.id.uuidString.lowercased())")
                #expect(change.author?.name == me.username)
                sawOwnProject = true
                break
            }
            #expect(sawOwnProject)
        } catch {
            _ = try? await api.rest.perform {
                try await $0.deleteProject(path: .init(projectId: created.id), query: .init(version: created.version)).noContent
            }
            throw error
        }

        _ = try await api.rest.perform {
            try await $0.deleteProject(path: .init(projectId: created.id), query: .init(version: created.version)).noContent
        }
    }
}
