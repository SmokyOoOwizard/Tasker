import Foundation
import Testing
import TaskerAPI
@testable import Tasker

private func agentToken(
    agent: UUID,
    name: String,
    prefix: String = "tsk_test",
    createdAt: Date,
    expiresAt: Date? = nil,
    revokedAt: Date? = nil
) -> AdminAgentToken {
    AdminAgentToken(
        id: UUID(), agentId: agent, name: name, prefix: prefix,
        createdAt: createdAt, expiresAt: expiresAt, lastUsedAt: nil, revokedAt: revokedAt)
}

@Suite @MainActor struct AgentTokensTests {
    @Test func serverLoadsTokensOfAllAgentsNewestFirst() async {
        let source = StubAdminSource()
        source.modeValue = .server
        let alpha = AdminAgent(id: UUID(), name: "alpha", version: "1")
        let beta = AdminAgent(id: UUID(), name: "beta", version: "1")
        source.agentsValue = [alpha, beta]
        let older = agentToken(agent: alpha.id, name: "laptop", createdAt: Date(timeIntervalSince1970: 100))
        let newer = agentToken(agent: beta.id, name: "ci", createdAt: Date(timeIntervalSince1970: 200))
        source.tokensByAgent = [alpha.id: [older], beta.id: [newer]]
        let model = AdminModel(source: source)
        let l = Localizer(choice: .ru)
        model.localizer = l

        await model.reload()

        #expect(model.phase == .ready)
        #expect(model.mode == .server)
        #expect(model.tokens.map(\.id) == [newer.id, older.id])
        #expect(model.tokensError == nil)
        #expect(model.agentName(for: alpha.id) == "alpha")
        #expect(source.tokenListCalls == 2)
        #expect(source.mcpCalls == 0)
        #expect(source.problemsCalls == 0)
    }

    @Test func localModeNeverAsksForAgentTokens() async {
        let source = StubAdminSource()
        source.modeValue = .local
        let agent = AdminAgent(id: UUID(), name: "alpha", version: "1")
        source.agentsValue = [agent]
        source.tokensByAgent = [agent.id: [agentToken(agent: agent.id, name: "laptop", createdAt: Date())]]
        let model = AdminModel(source: source)

        await model.reload()

        #expect(model.phase == .ready)
        #expect(model.mode == .local)
        #expect(model.tokens.isEmpty)
        #expect(model.tokensError == nil)
        #expect(source.tokenListCalls == 0)
        #expect(source.calls.filter { $0.hasPrefix("tokens ") }.isEmpty)
        #expect(source.mcpCalls == 1)
        #expect(source.problemsCalls == 1)
    }

    @Test func secretIsReturnedOnceAndListIsReloaded() async {
        let source = StubAdminSource()
        source.modeValue = .server
        let agent = AdminAgent(id: UUID(), name: "alpha", version: "1")
        source.agentsValue = [agent]
        source.issuedSecret = "tsk_once_secret"
        let model = AdminModel(source: source)
        await model.reload()
        let expiresAt = Date(timeIntervalSince1970: 2_000_000_000)

        let result = await model.issueAgentToken(agent: agent.id, name: "  laptop  ", expiresAt: expiresAt)

        guard case .success(let issued) = result else {
            Issue.record("expected the token to be issued")
            return
        }
        #expect(issued.secret == "tsk_once_secret")
        #expect(issued.info.name == "laptop")
        #expect(issued.info.expiresAt == expiresAt)
        #expect(model.tokens.contains { $0.id == issued.info.id })
        #expect(source.calls.contains("createToken \(agent.id.uuidString.lowercased()) laptop"))
        #expect(source.tokenListCalls == 2)
    }

    @Test func emptyNameIsRejectedBeforeTheRequestAndDraftStaysUsable() async {
        let source = StubAdminSource()
        source.modeValue = .server
        let agent = AdminAgent(id: UUID(), name: "alpha", version: "1")
        source.agentsValue = [agent]
        let model = AdminModel(source: source)
        let l = Localizer(choice: .ru)
        model.localizer = l
        await model.reload()

        let result = await model.issueAgentToken(agent: agent.id, name: "   ", expiresAt: nil)

        guard case .failure(let failure) = result else {
            Issue.record("expected an empty token name to be refused")
            return
        }
        #expect(failure.message == l.string(.agentTokensNameRequired))
        #expect(!failure.conflict)
        #expect(source.tokenListCalls == 1)
        #expect(!source.calls.contains { $0.hasPrefix("createToken ") })
    }

