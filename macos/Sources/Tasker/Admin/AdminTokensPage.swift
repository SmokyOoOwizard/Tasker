import AppKit
import SwiftUI

/// Agent tokens of the current server. A local folder only explains that
/// tokens live on a server — the model never asks `agentTokens` there.
struct AdminTokensPage: View {
    let model: AdminModel
    let serverName: String
    @Environment(\.localizer) private var l
    @State private var sheet: TokenSheet?
    @State private var issued: AdminIssuedAgentToken?

    private enum TokenSheet: Identifiable {
        case issue
        case revoke(AdminAgentToken)

        var id: String {
            switch self {
            case .issue: "issue"
            case .revoke(let token): "revoke-\(token.id.uuidString)"
            }
        }
    }

    var body: some View {
        Group {
            if model.phase != .ready {
                switch model.phase {
                case .loading:
                    LiveMessageView(text: l.string(.settingsLoading))
                case .failed(let message):
                    LiveMessageView(text: l.string(.settingsLoadFailed, message))
                case .ready:
                    EmptyView()
                }
            } else if model.mode == .server {
                serverPage
            } else {
                localPage
            }
        }
        // The secret is shown once: leaving the page forgets it.
        .onDisappear { issued = nil }
    }

    private var serverPage: some View {
        SettingsPageFrame(title: .adminTokensTitle, lead: l.string(.agentTokensPageLead, serverName)) {
            VStack(alignment: .leading, spacing: DesignSpacing.gap10) {
                if let issued {
                    issuedCard(issued)
                }
                SettingsCard {
                    HStack(spacing: DesignSpacing.gap6) {
                        Text(l.string(.agentTokensSection))
                            .font(.designEmphasis(DesignTypography.baseSize))
                        SettingsChip(text: String(model.tokens.count))
                        Spacer(minLength: 0)
                        Button {
                            sheet = .issue
                        } label: {
                            HStack(spacing: 4) {
                                MockupIconView(icon: .plus, size: 10)
                                Text(l.string(.agentTokensIssue))
                            }
                        }
                        .controlSize(.small)
                        .disabled(model.agents.isEmpty)
                    }
                    Text(l.string(.agentTokensIntro))
                        .font(.design(DesignTypography.smallSize))
                        .foregroundStyle(DesignColor.mut.color)
                        .fixedSize(horizontal: false, vertical: true)
                    if let error = model.tokensError {
                        HStack(alignment: .firstTextBaseline, spacing: DesignSpacing.gap8) {
                            Text(error)
                                .foregroundStyle(DesignColor.red.color)
                                .fixedSize(horizontal: false, vertical: true)
                            Spacer(minLength: 0)
                            Button(l.string(.serversRetry)) {
                                Task { await model.reload() }
                            }
                            .controlSize(.small)
                        }
                    }
                    if model.agents.isEmpty {
                        Text(l.string(.agentTokensNoAgents))
                            .foregroundStyle(DesignColor.mut.color)
                            .padding(.vertical, 9)
                    } else if model.tokens.isEmpty {
                        Text(l.string(.adminTokensEmpty))
                            .foregroundStyle(DesignColor.mut.color)
                            .padding(.vertical, 9)
                    } else {
                        VStack(spacing: 0) {
                            ForEach(model.tokens) { token in
                                tokenRow(token)
                            }
                        }
                    }
                }
            }
        }
        .sheet(item: $sheet) { route in
            switch route {
            case .issue:
                AgentTokenIssueSheet(
                    model: model,
                    close: { sheet = nil },
                    onIssued: { result in
                        issued = result
                        sheet = nil
                    })
            case .revoke(let token):
                AgentTokenRevokeSheet(model: model, token: token, close: { sheet = nil })
            }
        }
    }

    private var localPage: some View {
        SettingsPageFrame(title: .adminTokensTitle, lead: l.string(.agentTokensLocalLead)) {
            SettingsCard {
                HStack(spacing: DesignSpacing.gap6) {
                    Text(l.string(.agentTokensSection))
                        .font(.designEmphasis(DesignTypography.baseSize))
                    SettingsChip(text: "0")
                    Spacer(minLength: 0)
                }
                Text(l.string(.adminTokensServerOnly))
                    .foregroundStyle(DesignColor.mut.color)
                    .padding(.vertical, 9)
            }
        }
    }

    private func issuedCard(_ issued: AdminIssuedAgentToken) -> some View {
        SettingsCard(tint: DesignColor.acc.color.opacity(0.5)) {
            Text(l.string(.webAgentsTokenIssuedTitle, issued.name))
                .font(.designEmphasis(DesignTypography.baseSize))
            Text(l.string(.webAgentsTokenCopyNow))
                .font(.design(DesignTypography.smallSize))
                .foregroundStyle(DesignColor.mut.color)
                .fixedSize(horizontal: false, vertical: true)
            HStack(spacing: DesignSpacing.gap8) {
                Text(verbatim: issued.secret)
                    .font(.design(DesignTypography.smallSize, mono: true))
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .textSelection(.enabled)
                    .padding(.horizontal, 8)
                    .padding(.vertical, 4)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(DesignColor.bg.color, in: RoundedRectangle(cornerRadius: DesignRadius.control))
                    .overlay(
                        RoundedRectangle(cornerRadius: DesignRadius.control)
                            .strokeBorder(DesignColor.line2.color, lineWidth: DesignLayout.borderWidth))
                Button(l.string(.webAgentsCopy)) { copy(issued.secret) }
                    .controlSize(.small)
            }
            HStack {
                Spacer(minLength: 0)
                Button(l.string(.agentTokensDone)) { self.issued = nil }
                    .controlSize(.small)
            }
        }
    }

