import Foundation
@testable import Tasker

final class StubUpdateTransport: UpdateTransport, @unchecked Sendable {
    private let lock = NSLock()
    private var responses: [String: UpdateHTTPResponse] = [:]
    private var sendErrors: [String: UpdateError] = [:]
    private var downloads: [String: DownloadedUpdate] = [:]
    private var downloadErrors: [String: UpdateError] = [:]
    private var recordedRequests: [URLRequest] = []
    private var recordedProgress: [Double?] = []

    /// A delay between progress steps lets a test observe the downloading state.
    var downloadStepDelayMilliseconds = 0
    var downloadProgressSteps: [Double?] = [0.5, 1]

    func respond(url: String, _ response: UpdateHTTPResponse) {
        lock.withLock {
            responses[url] = response
            sendErrors[url] = nil
        }
    }

    func failSend(url: String, error: UpdateError) {
        lock.withLock { sendErrors[url] = error }
    }

    func provideDownload(url: String, file: URL, statusCode: Int = 200) {
        lock.withLock {
            downloads[url] = DownloadedUpdate(fileURL: file, statusCode: statusCode)
            downloadErrors[url] = nil
        }
    }

    func failDownload(url: String, error: UpdateError) {
        lock.withLock { downloadErrors[url] = error }
    }

    var requests: [URLRequest] {
        lock.withLock { recordedRequests }
    }

    var progressValues: [Double?] {
        lock.withLock { recordedProgress }
    }

    func send(_ request: URLRequest) async throws -> UpdateHTTPResponse {
        lock.withLock { recordedRequests.append(request) }
        let key = request.url?.absoluteString ?? ""
        if let error = lock.withLock({ sendErrors[key] }) { throw error }
        if let response = lock.withLock({ responses[key] }) { return response }
        throw UpdateError.unexpectedResponse("Unhandled send: \(key)")
    }

    func download(
        _ request: URLRequest,
        progress: @escaping @Sendable (Double?) -> Void
    ) async throws -> DownloadedUpdate {
        lock.withLock { recordedRequests.append(request) }
        let key = request.url?.absoluteString ?? ""
        let steps = lock.withLock { downloadProgressSteps }
        let delay = lock.withLock { downloadStepDelayMilliseconds }
        for (index, step) in steps.enumerated() {
            lock.withLock { recordedProgress.append(step) }
            progress(step)
            if index < steps.count - 1, delay > 0 {
                try? await Task.sleep(for: .milliseconds(delay))
            }
        }
        if let error = lock.withLock({ downloadErrors[key] }) { throw error }
        if let download = lock.withLock({ downloads[key] }) { return download }
        throw UpdateError.unexpectedResponse("Unhandled download: \(key)")
    }
}

func updateTestDirectory() throws -> URL {
    let url = FileManager.default.temporaryDirectory
        .appending(path: "TaskerUpdateTests-\(UUID().uuidString)", directoryHint: .isDirectory)
    try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    return url
}

/// Writes the minimal application structure the updater validates: an
/// executable named Tasker and an Info.plist with the marketing version.
func writeTestBundle(at application: URL, version: String, bundleIdentifier: String = "com.technotronika.tasker") throws {
    let fileManager = FileManager.default
    let macos = application.appending(path: "Contents/MacOS", directoryHint: .isDirectory)
    try fileManager.createDirectory(at: macos, withIntermediateDirectories: true)
    let executable = macos.appending(path: "Tasker")
    try Data("#!/bin/sh\nexit 0\n".utf8).write(to: executable)
    try fileManager.setAttributes([.posixPermissions: 0o755], ofItemAtPath: executable.path)
    let plist: [String: Any] = [
        "CFBundleIdentifier": bundleIdentifier,
        "CFBundleExecutable": "Tasker",
        "CFBundlePackageType": "APPL",
        "CFBundleShortVersionString": version,
    ]
    let data = try PropertyListSerialization.data(fromPropertyList: plist, format: .xml, options: 0)
    try data.write(to: application.appending(path: "Contents/Info.plist"))
}

/// Creates a zip with the same top-level Tasker.app that
/// `scripts/macos-build.sh package` produces.
func makeTaskerZip(version: String, in root: URL) throws -> URL {
    let payload = root.appending(path: "zip-payload-\(UUID().uuidString)", directoryHint: .isDirectory)
    let application = payload.appending(path: "Tasker.app", directoryHint: .isDirectory)
    try writeTestBundle(at: application, version: version)
    let zip = root.appending(path: "Tasker-\(version)-osx-arm64.zip")
    let process = Process()
    process.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
    process.arguments = ["-c", "-k", "--keepParent", application.path, zip.path]
    let errors = Pipe()
    process.standardError = errors
    process.standardOutput = FileHandle.nullDevice
    try process.run()
    let data = errors.fileHandleForReading.readDataToEndOfFile()
    process.waitUntilExit()
    guard process.terminationStatus == 0 else {
        throw NSError(domain: "UpdateTestSupport", code: Int(process.terminationStatus), userInfo: [
            NSLocalizedDescriptionKey: String(decoding: data, as: UTF8.self),
        ])
    }
    return zip
}

func makeUpdateCandidate(
    versionText: String = "2.0.0",
    architecture: UpdateArchitecture = .arm64,
    checksum: Bool = true,
    diskImage: Bool = true
) -> UpdateCandidate {
    let version = SemanticVersion(versionText)!
    let archiveName = UpdateReleasePolicy.archiveName(for: version, architecture: architecture)
    let asset = GitHubReleaseAsset(
        name: archiveName,
        browserDownloadURL: URL(string: "https://example.invalid/\(archiveName)")!
    )
    let checksumAsset = checksum ? GitHubReleaseAsset(
        name: archiveName + ".sha256",
        browserDownloadURL: URL(string: "https://example.invalid/\(archiveName).sha256")!
    ) : nil
    let dmgName = UpdateReleasePolicy.diskImageName(for: version, architecture: architecture)
    let dmgAsset = diskImage ? GitHubReleaseAsset(
        name: dmgName,
        browserDownloadURL: URL(string: "https://example.invalid/\(dmgName)")!
    ) : nil
    return UpdateCandidate(
        version: version,
        tagName: "v\(versionText)",
        name: "Tasker \(versionText)",
        notes: "Release notes",
        releaseURL: URL(string: "https://example.invalid/releases/v\(versionText)")!,
        archive: asset,
        checksum: checksumAsset,
        diskImage: dmgAsset
    )
}

func releaseResponse(_ release: GitHubRelease, statusCode: Int = 200) throws -> UpdateHTTPResponse {
    let data = try JSONEncoder().encode(release)
    return UpdateHTTPResponse(data: data, statusCode: statusCode)
}
