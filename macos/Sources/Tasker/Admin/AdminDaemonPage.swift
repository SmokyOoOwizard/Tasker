import Foundation
import Observation
import SwiftUI

struct DaemonWorkspaceEntry: Equatable, Sendable, Identifiable {
    var kind: String
    var path: String
    var unsupported: String?

    var id: String { path }
}

@MainActor
@Observable
final class DaemonAdminModel {
    private(set) var settingsPort: Int?
    private(set) var autostartEnabled: Bool?
    private(set) var serveWeb: Bool?
    private(set) var workspaces: [DaemonWorkspaceEntry] = []
    private(set) var busy = false
    private(set) var error: String?

    @ObservationIgnored private let runner: any CommandRunning
    @ObservationIgnored private let console: String

    init(runner: any CommandRunning, console: String) {
        self.runner = runner
        self.console = console
    }

    static func live() -> DaemonAdminModel {
        DaemonAdminModel(runner: SystemCommandRunner(), console: Bundle.main.bundleURL.appending(path: "Contents/Helpers/tasker").path)
    }

    func refresh() async {
        async let port = readPort()
        async let autostart = readAutostart()
        async let web = readWeb()
        async let list = readWorkspaces()
        let (newPort, newAutostart, newWeb, newWorkspaces) = await (port, autostart, web, list)
        settingsPort = newPort
        autostartEnabled = newAutostart
        serveWeb = newWeb
        if let newWorkspaces { workspaces = newWorkspaces }
    }

    func start() async -> String? {
        await run(["mcp", "start"])
    }

    func stop() async -> String? {
        await run(["mcp", "stop"])
    }

    func restart() async -> String? {
        await run(["mcp", "restart"])
    }

    func setAutostart(_ enabled: Bool) async -> String? {
        await run(["mcp", "autostart", enabled ? "enable" : "disable"])
    }

    func setServeWeb(_ enabled: Bool) async -> String? {
        await run(["mcp", "web", enabled ? "on" : "off"])
    }

    func setPort(_ port: Int) async -> String? {
        if let failure = await run(["mcp", "port", String(port)]) { return failure }
        return await run(["mcp", "restart"])
    }

    func addWorkspace(_ path: String) async -> String? {
        await run(["mcp", "workspace", "add", path])
    }

    func removeWorkspace(_ path: String) async -> String? {
        await run(["mcp", "workspace", "remove", path])
    }

    private func readPort() async -> Int? {
        let result = await runner.run(console, ["mcp", "port", "--json"])
        guard result.succeeded, let data = result.output.data(using: .utf8),
              let value = try? JSONDecoder().decode(PortPayload.self, from: data) else { return nil }
        return value.port
    }

    private func readAutostart() async -> Bool? {
        let result = await runner.run(console, ["mcp", "autostart", "status", "--json"])
        guard result.succeeded, let data = result.output.data(using: .utf8),
              let value = try? JSONDecoder().decode(AutostartPayload.self, from: data) else { return nil }
        return value.enabled
    }

    private func readWeb() async -> Bool? {
        let result = await runner.run(console, ["mcp", "web", "--json"])
        guard result.succeeded, let data = result.output.data(using: .utf8),
              let value = try? JSONDecoder().decode(WebPayload.self, from: data) else { return nil }
        return value.enabled
    }

    private func readWorkspaces() async -> [DaemonWorkspaceEntry]? {
        let result = await runner.run(console, ["mcp", "workspace", "list", "--json"])
        guard result.succeeded, let data = result.output.data(using: .utf8),
              let value = try? JSONDecoder().decode([WorkspacePayload].self, from: data) else { return nil }
        return value.map { DaemonWorkspaceEntry(kind: $0.kind, path: $0.path, unsupported: $0.unsupported) }
    }

    private func run(_ arguments: [String]) async -> String? {
        guard !busy else { return nil }
        busy = true
        defer { busy = false }
        let result = await runner.run(console, arguments)
        if !result.succeeded {
            let message = result.output.trimmingCharacters(in: .whitespacesAndNewlines)
            error = message.isEmpty ? String(result.exitCode) : message
            return error
        }
        error = nil
        await refresh()
        return nil
    }
}

