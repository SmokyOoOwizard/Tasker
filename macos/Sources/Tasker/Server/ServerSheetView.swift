import SwiftUI

/// The Servers sheet: the server list and, inside it, the connection wizard.
/// Presented from the "+" button in the tab strip, the project menu and the
/// server tab's gate — not from App Settings.
struct ServerSheetView: View {
    @Environment(ServersModel.self) private var servers
    @Environment(ServerUIModel.self) private var ui

    var body: some View {
        Group {
            switch ui.sheet ?? .list {
            case .list:
                ServersListView()
            case .add, .edit, .signIn:
                ServerWizardView(route: ui.sheet ?? .add)
                    .id(ui.sheet?.id ?? ServerSheetRoute.add.id)
            }
        }
        .frame(width: 680)
        .frame(minHeight: 360, maxHeight: 640)
        .background(DesignColor.panel.color)
    }
}

private struct ServersListView: View {
    @Environment(ServersModel.self) private var servers
    @Environment(ServerUIModel.self) private var ui
    @Environment(\.workspaceWindow) private var window
    @Environment(\.localizer) private var l

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .top, spacing: DesignSpacing.gap10) {
                VStack(alignment: .leading, spacing: 4) {
                    Text(l.string(.serversTitle))
                        .font(.design(DesignTypography.titleSize, weight: DesignTypography.semiboldWeight))
                    Text(l.string(.serversLead))
                        .font(.design(DesignTypography.smallSize))
                        .foregroundStyle(DesignColor.mut.color)
                        .fixedSize(horizontal: false, vertical: true)
                }
                Spacer(minLength: 0)
                Button {
                    ui.addServer(in: window)
                } label: {
                    Label(l.string(.serversAdd), systemImage: "plus")
                }
                .buttonStyle(.borderedProminent)
                .controlSize(.small)
            }
            .padding(.horizontal, DesignSpacing.pagePadX)
            .padding(.top, 16)
            .padding(.bottom, 10)

            DesignDivider()

            ScrollView {
                VStack(alignment: .leading, spacing: DesignSpacing.gap10) {
                    if servers.connections.isEmpty {
                        Text(l.string(.serversEmpty))
                            .font(.design(DesignTypography.smallSize))
                            .foregroundStyle(DesignColor.mut.color)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .padding(.vertical, DesignSpacing.gap6)
                    } else {
                        ForEach(servers.connections, id: \.id) { server in
                            ServerRow(server: server)
                        }
                    }
                    Text(l.string(.serversDeleteHint))
                        .font(.design(DesignTypography.captionSize))
                        .foregroundStyle(DesignColor.dim.color)
                        .fixedSize(horizontal: false, vertical: true)
                }
                .padding(.horizontal, DesignSpacing.pagePadX)
                .padding(.vertical, 12)
            }

            DesignDivider()

            HStack {
                Spacer(minLength: 0)
                Button(l.string(.serversDone)) { ui.close() }
            }
            .padding(.horizontal, DesignSpacing.pagePadX)
            .padding(.vertical, 10)
        }
    }
}

private struct ServerRow: View {
    let server: ServerConnectionModel
    @Environment(ServersModel.self) private var servers
    @Environment(ServerUIModel.self) private var ui
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(\.workspaceWindow) private var window
    @Environment(\.localizer) private var l
    @State private var confirmingDelete = false

