import Foundation
import Observation
import TaskerAPI

/// The local display name: `userName` in `settings.json` (the one `tasker
/// whoami` changes and shows). Empty means the system user name.
struct UserNameStore: Sendable {
    var file: WorkspaceSettingsFile
    var systemName: String

    init(file: WorkspaceSettingsFile = WorkspaceSettingsFile(directory: DaemonPaths().dataDirectory), systemName: String = Self.currentSystemName()) {
        self.file = file
        self.systemName = systemName
    }

    static func currentSystemName() -> String { normalized(NSUserName()) }

    static func normalized(_ name: String?) -> String {
        var text = (name ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if let slash = text.lastIndex(of: "\\") { text = String(text[text.index(after: slash)...]) }
        if let at = text.firstIndex(of: "@"), at != text.startIndex { text = String(text[..<at]) }
        return text.isEmpty ? "user" : text
    }

    func configured() throws -> String? { try file.userName() }

    func current() throws -> String { try configured() ?? systemName }

    func set(_ name: String?) throws { try file.setUserName(name) }
}

struct ProfileAccount: Equatable, Sendable {
    var id: UUID
    var username: String
    var email: String?
    var isAdmin: Bool
    var createdAt: Date
    var version: String
}

struct ProfileServer: Equatable, Sendable {
    var name: String
    var url: String
}

/// Account operations for the current server (`me`, `PATCH /api/users/{id}`,
/// `POST /api/users/{id}/password`). A protocol so the model can be exercised
/// without a server.
@MainActor
protocol ProfileSource: AnyObject {
    func me() async throws -> ProfileAccount
    func updateProfile(id: UUID, username: String, email: String, version: String) async throws -> ProfileAccount
    func changePassword(id: UUID, currentPassword: String, newPassword: String) async throws
    func signIn(login: String, password: String) async -> Bool
}

/// Profile of the current source. Local: the previous local name editor and no
/// network at all. Server: `me` with username, email, admin flag and date, a
/// draft-preserving edit, and a password change that signs the device back in.
@MainActor
@Observable
final class ProfileModel {
    enum Phase: Equatable {
        case loading
        case ready
        case failed(String)
    }

    private(set) var phase: Phase
    private(set) var account: ProfileAccount?
    private(set) var server: ProfileServer?

    // Local profile (no account on a server).
    private(set) var userName = ""
    private(set) var configuredName: String?
    var localNameDraft = ""
    private(set) var localNameError: String?

    // Server profile drafts. They live on the model, so a failed request keeps
    // them and a re-read of the same server does not wipe unsaved input.
    var usernameDraft = ""
    var emailDraft = ""
    var currentPassword = ""
    var newPassword = ""
    var repeatPassword = ""
    private(set) var profileError: String?
    private(set) var passwordError: String?
    private(set) var profileNotice: String?
    private(set) var passwordNotice: String?
    private(set) var busy = false

    let systemName: String

    @ObservationIgnored var localizer: Localizer
    @ObservationIgnored var onNotice: ((String) -> Void)?
    @ObservationIgnored private let source: (any ProfileSource)?
    @ObservationIgnored private let names: UserNameStore
    @ObservationIgnored private var loadTask: Task<Void, Never>?
    @ObservationIgnored private var generation = 0

    init(
        source: (any ProfileSource)? = nil,
        server: ProfileServer? = nil,
        names: UserNameStore = UserNameStore(),
        localizer: Localizer = Localizer(choice: .system)
    ) {
        self.source = source
        self.server = source == nil ? nil : server
        self.names = names
        systemName = names.systemName
        self.localizer = localizer
        if source == nil {
            phase = .ready
            refreshLocalName()
            localNameDraft = userName
        } else {
            phase = .loading
        }
    }

    var isServer: Bool { source != nil }

    // MARK: - Loading

    /// Starts loading the server profile in the background. A local profile
    /// never touches the network.
    func load() {
        guard source != nil else {
            refreshLocalName()
            return
        }
        generation += 1
        let current = generation
        loadTask?.cancel()
        loadTask = Task { [weak self] in await self?.fetch(current) }
    }

