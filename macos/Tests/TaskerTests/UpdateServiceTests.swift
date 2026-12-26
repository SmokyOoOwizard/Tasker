import Foundation
import Testing
@testable import Tasker

@Suite struct SHA256DigestTests {
    @Test func hashesKnownData() {
        #expect(SHA256Digest.hex(of: Data("abc".utf8)) == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")
    }

    @Test func parsesChecksumFiles() {
        let valid = String(repeating: "A", count: 64)
        #expect(SHA256Digest.parse("\(valid)  Tasker-1.2.0-osx-arm64.zip\n") == valid.lowercased())
        #expect(SHA256Digest.parse("  \(valid)\tTasker.zip") == valid.lowercased())
        #expect(SHA256Digest.parse("not-a-hash  Tasker.zip") == nil)
        #expect(SHA256Digest.parse(String(repeating: "a", count: 63)) == nil)
        #expect(SHA256Digest.parse("") == nil)
        #expect(SHA256Digest.parse("zz" + String(repeating: "a", count: 62)) == nil)
    }
}

@Suite struct UpdateServiceTests {
    @Test func checkReturnsTheMatchingAvailableCandidate() async throws {
        let transport = StubUpdateTransport()
        let candidate = makeUpdateCandidate()
        let release = GitHubRelease(
            tagName: candidate.tagName,
            name: candidate.name,
            body: candidate.notes,
            htmlURL: candidate.releaseURL,
            assets: [candidate.archive] + [candidate.checksum, candidate.diskImage].compactMap { $0 }
        )
        transport.respond(url: UpdateEndpoint.latestRelease.absoluteString, try releaseResponse(release))
        let service = UpdateService(transport: transport, currentVersion: "1.0.0", architecture: .arm64)

        let result = try await service.checkForUpdate()
        guard case .available(let found) = result else {
            Issue.record("expected an available update")
            return
        }
        #expect(found.archive.name == "Tasker-2.0.0-osx-arm64.zip")
        #expect(found.checksum?.name == "Tasker-2.0.0-osx-arm64.zip.sha256")
    }

    @Test func verifiesTheChecksumAndUnpacksTaskerApp() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let archive = try makeTaskerZip(version: "2.0.0", in: root)
        let digest = try SHA256Digest.hex(ofFileAt: archive)
        let candidate = makeUpdateCandidate()
        let transport = StubUpdateTransport()
        transport.provideDownload(url: candidate.archive.browserDownloadURL.absoluteString, file: archive)
        transport.respond(
            url: candidate.checksum!.browserDownloadURL.absoluteString,
            UpdateHTTPResponse(data: Data("\(digest)  \(candidate.archive.name)\n".utf8), statusCode: 200)
        )
        let stagingRoot = root.appending(path: "staging", directoryHint: .isDirectory)
        let service = UpdateService(
            transport: transport, currentVersion: "1.0.0", architecture: .arm64, stagingRoot: stagingRoot)

        let prepared = try await service.downloadAndPrepare(candidate) { _ in }

