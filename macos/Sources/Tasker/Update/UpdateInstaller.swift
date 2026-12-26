import Foundation

struct UpdateInstallPlan: Equatable, Sendable {
    let scriptURL: URL
    let scriptArguments: [String]
    let processID: Int32
    let stagedApplication: URL
    let targetApplication: URL
    let backupApplication: URL
    let logURL: URL
    let stagingDirectory: URL
    let expectedVersion: String
}

enum UpdateInstallerScript {
    /// The script receives every path as a positional argument; no user path
    /// is ever interpolated into shell source. It waits for the old process to
    /// exit, copies the new bundle next to the target (same volume), renames
    /// the old bundle to a backup, renames the new one into place, starts it
    /// and rolls back when any step fails.
    static let source = #"""
#!/bin/sh
# Tasker update helper. Paths and the version arrive as positional arguments.
set -u
trap '' HUP INT TERM

if [ "$#" -lt 7 ]; then
  exit 2
fi

old_pid="$1"
staged_app="$2"
target_app="$3"
backup_app="$4"
log_file="$5"
expected_version="$6"
staging_dir="$7"
incoming=""
backed_up=0

log() {
  printf '%s %s\n' "$(date -u '+%Y-%m-%dT%H:%M:%SZ')" "$*" >> "$log_file" 2>/dev/null || true
}

cleanup_stage() {
  if [ -n "$staging_dir" ]; then
    rm -rf "$staging_dir" 2>/dev/null || true
  fi
}

restore() {
  if [ "$backed_up" -eq 1 ] && [ -d "$backup_app" ]; then
    rm -rf "$target_app" 2>/dev/null || true
    if mv "$backup_app" "$target_app" 2>/dev/null; then
      backed_up=0
      log "restored the previous version"
      /usr/bin/open -n "$target_app" >/dev/null 2>&1 || true
    else
      log "could not restore the previous version from $backup_app"
    fi
  fi
  if [ -n "$incoming" ]; then
    rm -rf "$incoming" 2>/dev/null || true
  fi
  cleanup_stage
}

fail_restore() {
  log "ERROR: $*"
  restore
  exit 1
}

is_running() {
  ps -axo command= | TASKER_UPDATE_EXECUTABLE="$target_app/Contents/MacOS/Tasker" /usr/bin/awk 'index($0, ENVIRON["TASKER_UPDATE_EXECUTABLE"]) > 0 { found = 1 } END { exit !found }'
}

if [ ! -d "$staged_app" ] || [ ! -x "$staged_app/Contents/MacOS/Tasker" ]; then
  fail_restore "the staged application is missing"
fi
if [ ! -d "$target_app" ]; then
  fail_restore "the target application is missing: $target_app"
fi

parent="$(dirname "$target_app")"
incoming="$parent/.Tasker.app.update-incoming-$$"

if [ ! -w "$parent" ]; then
  fail_restore "the target folder is not writable: $parent"
fi

actual_version="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$staged_app/Contents/Info.plist" 2>/dev/null || true)"
if [ "$actual_version" != "$expected_version" ]; then
  fail_restore "unexpected version '$actual_version', expected '$expected_version'"
fi

attempt=0
while kill -0 "$old_pid" 2>/dev/null; do
  attempt=$((attempt + 1))
  if [ "$attempt" -gt 300 ]; then
    fail_restore "Tasker did not exit within 60 seconds"
  fi
  sleep 0.2
done

/usr/bin/xattr -dr com.apple.quarantine "$staged_app" >/dev/null 2>&1 || true

if [ -e "$backup_app" ]; then
  if ! rm -rf "$backup_app"; then
    log "ERROR: could not remove the stale backup: $backup_app"
    cleanup_stage
    exit 1
  fi
fi

rm -rf "$incoming"
if ! /usr/bin/ditto "$staged_app" "$incoming"; then
  fail_restore "could not copy the new application"
fi

if ! mv "$target_app" "$backup_app"; then
  fail_restore "could not back up the old application"
fi
backed_up=1

if ! mv "$incoming" "$target_app"; then
  fail_restore "could not put the new application in place"
fi

if ! /usr/bin/open -n "$target_app" >/dev/null 2>&1; then
  fail_restore "could not launch the new application"
fi

attempt=0
running=0
while [ "$attempt" -lt 40 ]; do
  if is_running; then
    running=1
    break
  fi
  attempt=$((attempt + 1))
  sleep 0.25
