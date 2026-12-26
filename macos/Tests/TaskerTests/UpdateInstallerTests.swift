import Foundation
import Testing
@testable import Tasker

@Suite struct UpdateInstallerTests {
    @Test func helperScriptIsValidPOSIXShell() throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let script = root.appending(path: "install-update.sh")
        try Data(UpdateInstallerScript.source.utf8).write(to: script)
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/sh")
        process.arguments = ["-n", script.path]
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        try process.run()
        process.waitUntilExit()
        #expect(process.terminationStatus == 0)
    }

    @Test func helperScriptUsesArgsQuotesBackupAndRollback() {
        let source = UpdateInstallerScript.source
        #expect(source.contains("old_pid=\"$1\""))
        #expect(source.contains("target_app=\"$3\""))
        #expect(source.contains("backup_app=\"$4\""))
        #expect(source.contains("while kill -0 \"$old_pid\""))
        #expect(source.contains("mv \"$target_app\" \"$backup_app\""))
        #expect(source.contains("mv \"$incoming\" \"$target_app\""))
        #expect(source.contains("/usr/bin/open -n \"$target_app\""))
        #expect(source.contains("restore()"))
        #expect(source.contains("xattr -dr com.apple.quarantine"))
        #expect(!source.contains("eval "))
    }

    @Test func planPassesPathsAndVersionAsPositionalArguments() throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let staging = root.appending(path: "staging", directoryHint: .isDirectory)
        let stagedApp = staging.appending(path: "payload/Tasker.app", directoryHint: .isDirectory)
        try writeTestBundle(at: stagedApp, version: "2.0.0")
        let installed = root.appending(path: "Installed", directoryHint: .isDirectory)
        let target = installed.appending(path: "Tasker.app", directoryHint: .isDirectory)
        try writeTestBundle(at: target, version: "1.0.0")
        let logs = root.appending(path: "logs", directoryHint: .isDirectory)
        let prepared = PreparedUpdate(
            candidate: makeUpdateCandidate(),
            stagingDirectory: staging,
            applicationURL: stagedApp,
            verifiedSHA256: "abc"
        )
        let installer = UpdateInstaller(processID: 4242, logsDirectory: logs)

        let plan = try installer.makePlan(prepared: prepared, target: target)

        #expect(plan.scriptURL == staging.appending(path: "install-update.sh"))
        #expect(plan.scriptArguments == [
            "4242",
            stagedApp.path,
            target.path,
            installed.appending(path: ".Tasker.app.tasker-backup").path,
            logs.appending(path: "update.log").path,
            "2.0.0",
            staging.path,
        ])
        #expect(plan.backupApplication.deletingLastPathComponent() == installed)
        #expect(plan.expectedVersion == "2.0.0")
    }

    @Test func hostileLookingPathsStayArgumentsAndNeverEnterTheScript() throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let staging = root.appending(path: "staging", directoryHint: .isDirectory)
        let stagedApp = staging.appending(path: "payload/Tasker.app", directoryHint: .isDirectory)
        try writeTestBundle(at: stagedApp, version: "2.0.0")
        let parent = root.appending(path: "Odd $(touch pwned)", directoryHint: .isDirectory)
        let target = parent.appending(path: "Tasker `id`.app", directoryHint: .isDirectory)
        try writeTestBundle(at: target, version: "1.0.0")
        let prepared = PreparedUpdate(
            candidate: makeUpdateCandidate(),
            stagingDirectory: staging,
            applicationURL: stagedApp,
            verifiedSHA256: nil
        )
        let installer = UpdateInstaller(processID: 7, logsDirectory: root.appending(path: "logs", directoryHint: .isDirectory))

        let plan = try installer.makePlan(prepared: prepared, target: target)

        #expect(plan.scriptArguments[2] == target.path)
        #expect(plan.scriptArguments[3] == parent.appending(path: ".Tasker.app.tasker-backup").path)
        #expect(!UpdateInstallerScript.source.contains("pwned"))
        #expect(!UpdateInstallerScript.source.contains("`id`"))
        #expect(!UpdateInstallerScript.source.contains(root.path))
    }

    @Test func planRejectsANonApplicationTarget() throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let staging = root.appending(path: "staging", directoryHint: .isDirectory)
        let stagedApp = staging.appending(path: "payload/Tasker.app", directoryHint: .isDirectory)
        try writeTestBundle(at: stagedApp, version: "2.0.0")
        let target = root.appending(path: "not-an-app", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: target, withIntermediateDirectories: true)
        let prepared = PreparedUpdate(
            candidate: makeUpdateCandidate(), stagingDirectory: staging, applicationURL: stagedApp, verifiedSHA256: nil)
        let installer = UpdateInstaller(processID: 7, logsDirectory: root.appending(path: "logs", directoryHint: .isDirectory))

        #expect(throws: UpdateError.installationUnavailable(.notAnApplication)) {
            _ = try installer.makePlan(prepared: prepared, target: target)
        }
    }

    @Test func planReportsAMissingPreparedBundle() throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let staging = root.appending(path: "staging", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: staging, withIntermediateDirectories: true)
        let target = root.appending(path: "Tasker.app", directoryHint: .isDirectory)
        try writeTestBundle(at: target, version: "1.0.0")
        let prepared = PreparedUpdate(
            candidate: makeUpdateCandidate(),
            stagingDirectory: staging,
            applicationURL: staging.appending(path: "payload/Tasker.app"),
            verifiedSHA256: nil
        )
        let installer = UpdateInstaller(processID: 7, logsDirectory: root.appending(path: "logs", directoryHint: .isDirectory))
        #expect(throws: UpdateError.preparedMissing) {
            _ = try installer.makePlan(prepared: prepared, target: target)
        }
    }

    @Test func availabilityClassifiesDevelopingTemporaryReadOnlyAndMalformedBundles() throws {
        let root = try updateTestDirectory()
        defer { try? FileManager.default.removeItem(at: root) }
        let application = root.appending(path: "Tasker.app", directoryHint: .isDirectory)
        try writeTestBundle(at: application, version: "1.0.0")
        let installed = UpdateInstallAvailability.classify(bundleURL: application, location: .installed) { _ in true }
        #expect(installed == .available(applicationURL: application))
        #expect(UpdateInstallAvailability.classify(bundleURL: application, location: .development) { _ in true } == .development)
        #expect(UpdateInstallAvailability.classify(bundleURL: application, location: .temporary) { _ in true } == .temporary)
        #expect(UpdateInstallAvailability.classify(bundleURL: application, location: .installed) { _ in false }
            == .notWritable(path: root.path))
        #expect(UpdateInstallAvailability.classify(bundleURL: root, location: .installed) { _ in true } == .notAnApplication)
        #expect(installed.applicationURL == application)
        #expect(installed.isAvailable)
    }
}
