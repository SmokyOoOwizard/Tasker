import AppKit
import ApplicationServices
import SwiftUI
import Testing
@testable import Tasker

/// The tab is one combined accessibility element. Its help must contain the
/// project's full path once, not once per child the element was combined from.
@MainActor
@Suite struct WorkspaceTabHelpTests {
    private func attribute(_ element: AXUIElement, _ name: String) -> CFTypeRef? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, name as CFString, &value) == .success else { return nil }
        return value
    }

    private func tabHelps(in element: AXUIElement) -> [String] {
        var helps: [String] = []
        if (attribute(element, kAXRoleAttribute) as? String) == kAXButtonRole,
           let help = attribute(element, kAXHelpAttribute) as? String {
            helps.append(help)
        }
        for child in attribute(element, kAXChildrenAttribute) as? [AXUIElement] ?? [] {
            helps.append(contentsOf: tabHelps(in: child))
        }
        return helps
    }

    private func hostedTabButtonHelp() async throws -> (helps: [String], fullPath: String) {
        let defaults = UserDefaults(suiteName: "tasker-tab-help-tests-\(UUID().uuidString)")!
        let layout = WorkspaceLayout(defaults: defaults)
        let windowID = layout.claimWindow(requested: nil)
        let projectID = "c24cad56-b4fe-46ca-90d2-21988fe3ffae"
        let tabID = layout.newTab("/tmp/one", project: UUID(uuidString: projectID), section: .tasks, in: windowID)!
        let window = layout.window(windowID)!
        let tab = layout.tab(tabID)!
        let catalog = ProjectCatalogModel(defaults: defaults, fetch: { _ in
            let provider = CatalogProvider(
                id: "p1", name: "Work", kind: .localFolder, path: "/tmp/one",
                pathSegments: ["tmp", "one"], basePath: "/w/Work", state: .ready,
                error: nil, key: "Work")
            let project = CatalogProject(
                id: projectID, name: "DentaCRM", createdAt: Date(timeIntervalSince1970: 0),
                version: "1", providerId: "p1")
            return CatalogResponse(providers: [provider], projects: [project])
        })
        catalog.follow(.running(DaemonStatus(
            pid: 1, port: 5719, version: "1", build: "1",
            workspaces: [DaemonWorkspace(path: "/tmp/one", state: "open", key: "Work", error: nil)])))
        #expect(await catalog.refreshNow())
        #expect(catalog.tabTitle(path: tab.path, project: tab.project) == "DentaCRM")
        let fullPath = try #require(catalog.label(forTabPath: tab.path, project: tab.project)?.fullPath)

        let directory = FileManager.default.temporaryDirectory.appending(path: "tasker-tab-help-\(UUID().uuidString)")
        let workspaces = WorkspaceController(layout: layout, settings: WorkspaceSettingsFile(directory: directory))
        let sessions = WorkspaceSessions(layout: layout, defaults: defaults)
        let view = WorkspaceTabItem(
            tab: tab, window: window, title: "DentaCRM", selected: true, status: .open(key: "Work"))
            .environment(workspaces)
            .environment(sessions)
            .environment(catalog)
            .environment(ServerConnectionModel(defaults: defaults))
            .environment(\.localizer, Localizer(language: .en))

        let windowTitle = "tasker-tab-help-test-\(UUID().uuidString)"
        let host = NSWindow(
            contentRect: NSRect(x: 120, y: 120, width: 320, height: 60),
            styleMask: [.titled], backing: .buffered, defer: false)
        host.title = windowTitle
        host.contentView = NSHostingView(rootView: view)
        host.orderFrontRegardless()
        defer { host.orderOut(nil) }

        let app = AXUIElementCreateApplication(getpid())
        for _ in 0..<30 {
            if let windows = attribute(app, kAXWindowsAttribute) as? [AXUIElement] {
                for window in windows where (attribute(window, kAXTitleAttribute) as? String) == windowTitle {
                    let helps = tabHelps(in: window)
                    if !helps.isEmpty { return (helps, fullPath) }
                }
            }
            try await Task.sleep(for: .milliseconds(100))
        }
        Issue.record("tab accessibility element did not appear")
        return ([], fullPath)
    }

    @Test(.enabled(if: AXIsProcessTrusted(), "Accessibility access is required to read the test host's AX tree"))
    func tabHelpIsTheFullPathExactlyOnce() async throws {
        let (helps, fullPath) = try await hostedTabButtonHelp()
        #expect(helps == [fullPath])
        #expect(helps == ["/tmp/one/DentaCRM"])
    }
}