done

if [ "$running" -eq 1 ]; then
  # The process existed a moment ago. Make sure it is still alive after the
  # initial launch instead of trusting a process that died right away.
  sleep 2
  if ! is_running; then
    running=0
  fi
fi

if [ "$running" -ne 1 ]; then
  fail_restore "the new application did not start"
fi

log "updated to $expected_version"
rm -rf "$backup_app"
cleanup_stage
exit 0
"""#
}

/// Writes the helper next to the prepared bundle and starts it detached from
/// the current app. The helper is a normal child process; it survives the
/// parent's exit and waits for the parent PID to disappear before swapping.
struct UpdateInstaller: UpdateInstalling {
    let processID: Int32
    let logsDirectory: URL

    init(processID: Int32 = ProcessInfo.processInfo.processIdentifier, logsDirectory: URL? = nil) {
        self.processID = processID
        self.logsDirectory = logsDirectory ?? Self.defaultLogsDirectory()
    }

    static func defaultLogsDirectory() -> URL {
        let library = FileManager.default.urls(for: .libraryDirectory, in: .userDomainMask).first
            ?? URL(fileURLWithPath: NSHomeDirectory()).appending(path: "Library")
        return library.appending(path: "Logs/Tasker", directoryHint: .isDirectory)
    }

    func makePlan(prepared: PreparedUpdate, target: URL) throws -> UpdateInstallPlan {
        let fileManager = FileManager.default
        guard target.pathExtension.lowercased() == "app",
              fileManager.fileExists(atPath: target.appending(path: "Contents/Info.plist").path),
              fileManager.fileExists(atPath: target.appending(path: "Contents/MacOS/Tasker").path) else {
            throw UpdateError.installationUnavailable(.notAnApplication)
        }
        guard fileManager.fileExists(atPath: prepared.applicationURL.path) else {
            throw UpdateError.preparedMissing
        }
        let parent = target.deletingLastPathComponent()
        guard fileManager.isWritableFile(atPath: parent.path) else {
            throw UpdateError.installationUnavailable(.notWritable(path: parent.path))
        }

        let scriptURL = prepared.stagingDirectory.appending(path: "install-update.sh")
        let backup = parent.appending(path: ".Tasker.app.tasker-backup")
        let log = logsDirectory.appending(path: "update.log")
        let arguments = [
            String(processID),
            prepared.applicationURL.path,
            target.path,
            backup.path,
            log.path,
            prepared.version.description,
            prepared.stagingDirectory.path,
        ]
        return UpdateInstallPlan(
            scriptURL: scriptURL,
            scriptArguments: arguments,
            processID: processID,
            stagedApplication: prepared.applicationURL,
            targetApplication: target,
            backupApplication: backup,
            logURL: log,
            stagingDirectory: prepared.stagingDirectory,
            expectedVersion: prepared.version.description
        )
    }

    func install(prepared: PreparedUpdate, target: URL) throws {
        let plan = try makePlan(prepared: prepared, target: target)
        let fileManager = FileManager.default
        do {
            try fileManager.createDirectory(at: logsDirectory, withIntermediateDirectories: true)
            try Data(UpdateInstallerScript.source.utf8).write(to: plan.scriptURL, options: .atomic)
            try fileManager.setAttributes([.posixPermissions: 0o700], ofItemAtPath: plan.scriptURL.path)
        } catch {
            throw UpdateError.storage(error.localizedDescription)
        }

        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/sh")
        process.arguments = [plan.scriptURL.path] + plan.scriptArguments
        process.currentDirectoryURL = URL(fileURLWithPath: "/")
        process.standardInput = FileHandle.nullDevice
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        do {
            try process.run()
        } catch {
            throw UpdateError.installFailed(error.localizedDescription)
        }
        UpdateHelperProcessRegistry.shared.hold(process)
    }
}

/// Keeps the spawned helper alive while the app is finishing its termination.
/// The child is re-parented by the system after the app exits.
private final class UpdateHelperProcessRegistry: @unchecked Sendable {
    static let shared = UpdateHelperProcessRegistry()
    private let lock = NSLock()
    private var processes: [Process] = []

    func hold(_ process: Process) {
        lock.withLock {
            processes.removeAll { !$0.isRunning }
            processes.append(process)
        }
    }
}
