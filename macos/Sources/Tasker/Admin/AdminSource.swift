import Foundation
import TaskerAPI

protocol AdminSource: Sendable {
    func agents() async throws -> [AdminAgent]
    func mcp() async throws -> AdminMcp
    func problems() async throws -> AdminProblems
    func mode() async -> ProjectMode
    func createAgent(name: String) async throws
    func renameAgent(_ agent: AdminAgent, name: String) async throws
    func deleteAgent(_ agent: AdminAgent) async throws
    func setRights(_ agent: AdminAgent, rights: AgentRightsValue) async throws
    func issueAgentToken(agent: UUID) async throws -> String
    func agentTokens(agent: UUID) async throws -> [AdminAgentToken]
    func createAgentToken(agent: UUID, name: String, expiresAt: Date?) async throws -> AdminIssuedAgentToken
    func revokeAgentToken(agent: UUID, token: UUID) async throws
    func cleanup(project: UUID) async throws -> AdminCleanupResult
}

struct AdminCleanupResult: Equatable, Sendable {
    var changes: Int
    var skipped: Bool
}

private extension UUID {
    var wire: String { uuidString.lowercased() }
}

struct GraphQLAdminSource: AdminSource {
    static let secondFolderMarker = "Second folder of the project"

    let client: TaskerAPIClient

    func agents() async throws -> [AdminAgent] {
        try await client.graphQL.fetch(AdminAgentsQuery()).agents.data
            .map { agent in
                AdminAgent(
                    id: agent.id, name: agent.username, version: agent.version,
                    rights: agent.rights.map {
                        AgentRightsValue(
                            editTasks: $0.editTasks, deleteTasks: $0.deleteTasks, configureProject: $0.configureProject, manageSeries: $0.manageSeries)
                    } ?? .full)
            }
            .sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }

    func mcp() async throws -> AdminMcp {
        let data = try await client.graphQL.fetch(AdminMcpQuery()).workspaceMcp
        return AdminMcp(
            daemon: data.daemon, port: data.port, url: data.url, workspace: data.workspace, workspaceState: data.workspaceState,
            error: data.error, agentHeader: data.agentHeader, agentTokenHeader: data.agentTokenHeader)
    }

    func mode() async -> ProjectMode {
        guard let health = try? await client.rest.perform({ try await $0.getHealth().ok.body.json }) else { return .local }
        return ProjectMode(wire: health.mode)
    }

    func problems() async throws -> AdminProblems {
        let data = try await client.graphQL.fetch(AdminProblemsQuery())
        var items: [AdminProblem] = data.workspaceProblems.data.map { problem in
            problem.error.hasPrefix(Self.secondFolderMarker)
                ? AdminProblem(.secondFolder(path: problem.path))
                : AdminProblem(.unreadableFile(path: problem.path, error: problem.error))
        }
        for project in data.projects.data {
            let prefixes = Dictionary(project.seriesList.data.map { ($0.id, $0.prefix) }, uniquingKeysWith: { first, _ in first })
            let series = project.seriesHealth
            for conflict in series.numberConflicts {
                items.append(AdminProblem(.numberConflict(AdminNumberConflict(
                    project: project.id, projectName: project.name, series: conflict.seriesId, prefix: prefixes[conflict.seriesId] ?? "",
                    number: conflict.number, taskCount: conflict.taskIds.count))))
            }
            for conflict in series.prefixConflicts {
                items.append(AdminProblem(.prefixConflict(project: project.name, prefix: conflict.prefix)))
            }
            if series.tasksWithInvalidSeries > 0 {
                items.append(AdminProblem(.invalidSeries(project: project.name, count: series.tasksWithInvalidSeries)))
            }
            if series.unreadableSeriesFiles > 0 {
                items.append(AdminProblem(.unreadableSeries(project: project.name, count: series.unreadableSeriesFiles)))
            }
            let links = project.linkHealth
            if links.tasksWithInvalidLinks > 0 {
                items.append(AdminProblem(.invalidLinks(project: project.id, name: project.name, count: links.tasksWithInvalidLinks)))
            }
            if links.unreadableFiles > 0 {
                items.append(AdminProblem(.unreadableLinks(project: project.name, count: links.unreadableFiles)))
            }
            for cycle in links.cycles {
                let path = cycle.path.map { task -> String in
                    if let number = task.seriesNumbers.first(where: { prefixes[$0.seriesId] != nil }), let prefix = prefixes[number.seriesId] {
                        return "\(prefix)-\(number.number)"
                    }
                    return task.title
                }
                items.append(AdminProblem(.linkCycle(AdminLinkCycle(
                    projectName: project.name, typeName: cycle.typeName, path: path.joined(separator: " → ")))))
            }
        }
        return AdminProblems(items: items)
    }

