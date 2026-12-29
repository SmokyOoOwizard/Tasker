import SwiftUI

struct WorkspaceGate<Content: View>: View {
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(WorkspaceTabSession.self) private var session
    @Environment(\.workspaceWindow) private var window
    @Environment(DaemonConnection.self) private var connection
    @Environment(ServersModel.self) private var servers
    @Environment(ServerUIModel.self) private var serverUI
    @Environment(\.localizer) private var l
    @ViewBuilder var content: () -> Content

    var body: some View {
        if let path = session.path {
            if ServerProviderPath.isServer(path) {
                serverGate(path)
            } else {
                localGate(path)
            }
        } else {
            message(l.string(.workspaceNoneOpen)) {
                Button(l.string(.workspaceOpen)) {
                    Task { await workspaces.openFolder(l, window: window) }
                }
            }
        }
    }

    @ViewBuilder
    private func localGate(_ path: String) -> some View {
        switch WorkspaceTabStatus(path: path, in: connection.state.status) {
        case .open:
            content()
                .id(session.id)
        case .opening:
            message(l.string(.workspaceOpening))
        case .failed(let error):
            message(l.string(.workspaceFailed, error))
        case .absent:
            message(l.string(.workspaceAbsent)) {
                Button(l.string(.workspaceConnect)) {
                    Task { await workspaces.reconnect(path) }
                }
            }
        }
    }

    /// Server tabs do not wait for the local daemon: they need only their own
    /// server. Sign-in, an expired session and an unreachable server are shown
    /// inside the server tab itself; local tabs keep working.
    @ViewBuilder
    private func serverGate(_ path: String) -> some View {
        if let server = servers.server(forPath: path) {
            switch server.status {
            case .signedIn:
                content()
                    .id(session.id)
            case .connecting:
                message(l.string(.liveConnecting))
            case .needsSignIn:
                gate(title: l.string(.serversGateLoginTitle), text: l.string(.serversGateLoginBody, server.name)) {
                    loginActions(server)
                }
            case .expired:
                gate(title: l.string(.serversGateExpiredTitle), text: l.string(.serversGateExpiredBody, server.name)) {
                    loginActions(server)
                }
            case .unavailable:
                gate(
                    title: l.string(.serversGateUnavailableTitle),
                    text: l.string(.serversGateUnavailableBody, server.baseURL.absoluteString)
                ) {
                    retryActions(server)
                }
            }
        } else {
            gate(title: l.string(.serversGateUnavailableTitle), text: l.string(.serversGateMissingBody)) {
                serversAction
            }
        }
    }

    @ViewBuilder
    private func loginActions(_ server: ServerConnectionModel) -> some View {
        Button(l.string(.serversSignIn)) { serverUI.signIn(server.id, in: window) }
            .buttonStyle(.borderedProminent)
        serversAction
    }

    @ViewBuilder
    private func retryActions(_ server: ServerConnectionModel) -> some View {
        Button(l.string(.serversRetry)) { Task { await server.retry() } }
            .buttonStyle(.borderedProminent)
        serversAction
    }

    private var serversAction: some View {
        Button(l.string(.serversGateServers)) { serverUI.showServers(in: window) }
    }

    private func gate<Actions: View>(title: String, text: String, @ViewBuilder actions: () -> Actions) -> some View {
        VStack(spacing: DesignSpacing.gap10) {
            Image(systemName: "server.rack")
                .font(.system(size: 18))
                .foregroundStyle(DesignColor.mut.color)
                .frame(width: 44, height: 44)
                .background(DesignColor.panel.color, in: RoundedRectangle(cornerRadius: DesignRadius.badge))
                .overlay(
                    RoundedRectangle(cornerRadius: DesignRadius.badge)
                        .strokeBorder(DesignColor.line2.color, lineWidth: DesignLayout.borderWidth)
                )
            Text(title)
                .font(.design(DesignTypography.titleSize, weight: DesignTypography.semiboldWeight))
                .foregroundStyle(DesignColor.tx.color)
            Text(text)
                .font(.design(DesignTypography.baseSize))
                .foregroundStyle(DesignColor.mut.color)
                .multilineTextAlignment(.center)
                .fixedSize(horizontal: false, vertical: true)
            actions()
        }
        .frame(maxWidth: 520)
        .padding(DesignSpacing.pagePadX)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private func message(_ text: String) -> some View {
        message(text) { EmptyView() }
    }

    private func message<Actions: View>(_ text: String, @ViewBuilder actions: () -> Actions) -> some View {
        VStack(spacing: DesignSpacing.gap10) {
            Text(text)
                .font(.design(DesignTypography.baseSize))
                .foregroundStyle(DesignColor.mut.color)
            actions()
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

struct WorkspaceFailureBanner: View {
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(\.localizer) private var l

    var body: some View {
        if let failure = workspaces.failure {
            HStack(spacing: DesignSpacing.gap8) {
                Text(l.string(.workspaceAddFailed, failure))
                    .lineLimit(2)
                Spacer(minLength: 0)
                Button {
                    workspaces.dismissFailure()
                } label: {
                    Image(systemName: "xmark")
                        .font(.system(size: 9, weight: .semibold))
                }
                .buttonStyle(.plain)
                .help(l.string(.commonDismiss))
            }
            .font(.design(DesignTypography.smallSize))
            .foregroundStyle(DesignColor.red.color)
            .padding(.horizontal, DesignSpacing.pagePadX)
            .padding(.vertical, DesignSpacing.gap6)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(DesignColor.accbg.color)
        }
    }
}
