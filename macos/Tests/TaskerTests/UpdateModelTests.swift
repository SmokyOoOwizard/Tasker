import Foundation
import Testing
@testable import Tasker

final class SpyUpdateInstaller: UpdateInstalling, @unchecked Sendable {
    private let lock = NSLock()
    private var recorded: [(PreparedUpdate, URL)] = []
    private var failure: UpdateError?

    var calls: [(PreparedUpdate, URL)] { lock.withLock { recorded } }

    func fail(with error: UpdateError) {
        lock.withLock { failure = error }
    }

    func install(prepared: PreparedUpdate, target: URL) throws {
        try lock.withLock {
            recorded.append((prepared, target))
            if let failure { throw failure }
        }
    }
}

@MainActor
@Suite struct AppUpdateModelTests {
    private let target = URL(fileURLWithPath: "/Applications/Tasker.app", isDirectory: true)

    private func wire(
        transport: StubUpdateTransport,
        candidate: UpdateCandidate = makeUpdateCandidate(),
        root: URL,
        currentVersion: String = "1.0.0",
        availability: UpdateInstallAvailability
    ) -> (AppUpdateModel, UpdateService) {
        let service = UpdateService(
            transport: transport,
            currentVersion: currentVersion,
            architecture: .arm64,
            stagingRoot: root.appending(path: "staging", directoryHint: .isDirectory)
        )
        let model = AppUpdateModel(
            currentVersion: currentVersion,
            availability: availability,
            service: service,
            installer: SpyUpdateInstaller()
        )
        return (model, service)
    }

    private func release(_ candidate: UpdateCandidate) -> GitHubRelease {
        GitHubRelease(
            tagName: candidate.tagName,
            name: candidate.name,
            body: candidate.notes,
            htmlURL: candidate.releaseURL,
            assets: [candidate.archive] + [candidate.checksum, candidate.diskImage].compactMap { $0 }
        )
    }

    private func wireUpdate(
        root: URL,
        transport: StubUpdateTransport,
        availability: UpdateInstallAvailability,
        downloadDelay: Int = 0
    ) throws -> (AppUpdateModel, UpdateCandidate, SpyUpdateInstaller) {
        let candidate = makeUpdateCandidate()
        let archive = try makeTaskerZip(version: "2.0.0", in: root)
        let digest = try SHA256Digest.hex(ofFileAt: archive)
        transport.respond(url: UpdateEndpoint.latestRelease.absoluteString, try releaseResponse(release(candidate)))
        transport.respond(
            url: candidate.checksum!.browserDownloadURL.absoluteString,
            UpdateHTTPResponse(data: Data("\(digest)  \(candidate.archive.name)\n".utf8), statusCode: 200)
        )
        transport.provideDownload(url: candidate.archive.browserDownloadURL.absoluteString, file: archive)
        transport.downloadStepDelayMilliseconds = downloadDelay
        let installer = SpyUpdateInstaller()
        let service = UpdateService(
            transport: transport,
            currentVersion: "1.0.0",
            architecture: .arm64,
            stagingRoot: root.appending(path: "staging", directoryHint: .isDirectory)
        )
        let model = AppUpdateModel(
            currentVersion: "1.0.0",
            availability: availability,
            service: service,
            installer: installer
        )
        return (model, candidate, installer)
    }

    private func waitForHalfDownloaded(_ model: AppUpdateModel) async {
        for _ in 0..<400 {
            if case .downloading(_, let fraction) = model.phase, fraction == 0.5 { return }
            try? await Task.sleep(for: .milliseconds(5))
        }
        Issue.record("the model never reported 50 percent while downloading")
    }

    @Test func checkDownloadInstallMoveThroughTheExpectedStates() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let transport = StubUpdateTransport()
        let (model, candidate, installer) = try wireUpdate(
            root: root, transport: transport, availability: .available(applicationURL: target), downloadDelay: 80)

        #expect(model.phase == .idle)
        #expect(model.canCheck)
        #expect(!model.canDownload)
        #expect(!model.canInstall)