    var body: some View {
        VStack(alignment: .leading, spacing: DesignSpacing.gap8) {
            HStack(alignment: .top, spacing: DesignSpacing.gap10) {
                Image(systemName: "server.rack")
                    .font(.system(size: 15))
                    .foregroundStyle(DesignColor.acc.color)
                    .frame(width: 32, height: 32)
                    .background(DesignColor.accbg.color, in: RoundedRectangle(cornerRadius: DesignRadius.badge))
                VStack(alignment: .leading, spacing: 2) {
                    Text(server.name)
                        .font(.designEmphasis(DesignTypography.baseSize))
                        .lineLimit(1)
                    Text(server.baseURL.absoluteString)
                        .font(.design(DesignTypography.captionSize, mono: true))
                        .foregroundStyle(DesignColor.dim.color)
                        .lineLimit(1)
                        .textSelection(.enabled)
                }
                Spacer(minLength: 0)
                VStack(alignment: .trailing, spacing: 3) {
                    ServerStatusChip(status: server.status)
                    if let account = server.account {
                        Text(account.email ?? account.username)
                            .font(.design(DesignTypography.captionSize))
                            .foregroundStyle(DesignColor.mut.color)
                            .lineLimit(1)
                    }
                }
            }
            HStack(spacing: DesignSpacing.gap6) {
                actions
            }
        }
        .padding(12)
        .background(DesignColor.bg.color, in: RoundedRectangle(cornerRadius: DesignRadius.panel))
        .overlay(
            RoundedRectangle(cornerRadius: DesignRadius.panel)
                .strokeBorder(DesignColor.line.color, lineWidth: DesignLayout.borderWidth)
        )
        .alert(l.string(.serversDeleteTitle, server.name), isPresented: $confirmingDelete) {
            Button(l.string(.serversDelete), role: .destructive) {
                Task { await servers.remove(id: server.id) }
            }
            Button(l.string(.commonCancel), role: .cancel) {}
        } message: {
            Text(l.string(.serversDeleteHint))
        }
    }

    @ViewBuilder
    private var actions: some View {
        if server.isSignedIn {
            Button(l.string(.serversOpen)) { open() }
            Button(l.string(.serversSignOut)) { Task { await servers.signOut(id: server.id) } }
            if server.status == .unavailable {
                Button(l.string(.serversRetry)) { Task { await servers.retry(id: server.id) } }
            }
            editAndDelete
        } else {
            switch server.status {
            case .connecting:
                ProgressView().controlSize(.small)
            case .unavailable:
                Button(l.string(.serversRetry)) { Task { await servers.retry(id: server.id) } }
            default:
                Button(l.string(.serversSignIn)) { ui.signIn(server.id, in: window) }
                    .buttonStyle(.borderedProminent)
            }
            editAndDelete
        }
    }

    @ViewBuilder
    private var editAndDelete: some View {
        Button(l.string(.serversEdit)) { ui.edit(server.id, in: window) }
        Button(l.string(.serversDelete), role: .destructive) { confirmingDelete = true }
    }

    private func open() {
        _ = ServerTabOpener(layout: workspaces.layout).open(server, in: window)
        ui.close()
    }
}

struct ServerStatusChip: View {
    let status: ServerStatus
    @Environment(\.localizer) private var l

    var body: some View {
        HStack(spacing: 5) {
            Circle().fill(color.color).frame(width: 6, height: 6)
            Text(l.string(label))
                .font(.design(DesignTypography.captionSize))
                .foregroundStyle(color.color)
        }
        .padding(.horizontal, 6)
        .frame(height: 18)
        .overlay(
            RoundedRectangle(cornerRadius: DesignRadius.chip)
                .strokeBorder(DesignColor.line.color, lineWidth: DesignLayout.borderWidth)
        )
        .help(l.string(label))
    }

    private var color: DesignColor {
        switch status {
        case .signedIn: .green
        case .needsSignIn, .expired, .connecting: .amber
        case .unavailable: .red
        }
    }

    private var label: L10nKey {
        switch status {
        case .signedIn: .serversStatusConnected
        case .needsSignIn: .serversStatusNeedsSignIn
        case .expired: .serversStatusExpired
        case .connecting: .liveConnecting
        case .unavailable: .serversStatusUnavailable
        }
    }
}

private struct ServerWizardView: View {
    let route: ServerSheetRoute
    @Environment(ServersModel.self) private var servers
    @Environment(ServerUIModel.self) private var ui
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(\.workspaceWindow) private var window
    @Environment(\.localizer) private var l
    @State private var wizard: ServerWizardModel?