private struct PortPayload: Decodable {
    var port: Int
}

private struct AutostartPayload: Decodable {
    var manager: String
    var enabled: Bool
    var loaded: Bool
}

private struct WebPayload: Decodable {
    var enabled: Bool
}

private struct WorkspacePayload: Decodable {
    var kind: String
    var path: String
    var unsupported: String?
}

struct AdminDaemonPage: View {
    @Environment(DaemonConnection.self) private var connection
    @Environment(WorkspaceTabSession.self) private var session
    @Environment(\.localizer) private var l
    @State private var model: DaemonAdminModel?
    @State private var confirmingStop = false
    @State private var removing: String?
    @State private var portText = ""
    @State private var newWorkspace = ""

    var body: some View {
        SettingsPageFrame(title: .adminPageDaemon, lead: l.string(.adminDaemonLead)) {
            if let model {
                VStack(alignment: .leading, spacing: DesignSpacing.gap10) {
                    statusCard(model)
                    portCard(model)
                    webCard(model)
                    workspacesCard(model)
                }
                .task { await model.refresh() }
            }
        }
        .task {
            if model == nil {
                model = DaemonAdminModel.live()
                portText = model?.settingsPort.map(String.init) ?? ""
            }
        }
        .onChange(of: model?.settingsPort) { _, newValue in
            portText = newValue.map(String.init) ?? ""
        }
        .confirmationDialog(
            l.string(.adminDaemonStopConfirmTitle), isPresented: $confirmingStop, titleVisibility: .visible
        ) {
            Button(l.string(.adminDaemonStop), role: .destructive) { stopDaemon() }
            Button(l.string(.commonCancel), role: .cancel) {}
        } message: {
            Text(l.string(.adminDaemonStopConfirmBody))
        }
        .confirmationDialog(
            l.string(.adminDaemonWorkspaceRemoveTitle), isPresented: removingBinding, titleVisibility: .visible
        ) {
            Button(l.string(.adminDaemonWorkspaceRemove), role: .destructive) {
                if let path = removing { removeWorkspace(path) }
            }
            Button(l.string(.commonCancel), role: .cancel) {}
        } message: {
            Text(l.string(.adminDaemonWorkspaceRemoveBody, removing ?? ""))
        }
    }

    private var removingBinding: Binding<Bool> {
        Binding(get: { removing != nil }, set: { if !$0 { removing = nil } })
    }

    private var runningStatus: DaemonStatus? { connection.state.status }

    private var appearance: (label: L10nKey, color: DesignColor) {
        switch connection.state {
        case .running: (.adminDaemonRunning, .green)
        case .starting: (.adminDaemonStarting, .amber)
        case .versionMismatch: (.adminDaemonVersionMismatch, .amber)
        case .stopped: (.adminDaemonStopped, .red)
        }
    }

