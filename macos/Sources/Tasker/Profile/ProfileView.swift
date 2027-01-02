import SwiftUI

/// Profile of the current source, opened by the profile button in the
/// sidebar. The model lives in the tab session, so every server tab shows and
/// re-reads its own account.
struct ProfileSection: View {
    @Environment(WorkspaceTabSession.self) private var session
    @Environment(ServersModel.self) private var servers
    @Environment(\.localizer) private var l

    var body: some View {
        let server = session.path.flatMap { servers.server(forPath: $0) }
        let model = session.attachProfile(server: server, localizer: l)
        ProfileScreen(model: model)
            .id(ObjectIdentifier(model))
            .task(id: session.id) { await model.reload() }
            .onChange(of: l.language, initial: true) { model.localizer = l }
    }
}

struct ProfileScreen: View {
    let model: ProfileModel
    @Environment(\.localizer) private var l

    var body: some View {
        switch model.phase {
        case .loading:
            LiveMessageView(text: l.string(.taskListLoading))
        case .failed(let message):
            VStack(spacing: DesignSpacing.gap10) {
                Text(l.string(.overviewLoadFailed, message))
                    .font(.design(DesignTypography.baseSize))
                    .foregroundStyle(DesignColor.mut.color)
                    .multilineTextAlignment(.center)
                    .fixedSize(horizontal: false, vertical: true)
                Button(l.string(.serversRetry)) {
                    Task { await model.reload() }
                }
            }
            .padding(DesignSpacing.pagePadX)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        case .ready:
            ScrollView {
                Group {
                    if model.isServer {
                        ServerProfileView(model: model)
                    } else {
                        LocalProfileView(model: model)
                    }
                }
                .frame(maxWidth: 760, alignment: .leading)
                .padding(.horizontal, DesignSpacing.pagePadX + 8)
                .padding(.vertical, 22)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
        }
    }
}

private struct ServerProfileView: View {
    @Bindable var model: ProfileModel
    @Environment(\.localizer) private var l

    var body: some View {
        SettingsPageFrame(
            title: .sidebarProfile,
            lead: l.string(.profileServerLead, model.server?.name ?? "", model.server?.url ?? "")
        ) {
            if let account = model.account {
                VStack(alignment: .leading, spacing: DesignSpacing.gap10) {
                    hero(account)
                    accountCard
                    passwordCard
                }
            }
        }
    }

    private func hero(_ account: ProfileAccount) -> some View {
        SettingsCard {
            HStack(spacing: DesignSpacing.gap10) {
                Text(verbatim: String(account.username.prefix(1)).uppercased())
                    .font(.design(DesignTypography.titleSize, weight: DesignTypography.semiboldWeight))
                    .foregroundStyle(DesignColor.acc.color)
                    .frame(width: 44, height: 44)
                    .background(DesignColor.accbg.color, in: Circle())
                VStack(alignment: .leading, spacing: 4) {
                    HStack(spacing: DesignSpacing.gap6) {
                        Text(account.username)
                            .font(.designEmphasis(DesignTypography.baseSize))
                        if account.isAdmin {
                            SettingsChip(text: l.string(.webProfileAdmin), accent: true)
                        }
                    }
                    Text(l.string(.webProfileSince, account.email ?? "", l.longDate(account.createdAt)))
                        .font(.design(DesignTypography.smallSize))
                        .foregroundStyle(DesignColor.mut.color)
                        .fixedSize(horizontal: false, vertical: true)
                }
                Spacer(minLength: 0)
            }
        }
    }

    private var accountCard: some View {
        SettingsCard {
            Text(l.string(.webProfileTabProfile))
                .font(.designEmphasis(DesignTypography.baseSize))
            HStack(alignment: .top, spacing: DesignSpacing.gap10) {
                ProfileTextField(label: .webCommonUsername, text: $model.usernameDraft)
                ProfileTextField(label: .webCommonEmail, text: $model.emailDraft)
            }
            .disabled(model.busy)
            if let error = model.profileError {
                ProfileMessage(text: error, color: DesignColor.red.color)
            }
            if let notice = model.profileNotice {
                ProfileMessage(text: notice, color: DesignColor.green.color)
            }
            HStack {
                Spacer(minLength: 0)
                Button(l.string(.commonSave)) {
                    Task { await model.saveProfile() }
                }
                .keyboardShortcut(.defaultAction)
                .disabled(!model.canSaveProfile)
            }
        }
    }

