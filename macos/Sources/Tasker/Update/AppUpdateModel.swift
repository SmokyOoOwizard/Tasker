import Foundation
import Observation

protocol UpdateInstalling: Sendable {
    func install(prepared: PreparedUpdate, target: URL) throws
}

/// Drives one update check at a time: checking, available, downloading with
/// progress, ready, installing, error. It never installs without an explicit
/// call from the user; checking and downloading do not change the app.
@MainActor
@Observable
final class AppUpdateModel {
    enum Phase: Equatable, Sendable {
        case idle
        case checking
        case upToDate(latestVersion: SemanticVersion)
        case noStableRelease
        case available(UpdateCandidate)
        case downloading(version: String, fraction: Double?)
        case ready(PreparedUpdate)
        case installing(version: String)
        case failed(UpdateError)
    }

    private(set) var phase: Phase = .idle
    let currentVersion: String
    let availability: UpdateInstallAvailability
    @ObservationIgnored private let service: UpdateService
    @ObservationIgnored private let installer: any UpdateInstalling

    init(
        currentVersion: String,
        availability: UpdateInstallAvailability,
        service: UpdateService,
        installer: any UpdateInstalling = UpdateInstaller()
    ) {
        self.currentVersion = currentVersion
        self.availability = availability
        self.service = service
        self.installer = installer
    }

    static func live() -> AppUpdateModel {
        let version = AppInfo.version
        let service = UpdateService(
            transport: URLSessionUpdateTransport(),
            currentVersion: version,
            architecture: .current
        )
        return AppUpdateModel(
            currentVersion: version,
            availability: .current(),
            service: service,
            installer: UpdateInstaller()
        )
    }

    var isBusy: Bool {
        switch phase {
        case .checking, .downloading, .installing: true
        default: false
        }
    }

    var canCheck: Bool {
        switch phase {
        case .checking, .downloading, .ready, .installing: false
        default: true
        }
    }

    var canDownload: Bool {
        if case .available = phase { return true }
        return false
    }

    var canInstall: Bool {
        if case .ready = phase, availability.isAvailable { return true }
        return false
    }

    func check() async {
        guard canCheck else { return }
        phase = .checking
        do {
            switch try await service.checkForUpdate() {
            case .upToDate(let latest):
                phase = .upToDate(latestVersion: latest)
            case .available(let candidate):
                phase = .available(candidate)
            case .noStableRelease:
                phase = .noStableRelease
            }
        } catch {
            phase = .failed(UpdateError.from(error))
        }
    }

    func download() async {
        guard case .available(let candidate) = phase else { return }
        phase = .downloading(version: candidate.version.description, fraction: 0)
        let onProgress: @Sendable (Double?) -> Void = { [weak self] fraction in
            Task { @MainActor [weak self] in
                guard let self, case .downloading(let version, _) = self.phase else { return }
                self.phase = .downloading(version: version, fraction: fraction)
            }
        }
        do {
            let prepared = try await service.downloadAndPrepare(candidate, progress: onProgress)
            phase = .ready(prepared)
        } catch {
            phase = .failed(UpdateError.from(error))
        }
    }

    /// Starts the detached helper. The caller terminates the app when this
    /// returns `true`; the helper waits for the process to exit and then swaps
    /// the bundle and opens the new version.
    func installAndRestart() async -> Bool {
        guard case .ready(let prepared) = phase else { return false }
        guard case .available(let target) = availability else {
            phase = .failed(.installationUnavailable(availability))
            return false
        }
        phase = .installing(version: prepared.version.description)
        do {
            try installer.install(prepared: prepared, target: target)
            return true
        } catch {
            phase = .failed(UpdateError.from(error))
            return false
        }
    }
}
