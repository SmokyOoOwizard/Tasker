import Foundation

/// The architecture suffix used by the macOS release assets, for example
/// `Tasker-1.2.0-osx-arm64.zip`.
enum UpdateArchitecture: String, CaseIterable, Sendable {
    case arm64 = "osx-arm64"
    case x64 = "osx-x64"

    static var current: UpdateArchitecture {
        #if arch(arm64)
        return .arm64
        #else
        return .x64
        #endif
    }
}

/// A SemVer 2.0 version with an optional leading `v`, as used by GitHub tags.
/// The core accepts one to three numeric components; a missing minor or patch
/// component is zero. Build metadata does not take part in ordering.
struct SemanticVersion: Hashable, Comparable, Sendable, CustomStringConvertible {
    let major: Int
    let minor: Int
    let patch: Int
    let prerelease: [String]
    let build: [String]

    init(major: Int, minor: Int = 0, patch: Int = 0, prerelease: [String] = [], build: [String] = []) {
        self.major = major
        self.minor = minor
        self.patch = patch
        self.prerelease = prerelease
        self.build = build
    }

    init?(_ text: String) {
        var value = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !value.isEmpty else { return nil }
        if value.first == "v" || value.first == "V" { value.removeFirst() }
        guard !value.isEmpty else { return nil }

        let plusParts = value.split(separator: "+", maxSplits: 1, omittingEmptySubsequences: false)
        let beforeBuild = String(plusParts[0])
        let minusParts = beforeBuild.split(separator: "-", maxSplits: 1, omittingEmptySubsequences: false)
        let coreParts = minusParts[0].split(separator: ".", omittingEmptySubsequences: false)
        guard (1...3).contains(coreParts.count) else { return nil }

        var numbers: [Int] = []
        for part in coreParts {
            guard !part.isEmpty, part.allSatisfy({ $0.isASCII && $0.isNumber }), let number = Int(part), number >= 0 else { return nil }
            numbers.append(number)
        }

        var prerelease: [String] = []
        if minusParts.count == 2 {
            guard !minusParts[1].isEmpty else { return nil }
            prerelease = minusParts[1].split(separator: ".", omittingEmptySubsequences: false).map(String.init)
            guard prerelease.allSatisfy(Self.validIdentifier) else { return nil }
        }

        var build: [String] = []
        if plusParts.count == 2 {
            guard !plusParts[1].isEmpty else { return nil }
            build = plusParts[1].split(separator: ".", omittingEmptySubsequences: false).map(String.init)
            guard build.allSatisfy(Self.validIdentifier) else { return nil }
        }

        self.init(
            major: numbers[0],
            minor: numbers.count > 1 ? numbers[1] : 0,
            patch: numbers.count > 2 ? numbers[2] : 0,
            prerelease: prerelease,
            build: build
        )
    }

    private static func validIdentifier(_ identifier: String) -> Bool {
        guard !identifier.isEmpty else { return false }
        return identifier.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-") }
    }

    var isPrerelease: Bool { !prerelease.isEmpty }

    /// The version without prerelease or build metadata, as used in asset names.
    var core: String { "\(major).\(minor).\(patch)" }

    var description: String {
        var text = core
        if !prerelease.isEmpty { text += "-" + prerelease.joined(separator: ".") }
        if !build.isEmpty { text += "+" + build.joined(separator: ".") }
        return text
    }

    /// Build metadata is ignored for precedence and therefore also for
    /// equality, keeping `==` consistent with `<`.
    static func == (lhs: SemanticVersion, rhs: SemanticVersion) -> Bool {
        lhs.major == rhs.major && lhs.minor == rhs.minor && lhs.patch == rhs.patch
            && lhs.prerelease == rhs.prerelease
    }

    func hash(into hasher: inout Hasher) {
        hasher.combine(major)
        hasher.combine(minor)
        hasher.combine(patch)
        for identifier in prerelease { hasher.combine(identifier) }
    }

    static func < (lhs: SemanticVersion, rhs: SemanticVersion) -> Bool {
        if lhs.major != rhs.major { return lhs.major < rhs.major }
        if lhs.minor != rhs.minor { return lhs.minor < rhs.minor }
        if lhs.patch != rhs.patch { return lhs.patch < rhs.patch }

        if lhs.prerelease.isEmpty || rhs.prerelease.isEmpty {
            return !lhs.prerelease.isEmpty && rhs.prerelease.isEmpty
        }
        for (left, right) in zip(lhs.prerelease, rhs.prerelease) where left != right {
            if let leftNumber = Int(left), let rightNumber = Int(right) {
                return leftNumber < rightNumber
            }
            if Int(left) != nil { return true }
            if Int(right) != nil { return false }
            return left < right
        }
        return lhs.prerelease.count < rhs.prerelease.count
    }
}

