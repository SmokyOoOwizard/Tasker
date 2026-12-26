import Foundation
import Testing
@testable import Tasker

@Suite struct SemanticVersionTests {
    @Test func parsesPrefixesAndShortCoreVersions() {
        #expect(SemanticVersion("v1.2.3")?.description == "1.2.3")
        #expect(SemanticVersion("1.2")?.description == "1.2.0")
        #expect(SemanticVersion("1")?.description == "1.0.0")
        #expect(SemanticVersion(" 1.2.3 ")?.description == "1.2.3")
        #expect(SemanticVersion("1.2.3-rc.1+build.7")?.prerelease == ["rc", "1"])
        #expect(SemanticVersion("1.2.3+sha.abc")?.build == ["sha", "abc"])
        #expect(SemanticVersion("") == nil)
        #expect(SemanticVersion("nightly") == nil)
        #expect(SemanticVersion("1.2.3.4") == nil)
        #expect(SemanticVersion("1.2.x") == nil)
        #expect(SemanticVersion("1.2.3-") == nil)
        #expect(SemanticVersion("1.2.3+") == nil)
        #expect(SemanticVersion("1.2.3-beta..1") == nil)
    }

    @Test func ordersVersionsBySemanticVersionRules() {
        #expect(SemanticVersion("1.10.0")! > SemanticVersion("1.9.9")!)
        #expect(SemanticVersion("2.0.0")! > SemanticVersion("1.99.99")!)
        #expect(SemanticVersion("1.0.0")! == SemanticVersion("v1.0.0+build.7")!)
        #expect(SemanticVersion("1.0.0-alpha")! < SemanticVersion("1.0.0")!)
        #expect(SemanticVersion("1.0.0-alpha")! < SemanticVersion("1.0.0-alpha.1")!)
        #expect(SemanticVersion("1.0.0-alpha.2")! < SemanticVersion("1.0.0-alpha.10")!)
        #expect(SemanticVersion("1.0.0-alpha.1")! < SemanticVersion("1.0.0-alpha.beta")!)
        #expect(SemanticVersion("1.0.0-beta.2")! < SemanticVersion("1.0.0-beta.11")!)
        #expect(SemanticVersion("1.0.0-rc.1")! < SemanticVersion("1.0.0")!)
        #expect(SemanticVersion("1.1.0-rc.1")! > SemanticVersion("1.0.0")!)
    }
}

@Suite struct GitHubReleaseDecodingTests {
    private let sample = """
    {
      "tag_name": "v2.0.0",
      "name": "Tasker 2.0.0",
      "body": "Release notes",
      "html_url": "https://github.com/SmokyOoOwizard/Tasker/releases/tag/v2.0.0",
      "draft": false,
      "prerelease": false,
      "published_at": "2026-12-01T12:00:00Z",
      "assets": [
        {
          "name": "Tasker-2.0.0-osx-arm64.zip",
          "browser_download_url": "https://github.com/SmokyOoOwizard/Tasker/releases/download/v2.0.0/Tasker-2.0.0-osx-arm64.zip",
          "size": 12345
        },
        {
          "name": "Tasker-2.0.0-osx-arm64.zip.sha256",
          "browser_download_url": "https://github.com/SmokyOoOwizard/Tasker/releases/download/v2.0.0/Tasker-2.0.0-osx-arm64.zip.sha256"
        }
      ]
    }
    """

    @Test func decodesReleaseFieldsAndAssets() throws {
        let release = try JSONDecoder().decode(GitHubRelease.self, from: Data(sample.utf8))
        #expect(release.tagName == "v2.0.0")
        #expect(release.name == "Tasker 2.0.0")
        #expect(release.body == "Release notes")
        #expect(release.htmlURL?.absoluteString == "https://github.com/SmokyOoOwizard/Tasker/releases/tag/v2.0.0")
        #expect(!release.draft)
        #expect(!release.prerelease)
        #expect(release.assets.count == 2)
        #expect(release.assets[0].name == "Tasker-2.0.0-osx-arm64.zip")
        #expect(release.assets[0].size == 12345)
        #expect(release.assets[0].browserDownloadURL.absoluteString.hasSuffix("Tasker-2.0.0-osx-arm64.zip"))
        #expect(release.assets[1].size == nil)
    }