    private func statusCard(_ model: DaemonAdminModel) -> some View {
        SettingsCard {
            HStack(spacing: 6) {
                Circle().fill(appearance.color.color).frame(width: 8, height: 8)
                Text(l.string(appearance.label)).font(.designEmphasis(DesignTypography.baseSize))
            }
            if let status = runningStatus {
                VStack(alignment: .leading, spacing: 4) {
                    if let version = status.version, !version.isEmpty {
                        let build = status.build.map { " (\(l.string(.adminDaemonBuild, $0)))" } ?? ""
                        HStack(spacing: 6) {
                            Text(l.string(.adminDaemonVersion)).foregroundStyle(DesignColor.mut.color)
                            Text(verbatim: version + build).textSelection(.enabled)
                        }
                    }
                    HStack(spacing: 6) {
                        Text(l.string(.adminDaemonProcess)).foregroundStyle(DesignColor.mut.color)
                        Text(l.string(.adminDaemonPidValue, String(status.pid))).textSelection(.enabled)
                    }
                }
                .font(.design(DesignTypography.smallSize))
            }
            HStack(spacing: DesignSpacing.gap8) {
                if case .running = connection.state {
                    Button(l.string(.adminDaemonStop), role: .destructive) { confirmingStop = true }
                        .disabled(model.busy)
                    Button(l.string(.adminDaemonRestart)) { restartDaemon() }
                        .disabled(model.busy)
                } else {
                    Button(l.string(.adminDaemonStart)) { startDaemon() }
                        .disabled(model.busy)
                }
                Toggle(l.string(.adminDaemonAutostart), isOn: autostartBinding(model))
                    .toggleStyle(.switch)
            }
            if let error = model.error {
                Text(l.string(.adminDaemonCommandFailed, error))
                    .font(.design(DesignTypography.smallSize))
                    .foregroundStyle(DesignColor.red.color)
                    .fixedSize(horizontal: false, vertical: true)
            }
            Text(l.string(.adminDaemonManualStopNote))
                .font(.design(DesignTypography.captionSize))
                .foregroundStyle(DesignColor.dim.color)
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    private func portCard(_ model: DaemonAdminModel) -> some View {
        SettingsCard {
            Text(l.string(.adminDaemonPortTitle)).font(.designEmphasis(DesignTypography.baseSize))
            HStack(spacing: DesignSpacing.gap8) {
                TextField(l.string(.adminDaemonPortTitle), text: $portText)
                    .textFieldStyle(.roundedBorder)
                    .frame(width: 120)
                Button(l.string(.adminDaemonApplyPort)) { applyPort(model) }
                    .disabled(model.busy || Int(portText) == nil)
            }
            Text(l.string(.adminDaemonPortNote, "http://127.0.0.1:\(runningStatus?.port ?? model.settingsPort ?? 0)/mcp"))
                .font(.design(DesignTypography.captionSize))
                .foregroundStyle(DesignColor.dim.color)
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    private func workspacesCard(_ model: DaemonAdminModel) -> some View {
        SettingsCard {
            Text(l.string(.adminDaemonWorkspacesTitle)).font(.designEmphasis(DesignTypography.baseSize))
            VStack(spacing: 0) {
                ForEach(model.workspaces) { entry in
                    HStack(spacing: DesignSpacing.gap10) {
                        Text(verbatim: entry.path)
                            .font(.design(DesignTypography.smallSize, mono: true))
                            .lineLimit(1)
                            .truncationMode(.middle)
                        if let state = workspaceState(entry.path) {
                            workspaceChip(state)
                        }
                        Spacer(minLength: 0)
                        SettingsIconButton(icon: .trash, help: l.string(.adminDaemonWorkspaceRemove), destructive: true) {
                            removing = entry.path
                        }
                    }
                    .padding(.vertical, 7)
                    .overlay(alignment: .bottom) { DesignDivider() }
                }
                if model.workspaces.isEmpty {
                    Text(l.string(.adminDaemonWorkspacesEmpty))
                        .foregroundStyle(DesignColor.mut.color)
                        .padding(.vertical, 9)
                }
            }
            HStack(spacing: DesignSpacing.gap8) {
                TextField(l.string(.adminDaemonWorkspaceAddPlaceholder), text: $newWorkspace)
                    .textFieldStyle(.roundedBorder)
                Button(l.string(.adminDaemonWorkspaceAdd)) { addWorkspace(model) }
                    .disabled(model.busy || newWorkspace.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }
    }

    private func webCard(_ model: DaemonAdminModel) -> some View {
        SettingsCard {
            Toggle(l.string(.adminDaemonWeb), isOn: webBinding(model))
                .toggleStyle(.switch)
                .disabled(model.busy)
            Text(l.string(
                .adminDaemonWebHint,
                "http://127.0.0.1:\(runningStatus?.port ?? model.settingsPort ?? 0)/w/<workspace>/"
            ))
            .font(.design(DesignTypography.captionSize))
            .foregroundStyle(DesignColor.dim.color)
            .fixedSize(horizontal: false, vertical: true)
        }
    }

    private func workspaceState(_ path: String) -> String? {
        runningStatus?.workspaces.first { $0.path == path }?.state
    }

    @ViewBuilder
    private func workspaceChip(_ state: String) -> some View {
        switch state {
        case "open":
            WorkspaceStateChip(color: .green, label: l.string(.adminDaemonWorkspaceOpen))
        case "opening":
            WorkspaceStateChip(color: .amber, label: l.string(.adminDaemonWorkspaceOpening))
        default:
            WorkspaceStateChip(color: .red, label: l.string(.adminDaemonWorkspaceFailed))
        }
    }

    private func autostartBinding(_ model: DaemonAdminModel) -> Binding<Bool> {
        Binding(
            get: { model.autostartEnabled ?? false },
            set: { enabled in
                Task {
                    let failure = await model.setAutostart(enabled)
                    if let failure {
                        session.failure(l.string(.adminDaemonCommandFailed, failure))
                    } else {
                        session.notice(l.string(enabled ? .adminDaemonAutostartOn : .adminDaemonAutostartOff))
                    }
                }
            }
        )
    }

    private func webBinding(_ model: DaemonAdminModel) -> Binding<Bool> {
        Binding(
            get: { model.serveWeb ?? true },
            set: { enabled in
                Task {
                    let failure = await model.setServeWeb(enabled)
                    if let failure {
                        session.failure(l.string(.adminDaemonCommandFailed, failure))
                    } else {
                        session.notice(l.string(enabled ? .adminDaemonWebOn : .adminDaemonWebOff))
                    }
                }
            }
        )
    }

    private func startDaemon() {
        Task {
            let failure = await model?.start()
            connection.userStarted()
            if let failure {
                session.failure(l.string(.adminDaemonCommandFailed, failure))
            } else {
                session.notice(l.string(.adminDaemonDoneStart))
            }
        }
    }

    private func stopDaemon() {
        connection.userStopped()
        Task {
            let failure = await model?.stop()
            if let failure {
                session.failure(l.string(.adminDaemonCommandFailed, failure))
            } else {
                session.notice(l.string(.adminDaemonDoneStop))
            }
        }
    }

    private func restartDaemon() {
        Task {
            let failure = await model?.restart()
            if let failure {
                session.failure(l.string(.adminDaemonCommandFailed, failure))
            } else {
                session.notice(l.string(.adminDaemonDoneRestart))
            }
        }
    }

    private func applyPort(_ model: DaemonAdminModel) {
        guard let port = Int(portText) else { return }
        Task {
            let failure = await model.setPort(port)
            if let failure {
                session.failure(l.string(.adminDaemonCommandFailed, failure))
            }
        }
    }

    private func addWorkspace(_ model: DaemonAdminModel) {
        let path = newWorkspace.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !path.isEmpty else { return }
        Task {
            let failure = await model.addWorkspace(path)
            if let failure {
                session.failure(l.string(.adminDaemonCommandFailed, failure))
            } else {
                newWorkspace = ""
                session.notice(l.string(.adminDaemonDoneWorkspaceAdd, path))
            }
        }
    }

    private func removeWorkspace(_ path: String) {
        Task {
            let failure = await model?.removeWorkspace(path)
            if let failure {
                session.failure(l.string(.adminDaemonCommandFailed, failure))
            } else {
                session.notice(l.string(.adminDaemonDoneWorkspaceRemove, path))
            }
        }
    }
}

private struct WorkspaceStateChip: View {
    let color: DesignColor
    let label: String

    var body: some View {
        HStack(spacing: 4) {
            Circle().fill(color.color).frame(width: 6, height: 6)
            Text(label)
        }
        .font(.design(DesignTypography.captionSize))
        .foregroundStyle(color.color)
        .padding(.horizontal, 6)
        .padding(.vertical, 1)
        .overlay(RoundedRectangle(cornerRadius: DesignRadius.tag).strokeBorder(color.color.opacity(0.4), lineWidth: DesignLayout.borderWidth))
    }
}
