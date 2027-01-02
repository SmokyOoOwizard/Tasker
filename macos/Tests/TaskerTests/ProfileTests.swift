import Foundation
import Testing
import TaskerAPI
@testable import Tasker

@MainActor
final class StubProfileSource: ProfileSource {
    var account = ProfileAccount(
        id: UUID(), username: "artem", email: "artem@example.com", isAdmin: true,
        createdAt: Date(timeIntervalSince1970: 1_700_000_000), version: "v1")
    var calls: [String] = []
    var meFailure: TaskerAPIError?
    var updateFailure: TaskerAPIError?
    var passwordFailure: TaskerAPIError?
    var signInResult = true

    func me() async throws -> ProfileAccount {
        calls.append("me")
        if let meFailure { throw meFailure }
        return account
    }

    func updateProfile(id: UUID, username: String, email: String, version: String) async throws -> ProfileAccount {
        calls.append("update \(username) \(email) \(version)")
        if let updateFailure { throw updateFailure }
        account.username = username
        account.email = email
        account.version = "v2"
        return account
    }

    func changePassword(id: UUID, currentPassword: String, newPassword: String) async throws {
        calls.append("password \(currentPassword) \(newPassword)")
        if let passwordFailure { throw passwordFailure }
    }

    func signIn(login: String, password: String) async -> Bool {
        calls.append("signIn \(login) \(password)")
        return signInResult
    }
}

@MainActor
private func serverProfile(_ source: StubProfileSource, l: Localizer = Localizer(choice: .ru)) async -> ProfileModel {
    let model = ProfileModel(
        source: source,
        server: ProfileServer(name: "Рабочий сервер", url: "https://tasker.example.com"),
        localizer: l)
    await model.reload()
    return model
}

private func profileScratchDirectory() throws -> URL {
    let url = FileManager.default.temporaryDirectory.appending(path: "tasker-profile-\(UUID().uuidString)")
    try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    return url
}

@Suite @MainActor struct ProfileModelTests {
    @Test func loadsMeAndSavesUsernameAndEmailWithVersion() async throws {
        let l = Localizer(choice: .ru)
        let source = StubProfileSource()
        let model = await serverProfile(source, l: l)

        #expect(model.isServer)
        #expect(model.phase == .ready)
        #expect(model.account?.username == "artem")
        #expect(model.account?.email == "artem@example.com")
        #expect(model.account?.isAdmin == true)
        #expect(model.account?.createdAt == source.account.createdAt)
        #expect(model.usernameDraft == "artem")
        #expect(model.emailDraft == "artem@example.com")
        #expect(!model.hasUnsavedProfileChanges)

        model.usernameDraft = "  artem2  "
        model.emailDraft = "artem2@example.com"
        #expect(model.canSaveProfile)
        #expect(await model.saveProfile())
        #expect(model.account?.username == "artem2")
        #expect(model.account?.email == "artem2@example.com")
        #expect(model.account?.version == "v2")
        #expect(model.usernameDraft == "artem2")
        #expect(model.emailDraft == "artem2@example.com")
        #expect(model.profileNotice == l.string(.profileSaved))
        #expect(source.calls == ["me", "update artem2 artem2@example.com v1"])
    }

    @Test func emptyFieldsAreNotSentAndDoNotClearDraft() async {
        let l = Localizer(choice: .ru)
        let source = StubProfileSource()
        let model = await serverProfile(source, l: l)
        model.usernameDraft = "   "
        model.emailDraft = "artem@example.com"

        #expect(!model.canSaveProfile)
        #expect(await model.saveProfile() == false)
        #expect(model.profileError == l.string(.profileRequired))
        #expect(model.usernameDraft == "   ")
        #expect(source.calls == ["me"])
    }