    @Test func toleratesOmittedOptionalFields() throws {
        let release = try JSONDecoder().decode(GitHubRelease.self, from: Data(#"{"tag_name":"v1.0.0"}"#.utf8))
        #expect(release.tagName == "v1.0.0")
        #expect(release.assets.isEmpty)
        #expect(!release.draft)
        #expect(!release.prerelease)
        #expect(release.body == nil)
    }
}

@Suite struct UpdateReleasePolicyTests {
    private func asset(_ name: String) -> GitHubReleaseAsset {
        GitHubReleaseAsset(name: name, browserDownloadURL: URL(string: "https://example.invalid/\(name)")!)
    }

    private func release(
        tag: String = "v2.0.0",
        draft: Bool = false,
        prerelease: Bool = false,
        assets: [GitHubReleaseAsset]? = nil
    ) -> GitHubRelease {
        let all = [
            "Tasker-2.0.0-osx-arm64.zip",
            "Tasker-2.0.0-osx-arm64.zip.sha256",
            "Tasker-2.0.0-osx-arm64.dmg",
            "Tasker-2.0.0-osx-x64.zip",
            "Tasker-2.0.0-osx-x64.zip.sha256",
            "Tasker-2.0.0-osx-x64.dmg",
        ].map(asset)
        return GitHubRelease(
            tagName: tag,
            name: "Tasker",
            body: "Release notes",
            htmlURL: URL(string: "https://example.invalid/release"),
            draft: draft,
            prerelease: prerelease,
            assets: assets ?? all
        )
    }

    @Test func choosesArm64ZipWithChecksumAndDiskImage() throws {
        let result = try UpdateReleasePolicy.select(
            release: release(), currentVersion: SemanticVersion("1.0.0")!, architecture: .arm64)
        guard case .available(let candidate) = result else {
            Issue.record("expected an update")
            return
        }
        #expect(candidate.version == SemanticVersion("2.0.0")!)
        #expect(candidate.tagName == "v2.0.0")
        #expect(candidate.archive.name == "Tasker-2.0.0-osx-arm64.zip")
        #expect(candidate.checksum?.name == "Tasker-2.0.0-osx-arm64.zip.sha256")
        #expect(candidate.diskImage?.name == "Tasker-2.0.0-osx-arm64.dmg")
        #expect(candidate.notes == "Release notes")
        #expect(candidate.releaseURL?.absoluteString == "https://example.invalid/release")
    }

    @Test func choosesTheZipForTheRequestedArchitecture() throws {
        let result = try UpdateReleasePolicy.select(
            release: release(), currentVersion: SemanticVersion("1.0.0")!, architecture: .x64)
        guard case .available(let candidate) = result else {
            Issue.record("expected an update")
            return
        }
        #expect(candidate.archive.name == "Tasker-2.0.0-osx-x64.zip")
        #expect(candidate.checksum?.name == "Tasker-2.0.0-osx-x64.zip.sha256")
        #expect(candidate.diskImage?.name == "Tasker-2.0.0-osx-x64.dmg")
    }

    @Test func sameOrOlderReleaseIsUpToDate() throws {
        let same = try UpdateReleasePolicy.select(
            release: release(tag: "v1.0.0", assets: []),
            currentVersion: SemanticVersion("1.0.0")!,
            architecture: .arm64
        )
        #expect(same == .upToDate(latest: SemanticVersion("1.0.0")!))
        let older = try UpdateReleasePolicy.select(
            release: release(tag: "v0.9.0", assets: []),
            currentVersion: SemanticVersion("1.0.0")!,
            architecture: .arm64
        )
        #expect(older == .upToDate(latest: SemanticVersion("0.9.0")!))
    }

    @Test func draftAndPrereleaseReleasesAreIgnored() throws {
        let current = SemanticVersion("1.0.0")!
        #expect(try UpdateReleasePolicy.select(release: release(draft: true), currentVersion: current, architecture: .arm64) == .noStableRelease)
        #expect(try UpdateReleasePolicy.select(release: release(prerelease: true), currentVersion: current, architecture: .arm64) == .noStableRelease)
        #expect(try UpdateReleasePolicy.select(release: release(tag: "v2.0.0-rc.1"), currentVersion: current, architecture: .arm64) == .noStableRelease)
    }

    @Test func missingArchiveNamesTheExpectedAsset() {
        let onlyX64 = release(assets: [
            asset("Tasker-2.0.0-osx-x64.zip"),
            asset("Tasker-2.0.0-osx-x64.zip.sha256"),
        ])
        #expect(throws: UpdateError.missingArchive(version: "2.0.0", name: "Tasker-2.0.0-osx-arm64.zip")) {
            try UpdateReleasePolicy.select(
                release: onlyX64, currentVersion: SemanticVersion("1.0.0")!, architecture: .arm64)
        }
    }

    @Test func missingChecksumAndDiskImageAreOptional() throws {
        let archive = asset("Tasker-2.0.0-osx-arm64.zip")
        let result = try UpdateReleasePolicy.select(
            release: release(assets: [archive]),
            currentVersion: SemanticVersion("1.0.0")!,
            architecture: .arm64
        )
        guard case .available(let candidate) = result else {
            Issue.record("expected an update")
            return
        }
        #expect(candidate.checksum == nil)
        #expect(candidate.diskImage == nil)
    }

    @Test func invalidTagIsReported() {
        #expect(throws: UpdateError.invalidVersion("nightly")) {
            try UpdateReleasePolicy.select(
                release: release(tag: "nightly"),
                currentVersion: SemanticVersion("1.0.0")!,
                architecture: .arm64
            )
        }
    }