    func createAgent(name: String) async throws {
        _ = try await client.rest.perform { try await $0.createAgent(body: .json(.init(username: name))).created.body.json }
    }

    func renameAgent(_ agent: AdminAgent, name: String) async throws {
        _ = try await client.rest.perform {
            try await $0.updateAgent(path: .init(id: agent.id.wire), body: .json(.init(username: name, version: agent.version))).ok.body.json
        }
    }

    func deleteAgent(_ agent: AdminAgent) async throws {
        try await client.rest.perform {
            try await $0.deleteAgent(path: .init(id: agent.id.wire), query: .init(version: agent.version)).noContent
        }
    }

    func setRights(_ agent: AdminAgent, rights: AgentRightsValue) async throws {
        _ = try await client.rest.perform {
            try await $0.updateAgent(
                path: .init(id: agent.id.wire), body: .json(.init(version: agent.version, rights: .init(value1: rights.wire)))
            ).ok.body.json
        }
    }

    /// Issues a local MCP token for the agent (the value is shown once) — the daemon checks it together with the agent id.
    func issueAgentToken(agent: UUID) async throws -> String {
        let issued = try await client.rest.perform {
            try await $0.createAgentMcpToken(
                path: .init(id: agent.uuidString.lowercased()),
                body: .json(.init(name: "Claude Code"))
            ).created.body.json
        }
        return issued.token
    }

    /// Server-only: the tokens of one agent with prefix, dates and status.
    func agentTokens(agent: UUID) async throws -> [AdminAgentToken] {
        let page = try await client.graphQL.fetch(AdminAgentTokensQuery(agentId: agent)).agentTokens
        return (page?.data ?? []).map {
            AdminAgentToken(
                id: $0.id, agentId: $0.agentId, name: $0.name, prefix: $0.prefix,
                createdAt: $0.createdAt, expiresAt: $0.expiresAt, lastUsedAt: $0.lastUsedAt, revokedAt: $0.revokedAt)
        }
    }

    /// Server-only: `POST /api/agents/{id}/tokens`; the secret is in the reply
    /// once and only its hash stays on the server.
    func createAgentToken(agent: UUID, name: String, expiresAt: Date?) async throws -> AdminIssuedAgentToken {
        let issued = try await client.rest.perform {
            try await $0.createAgentToken(
                path: .init(id: agent.uuidString.lowercased()),
                body: .json(.init(name: name, expiresAt: expiresAt))
            ).created.body.json
        }
        let info = issued.info
        guard let id = UUID(uuidString: info.id), let agentId = UUID(uuidString: info.agentId) else {
            throw TaskerAPIError.invalidResponse("Invalid agent token id")
        }
        return AdminIssuedAgentToken(
            secret: issued.token,
            info: AdminAgentToken(
                id: id, agentId: agentId, name: info.name, prefix: info.prefix,
                createdAt: info.createdAt, expiresAt: info.expiresAt, lastUsedAt: info.lastUsedAt, revokedAt: info.revokedAt))
    }

    /// Server-only: `DELETE /api/agents/{id}/tokens/{tokenId}`.
    func revokeAgentToken(agent: UUID, token: UUID) async throws {
        try await client.rest.perform {
            try await $0.revokeAgentToken(
                path: .init(id: agent.uuidString.lowercased(), tokenId: token.uuidString.lowercased())
            ).noContent
        }
    }

    func cleanup(project: UUID) async throws -> AdminCleanupResult {
        let report = try await client.rest.perform { try await $0.cleanupProject(path: .init(projectId: project.wire)).ok.body.json }
        return AdminCleanupResult(changes: report.changes.count, skipped: report.skipped || report.linksSkipReason != nil)
    }
}