        await model.check()
        #expect(model.phase == .available(candidate))
        #expect(model.canDownload)
        #expect(!model.canInstall)

        let task = Task { await model.download() }
        await waitForHalfDownloaded(model)
        await task.value

        guard case .ready(let prepared) = model.phase else {
            Issue.record("expected a ready update, got \(model.phase)")
            return
        }
        #expect(prepared.version == SemanticVersion("2.0.0")!)
        #expect(prepared.verifiedSHA256 != nil)
        #expect(model.canInstall)
        #expect(!model.canCheck)

        #expect(await model.installAndRestart())
        #expect(model.phase == .installing(version: "2.0.0"))
        #expect(installer.calls.count == 1)
        #expect(installer.calls.first?.1 == target)
        #expect(installer.calls.first?.0.candidate == candidate)
    }

    @Test func upToDateAndNoStableReleaseAreTerminalInfoStates() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }

        let upToDateTransport = StubUpdateTransport()
        upToDateTransport.respond(url: UpdateEndpoint.latestRelease.absoluteString, try releaseResponse(GitHubRelease(tagName: "v1.0.0")))
        let (upToDate, _) = wire(
            transport: upToDateTransport, root: root, availability: .available(applicationURL: target))
        await upToDate.check()
        #expect(upToDate.phase == .upToDate(latestVersion: SemanticVersion("1.0.0")!))
        #expect(upToDate.canCheck)

        let draftTransport = StubUpdateTransport()
        draftTransport.respond(
            url: UpdateEndpoint.latestRelease.absoluteString,
            try releaseResponse(GitHubRelease(tagName: "v2.0.0", draft: true), statusCode: 200)
        )
        let (draft, _) = wire(
            transport: draftTransport, root: root, availability: .available(applicationURL: target))
        await draft.check()
        #expect(draft.phase == .noStableRelease)
        #expect(draft.canCheck)
    }

    @Test func checkFailureKeepsTheCheckButtonAvailable() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let transport = StubUpdateTransport()
        transport.failSend(url: UpdateEndpoint.latestRelease.absoluteString, error: .transport("offline"))
        let (model, _) = wire(transport: transport, root: root, availability: .available(applicationURL: target))

        await model.check()
        #expect(model.phase == .failed(.transport("offline")))
        #expect(model.canCheck)

        transport.respond(url: UpdateEndpoint.latestRelease.absoluteString, try releaseResponse(GitHubRelease(tagName: "v1.0.0")))
        await model.check()
        #expect(model.phase == .upToDate(latestVersion: SemanticVersion("1.0.0")!))
    }

    @Test func developmentBuildCanCheckButCannotInstall() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let transport = StubUpdateTransport()
        let (model, _, installer) = try wireUpdate(
            root: root, transport: transport, availability: .development)

        await model.check()
        await model.download()
        guard case .ready = model.phase else {
            Issue.record("a development build should still be able to download")
            return
        }
        #expect(!model.canInstall)
        #expect(await model.installAndRestart() == false)
        #expect(model.phase == .failed(.installationUnavailable(.development)))
        #expect(installer.calls.isEmpty)
    }

    @Test func invalidActionsInIdleDoNothing() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let transport = StubUpdateTransport()
        let (model, _) = wire(transport: transport, root: root, availability: .available(applicationURL: target))

        await model.download()
        #expect(model.phase == .idle)
        #expect(await model.installAndRestart() == false)
        #expect(model.phase == .idle)
        #expect(transport.requests.isEmpty)
    }

    @Test func installFailureIsShownWithoutClaimingSuccess() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let transport = StubUpdateTransport()
        let (model, _, installer) = try wireUpdate(
            root: root, transport: transport, availability: .available(applicationURL: target))
        installer.fail(with: .installFailed("spawn failed"))

        await model.check()
        await model.download()
        #expect(await model.installAndRestart() == false)
        #expect(model.phase == .failed(.installFailed("spawn failed")))
        #expect(model.canCheck)
    }
}