    func reload() async {
        guard source != nil else {
            refreshLocalName()
            return
        }
        generation += 1
        await fetch(generation)
    }

    func stop() {
        generation += 1
        loadTask?.cancel()
        loadTask = nil
    }

    func updateServer(name: String, url: String) {
        guard isServer else { return }
        server = ProfileServer(name: name, url: url)
    }

    private func fetch(_ current: Int) async {
        guard let source else { return }
        do {
            let fresh = try await source.me()
            guard current == generation else { return }
            let sameAccount = account?.id == fresh.id
            // A re-read (tab switch) must not overwrite a draft the user is
            // editing, but another account on the same server starts clean.
            let keepDraft = sameAccount && account != nil && hasUnsavedProfileChanges
            if !sameAccount {
                profileError = nil
                profileNotice = nil
                passwordError = nil
                passwordNotice = nil
                currentPassword = ""
                newPassword = ""
                repeatPassword = ""
            }
            account = fresh
            if !keepDraft {
                usernameDraft = fresh.username
                emailDraft = fresh.email ?? ""
            }
            phase = .ready
        } catch is CancellationError {
        } catch {
            guard current == generation else { return }
            if phase != .ready {
                phase = .failed(localizer.message(for: error))
            }
        }
    }

    // MARK: - Local name

    private func refreshLocalName() {
        configuredName = (try? names.configured()) ?? nil
        userName = configuredName ?? names.systemName
    }

    var localNameChanged: Bool {
        localNameDraft.trimmingCharacters(in: .whitespacesAndNewlines) != userName
    }

    var canSaveLocalName: Bool { !busy && localNameChanged }

    @discardableResult
    func saveLocalName() -> Bool {
        let value = localNameDraft.trimmingCharacters(in: .whitespacesAndNewlines)
        if value.count > WorkspaceSettingsFile.maxUserNameLength {
            localNameError = localizer.string(.adminProfileTooLong, String(WorkspaceSettingsFile.maxUserNameLength))
            return false
        }
        do {
            try names.set(value.isEmpty ? nil : value)
        } catch {
            localNameError = localizer.string(.adminProfileSaveFailed, error.localizedDescription)
            return false
        }
        refreshLocalName()
        localNameDraft = userName
        localNameError = nil
        onNotice?(localizer.string(.adminProfileSaved, userName))
        return true
    }

    @discardableResult
    func resetLocalName() -> Bool {
        localNameDraft = ""
        return saveLocalName()
    }

    var canResetLocalName: Bool { !busy && configuredName != nil }

    // MARK: - Server profile