        #expect(prepared.version == SemanticVersion("2.0.0")!)
        #expect(prepared.verifiedSHA256 == digest)
        #expect(FileManager.default.isExecutableFile(
            atPath: prepared.applicationURL.appending(path: "Contents/MacOS/Tasker").path))
        #expect(prepared.stagingDirectory.path.hasPrefix(stagingRoot.path))
        #expect(transport.progressValues == [0.5, 1.0])
        let checksumRequest = try #require(transport.requests.first {
            $0.url == candidate.checksum?.browserDownloadURL
        })
        #expect(checksumRequest.value(forHTTPHeaderField: "User-Agent") == "Tasker-macOS/1.0.0")
        #expect(checksumRequest.value(forHTTPHeaderField: "Authorization") == nil)
    }

    @Test func checksumMismatchFailsAndRemovesStaging() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let archive = try makeTaskerZip(version: "2.0.0", in: root)
        let actual = try SHA256Digest.hex(ofFileAt: archive)
        let expected = String(repeating: "0", count: 64)
        let candidate = makeUpdateCandidate()
        let transport = StubUpdateTransport()
        transport.provideDownload(url: candidate.archive.browserDownloadURL.absoluteString, file: archive)
        transport.respond(
            url: candidate.checksum!.browserDownloadURL.absoluteString,
            UpdateHTTPResponse(data: Data("\(expected)  Tasker.zip\n".utf8), statusCode: 200)
        )
        let stagingRoot = root.appending(path: "staging", directoryHint: .isDirectory)
        let service = UpdateService(
            transport: transport, currentVersion: "1.0.0", architecture: .arm64, stagingRoot: stagingRoot)

        do {
            _ = try await service.downloadAndPrepare(candidate) { _ in }
            Issue.record("expected a checksum mismatch")
        } catch let error as UpdateError {
            #expect(error == .checksumMismatch(expected: expected, actual: actual))
        } catch {
            Issue.record("unexpected error: \(error)")
        }
        #expect(try FileManager.default.contentsOfDirectory(atPath: stagingRoot.path).isEmpty)
    }

    @Test func malformedChecksumFileIsRejected() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let archive = try makeTaskerZip(version: "2.0.0", in: root)
        let candidate = makeUpdateCandidate()
        let transport = StubUpdateTransport()
        transport.provideDownload(url: candidate.archive.browserDownloadURL.absoluteString, file: archive)
        transport.respond(
            url: candidate.checksum!.browserDownloadURL.absoluteString,
            UpdateHTTPResponse(data: Data("not a checksum".utf8), statusCode: 200)
        )
        let service = UpdateService(
            transport: transport, currentVersion: "1.0.0", architecture: .arm64,
            stagingRoot: root.appending(path: "staging", directoryHint: .isDirectory))
        await #expect(throws: UpdateError.checksumFile) {
            try await service.downloadAndPrepare(candidate) { _ in }
        }
    }

    @Test func aMissingChecksumAssetStillPreparesTheUpdate() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let archive = try makeTaskerZip(version: "2.0.0", in: root)
        let candidate = makeUpdateCandidate(checksum: false)
        let transport = StubUpdateTransport()
        transport.provideDownload(url: candidate.archive.browserDownloadURL.absoluteString, file: archive)
        let service = UpdateService(
            transport: transport, currentVersion: "1.0.0", architecture: .arm64,
            stagingRoot: root.appending(path: "staging", directoryHint: .isDirectory))

        let prepared = try await service.downloadAndPrepare(candidate) { _ in }
        #expect(prepared.verifiedSHA256 == nil)
        #expect(prepared.candidate.checksum == nil)
        #expect(FileManager.default.fileExists(atPath: prepared.applicationURL.path))
        #expect(transport.requests.count == 1)
    }

    @Test func rejectsABundleWithAnotherVersion() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let archive = try makeTaskerZip(version: "1.0.0", in: root)
        let digest = try SHA256Digest.hex(ofFileAt: archive)
        let candidate = makeUpdateCandidate(versionText: "2.0.0")
        let transport = StubUpdateTransport()
        transport.provideDownload(url: candidate.archive.browserDownloadURL.absoluteString, file: archive)
        transport.respond(
            url: candidate.checksum!.browserDownloadURL.absoluteString,
            UpdateHTTPResponse(data: Data("\(digest)  Tasker.zip\n".utf8), statusCode: 200)
        )
        let stagingRoot = root.appending(path: "staging", directoryHint: .isDirectory)
        let service = UpdateService(
            transport: transport, currentVersion: "1.0.0", architecture: .arm64, stagingRoot: stagingRoot)

        do {
            _ = try await service.downloadAndPrepare(candidate) { _ in }
            Issue.record("expected a version mismatch")
        } catch let error as UpdateError {
            #expect(error == .versionMismatch(found: "1.0.0", expected: "2.0.0"))
        } catch {
            Issue.record("unexpected error: \(error)")
        }
        #expect(try FileManager.default.contentsOfDirectory(atPath: stagingRoot.path).isEmpty)
    }

    @Test func rejectsAnArchiveWithoutTaskerApp() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let payload = root.appending(path: "payload", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: payload, withIntermediateDirectories: true)
        try Data("not an app".utf8).write(to: payload.appending(path: "readme.txt"))
        let archive = root.appending(path: "Tasker-2.0.0-osx-arm64.zip")
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
        process.arguments = ["-c", "-k", payload.path, archive.path]
        try process.run()
        process.waitUntilExit()
        let digest = try SHA256Digest.hex(ofFileAt: archive)
        let candidate = makeUpdateCandidate()
        let transport = StubUpdateTransport()
        transport.provideDownload(url: candidate.archive.browserDownloadURL.absoluteString, file: archive)
        transport.respond(
            url: candidate.checksum!.browserDownloadURL.absoluteString,
            UpdateHTTPResponse(data: Data("\(digest)  Tasker.zip\n".utf8), statusCode: 200)
        )
        let service = UpdateService(
            transport: transport, currentVersion: "1.0.0", architecture: .arm64,
            stagingRoot: root.appending(path: "staging", directoryHint: .isDirectory))
        await #expect(throws: UpdateError.archive) {
            try await service.downloadAndPrepare(candidate) { _ in }
        }
    }

    @Test func downloadHTTPErrorIsReportedAndStagingIsRemoved() async throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let payload = root.appending(path: "unused.txt")
        try Data("error body".utf8).write(to: payload)
        let candidate = makeUpdateCandidate()
        let transport = StubUpdateTransport()
        transport.provideDownload(url: candidate.archive.browserDownloadURL.absoluteString, file: payload, statusCode: 404)
        let stagingRoot = root.appending(path: "staging", directoryHint: .isDirectory)
        let service = UpdateService(
            transport: transport, currentVersion: "1.0.0", architecture: .arm64, stagingRoot: stagingRoot)
        await #expect(throws: UpdateError.httpStatus(404)) {
            try await service.downloadAndPrepare(candidate) { _ in }
        }
        #expect(try FileManager.default.contentsOfDirectory(atPath: stagingRoot.path).isEmpty)
    }
}