    var body: some View {
        Group {
            if let wizard {
                content(wizard)
            } else {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .onAppear {
            if wizard == nil {
                wizard = ServerWizardModel(servers: servers, localizer: { l }, route: route)
            }
        }
    }

    @ViewBuilder
    private func content(_ model: ServerWizardModel) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            VStack(alignment: .leading, spacing: 4) {
                Text(title(model))
                    .font(.design(DesignTypography.titleSize, weight: DesignTypography.semiboldWeight))
                Text(lead(model))
                    .font(.design(DesignTypography.smallSize))
                    .foregroundStyle(DesignColor.mut.color)
                    .fixedSize(horizontal: false, vertical: true)
            }
            .padding(.horizontal, DesignSpacing.pagePadX)
            .padding(.top, 16)
            .padding(.bottom, 10)

            DesignDivider()

            ScrollView {
                VStack(alignment: .leading, spacing: DesignSpacing.gap10) {
                    switch model.step {
                    case .address:
                        addressFields(model)
                    case .login:
                        loginFields(model)
                    case .register:
                        registerFields(model)
                    }
                    if let error = model.errorMessage {
                        Text(error)
                            .font(.design(DesignTypography.smallSize))
                            .foregroundStyle(DesignColor.red.color)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                }
                .padding(.horizontal, DesignSpacing.pagePadX)
                .padding(.vertical, 12)
            }

            DesignDivider()
            footer(model)
        }
    }

    @ViewBuilder
    private func addressFields(_ model: ServerWizardModel) -> some View {
        @Bindable var wizard = model
        backToServers
        LabeledTextField(label: .serversName, placeholder: .serversNamePlaceholder, text: $wizard.name)
        LabeledTextField(label: .serversAddress, placeholder: .serversAddressPlaceholder, text: $wizard.address)
        Text(l.string(.serversAddressHint))
            .font(.design(DesignTypography.captionSize))
            .foregroundStyle(DesignColor.mut.color)
            .fixedSize(horizontal: false, vertical: true)
    }

    @ViewBuilder
    private func loginFields(_ model: ServerWizardModel) -> some View {
        @Bindable var wizard = model
        backToServers
        serverLine(model)
        LabeledTextField(label: .appSettingsServerLogin, placeholder: nil, text: $wizard.login)
        LabeledSecureField(label: .appSettingsServerPassword, text: $wizard.password)
        Button(l.string(.serversLoginFirstRun)) { model.switchToRegister() }
            .buttonStyle(.plain)
            .font(.design(DesignTypography.captionSize))
            .foregroundStyle(DesignColor.acc.color)
    }

    @ViewBuilder
    private func registerFields(_ model: ServerWizardModel) -> some View {
        @Bindable var wizard = model
        backToServers
        serverLine(model)
        LabeledTextField(label: .serversUsername, placeholder: nil, text: $wizard.username)
        LabeledTextField(label: .serversEmail, placeholder: nil, text: $wizard.email)
        HStack(alignment: .top, spacing: DesignSpacing.gap10) {
            LabeledSecureField(label: .appSettingsServerPassword, text: $wizard.password)
            LabeledSecureField(label: .serversPasswordRepeat, text: $wizard.passwordRepeat)
        }
        Button(l.string(.serversRegisterHaveAccount)) { model.switchToLogin() }
            .buttonStyle(.plain)
            .font(.design(DesignTypography.captionSize))
            .foregroundStyle(DesignColor.acc.color)
    }

    private var backToServers: some View {
        Button {
            ui.backToList()
        } label: {
            Label(l.string(.serversBackToServers), systemImage: "chevron.left")
                .font(.design(DesignTypography.captionSize))
                .foregroundStyle(DesignColor.mut.color)
        }
        .buttonStyle(.plain)
    }

    private func serverLine(_ model: ServerWizardModel) -> some View {
        HStack(spacing: DesignSpacing.gap6) {
            Image(systemName: "server.rack")
                .font(.system(size: 11))
            Text(model.serverAddress)
                .font(.design(DesignTypography.captionSize, mono: true))
                .textSelection(.enabled)
        }
        .foregroundStyle(DesignColor.mut.color)
    }

    private func title(_ model: ServerWizardModel) -> String {
        switch model.step {
        case .address:
            if case .edit = model.mode { return l.string(.serversEditTitle) }
            return l.string(.serversAddTitle)
        case .login:
            return l.string(.serversLoginTitle, model.serverName)
        case .register:
            return l.string(.serversRegisterTitle)
        }
    }

    private func lead(_ model: ServerWizardModel) -> String {
        switch model.step {
        case .address:
            return l.string(.serversAddressLead)
        case .login:
            return l.string(.serversLoginLead)
        case .register:
            return l.string(.serversRegisterLead, model.serverName)
        }
    }

    @ViewBuilder
    private func footer(_ model: ServerWizardModel) -> some View {
        HStack(spacing: DesignSpacing.gap8) {
            if model.isBusy {
                ProgressView().controlSize(.small)
            }
            Spacer(minLength: 0)
            switch model.step {
            case .address:
                Button(l.string(.commonCancel)) { ui.close() }
                Button(l.string(.serversCheck)) { check(model) }
                    .buttonStyle(.borderedProminent)
                    .disabled(!model.canSubmitAddress)
            case .login:
                Button(l.string(.serversBack)) { back(model) }
                Button(l.string(.serversSignIn)) { signIn(model) }
                    .buttonStyle(.borderedProminent)
                    .disabled(!model.canSubmitLogin)
            case .register:
                Button(l.string(.serversBack)) { back(model) }
                Button(l.string(.serversRegisterSubmit)) { register(model) }
                    .buttonStyle(.borderedProminent)
                    .disabled(!model.canSubmitRegistration)
            }
        }
        .padding(.horizontal, DesignSpacing.pagePadX)
        .padding(.vertical, 10)
    }

    private func check(_ model: ServerWizardModel) {
        Task {
            let done = await model.submitAddress()
            if done, model.step == .address {
                if case .add = model.mode {
                    finish(model)
                } else {
                    ui.close()
                }
            }
        }
    }

    private func signIn(_ model: ServerWizardModel) {
        Task {
            if await model.submitLogin() {
                finish(model)
            }
        }
    }

    private func register(_ model: ServerWizardModel) {
        Task {
            if await model.submitRegistration() {
                finish(model)
            }
        }
    }

    private func back(_ model: ServerWizardModel) {
        switch model.step {
        case .login:
            switch model.mode {
            case .add, .edit:
                model.backToAddress()
            case .signIn:
                ui.backToList()
            }
        case .register:
            switch model.mode {
            case .signIn:
                model.switchToLogin()
            case .add, .edit:
                model.backToAddress()
            }
        case .address:
            ui.backToList()
        }
    }

    private func finish(_ model: ServerWizardModel) {
        if let server = model.server {
            _ = ServerTabOpener(layout: workspaces.layout).open(server, in: window)
        }
        ui.close()
    }
}

private struct LabeledTextField: View {
    let label: L10nKey
    let placeholder: L10nKey?
    @Binding var text: String
    @Environment(\.localizer) private var l

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(l.string(label))
                .font(.design(DesignTypography.captionSize))
                .foregroundStyle(DesignColor.mut.color)
            TextField(l.string(label), text: $text, prompt: placeholder.map { Text(l.string($0)) })
                .labelsHidden()
                .textFieldStyle(.roundedBorder)
        }
    }
}

private struct LabeledSecureField: View {
    let label: L10nKey
    @Binding var text: String
    @Environment(\.localizer) private var l

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(l.string(label))
                .font(.design(DesignTypography.captionSize))
                .foregroundStyle(DesignColor.mut.color)
            SecureField(l.string(label), text: $text)
                .labelsHidden()
                .textFieldStyle(.roundedBorder)
        }
    }
}