struct GitHubReleaseAsset: Codable, Equatable, Sendable {
    let name: String
    let browserDownloadURL: URL
    let size: Int?

    enum CodingKeys: String, CodingKey {
        case name
        case browserDownloadURL = "browser_download_url"
        case size
    }

    init(name: String, browserDownloadURL: URL, size: Int? = nil) {
        self.name = name
        self.browserDownloadURL = browserDownloadURL
        self.size = size
    }
}

/// The fields of a GitHub release that the updater uses. Unknown fields are
/// ignored, so GitHub can add more without breaking old clients.
struct GitHubRelease: Codable, Equatable, Sendable {
    let tagName: String
    let name: String?
    let body: String?
    let htmlURL: URL?
    let draft: Bool
    let prerelease: Bool
    let assets: [GitHubReleaseAsset]
    let publishedAt: String?

    enum CodingKeys: String, CodingKey {
        case tagName = "tag_name"
        case name
        case body
        case htmlURL = "html_url"
        case draft
        case prerelease
        case assets
        case publishedAt = "published_at"
    }

    init(
        tagName: String,
        name: String? = nil,
        body: String? = nil,
        htmlURL: URL? = nil,
        draft: Bool = false,
        prerelease: Bool = false,
        assets: [GitHubReleaseAsset] = [],
        publishedAt: String? = nil
    ) {
        self.tagName = tagName
        self.name = name
        self.body = body
        self.htmlURL = htmlURL
        self.draft = draft
        self.prerelease = prerelease
        self.assets = assets
        self.publishedAt = publishedAt
    }

    init(from decoder: any Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        tagName = try container.decode(String.self, forKey: .tagName)
        name = try container.decodeIfPresent(String.self, forKey: .name)
        body = try container.decodeIfPresent(String.self, forKey: .body)
        htmlURL = try container.decodeIfPresent(URL.self, forKey: .htmlURL)
        draft = try container.decodeIfPresent(Bool.self, forKey: .draft) ?? false
        prerelease = try container.decodeIfPresent(Bool.self, forKey: .prerelease) ?? false
        assets = try container.decodeIfPresent([GitHubReleaseAsset].self, forKey: .assets) ?? []
        publishedAt = try container.decodeIfPresent(String.self, forKey: .publishedAt)
    }
}

/// A newer stable release that has an archive for the current architecture.
struct UpdateCandidate: Equatable, Sendable {
    let version: SemanticVersion
    let tagName: String
    let name: String?
    let notes: String
    let releaseURL: URL?
    let archive: GitHubReleaseAsset
    let checksum: GitHubReleaseAsset?
    let diskImage: GitHubReleaseAsset?
}

/// A verified archive unpacked into a temporary directory, ready to be put in
/// place of the running application.
struct PreparedUpdate: Equatable, Sendable {
    let candidate: UpdateCandidate
    let stagingDirectory: URL
    let applicationURL: URL
    let verifiedSHA256: String?

    var version: SemanticVersion { candidate.version }
}

enum UpdateCheckResult: Equatable, Sendable {
    case upToDate(latest: SemanticVersion)
    case available(UpdateCandidate)
    case noStableRelease
}

/// Turns a decoded release into an update candidate, or reports that there is
/// nothing to install. Asset names use the version from the release tag without
/// a leading `v`, exactly as `scripts/macos-build.sh package` names them.
enum UpdateReleasePolicy {
    static func archiveName(for version: SemanticVersion, architecture: UpdateArchitecture) -> String {
        "Tasker-\(version.core)-\(architecture.rawValue).zip"
    }

    static func diskImageName(for version: SemanticVersion, architecture: UpdateArchitecture) -> String {
        "Tasker-\(version.core)-\(architecture.rawValue).dmg"
    }

    static func select(
        release: GitHubRelease,
        currentVersion: SemanticVersion,
        architecture: UpdateArchitecture
    ) throws -> UpdateCheckResult {
        guard !release.draft, !release.prerelease else { return .noStableRelease }
        guard let latest = SemanticVersion(release.tagName) else {
            throw UpdateError.invalidVersion(release.tagName)
        }
        guard !latest.isPrerelease else { return .noStableRelease }
        guard latest > currentVersion else { return .upToDate(latest: latest) }

        let archiveName = archiveName(for: latest, architecture: architecture)
        guard let archive = release.assets.first(where: { $0.name == archiveName }) else {
            throw UpdateError.missingArchive(version: latest.core, name: archiveName)
        }
        let checksum = release.assets.first(where: { $0.name == archiveName + ".sha256" })
        let diskImage = release.assets.first(where: { $0.name == diskImageName(for: latest, architecture: architecture) })
        return .available(UpdateCandidate(
            version: latest,
            tagName: release.tagName,
            name: release.name,
            notes: release.body ?? "",
            releaseURL: release.htmlURL,
            archive: archive,
            checksum: checksum,
            diskImage: diskImage
        ))
    }
}