    @Test func assetNamesMatchThePackagingConvention() {
        let version = SemanticVersion("1.1.0-rc.1")!
        #expect(UpdateReleasePolicy.archiveName(for: version, architecture: .arm64) == "Tasker-1.1.0-osx-arm64.zip")
        #expect(UpdateReleasePolicy.diskImageName(for: version, architecture: .x64) == "Tasker-1.1.0-osx-x64.dmg")
    }
}

@Suite struct UpdateServiceRequestTests {
    @Test func sendsGitHubHeadersWithoutACredential() async throws {
        let transport = StubUpdateTransport()
        transport.respond(url: UpdateEndpoint.latestRelease.absoluteString, try releaseResponse(GitHubRelease(tagName: "v1.0.0")))
        let service = UpdateService(transport: transport, currentVersion: "1.0.0", architecture: .arm64)

        let result = try await service.checkForUpdate()
        #expect(result == .upToDate(latest: SemanticVersion("1.0.0")!))
        let request = try #require(transport.requests.first)
        #expect(request.url == UpdateEndpoint.latestRelease)
        #expect(request.value(forHTTPHeaderField: "Accept") == "application/vnd.github+json")
        #expect(request.value(forHTTPHeaderField: "User-Agent") == "Tasker-macOS/1.0.0")
        #expect(request.value(forHTTPHeaderField: "X-GitHub-Api-Version") == "2022-11-28")
        #expect(request.value(forHTTPHeaderField: "Authorization") == nil)
    }

    @Test func noPublishedReleaseIsNotAnError() async throws {
        let transport = StubUpdateTransport()
        transport.respond(url: UpdateEndpoint.latestRelease.absoluteString, UpdateHTTPResponse(data: Data("{}".utf8), statusCode: 404))
        let service = UpdateService(transport: transport, currentVersion: "1.0.0", architecture: .arm64)
        #expect(try await service.checkForUpdate() == .noStableRelease)
    }

    @Test func rateLimitAndServerErrorsAreClassified() async throws {
        let transport = StubUpdateTransport()
        transport.respond(
            url: UpdateEndpoint.latestRelease.absoluteString,
            UpdateHTTPResponse(data: Data(), statusCode: 403, headers: ["X-RateLimit-Remaining": "0"])
        )
        let service = UpdateService(transport: transport, currentVersion: "1.0.0", architecture: .arm64)
        await #expect(throws: UpdateError.rateLimited) { try await service.checkForUpdate() }

        transport.respond(url: UpdateEndpoint.latestRelease.absoluteString, UpdateHTTPResponse(data: Data(), statusCode: 500))
        await #expect(throws: UpdateError.httpStatus(500)) { try await service.checkForUpdate() }
    }

    @Test func malformedReleaseJSONIsReported() async {
        let transport = StubUpdateTransport()
        transport.respond(url: UpdateEndpoint.latestRelease.absoluteString, UpdateHTTPResponse(data: Data("not json".utf8), statusCode: 200))
        let service = UpdateService(transport: transport, currentVersion: "1.0.0", architecture: .arm64)
        do {
            _ = try await service.checkForUpdate()
            Issue.record("expected an error")
        } catch let error as UpdateError {
            guard case .unexpectedResponse = error else {
                Issue.record("unexpected error: \(error)")
                return
            }
        } catch {
            Issue.record("unexpected error: \(error)")
        }
    }
}