    @Test func forbiddenAndRateLimitIssueErrorsKeepTheList() async {
        let source = StubAdminSource()
        source.modeValue = .server
        let agent = AdminAgent(id: UUID(), name: "alpha", version: "1")
        source.agentsValue = [agent]
        let existing = agentToken(agent: agent.id, name: "old", createdAt: Date(timeIntervalSince1970: 100))
        source.tokensByAgent = [agent.id: [existing]]
        let model = AdminModel(source: source)
        let l = Localizer(choice: .ru)
        model.localizer = l
        await model.reload()

        source.createTokenFailure = .forbidden(Refusal(code: "user.adminOnly", message: "x"))
        let forbidden = await model.issueAgentToken(agent: agent.id, name: "laptop", expiresAt: nil)
        guard case .failure(let forbiddenFailure) = forbidden else {
            Issue.record("expected a forbidden failure")
            return
        }
        #expect(forbiddenFailure.message == l.string(.agentTokensErrorForbidden))
        #expect(!forbiddenFailure.conflict)
        #expect(source.tokenListCalls == 1)
        #expect(model.tokens.map(\.id) == [existing.id])

        source.createTokenFailure = .server(status: 429, refusal: Refusal(code: "auth.tooManyAttempts", message: "x"))
        let limited = await model.issueAgentToken(agent: agent.id, name: "laptop", expiresAt: nil)
        guard case .failure(let limitedFailure) = limited else {
            Issue.record("expected a rate-limit failure")
            return
        }
        #expect(limitedFailure.message == l.string(.agentTokensIssueFailed, l.string(.serverErrorTooMany)))
        #expect(!limitedFailure.conflict)
        #expect(source.tokenListCalls == 1)
    }

    @Test func conflictReloadsTheTokenList() async {
        let source = StubAdminSource()
        source.modeValue = .server
        let agent = AdminAgent(id: UUID(), name: "alpha", version: "1")
        source.agentsValue = [agent]
        let before = agentToken(agent: agent.id, name: "old", createdAt: Date(timeIntervalSince1970: 100))
        source.tokensByAgent = [agent.id: [before]]
        let model = AdminModel(source: source)
        let l = Localizer(choice: .ru)
        model.localizer = l
        await model.reload()

        // The agent changed on the server between loading the list and issuing.
        let fresh = agentToken(agent: agent.id, name: "fresh", createdAt: Date(timeIntervalSince1970: 200))
        source.tokensByAgent = [agent.id: [fresh, before]]
        source.createTokenFailure = .conflict(Conflict(kind: .modified, refusal: Refusal(code: "entity.modified", message: "x")))

        let result = await model.issueAgentToken(agent: agent.id, name: "draft-name", expiresAt: nil)

        guard case .failure(let failure) = result else {
            Issue.record("expected a conflict failure")
            return
        }
        #expect(failure.conflict)
        #expect(failure.message == l.string(.agentTokensErrorConflict))
        #expect(model.tokens.map(\.id) == [fresh.id, before.id])
        #expect(source.tokenListCalls == 2)
        #expect(source.calls.contains("createToken \(agent.id.uuidString.lowercased()) draft-name"))
    }

    @Test func revokeReloadsAndNotifies() async {
        let source = StubAdminSource()
        source.modeValue = .server
        let agent = AdminAgent(id: UUID(), name: "alpha", version: "1")
        source.agentsValue = [agent]
        let token = agentToken(agent: agent.id, name: "laptop", createdAt: Date(timeIntervalSince1970: 100))
        source.tokensByAgent = [agent.id: [token]]
        let model = AdminModel(source: source)
        var notices: [String] = []
        let l = Localizer(choice: .ru)
        model.localizer = l
        model.onNotice = { notices.append($0) }
        await model.reload()

        let failure = await model.revokeAgentToken(token)

        #expect(failure == nil)
        #expect(notices == [l.string(.adminTokenRevokedMessage, "laptop")])
        #expect(model.tokens.first?.revokedAt != nil)
        #expect(model.tokens.first?.status() == .revoked)
        #expect(source.tokenListCalls == 2)
    }