/// Whether the currently running bundle can be replaced in place. A build
/// product, a disk image, AppTranslocation and a read-only folder all report a
/// reason that can be shown to the user.
enum UpdateInstallAvailability: Equatable, Sendable {
    case available(applicationURL: URL)
    case development
    case temporary
    case notWritable(path: String)
    case notAnApplication

    var isAvailable: Bool {
        if case .available = self { return true }
        return false
    }

    var applicationURL: URL? {
        if case .available(let url) = self { return url }
        return nil
    }

    func message(_ l: Localizer) -> String {
        switch self {
        case .available: return ""
        case .development: return l.string(.appUpdateUnavailableDevelopment)
        case .temporary: return l.string(.appUpdateUnavailableTemporary)
        case .notWritable: return l.string(.appUpdateUnavailableNotWritable)
        case .notAnApplication: return l.string(.appUpdateUnavailableNotApplication)
        }
    }

    static func current(bundleURL: URL = Bundle.main.bundleURL) -> UpdateInstallAvailability {
        classify(bundleURL: bundleURL, location: InstallLocation.current) { url in
            FileManager.default.isWritableFile(atPath: url.path)
        }
    }

    static func classify(
        bundleURL: URL,
        location: InstallLocation,
        isWritable: (URL) -> Bool
    ) -> UpdateInstallAvailability {
        if location == .temporary { return .temporary }
        if location == .development { return .development }
        let info = bundleURL.appending(path: "Contents/Info.plist")
        let executable = bundleURL.appending(path: "Contents/MacOS/Tasker")
        guard bundleURL.pathExtension.lowercased() == "app",
              FileManager.default.fileExists(atPath: info.path),
              FileManager.default.fileExists(atPath: executable.path) else {
            return .notAnApplication
        }
        let parent = bundleURL.deletingLastPathComponent()
        guard isWritable(parent) else { return .notWritable(path: parent.path) }
        return .available(applicationURL: bundleURL)
    }
}

enum UpdateError: Error, Equatable, Sendable {
    case transport(String)
    case httpStatus(Int)
    case rateLimited
    case unexpectedResponse(String)
    case invalidVersion(String)
    case missingArchive(version: String, name: String)
    case checksumFile
    case checksumMismatch(expected: String, actual: String)
    case archive
    case versionMismatch(found: String, expected: String)
    case preparedMissing
    case storage(String)
    case installationUnavailable(UpdateInstallAvailability)
    case installFailed(String)
    case unknown(String)

    static func from(_ error: any Error) -> UpdateError {
        (error as? UpdateError) ?? .unknown(error.localizedDescription)
    }

    func message(_ l: Localizer) -> String {
        switch self {
        case .transport(let detail):
            return l.string(.appUpdateErrorTransport, detail)
        case .httpStatus(let code):
            return l.string(.appUpdateErrorHTTP, String(code))
        case .rateLimited:
            return l.string(.appUpdateErrorRateLimited)
        case .unexpectedResponse(let detail):
            return detail.isEmpty ? l.string(.appUpdateErrorResponse) : l.string(.appUpdateErrorResponseDetail, detail)
        case .invalidVersion(let value):
            return l.string(.appUpdateErrorInvalidVersion, value)
        case .missingArchive(let version, let name):
            return l.string(.appUpdateErrorMissingArchive, name, version)
        case .checksumFile:
            return l.string(.appUpdateErrorChecksumFile)
        case .checksumMismatch:
            return l.string(.appUpdateErrorChecksumMismatch)
        case .archive:
            return l.string(.appUpdateErrorArchive)
        case .versionMismatch(let found, let expected):
            return l.string(.appUpdateErrorBundleVersion, found, expected)
        case .preparedMissing:
            return l.string(.appUpdateErrorPreparedMissing)
        case .storage(let detail):
            return l.string(.appUpdateErrorStorage, detail)
        case .installationUnavailable(let availability):
            return availability.message(l)
        case .installFailed(let detail):
            return l.string(.appUpdateErrorInstall, detail)
        case .unknown(let detail):
            return l.string(.appUpdateErrorUnknown, detail)
        }
    }
}
