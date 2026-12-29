import Foundation
import Observation
import TaskerAPI

enum AdminPage: String, CaseIterable, Identifiable, Sendable {
    case agents
    case tokens
    case problems
    case daemon

    var id: String { rawValue }

    var titleKey: L10nKey {
        switch self {
        case .agents: .adminPageAgents
        case .tokens: .adminTokensTitle
        case .problems: .adminPageProblems
        case .daemon: .adminPageDaemon
        }
    }
}

/// Why a token action failed. `conflict` tells the dialog that the list was
/// re-read after a 409 and the draft can be reviewed before retrying.
struct AgentTokenFailure: Error, Equatable, Sendable {
    var message: String
    var conflict: Bool
}

@MainActor
@Observable
final class AdminModel {
    private(set) var phase: SettingsPhase = .loading
    private(set) var agents: [AdminAgent] = []
    private(set) var mcp: AdminMcp?
    private(set) var problems = AdminProblems()
    private(set) var mode: ProjectMode = .local
    private(set) var tokens: [AdminAgentToken] = []
    private(set) var tokensError: String?
    private(set) var busy = false

    @ObservationIgnored var localizer = Localizer(choice: .system)
    @ObservationIgnored var onNotice: ((String) -> Void)?
    @ObservationIgnored private let source: any AdminSource
    @ObservationIgnored private var loadTask: Task<Void, Never>?
    @ObservationIgnored private var generation = 0

    init(source: any AdminSource) {
        self.source = source
    }

    var problemCount: Int { problems.count }

    var activitySource: (any AgentActivitySource)? {
        (source as? GraphQLAdminSource).map { RESTAgentActivitySource(client: $0.client) }
    }

    func load() {
        generation += 1
        let current = generation
        loadTask?.cancel()
        loadTask = Task { [weak self] in await self?.fetch(current) }
    }

    func reload() async {
        generation += 1
        await fetch(generation)
    }

    func stop() {
        generation += 1
        loadTask?.cancel()
        loadTask = nil
    }

    private func fetch(_ current: Int) async {
        let newMode = await source.mode()
        guard current == generation else { return }
        mode = newMode
        do {
            let newAgents = try await source.agents()
            guard current == generation else { return }
            agents = newAgents
            if newMode == .server {
                // `workspaceMcp` and `workspaceProblems` are desktop-only
                // queries: on a server they fail and must not block agents or
                // tokens.
                mcp = nil
                problems = AdminProblems()
                let loaded = await loadTokens(for: newAgents)
                guard current == generation else { return }
                tokens = loaded.tokens
                tokensError = loaded.error
            } else {
                async let loadedMcp = source.mcp()
                async let loadedProblems = source.problems()
                let (newMcp, newProblems) = try await (loadedMcp, loadedProblems)
                guard current == generation else { return }
                mcp = newMcp
                problems = newProblems
                // Local tokens live in the MCP daemon, not on a server: never
                // ask for server agent tokens in a local folder.
                tokens = []
                tokensError = nil
            }
            phase = .ready
        } catch is CancellationError {
        } catch {
            guard current == generation else { return }
            if phase != .ready { phase = .failed(localizer.message(for: error)) }
        }
    }

    private func loadTokens(for agents: [AdminAgent]) async -> (tokens: [AdminAgentToken], error: String?) {
        var result: [AdminAgentToken] = []
        var failure: String?
        for agent in agents {
            if Task.isCancelled { return ([], nil) }
            do {
                result.append(contentsOf: try await source.agentTokens(agent: agent.id))
            } catch is CancellationError {
                return ([], nil)
            } catch {
                if failure == nil { failure = ServerErrorText.describe(error, l: localizer) }
            }
        }
        result.sort { $0.createdAt > $1.createdAt }
        return (result, failure)
    }

    func agentName(for id: UUID) -> String {
        agents.first { $0.id == id }?.name ?? id.uuidString.lowercased()
    }

    func createAgent(_ name: String) async -> String? {
        await run(.adminAgentCreated, name) { try await source.createAgent(name: name) }
    }

