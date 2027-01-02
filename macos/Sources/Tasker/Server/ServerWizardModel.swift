import Foundation
import Observation

/// The connection wizard: name/address → `GET /api/health` (`mode=Server`) →
/// sign-in, or registration of the first administrator when the server says
/// registration is open. All network work goes through `ServersModel`.
@MainActor
@Observable
final class ServerWizardModel {
    enum Step: Equatable, Sendable {
        case address
        case login
        case register
    }

    enum Mode: Equatable, Sendable {
        case add
        case edit(UUID)
        case signIn(UUID)
    }

    let mode: Mode
    private(set) var step: Step
    private(set) var serverID: UUID?
    private(set) var isBusy = false
    private(set) var errorMessage: String?
    private(set) var registrationOpen = false

    var name = ""
    var address = ""
    var login = ""
    var password = ""
    var username = ""
    var email = ""
    var passwordRepeat = ""

    @ObservationIgnored private let servers: ServersModel
    @ObservationIgnored private let localizer: () -> Localizer

    init(servers: ServersModel, localizer: @escaping () -> Localizer, route: ServerSheetRoute) {
        self.servers = servers
        self.localizer = localizer
        switch route {
        case .add:
            mode = .add
            step = .address
        case .edit(let id):
            mode = .edit(id)
            step = .address
            serverID = id
            if let server = servers.server(id: id) {
                name = server.name
                address = server.baseURL.absoluteString
            }
        case .signIn(let id):
            mode = .signIn(id)
            step = .login
            serverID = id
            if let server = servers.server(id: id) {
                name = server.name
                address = server.baseURL.absoluteString
            }
        case .list:
            mode = .add
            step = .address
        }
    }

    var server: ServerConnectionModel? {
        serverID.flatMap { servers.server(id: $0) }
    }

    var serverName: String { server?.name ?? name }
    var serverAddress: String { server?.baseURL.absoluteString ?? address }

    var trimmedAddress: String { address.trimmingCharacters(in: .whitespacesAndNewlines) }
    var canSubmitAddress: Bool { !isBusy && !trimmedAddress.isEmpty }
    var canSubmitLogin: Bool { !isBusy && !login.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && !password.isEmpty }
    var canSubmitRegistration: Bool {
        !isBusy && !username.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            && !email.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            && !password.isEmpty && !passwordRepeat.isEmpty
    }

    /// Checks the address and stores it as a server when it is a Tasker Server.
    /// Returns true when there is nothing left to ask (the server is already
    /// signed in after an edit) or when the wizard moved to the login or
    /// registration step.
    @discardableResult
    func submitAddress() async -> Bool {
        guard !isBusy else { return false }
        errorMessage = nil
        let trimmedName = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let trimmedAddress = address.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmedAddress.isEmpty else {
            errorMessage = localizer().string(.appSettingsServerInvalidURL)
            return false
        }
        isBusy = true
        defer { isBusy = false }
        switch await servers.checkAddress(trimmedAddress) {
        case .invalid(let message), .failed(let message):
            errorMessage = message
            return false
        case .ok(let url):
            switch mode {
            case .add:
                let connection = servers.add(name: trimmedName, url: url)
                serverID = connection.id
                name = connection.name
                address = connection.baseURL.absoluteString
                if connection.isSignedIn { return true }
            case .edit(let id):
                guard let connection = servers.server(id: id) else {
                    errorMessage = localizer().string(.serversNotFound)
                    return false
                }
                let unchanged = connection.baseURL == url
                await servers.update(id: id, name: trimmedName, url: url)
                self.name = connection.name
                self.address = connection.baseURL.absoluteString
                serverID = id
                if unchanged, connection.isSignedIn { return true }
            case .signIn:
                break
            }
            let open = (await servers.registrationOpen(for: url)) ?? false
            registrationOpen = open
            step = open ? .register : .login
            return true
        }
    }

    @discardableResult
    func submitLogin() async -> Bool {
        guard !isBusy else { return false }
        guard let serverID else { return false }
        let trimmedLogin = login.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmedLogin.isEmpty, !password.isEmpty else {
            errorMessage = localizer().string(.appSettingsServerLoginRequired)
            return false
        }
        errorMessage = nil
        isBusy = true
        defer { isBusy = false }
        let ok = await servers.signIn(id: serverID, login: trimmedLogin, password: password)
        if ok {
            password = ""
            errorMessage = nil
        } else {
            errorMessage = servers.server(id: serverID)?.errorMessage ?? localizer().string(.serversLoginFailed)
        }
        return ok
    }

    @discardableResult
    func submitRegistration() async -> Bool {
        guard !isBusy else { return false }
        guard let serverID else { return false }
        let username = username.trimmingCharacters(in: .whitespacesAndNewlines)
        let email = email.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !username.isEmpty, !email.isEmpty, !password.isEmpty else {
            errorMessage = localizer().string(.serversRegistrationRequired)
            return false
        }
        guard password == passwordRepeat else {
            errorMessage = localizer().string(.serversPasswordMismatch)
            return false
        }
        errorMessage = nil
        isBusy = true
        defer { isBusy = false }
        let ok = await servers.register(id: serverID, username: username, email: email, password: password)
        if ok {
            password = ""
            passwordRepeat = ""
            errorMessage = nil
        } else {
            errorMessage = servers.server(id: serverID)?.errorMessage ?? localizer().string(.serversRegistrationFailed)
        }
        return ok
    }

    func switchToLogin() {
        errorMessage = nil
        step = .login
    }

    func switchToRegister() {
        errorMessage = nil
        step = .register
    }

    func backToAddress() {
        if case .signIn = mode { return }
        errorMessage = nil
        step = .address
    }
}
