import SwiftUI

/// Application settings block for the optional Tasker server connection.
/// URL validation comes first; the account fields appear once the address is
/// known to be a Tasker server.
struct ServerSettingsSection: View {
    @Environment(ServerConnectionModel.self) private var server
    @Environment(\.localizer) private var l
    @State private var urlText = ""
    @State private var login = ""
    @State private var password = ""

    var body: some View {
        Section(l.string(.appSettingsServer)) {
            Text(l.string(.appSettingsServerHint))
                .font(.design(DesignTypography.smallSize))
                .foregroundStyle(DesignColor.mut.color)
                .fixedSize(horizontal: false, vertical: true)
            TextField(l.string(.appSettingsServerURL), text: $urlText)
                .textFieldStyle(.roundedBorder)
                .disabled(server.isSignedIn || server.isBusy)
                .onSubmit(check)
            if server.isSignedIn, let account = server.account {
                Text(l.string(.appSettingsServerSignedInAs, account.username))
                Text(server.baseURL?.absoluteString ?? "")
                    .font(.design(DesignTypography.smallSize))
                    .foregroundStyle(DesignColor.mut.color)
                    .textSelection(.enabled)
                HStack {
                    Button(l.string(.appSettingsServerSignOut)) { Task { await server.signOut() } }
                    Button(l.string(.appSettingsServerRefresh)) { Task { await server.refreshCatalog() } }
                    Spacer(minLength: 0)
                    Button(l.string(.appSettingsServerForget)) { Task { await server.forgetServer() } }
                }
                .disabled(server.isBusy)
            } else {
                HStack {
                    Button(l.string(.appSettingsServerCheck), action: check)
                        .disabled(server.isBusy || urlText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                    if server.isBusy { ProgressView().controlSize(.small) }
                }
                if server.baseURL != nil {
                    TextField(l.string(.appSettingsServerLogin), text: $login)
                        .textFieldStyle(.roundedBorder)
                        .disabled(server.isBusy)
                    SecureField(l.string(.appSettingsServerPassword), text: $password)
                        .textFieldStyle(.roundedBorder)
                        .disabled(server.isBusy)
                        .onSubmit(signIn)
                    HStack {
                        Button(l.string(.appSettingsServerSignIn), action: signIn)
                            .disabled(server.isBusy || login.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || password.isEmpty)
                        Spacer(minLength: 0)
                        Button(l.string(.appSettingsServerForget)) { Task { await server.forgetServer() } }
                            .disabled(server.isBusy)
                    }
                }
            }
            if let error = server.errorMessage {
                Text(error)
                    .font(.design(DesignTypography.smallSize))
                    .foregroundStyle(DesignColor.red.color)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
        .onAppear { urlText = server.baseURL?.absoluteString ?? "" }
        .onChange(of: server.baseURL) { _, url in urlText = url?.absoluteString ?? "" }
    }

    private func check() {
        Task {
            let ok = await server.connect(urlText: urlText)
            if ok { urlText = server.baseURL?.absoluteString ?? urlText }
        }
    }

    private func signIn() {
        Task {
            let ok = await server.signIn(login: login, password: password)
            if ok { password = "" }
        }
    }
}