    private var passwordCard: some View {
        SettingsCard {
            Text(l.string(.webProfileChangePassword))
                .font(.designEmphasis(DesignTypography.baseSize))
            ProfileSecureField(label: .webProfileCurrentPassword, text: $model.currentPassword)
            HStack(alignment: .top, spacing: DesignSpacing.gap10) {
                ProfileSecureField(label: .webProfileNewPassword, text: $model.newPassword)
                ProfileSecureField(label: .webProfileRepeatPassword, text: $model.repeatPassword)
            }
            .disabled(model.busy)
            Text(l.string(.webProfilePasswordHint))
                .font(.design(DesignTypography.smallSize))
                .foregroundStyle(DesignColor.mut.color)
                .fixedSize(horizontal: false, vertical: true)
            if let error = model.passwordError {
                ProfileMessage(text: error, color: DesignColor.red.color)
            }
            if let notice = model.passwordNotice {
                ProfileMessage(text: notice, color: DesignColor.green.color)
            }
            HStack {
                Spacer(minLength: 0)
                Button(l.string(.webProfileChangePassword)) {
                    Task { await model.changePassword() }
                }
                .controlSize(.small)
                .disabled(!model.canChangePassword)
            }
        }
    }
}

private struct LocalProfileView: View {
    @Bindable var model: ProfileModel
    @Environment(\.localizer) private var l

    var body: some View {
        SettingsPageFrame(title: .sidebarProfile, lead: l.string(.profileLocalLead)) {
            SettingsCard {
                Text(l.string(.adminProfileLead))
                    .font(.design(DesignTypography.smallSize))
                    .foregroundStyle(DesignColor.mut.color)
                    .fixedSize(horizontal: false, vertical: true)
                SettingsLabeled(title: l.string(.adminProfileName)) {
                    TextField(l.string(.adminProfileName), text: $model.localNameDraft)
                        .labelsHidden()
                        .textFieldStyle(.roundedBorder)
                        .onSubmit { model.saveLocalName() }
                }
                Text(l.string(.adminProfileHint, model.systemName))
                    .font(.design(DesignTypography.smallSize))
                    .foregroundStyle(DesignColor.mut.color)
                    .fixedSize(horizontal: false, vertical: true)
                if let error = model.localNameError {
                    ProfileMessage(text: error, color: DesignColor.red.color)
                }
                HStack {
                    Button(l.string(.adminProfileReset)) {
                        model.resetLocalName()
                    }
                    .disabled(!model.canResetLocalName)
                    Spacer(minLength: 0)
                    Button(l.string(.commonSave)) {
                        model.saveLocalName()
                    }
                    .keyboardShortcut(.defaultAction)
                    .disabled(!model.canSaveLocalName)
                }
                Text(l.string(.adminProfileServerOnly))
                    .font(.design(DesignTypography.smallSize))
                    .foregroundStyle(DesignColor.mut.color)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }
}

private struct ProfileTextField: View {
    let label: L10nKey
    @Binding var text: String
    @Environment(\.localizer) private var l

    var body: some View {
        SettingsLabeled(title: l.string(label)) {
            TextField(l.string(label), text: $text)
                .labelsHidden()
                .textFieldStyle(.roundedBorder)
        }
    }
}

private struct ProfileSecureField: View {
    let label: L10nKey
    @Binding var text: String
    @Environment(\.localizer) private var l

    var body: some View {
        SettingsLabeled(title: l.string(label)) {
            SecureField(l.string(label), text: $text)
                .labelsHidden()
                .textFieldStyle(.roundedBorder)
        }
    }
}

private struct ProfileMessage: View {
    let text: String
    let color: Color

    var body: some View {
        Text(text)
            .font(.design(DesignTypography.smallSize))
            .foregroundStyle(color)
            .fixedSize(horizontal: false, vertical: true)
    }
}
