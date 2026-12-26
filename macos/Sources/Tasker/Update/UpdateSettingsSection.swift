import AppKit
import SwiftUI

/// The small Updates section of the application settings: current version,
/// explicit "Check for Updates", release notes, download progress and an
/// "Install and Restart" button once a verified bundle is ready.
struct UpdateSettingsSection: View {
    @Environment(AppUpdateModel.self) private var updates
    @Environment(WorkspaceSessions.self) private var sessions
    @Environment(\.localizer) private var l
    @State private var confirmationShown = false
    @State private var confirmationMessage = ""
    @State private var confirmationVersion = ""

    var body: some View {
        Section(l.string(.appUpdateHeading)) {
            HStack {
                Text(l.string(.placeholderVersion, updates.currentVersion))
                    .monospacedDigit()
                Spacer(minLength: 0)
                Button(l.string(.appUpdateCheck)) {
                    Task { await updates.check() }
                }
                .disabled(!updates.canCheck)
            }
            if !updates.availability.isAvailable {
                Text(updates.availability.message(l))
                    .font(.design(DesignTypography.smallSize))
                    .foregroundStyle(DesignColor.mut.color)
                    .fixedSize(horizontal: false, vertical: true)
            }
            phaseContent
            Text(l.string(.appUpdateAdHocNote))
                .font(.design(DesignTypography.smallSize))
                .foregroundStyle(DesignColor.mut.color)
                .fixedSize(horizontal: false, vertical: true)
        }
        .confirmationDialog(
            l.string(.appUpdateConfirmTitle, confirmationVersion),
            isPresented: $confirmationShown,
            titleVisibility: .visible
        ) {
            Button(l.string(.appUpdateInstall)) { confirmInstall() }
            Button(l.string(.commonCancel), role: .cancel) {}
        } message: {
            Text(confirmationMessage)
        }
    }

    @ViewBuilder
    private var phaseContent: some View {
        switch updates.phase {
        case .idle:
            EmptyView()
        case .checking:
            HStack(spacing: DesignSpacing.gap8) {
                ProgressView().controlSize(.small)
                Text(l.string(.appUpdateChecking))
            }
        case .upToDate:
            Text(l.string(.appUpdateUpToDate))
        case .noStableRelease:
            Text(l.string(.appUpdateNoStable))
        case .available(let candidate):
            VStack(alignment: .leading, spacing: DesignSpacing.gap8) {
                Text(l.string(.appUpdateAvailable, candidate.version.description))
                    .font(.design(DesignTypography.baseSize, weight: .semibold))
                notes(candidate.notes)
                HStack(spacing: DesignSpacing.gap10) {
                    Button(l.string(.appUpdateDownload)) {
                        Task { await updates.download() }
                    }
                    .disabled(!updates.canDownload)
                    if let diskImage = candidate.diskImage {
                        Button(l.string(.appUpdateDownloadDMG)) {
                            NSWorkspace.shared.open(diskImage.browserDownloadURL)
                        }
                        .buttonStyle(.link)
                    }
                }
            }
        case .downloading(let version, let fraction):
            VStack(alignment: .leading, spacing: DesignSpacing.gap6) {
                Text(l.string(.appUpdateAvailable, version))
                if let fraction {
                    ProgressView(value: min(max(fraction, 0), 1))
                        .progressViewStyle(.linear)
                    Text(l.string(.appUpdateDownloadingWithProgress, String(Int((fraction * 100).rounded()))))
                        .font(.design(DesignTypography.smallSize))
                        .foregroundStyle(DesignColor.mut.color)
                } else {
                    HStack(spacing: DesignSpacing.gap8) {
                        ProgressView().controlSize(.small)
                        Text(l.string(.appUpdateDownloading))
                    }
                }
            }
        case .ready(let prepared):
            VStack(alignment: .leading, spacing: DesignSpacing.gap8) {
                Text(l.string(.appUpdateReady, prepared.version.description))
                    .font(.design(DesignTypography.baseSize, weight: .semibold))
                if prepared.verifiedSHA256 == nil {
                    Text(l.string(.appUpdateNoChecksum))
                        .font(.design(DesignTypography.smallSize))
                        .foregroundStyle(DesignColor.amber.color)
                        .fixedSize(horizontal: false, vertical: true)
                }
                Button(l.string(.appUpdateInstall)) { requestInstall(prepared) }
                    .disabled(!updates.canInstall)
            }
        case .installing:
            HStack(spacing: DesignSpacing.gap8) {
                ProgressView().controlSize(.small)
                Text(l.string(.appUpdateInstalling))
            }
        case .failed(let error):
            Text(error.message(l))
                .font(.design(DesignTypography.smallSize))
                .foregroundStyle(DesignColor.red.color)
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    @ViewBuilder
    private func notes(_ text: String) -> some View {
        if !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            VStack(alignment: .leading, spacing: DesignSpacing.gap6) {
                Text(l.string(.appUpdateNotes))
                    .font(.design(DesignTypography.smallSize, weight: .semibold))
                ScrollView {
                    Text(text)
                        .font(.design(DesignTypography.smallSize))
                        .textSelection(.enabled)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                .frame(maxHeight: 130)
            }
            .padding(DesignSpacing.gap8)
            .background(DesignColor.panel.color, in: RoundedRectangle(cornerRadius: DesignRadius.card))
        }
    }

    private func requestInstall(_ prepared: PreparedUpdate) {
        let target = updates.availability.applicationURL
        let parentPath = target?.deletingLastPathComponent().path ?? ""
        var message = l.string(.appUpdateConfirmMessage, parentPath)
        let drafts = sessions.unsavedTabNames()
        if !drafts.isEmpty {
            message += "\n\n" + l.string(.appUpdateConfirmUnsaved, drafts.joined(separator: ", "))
        }
        confirmationVersion = prepared.version.description
        confirmationMessage = message
        confirmationShown = true
    }

    private func confirmInstall() {
        Task {
            if await updates.installAndRestart() {
                NSApp.terminate(nil)
            }
        }
    }
}
