import Foundation
import Testing
@testable import Tasker

private final class FakeCommandRunner: CommandRunning, @unchecked Sendable {
    private let lock = NSLock()
    private var outputs: [String: CommandResult] = [:]
    private var _commands: [[String]] = []

    var commands: [[String]] { lock.withLock { _commands } }

    func set(_ arguments: [String], result: CommandResult) {
        lock.withLock { outputs[arguments.joined(separator: " ")] = result }
    }

    func run(_ executable: String, _ arguments: [String]) async -> CommandResult {
        lock.withLock { _commands.append(arguments) }
        let key = arguments.joined(separator: " ")
        return lock.withLock { outputs[key] } ?? CommandResult(exitCode: 0, output: "")
    }
}

@MainActor
struct DaemonAdminModelTests {
    @Test func readsConfiguredStateFromTheConsole() async {
        let runner = FakeCommandRunner()
        runner.set(["mcp", "port", "--json"], result: CommandResult(exitCode: 0, output: "{\"port\":6000}"))
        runner.set(["mcp", "autostart", "status", "--json"], result: CommandResult(exitCode: 0, output: "{\"manager\":\"launchd\",\"enabled\":true,\"loaded\":true}"))
        runner.set(["mcp", "web", "--json"], result: CommandResult(exitCode: 0, output: "{\"enabled\":true}"))
        runner.set(["mcp", "workspace", "list", "--json"], result: CommandResult(exitCode: 0, output: "[{\"kind\":\"files\",\"path\":\"/p\",\"unsupported\":null}]"))

        let model = DaemonAdminModel(runner: runner, console: "/x/tasker")
        await model.refresh()

        #expect(model.settingsPort == 6000)
        #expect(model.autostartEnabled == true)
        #expect(model.serveWeb == true)
        #expect(model.workspaces.map(\.path) == ["/p"])
    }

    @Test func actionsMapToConsoleCommands() async {
        let runner = FakeCommandRunner()
        runner.set(["mcp", "port", "--json"], result: CommandResult(exitCode: 0, output: "{\"port\":5719}"))
        runner.set(["mcp", "autostart", "status", "--json"], result: CommandResult(exitCode: 0, output: "{\"manager\":\"launchd\",\"enabled\":false,\"loaded\":false}"))
        runner.set(["mcp", "web", "--json"], result: CommandResult(exitCode: 0, output: "{\"enabled\":true}"))
        runner.set(["mcp", "workspace", "list", "--json"], result: CommandResult(exitCode: 0, output: "[]"))

        let model = DaemonAdminModel(runner: runner, console: "/x/tasker")
        _ = await model.start()
        _ = await model.stop()
        _ = await model.restart()
        _ = await model.setAutostart(true)
        _ = await model.setServeWeb(false)
        _ = await model.setPort(6001)
        _ = await model.addWorkspace("/w")
        _ = await model.removeWorkspace("/w")

        #expect(runner.commands.contains(["mcp", "start"]))
        #expect(runner.commands.contains(["mcp", "stop"]))
        #expect(runner.commands.contains(["mcp", "restart"]))
        #expect(runner.commands.contains(["mcp", "autostart", "enable"]))
        #expect(runner.commands.contains(["mcp", "web", "off"]))
        #expect(runner.commands.contains(["mcp", "port", "6001"]))
        #expect(runner.commands.contains(["mcp", "workspace", "add", "/w"]))
        #expect(runner.commands.contains(["mcp", "workspace", "remove", "/w"]))
    }

    @Test func portChangeRestartsTheDaemon() async {
        let runner = FakeCommandRunner()
        runner.set(["mcp", "port", "--json"], result: CommandResult(exitCode: 0, output: "{\"port\":5719}"))
        runner.set(["mcp", "autostart", "status", "--json"], result: CommandResult(exitCode: 0, output: "{\"manager\":\"launchd\",\"enabled\":false,\"loaded\":false}"))
        runner.set(["mcp", "web", "--json"], result: CommandResult(exitCode: 0, output: "{\"enabled\":true}"))
        runner.set(["mcp", "workspace", "list", "--json"], result: CommandResult(exitCode: 0, output: "[]"))

        let model = DaemonAdminModel(runner: runner, console: "/x/tasker")
        _ = await model.setPort(6001)

        #expect(runner.commands.contains(["mcp", "port", "6001"]))
        #expect(runner.commands.contains(["mcp", "restart"]))
    }

    @Test func failedCommandReturnsItsMessage() async {
        let runner = FakeCommandRunner()
        runner.set(["mcp", "stop"], result: CommandResult(exitCode: 1, output: "boom"))
        runner.set(["mcp", "port", "--json"], result: CommandResult(exitCode: 0, output: "{\"port\":5719}"))
        runner.set(["mcp", "autostart", "status", "--json"], result: CommandResult(exitCode: 0, output: "{\"manager\":\"launchd\",\"enabled\":false,\"loaded\":false}"))
        runner.set(["mcp", "web", "--json"], result: CommandResult(exitCode: 0, output: "{\"enabled\":true}"))
        runner.set(["mcp", "workspace", "list", "--json"], result: CommandResult(exitCode: 0, output: "[]"))

        let model = DaemonAdminModel(runner: runner, console: "/x/tasker")
        let error = await model.stop()

        #expect(error == "boom")
        #expect(model.error == "boom")
    }
}