    private func tokenRow(_ token: AdminAgentToken) -> some View {
        let status = token.status()
        var parts = ["\(token.prefix)…", statusText(status)]
        if status == .active {
            parts.append(
                token.expiresAt.map { l.string(.webAgentsTokenValidUntil, l.longDate($0)) }
                    ?? l.string(.agentTokensNoExpiry))
        }
        return SettingsRow {
            Text(verbatim: "\(model.agentName(for: token.agentId)) · \(token.name)")
        } meta: {
            VStack(alignment: .leading, spacing: 2) {
                Text(verbatim: parts.joined(separator: " · "))
                Text(verbatim: l.longDate(token.createdAt))
            }
        } actions: {
            if token.canRevoke() {
                Button(l.string(.webAgentsRevokeToken)) {
                    sheet = .revoke(token)
                }
                .controlSize(.small)
            }
        }
    }

    private func statusText(_ status: AdminAgentTokenStatus) -> String {
        switch status {
        case .active: l.string(.adminTokenActive)
        case .expired: l.string(.adminTokenExpired)
        case .revoked: l.string(.adminTokenRevoked)
        }
    }

    private func copy(_ text: String) {
        let board = NSPasteboard.general
        board.clearContents()
        board.setString(text, forType: .string)
        model.onNotice?(l.string(.agentTokensCopied))
    }
}

private struct AgentTokenIssueSheet: View {
    let model: AdminModel
    let close: () -> Void
    let onIssued: (AdminIssuedAgentToken) -> Void
    @Environment(\.localizer) private var l
    @State private var agentID: UUID?
    @State private var name = ""
    @State private var lifetime: AgentTokenLifetime = .days90
    @State private var error: String?
    @State private var busy = false

    private var trimmedName: String { name.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var canSave: Bool { agentID != nil && !trimmedName.isEmpty }

    var body: some View {
        SettingsSheet(
            title: l.string(.agentTokensIssue), width: 460, error: error,
            saveTitle: l.string(.agentTokensIssue), canSave: canSave, busy: busy,
            cancel: close, save: save
        ) {
            VStack(alignment: .leading, spacing: DesignSpacing.gap10) {
                SettingsLabeled(title: l.string(.agentTokensAgent)) {
                    Picker(l.string(.agentTokensAgent), selection: $agentID) {
                        ForEach(model.agents) { agent in
                            Text(agent.name).tag(Optional(agent.id))
                        }
                    }
                    .labelsHidden()
                }
                SettingsLabeled(title: l.string(.adminTokenNameLabel)) {
                    TextField(
                        l.string(.adminTokenNameLabel), text: $name,
                        prompt: Text(l.string(.webAgentsTokenNamePlaceholder))
                    )
                    .labelsHidden()
                    .textFieldStyle(.roundedBorder)
                }
                SettingsLabeled(title: l.string(.webAgentsLifetimeLabel)) {
                    Picker(l.string(.webAgentsLifetimeLabel), selection: $lifetime) {
                        ForEach(AgentTokenLifetime.allCases) { option in
                            Text(l.string(option.titleKey)).tag(option)
                        }
                    }
                    .labelsHidden()
                }
                if model.agents.isEmpty {
                    Text(l.string(.agentTokensNoAgents))
                        .foregroundStyle(DesignColor.mut.color)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
        }
        .task {
            if agentID == nil { agentID = model.agents.first?.id }
        }
    }

    private func save() {
        guard let agentID, canSave, !busy else { return }
        busy = true
        error = nil
        let expiresAt = lifetime.expiresAt(from: Date())
        Task {
            let result = await model.issueAgentToken(agent: agentID, name: trimmedName, expiresAt: expiresAt)
            busy = false
            switch result {
            case .success(let issued):
                onIssued(issued)
            case .failure(let failure):
                // The dialog stays open: agent, name and lifetime drafts stay
                // as they were, and after a 409 the list has been re-read.
                error = failure.message
            }
        }
    }
}

private struct AgentTokenRevokeSheet: View {
    let model: AdminModel
    let token: AdminAgentToken
    let close: () -> Void
    @Environment(\.localizer) private var l
    @State private var error: String?
    @State private var busy = false

    var body: some View {
        SettingsSheet(
            title: l.string(.agentTokensRevokeTitle), error: error,
            saveTitle: l.string(.webAgentsRevokeToken), busy: busy, destructive: true,
            cancel: close, save: revoke
        ) {
            Text(l.string(.webAgentsConfirmRevoke, token.name))
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    private func revoke() {
        guard !busy else { return }
        busy = true
        error = nil
        Task {
            let failure = await model.revokeAgentToken(token)
            busy = false
            if let failure {
                error = failure
            } else {
                close()
            }
        }
    }
}