    @Test func revokeForbiddenKeepsTheDialogOpenAndConflictReloads() async {
        let source = StubAdminSource()
        source.modeValue = .server
        let agent = AdminAgent(id: UUID(), name: "alpha", version: "1")
        source.agentsValue = [agent]
        let token = agentToken(agent: agent.id, name: "laptop", createdAt: Date(timeIntervalSince1970: 100))
        source.tokensByAgent = [agent.id: [token]]
        let model = AdminModel(source: source)
        let l = Localizer(choice: .ru)
        model.localizer = l
        await model.reload()

        source.revokeTokenFailure = .forbidden(Refusal(code: "user.adminOnly", message: "x"))
        let forbidden = await model.revokeAgentToken(token)
        #expect(forbidden == l.string(.agentTokensRevokeFailed, l.string(.serverErrorForbidden)))
        #expect(source.tokenListCalls == 1)
        #expect(model.tokens.first?.revokedAt == nil)

        source.revokeTokenFailure = .conflict(Conflict(kind: .modified, refusal: Refusal(code: "entity.modified", message: "x")))
        let conflict = await model.revokeAgentToken(token)
        #expect(conflict == l.string(.agentTokensErrorConflict))
        #expect(source.tokenListCalls == 2)
    }

    @Test func tokenLoadFailureKeepsAgentsAndShowsTheError() async {
        let source = StubAdminSource()
        source.modeValue = .server
        let agent = AdminAgent(id: UUID(), name: "alpha", version: "1")
        source.agentsValue = [agent]
        source.tokenListFailure = .forbidden(Refusal(code: "user.adminOnly", message: "x"))
        let model = AdminModel(source: source)
        let l = Localizer(choice: .ru)
        model.localizer = l

        await model.reload()

        #expect(model.phase == .ready)
        #expect(model.agents.map(\.name) == ["alpha"])
        #expect(model.tokens.isEmpty)
        #expect(model.tokensError == l.string(.serverErrorForbidden))
    }

    @Test func lifetimesAreIndefiniteOr30And90And365Days() {
        let now = Date(timeIntervalSince1970: 1_000_000)
        #expect(AgentTokenLifetime.allCases.map(\.id) == ["none", "30", "90", "365"])
        #expect(AgentTokenLifetime.allCases.map(\.days) == [nil, 30, 90, 365])
        #expect(AgentTokenLifetime.none.expiresAt(from: now) == nil)
        #expect(AgentTokenLifetime.days30.expiresAt(from: now) == now.addingTimeInterval(30 * 86_400))
        #expect(AgentTokenLifetime.days90.expiresAt(from: now) == now.addingTimeInterval(90 * 86_400))
        #expect(AgentTokenLifetime.year.expiresAt(from: now) == now.addingTimeInterval(365 * 86_400))
    }

    @Test func tokenStatusAndRevocabilityFollowDates() {
        let agent = UUID()
        let now = Date(timeIntervalSince1970: 1_000)
        let active = agentToken(agent: agent, name: "active", createdAt: Date(timeIntervalSince1970: 0), expiresAt: Date(timeIntervalSince1970: 2_000))
        let expired = agentToken(agent: agent, name: "expired", createdAt: Date(timeIntervalSince1970: 0), expiresAt: Date(timeIntervalSince1970: 900))
        let revoked = agentToken(agent: agent, name: "revoked", createdAt: Date(timeIntervalSince1970: 0), revokedAt: Date(timeIntervalSince1970: 950))
        let indefinite = agentToken(agent: agent, name: "forever", createdAt: Date(timeIntervalSince1970: 0))

        #expect(active.status(at: now) == .active)
        #expect(active.canRevoke(at: now))
        #expect(expired.status(at: now) == .expired)
        #expect(!expired.canRevoke(at: now))
        #expect(revoked.status(at: now) == .revoked)
        #expect(!revoked.canRevoke(at: now))
        #expect(indefinite.status(at: now) == .active)
    }
}