    @Test func conflictReloadsVersionButKeepsDraft() async {
        let l = Localizer(choice: .ru)
        let source = StubProfileSource()
        let model = await serverProfile(source, l: l)
        model.usernameDraft = "newname"
        model.emailDraft = "new@example.com"
        source.account.version = "v2"
        source.account.username = "changed-elsewhere"
        source.updateFailure = .conflict(Conflict(kind: .modified, refusal: Refusal(code: "entity.modified", message: "x")))

        #expect(await model.saveProfile() == false)
        #expect(model.profileError == l.string(.settingsConflictRetry))
        #expect(model.usernameDraft == "newname")
        #expect(model.emailDraft == "new@example.com")
        #expect(model.account?.version == "v2")
        #expect(model.account?.username == "changed-elsewhere")
        #expect(model.hasUnsavedProfileChanges)
        #expect(source.calls == ["me", "update newname new@example.com v1", "me"])
    }

    @Test func errors401403429AreShownAndDraftIsKept() async {
        let l = Localizer(choice: .ru)
        let cases: [(TaskerAPIError, L10nKey)] = [
            (.unauthenticated(Refusal(code: "auth.required", message: "x")), .serverErrorUnauthorized),
            (.forbidden(Refusal(code: "user.ownAccountOnly", message: "x")), .serverErrorForbidden),
            (.server(status: 429, refusal: Refusal(code: "auth.tooManyAttempts", message: "x")), .serverErrorTooMany),
        ]
        for (error, key) in cases {
            let source = StubProfileSource()
            let model = await serverProfile(source, l: l)
            model.usernameDraft = "draft-name"
            model.emailDraft = "draft@example.com"
            source.updateFailure = error

            #expect(await model.saveProfile() == false)
            #expect(model.profileError == l.string(key))
            #expect(model.usernameDraft == "draft-name")
            #expect(model.emailDraft == "draft@example.com")
            #expect(model.canSaveProfile)
        }
    }

    @Test func reloadKeepsUnsavedProfileDraft() async {
        let source = StubProfileSource()
        let model = await serverProfile(source)
        model.usernameDraft = "draft"
        model.emailDraft = "draft@example.com"

        await model.reload()

        #expect(model.usernameDraft == "draft")
        #expect(model.emailDraft == "draft@example.com")
        #expect(model.account?.username == "artem")
    }

    @Test func reloadOfAnotherAccountOnTheSameServerStartsClean() async {
        let source = StubProfileSource()
        let model = await serverProfile(source)
        model.usernameDraft = ""
        model.emailDraft = "x@example.com"
        #expect(await model.saveProfile() == false)
        model.usernameDraft = "draft"
        model.emailDraft = "draft@example.com"
        model.currentPassword = "old"
        model.newPassword = "new-password"
        model.repeatPassword = "different"
        #expect(await model.changePassword() == false)
        #expect(model.profileError != nil)
        #expect(model.passwordError != nil)

        source.account = ProfileAccount(
            id: UUID(), username: "other", email: "other@example.com", isAdmin: false,
            createdAt: Date(timeIntervalSince1970: 2), version: "v9")
        await model.reload()

        #expect(model.account?.username == "other")
        #expect(model.usernameDraft == "other")
        #expect(model.emailDraft == "other@example.com")
        #expect(model.currentPassword.isEmpty)
        #expect(model.newPassword.isEmpty)
        #expect(model.repeatPassword.isEmpty)
        #expect(model.profileError == nil)
        #expect(model.passwordError == nil)
    }

    @Test func passwordChecksRepeatThenChangesAndSignsInAgain() async {
        let l = Localizer(choice: .ru)
        let source = StubProfileSource()
        let model = await serverProfile(source, l: l)
        model.currentPassword = "old-password"
        model.newPassword = "new-password"
        model.repeatPassword = "other-password"

        #expect(await model.changePassword() == false)
        #expect(model.passwordError == l.string(.webProfilePasswordMismatch))
        #expect(model.currentPassword == "old-password")
        #expect(model.newPassword == "new-password")
        #expect(model.repeatPassword == "other-password")
        #expect(source.calls == ["me"])

        model.repeatPassword = "new-password"
        #expect(await model.changePassword())
        #expect(model.currentPassword.isEmpty)
        #expect(model.newPassword.isEmpty)
        #expect(model.repeatPassword.isEmpty)
        #expect(model.passwordError == nil)
        #expect(model.passwordNotice == l.string(.webProfilePasswordChanged))
        #expect(source.calls == ["me", "password old-password new-password", "signIn artem new-password"])
    }

