import SwiftUI

struct WorkspaceGate<Content: View>: View {
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(WorkspaceTabSession.self) private var session
    @Environment(\.workspaceWindow) private var window
    @Environment(DaemonConnection.self) private var connection
    @Environment(ServerConnectionModel.self) private var server
    @Environment(\.openSettings) private var openSettings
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

    /// Server tabs do not wait for the local daemon: they need the server
    /// connection, and a missing / changed server address is fixed in Settings.
    @ViewBuilder
    private func serverGate(_ path: String) -> some View {
        if server.isSignedIn, let baseURL = server.baseURL, ServerProviderPath.matches(path, baseURL: baseURL) {
            content()
                .id(session.id)
        } else if let baseURL = server.baseURL, ServerProviderPath.matches(path, baseURL: baseURL) {
            if server.isBusy || server.phase == .connecting {
                message(l.string(.liveConnecting))
            } else if let error = server.errorMessage {
                message(error) {
                    Button(l.string(.appSettingsServerRetry)) { Task { await server.retry() } }
                    Button(l.string(.appSettingsServerOpenSettings)) { openSettings() }
                }
            } else {
                message(l.string(.appSettingsServerSignInRequired)) {
                    Button(l.string(.appSettingsServerOpenSettings)) { openSettings() }
                }
            }
        } else {
            message(l.string(.appSettingsServerUnavailable)) {
                Button(l.string(.appSettingsServerOpenSettings)) { openSettings() }
            }
        }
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
