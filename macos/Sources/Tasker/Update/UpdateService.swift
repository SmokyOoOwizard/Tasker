import CryptoKit
import Foundation

struct UpdateHTTPResponse: Sendable {
    let data: Data
    let statusCode: Int
    let headers: [String: String]

    init(data: Data, statusCode: Int, headers: [String: String] = [:]) {
        self.data = data
        self.statusCode = statusCode
        self.headers = headers
    }

    func header(_ name: String) -> String? {
        headers.first { $0.key.caseInsensitiveCompare(name) == .orderedSame }?.value
    }
}

struct DownloadedUpdate: Sendable {
    let fileURL: URL
    let statusCode: Int
}

/// The network boundary of the updater. Tests replace it with a stub; the app
/// uses `URLSessionUpdateTransport`. No credential is ever added to a request.
protocol UpdateTransport: Sendable {
    func send(_ request: URLRequest) async throws -> UpdateHTTPResponse
    func download(_ request: URLRequest, progress: @escaping @Sendable (Double?) -> Void) async throws -> DownloadedUpdate
}

enum UpdateEndpoint {
    static let latestRelease = URL(string: "https://api.github.com/repos/SmokyOoOwizard/Tasker/releases/latest")!
}

/// Checks GitHub Releases and prepares the matching archive for installation.
struct UpdateService: Sendable {
    let transport: any UpdateTransport
    let currentVersion: String
    let architecture: UpdateArchitecture
    let latestReleaseURL: URL
    let stagingRoot: URL
    let userAgent: String

    init(
        transport: any UpdateTransport,
        currentVersion: String,
        architecture: UpdateArchitecture = .current,
        latestReleaseURL: URL = UpdateEndpoint.latestRelease,
        stagingRoot: URL = FileManager.default.temporaryDirectory,
        userAgent: String? = nil
    ) {
        self.transport = transport
        self.currentVersion = currentVersion
        self.architecture = architecture
        self.latestReleaseURL = latestReleaseURL
        self.stagingRoot = stagingRoot
        self.userAgent = userAgent ?? "Tasker-macOS/\(currentVersion)"
    }

    func checkForUpdate() async throws -> UpdateCheckResult {
        let response = try await send(releaseRequest())
        // GitHub answers 404 when a repository has no published release yet.
        if response.statusCode == 404 { return .noStableRelease }
        if let error = statusError(for: response) { throw error }
        let release: GitHubRelease
        do {
            release = try JSONDecoder().decode(GitHubRelease.self, from: response.data)
        } catch {
            throw UpdateError.unexpectedResponse(error.localizedDescription)
        }
        guard let current = SemanticVersion(currentVersion) else {
            throw UpdateError.invalidVersion(currentVersion)
        }
        return try UpdateReleasePolicy.select(release: release, currentVersion: current, architecture: architecture)
    }

    /// Downloads the release zip, verifies the matching SHA-256 asset when the
    /// release has one, unpacks it and checks that it is a Tasker.app of the
    /// expected version. On any failure the temporary staging directory is
    /// removed.
    func downloadAndPrepare(
        _ candidate: UpdateCandidate,
        progress: @escaping @Sendable (Double?) -> Void
    ) async throws -> PreparedUpdate {
        let fileManager = FileManager.default
        let stage = stagingRoot.appending(path: "TaskerUpdate-\(UUID().uuidString)", directoryHint: .isDirectory)
        do {
            try fileManager.createDirectory(at: stage, withIntermediateDirectories: true)
        } catch {
            throw UpdateError.storage(error.localizedDescription)
        }

        do {
            let archiveURL = stage.appending(path: candidate.archive.name)
            var archiveRequest = assetRequest(candidate.archive.browserDownloadURL)
            archiveRequest.timeoutInterval = 600
            let downloaded: DownloadedUpdate
            do {
                downloaded = try await transport.download(archiveRequest, progress: progress)
            } catch let error as UpdateError {
                throw error
            } catch {
                throw UpdateError.transport(error.localizedDescription)
            }
            if let error = statusError(code: downloaded.statusCode, headers: [:]) {
                try? fileManager.removeItem(at: downloaded.fileURL)
                throw error
            }
            do {
                try fileManager.moveItem(at: downloaded.fileURL, to: archiveURL)
            } catch {
                try? fileManager.removeItem(at: downloaded.fileURL)
                throw UpdateError.storage(error.localizedDescription)
            }

            var verifiedSHA256: String?
            if let checksumAsset = candidate.checksum {
                let response = try await send(assetRequest(checksumAsset.browserDownloadURL))
                if let error = statusError(for: response) { throw error }
                let text = String(decoding: response.data, as: UTF8.self)
                guard let expected = SHA256Digest.parse(text) else { throw UpdateError.checksumFile }
                let actual: String
                do {
                    actual = try SHA256Digest.hex(ofFileAt: archiveURL)
                } catch {
                    throw UpdateError.storage(error.localizedDescription)
                }
                guard actual == expected else {
                    throw UpdateError.checksumMismatch(expected: expected, actual: actual)
                }
                verifiedSHA256 = actual
            }

            try Task.checkCancellation()
            let payload = stage.appending(path: "payload", directoryHint: .isDirectory)
            do {
                try fileManager.createDirectory(at: payload, withIntermediateDirectories: true)
            } catch {
                throw UpdateError.storage(error.localizedDescription)
            }
            let extraction = try await UpdateProcess.run(
                executable: "/usr/bin/ditto",
                arguments: ["-x", "-k", archiveURL.path, payload.path]
            )
            guard extraction.status == 0 else { throw UpdateError.archive }

            let application = payload.appending(path: "Tasker.app", directoryHint: .isDirectory)
            try UpdateBundleInspector.validate(application, expectedVersion: candidate.version.description)
            return PreparedUpdate(
                candidate: candidate,
                stagingDirectory: stage,
                applicationURL: application,
                verifiedSHA256: verifiedSHA256
            )
        } catch {
            try? fileManager.removeItem(at: stage)
            if let error = error as? UpdateError { throw error }
            throw UpdateError.unknown(error.localizedDescription)
        }
    }