    @Test func passwordFailureKeepsAllThreeDrafts() async {
        let l = Localizer(choice: .ru)
        let source = StubProfileSource()
        let model = await serverProfile(source, l: l)
        let failure = TaskerAPIError.badRequest(Refusal(code: "user.currentPasswordIncorrect", message: "x"))
        source.passwordFailure = failure
        model.currentPassword = "wrong"
        model.newPassword = "new-password"
        model.repeatPassword = "new-password"

        #expect(await model.changePassword() == false)
        #expect(model.passwordError == l.message(for: failure))
        #expect(model.currentPassword == "wrong")
        #expect(model.newPassword == "new-password")
        #expect(model.repeatPassword == "new-password")
        #expect(source.calls == ["me", "password wrong new-password"])
    }

    @Test func passwordRateLimitAndReauthFailureKeepStateClear() async {
        let l = Localizer(choice: .ru)
        let source = StubProfileSource()
        source.passwordFailure = .server(status: 429, refusal: Refusal(code: "auth.tooManyAttempts", message: "x"))
        let model = await serverProfile(source, l: l)
        model.currentPassword = "old-password"
        model.newPassword = "new-password"
        model.repeatPassword = "new-password"

        #expect(await model.changePassword() == false)
        #expect(model.passwordError == l.string(.serverErrorTooMany))
        #expect(model.newPassword == "new-password")

        source.passwordFailure = nil
        source.signInResult = false
        #expect(await model.changePassword())
        #expect(model.passwordError == l.string(.profileReauthFailed))
        #expect(model.passwordNotice == nil)
        #expect(model.newPassword.isEmpty)
    }

    @Test func localProfileEditsNameWithoutAskingTheServer() async throws {
        let directory = try profileScratchDirectory()
        defer { try? FileManager.default.removeItem(at: directory) }
        let l = Localizer(choice: .ru)
        let names = UserNameStore(file: WorkspaceSettingsFile(directory: directory), systemName: "ivan")
        let model = ProfileModel(names: names, localizer: l)

        #expect(!model.isServer)
        #expect(model.account == nil)
        #expect(model.phase == .ready)
        #expect(model.localNameDraft == "ivan")
        #expect(!model.canResetLocalName)

        await model.reload()
        #expect(model.account == nil)
        #expect(model.localNameDraft == "ivan")
        #expect(try names.current() == "ivan")

        var notices: [String] = []
        model.onNotice = { notices.append($0) }
        model.localNameDraft = "  Мария  "
        #expect(model.canSaveLocalName)
        #expect(model.saveLocalName())
        #expect(try names.current() == "Мария")
        #expect(model.userName == "Мария")
        #expect(model.localNameDraft == "Мария")
        #expect(model.configuredName == "Мария")
        #expect(model.canResetLocalName)
        #expect(notices == [l.string(.adminProfileSaved, "Мария")])

        #expect(model.resetLocalName())
        #expect(try names.current() == "ivan")
        #expect(model.userName == "ivan")
        #expect(!model.canResetLocalName)

        model.localNameDraft = String(repeating: "x", count: 101)
        #expect(!model.saveLocalName())
        #expect(model.localNameError == l.string(.adminProfileTooLong, "100"))
        #expect(try names.current() == "ivan")
    }

    @Test func localProfileLoadDoesNotTouchTheNetwork() async {
        let names = UserNameStore(file: WorkspaceSettingsFile(directory: URL(fileURLWithPath: "/nonexistent-tasker-profile")), systemName: "ivan")
        let model = ProfileModel(names: names)
        model.load()
        await model.reload()
        #expect(model.phase == .ready)
        #expect(model.account == nil)
        #expect(model.usernameDraft.isEmpty)
        #expect(model.emailDraft.isEmpty)
        #expect(model.localNameDraft == "ivan")
    }
}