    func renameAgent(_ agent: AdminAgent, to name: String) async -> String? {
        await run(.adminAgentRenamed, name) { try await source.renameAgent(agent, name: name) }
    }

    func deleteAgent(_ agent: AdminAgent) async -> String? {
        await run(.adminAgentDeleted, agent.name) { try await source.deleteAgent(agent) }
    }

    func setRights(_ agent: AdminAgent, _ rights: AgentRightsValue) async -> String? {
        await run(.adminRightsSaved, agent.name) { try await source.setRights(agent, rights: rights) }
    }

    /// Issues a local MCP token for the agent and returns the ready `claude mcp add` command (the token is shown once).
    func connectCommand(_ agent: AdminAgent) async -> String? {
        guard let mcp else { return nil }
        do {
            let token = try await source.issueAgentToken(agent: agent.id)
            return mcp.command(agent: agent.id, token: token)
        } catch {
            onNotice?(SettingsModel.failure(error, l: localizer))
            return nil
        }
    }

    /// Issues a server agent token. The secret is only in the returned value;
    /// the model stores the token metadata and reloads the list.
    func issueAgentToken(agent: UUID, name: String, expiresAt: Date?) async -> Result<AdminIssuedAgentToken, AgentTokenFailure> {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            return .failure(AgentTokenFailure(message: localizer.string(.agentTokensNameRequired), conflict: false))
        }
        do {
            let issued = try await source.createAgentToken(agent: agent, name: trimmed, expiresAt: expiresAt)
            await reload()
            return .success(issued)
        } catch {
            let conflict = ServerErrorText.isConflict(error)
            if conflict { await reload() }
            return .failure(AgentTokenFailure(message: tokenFailure(error, operation: .issue), conflict: conflict))
        }
    }

    /// Revokes a server agent token. A 409 re-reads the list; the dialog stays
    /// open with the error so the user can confirm again.
    func revokeAgentToken(_ token: AdminAgentToken) async -> String? {
        do {
            try await source.revokeAgentToken(agent: token.agentId, token: token.id)
            onNotice?(localizer.string(.adminTokenRevokedMessage, token.name))
            await reload()
            return nil
        } catch {
            if ServerErrorText.isConflict(error) { await reload() }
            return tokenFailure(error, operation: .revoke)
        }
    }

    private enum TokenOperation {
        case issue
        case revoke
    }

    private func tokenFailure(_ error: any Error, operation: TokenOperation) -> String {
        if case TaskerAPIError.forbidden = error {
            return operation == .issue
                ? localizer.string(.agentTokensErrorForbidden)
                : localizer.string(.agentTokensRevokeFailed, localizer.string(.serverErrorForbidden))
        }
        if ServerErrorText.isConflict(error) {
            return localizer.string(.agentTokensErrorConflict)
        }
        let detail = ServerErrorText.describe(error, l: localizer)
        return operation == .issue
            ? localizer.string(.agentTokensIssueFailed, detail)
            : localizer.string(.agentTokensRevokeFailed, detail)
    }

    func cleanInvalidLinks(project: UUID) async -> String? {
        guard !busy else { return nil }
        busy = true
        defer { busy = false }
        let result: AdminCleanupResult
        do {
            result = try await source.cleanup(project: project)
        } catch {
            return SettingsModel.failure(error, l: localizer)
        }
        onNotice?(
            result.skipped
                ? localizer.string(.adminCleanupSkipped)
                : result.changes == 0 ? localizer.string(.adminCleanupNothing) : localizer.string(.adminCleanupDone, String(result.changes)))
        await reload()
        return nil
    }

    private func run(_ notice: L10nKey, _ argument: String, _ action: () async throws -> Void) async -> String? {
        guard !busy else { return nil }
        busy = true
        defer { busy = false }
        do {
            try await action()
        } catch {
            return SettingsModel.failure(error, l: localizer)
        }
        onNotice?(localizer.string(notice, argument))
        await reload()
        return nil
    }
}