    private func releaseRequest() -> URLRequest {
        var request = URLRequest(url: latestReleaseURL)
        request.httpMethod = "GET"
        request.cachePolicy = .reloadIgnoringLocalCacheData
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        request.setValue(userAgent, forHTTPHeaderField: "User-Agent")
        request.setValue("2022-11-28", forHTTPHeaderField: "X-GitHub-Api-Version")
        return request
    }

    private func assetRequest(_ url: URL) -> URLRequest {
        var request = URLRequest(url: url)
        request.httpMethod = "GET"
        request.cachePolicy = .reloadIgnoringLocalCacheData
        request.setValue("application/octet-stream", forHTTPHeaderField: "Accept")
        request.setValue(userAgent, forHTTPHeaderField: "User-Agent")
        return request
    }

    private func send(_ request: URLRequest) async throws -> UpdateHTTPResponse {
        do {
            return try await transport.send(request)
        } catch let error as UpdateError {
            throw error
        } catch {
            throw UpdateError.transport(error.localizedDescription)
        }
    }

    private func statusError(for response: UpdateHTTPResponse) -> UpdateError? {
        statusError(code: response.statusCode, headers: response.headers)
    }

    private func statusError(code: Int, headers: [String: String]) -> UpdateError? {
        if (200..<300).contains(code) { return nil }
        let remaining = headers.first { $0.key.caseInsensitiveCompare("x-ratelimit-remaining") == .orderedSame }?.value
        let retryAfter = headers.first { $0.key.caseInsensitiveCompare("retry-after") == .orderedSame }?.value
        if code == 429 || (code == 403 && (remaining == "0" || retryAfter != nil)) {
            return .rateLimited
        }
        return .httpStatus(code)
    }
}

/// SHA-256 helpers. The file hash is streamed so a large app archive is never
/// loaded into memory as a whole.
enum SHA256Digest {
    static func parse(_ text: String) -> String? {
        guard let token = text.split(whereSeparator: { $0.isWhitespace }).first.map(String.init) else { return nil }
        let hex = token.lowercased()
        guard hex.count == 64, hex.allSatisfy({ $0.isHexDigit && $0.isASCII }) else { return nil }
        return hex
    }

    static func hex(of data: Data) -> String {
        SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
    }

    static func hex(ofFileAt url: URL) throws -> String {
        let handle = try FileHandle(forReadingFrom: url)
        defer { try? handle.close() }
        var hasher = SHA256()
        while let chunk = try handle.read(upToCount: 1024 * 1024), !chunk.isEmpty {
            hasher.update(data: chunk)
        }
        return hasher.finalize().map { String(format: "%02x", $0) }.joined()
    }
}

struct UpdateProcessResult: Sendable {
    let status: Int32
    let stderr: String
}

enum UpdateProcess {
    /// Runs a helper executable off the main actor. `ditto` is only used with
    /// fixed arguments built by the updater, never with a shell.
    static func run(executable: String, arguments: [String]) async throws -> UpdateProcessResult {
        try await Task.detached(priority: .userInitiated) {
            let process = Process()
            process.executableURL = URL(fileURLWithPath: executable)
            process.arguments = arguments
            let errorPipe = Pipe()
            process.standardOutput = FileHandle.nullDevice
            process.standardError = errorPipe
            try process.run()
            let data = errorPipe.fileHandleForReading.readDataToEndOfFile()
            process.waitUntilExit()
            return UpdateProcessResult(
                status: process.terminationStatus,
                stderr: String(decoding: data, as: UTF8.self)
            )
        }.value
    }
}

enum UpdateBundleInspector {
    static func validate(_ application: URL, expectedVersion: String) throws {
        let fileManager = FileManager.default
        let info = application.appending(path: "Contents/Info.plist")
        let executable = application.appending(path: "Contents/MacOS/Tasker")
        guard fileManager.fileExists(atPath: info.path),
              fileManager.isExecutableFile(atPath: executable.path) else {
            throw UpdateError.archive
        }
        let data: Data
        do {
            data = try Data(contentsOf: info)
        } catch {
            throw UpdateError.archive
        }
        guard let plist = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any],
              let version = plist["CFBundleShortVersionString"] as? String else {
            throw UpdateError.archive
        }
        guard version == expectedVersion else {
            throw UpdateError.versionMismatch(found: version, expected: expectedVersion)
        }
    }
}