    private var trimmedUsername: String { usernameDraft.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var trimmedEmail: String { emailDraft.trimmingCharacters(in: .whitespacesAndNewlines) }

    var hasUnsavedProfileChanges: Bool {
        guard let account else { return false }
        return trimmedUsername != account.username || trimmedEmail != (account.email ?? "")
    }

    var canSaveProfile: Bool {
        isServer && !busy && account != nil && hasUnsavedProfileChanges && !trimmedUsername.isEmpty && !trimmedEmail.isEmpty
    }

    /// Saves username and email with the version the server gave us. On a
    /// conflict the fresh version is fetched but the draft is kept so the user
    /// can review it and retry.
    @discardableResult
    func saveProfile() async -> Bool {
        guard let source, let account, !busy else { return false }
        let username = trimmedUsername
        let email = trimmedEmail
        guard !username.isEmpty, !email.isEmpty else {
            profileError = localizer.string(.profileRequired)
            return false
        }
        busy = true
        profileError = nil
        profileNotice = nil
        defer { busy = false }
        do {
            let updated = try await source.updateProfile(id: account.id, username: username, email: email, version: account.version)
            self.account = updated
            usernameDraft = updated.username
            emailDraft = updated.email ?? ""
            profileNotice = localizer.string(.profileSaved)
            return true
        } catch {
            profileError = ServerErrorText.describe(error, l: localizer, conflict: .settingsConflictRetry)
            if ServerErrorText.isConflict(error) {
                if let fresh = try? await source.me() {
                    self.account = fresh
                }
            }
            return false
        }
    }

    var canChangePassword: Bool {
        isServer && !busy && account != nil
            && !currentPassword.isEmpty && !newPassword.isEmpty && !repeatPassword.isEmpty
    }

    /// Changes the password (current/new/repeat). The server ends every session
    /// of the account, so on success the current server is signed in again with
    /// the new password; a failure keeps all three drafts.
    @discardableResult
    func changePassword() async -> Bool {
        guard let source, let account, !busy else { return false }
        guard !currentPassword.isEmpty, !newPassword.isEmpty else {
            passwordError = localizer.string(.profilePasswordRequired)
            passwordNotice = nil
            return false
        }
        guard newPassword == repeatPassword else {
            passwordError = localizer.string(.webProfilePasswordMismatch)
            passwordNotice = nil
            return false
        }
        busy = true
        passwordError = nil
        passwordNotice = nil
        defer { busy = false }
        do {
            try await source.changePassword(id: account.id, currentPassword: currentPassword, newPassword: newPassword)
        } catch {
            passwordError = ServerErrorText.describe(error, l: localizer, conflict: .settingsConflictRetry)
            return false
        }
        let signedIn = await source.signIn(login: account.username, password: newPassword)
        currentPassword = ""
        newPassword = ""
        repeatPassword = ""
        if signedIn {
            passwordNotice = localizer.string(.webProfilePasswordChanged)
        } else {
            passwordError = localizer.string(.profileReauthFailed)
        }
        return true
    }
}

/// The server profile over the current `ServerConnectionModel`. The client is
/// read on every call: after a password change the server signs this device in
/// again and replaces the client, while the model and its drafts stay.
@MainActor
final class GraphQLProfileSource: ProfileSource {
    private let server: ServerConnectionModel

    init(server: ServerConnectionModel) {
        self.server = server
    }

    private func client() throws -> TaskerAPIClient {
        guard let client = server.client else {
            throw TaskerAPIError.unauthenticated(Refusal(code: "auth.required", message: "Sign in required"))
        }
        return client
    }

    func me() async throws -> ProfileAccount {
        let me = try await client().graphQL.fetch(MeQuery()).me
        return ProfileAccount(
            id: me.id, username: me.username, email: me.email, isAdmin: me.isAdmin,
            createdAt: me.createdAt, version: me.version)
    }

    func updateProfile(id: UUID, username: String, email: String, version: String) async throws -> ProfileAccount {
        let client = try client()
        let updated = try await Self.sendUpdate(
            client: client, id: id, username: username, email: email, version: version)
        guard let updatedID = UUID(uuidString: updated.id) else {
            throw TaskerAPIError.invalidResponse("Invalid user id: \(updated.id)")
        }
        server.updateAccount(username: updated.username, email: updated.email, isAdmin: updated.isAdmin)
        return ProfileAccount(
            id: updatedID, username: updated.username, email: updated.email, isAdmin: updated.isAdmin,
            createdAt: updated.createdAt, version: updated.version)
    }

    func changePassword(id: UUID, currentPassword: String, newPassword: String) async throws {
        try await Self.sendPasswordChange(
            client: try client(), id: id, currentPassword: currentPassword, newPassword: newPassword)
    }

    /// The REST closure is non-Sendable, so it is built outside the main actor.
    private nonisolated static func sendUpdate(
        client: TaskerAPIClient, id: UUID, username: String, email: String, version: String
    ) async throws -> Components.Schemas.User {
        try await client.rest.perform {
            try await $0.updateUser(
                path: .init(id: id.uuidString.lowercased()),
                body: .json(.init(username: username, email: email, version: version))
            ).ok.body.json
        }
    }

    private nonisolated static func sendPasswordChange(
        client: TaskerAPIClient, id: UUID, currentPassword: String, newPassword: String
    ) async throws {
        _ = try await client.rest.perform {
            try await $0.changeUserPassword(
                path: .init(id: id.uuidString.lowercased()),
                body: .json(.init(currentPassword: currentPassword, newPassword: newPassword))
            ).noContent
        }
    }

    func signIn(login: String, password: String) async -> Bool {
        await server.signIn(login: login, password: password)
    }
}
