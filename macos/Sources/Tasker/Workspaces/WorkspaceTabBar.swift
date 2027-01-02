import SwiftUI

fileprivate enum TabIndicator {
    case none
    case green
    case amber
    case red
}

struct WorkspaceTabBar: View {
    let window: WorkspaceWindow
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(WorkspaceSessions.self) private var sessions
    @Environment(DaemonConnection.self) private var connection
    @Environment(ProjectCatalogModel.self) private var catalog
    @Environment(ServersModel.self) private var servers
    static let gap: CGFloat = 96
    static let space = "workspaceTabBar"

    private var insertion: Int? {
        let target = workspaces.dropZones.target
        return target?.window == window.id ? target?.position : nil
    }

    var body: some View {
        let insertion = insertion
        HStack(alignment: .bottom, spacing: DesignSpacing.gap2) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(alignment: .bottom, spacing: DesignSpacing.gap2) {
                    ForEach(Array(window.tabs.enumerated()), id: \.element.id) { index, tab in
                        WorkspaceTabItem(
                            tab: tab,
                            window: window,
                            title: title(tab),
                            selected: window.selected == tab.id,
                            status: ServerProviderPath.isServer(tab.path)
                                ? nil
                                : WorkspaceTabStatus(path: tab.path, in: connection.state.status),
                            serverState: ServerProviderPath.isServer(tab.path)
                                ? servers.tabState(for: tab.path)
                                : nil
                        )
                        .padding(.leading, insertion == index ? Self.gap : 0)
                        .background(GeometryReader { proxy in
                            Color.clear.preference(key: WorkspaceTabFrames.self, value: [tab.id: proxy.frame(in: .named(Self.space))])
                        })
                    }
                    if insertion == window.tabs.count {
                        Color.clear.frame(width: Self.gap, height: 1)
                    }
                }
                .animation(.easeInOut(duration: 0.15), value: insertion)
                .animation(.easeInOut(duration: 0.15), value: window.tabs.map(\.id))
            }
            .fixedSize(horizontal: true, vertical: false)
            AddSourceButton()
            Spacer(minLength: 0)
        }
        .padding(.leading, 80)
        .padding(.trailing, 12)
        .frame(height: DesignLayout.tabBarHeight)
        .background(DesignColor.side.color)
        .overlay(alignment: .bottom) {
            DesignDivider()
        }
        .coordinateSpace(name: Self.space)
        .background(WorkspaceTabBarAnchor(window: window.id, zones: workspaces.dropZones))
        .onPreferenceChange(WorkspaceTabFrames.self) { workspaces.dropZones.setFrames($0, window: window.id) }
    }

    private func title(_ tab: WorkspaceTab) -> String {
        catalog.sourceTitle(path: tab.path, fallback: tab.path)
    }
}

private struct WorkspaceTabLabel: View {
    let title: String
    let selected: Bool
    let hovering: Bool
    let icon: String
    let indicator: TabIndicator
    let close: () -> Void
    let closeHelp: String

    var body: some View {
        HStack(spacing: 6) {
            Image(systemName: icon)
                .font(.system(size: 11))
            Text(verbatim: title)
                .lineLimit(1)
            indicatorView
            Button(action: close) {
                Image(systemName: "xmark")
                    .font(.system(size: 8, weight: .semibold))
                    .frame(width: 14, height: 14)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .opacity(hovering || selected ? 1 : 0)
            .help(closeHelp)
        }
        .font(.design(DesignTypography.smallSize))
        .foregroundStyle(selected ? DesignColor.tx.color : DesignColor.mut.color)
        .padding(.horizontal, 12)
        .padding(.vertical, 6)
        .background(
            UnevenRoundedRectangle(topLeadingRadius: DesignRadius.control, topTrailingRadius: DesignRadius.control)
                .fill(selected ? DesignColor.bg.color : hovering ? DesignColor.hov.color : .clear)
        )
        .overlay(
            UnevenRoundedRectangle(topLeadingRadius: DesignRadius.control, topTrailingRadius: DesignRadius.control)
                .strokeBorder(selected ? DesignColor.line.color : .clear, lineWidth: DesignLayout.borderWidth)
        )
    }

    @ViewBuilder
    private var indicatorView: some View {
        switch indicator {
        case .none:
            EmptyView()
        case .green:
            Circle().fill(DesignColor.green.color).frame(width: 7, height: 7)
        case .amber:
            Circle().fill(DesignColor.amber.color).frame(width: 7, height: 7)
        case .red:
            Circle().fill(DesignColor.red.color).frame(width: 7, height: 7)
        }
    }
}

struct WorkspaceTabItem: View {
    let tab: WorkspaceTab
    let window: WorkspaceWindow
    let title: String
    let selected: Bool
    let status: WorkspaceTabStatus?
    var serverState: ServerTabState? = nil
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(WorkspaceSessions.self) private var sessions
    @Environment(ProjectCatalogModel.self) private var catalog
    @Environment(\.localizer) private var l
    @Environment(\.colorScheme) private var scheme
    @Environment(\.displayScale) private var displayScale
    @Environment(\.openWindow) private var openWindow
    @State private var hovering = false

    private var layout: WorkspaceLayout { workspaces.layout }
    private var isServer: Bool { ServerProviderPath.isServer(tab.path) }

    private func label(hovering: Bool, selected: Bool) -> WorkspaceTabLabel {
        WorkspaceTabLabel(
            title: title,
            selected: selected,
            hovering: hovering,
            icon: isServer ? "server.rack" : "folder",
            indicator: indicator,
            close: { sessions.close(tab.id, l) },
            closeHelp: l.string(.workspaceCloseTab)
        )
    }

    private var indicator: TabIndicator {
        if let serverState {
            switch serverState {
            case .connected: return .green
            case .connecting, .needsSignIn, .expired: return .amber
            case .unavailable, .absent: return .red
            }
        }
        switch status ?? .absent {
        case .open: return .none
        case .opening: return .amber
        case .failed, .absent: return .red
        }
    }

    var body: some View {
        label(hovering: hovering, selected: selected)
            .overlay {
                WorkspaceTabDragSurface(
                    reservedTrailing: 26,
                    image: dragImage,
                    click: { layout.select(tab.id) },
                    begin: { layout.beginDragging(tab.id) },
                    moved: { point in
                        workspaces.dropZones.update(screenPoint: point, layout: layout, gap: WorkspaceTabBar.gap)
                        return workspaces.dropZones.target != nil
                    },
                    end: finishDrag
                )
            }
            .opacity(layout.draggingTab == tab.id ? 0.4 : 1)
            .padding(.bottom, selected ? -1 : 0)
            .contentShape(Rectangle())
            .onHover { hovering = $0 }
            .contextMenu { WorkspaceTabMenu(tab: tab.id, window: window) }
            .accessibilityElement(children: .combine)
            .accessibilityAddTraits(selected ? .isSelected : [])
            .accessibilityAction { layout.select(tab.id) }
            // Keep .help after the combine: before it, every combined child
            // inherits the help and the tab's accessibility help repeats the
            // full path once per child.
            .help(helpText)
    }

    @MainActor
    private func dragImage() -> NSImage? {
        let renderer = ImageRenderer(content: label(hovering: false, selected: true).environment(\.colorScheme, scheme))
        renderer.scale = displayScale
        return renderer.nsImage
    }

    private func finishDrag(source: NSWindow?, point: NSPoint, completed: Bool) {
        let target = workspaces.dropZones.target
        workspaces.dropZones.clear()
        layout.endDragging()
        guard completed else { return }
        if let target {
            layout.move(tab.id, to: target.window, at: target.position)
            return
        }
        guard let source, !source.frame.contains(point) else { return }
        let topLeft = NSPoint(x: point.x - 120, y: point.y + 16)
        guard let current = layout.window(containing: tab.id), current.tabs.count > 1 else {
            source.setFrameTopLeftPoint(topLeft)
            return
        }
        let size = source.frame.size
        let frame = NSRect(x: topLeft.x, y: topLeft.y - size.height, width: size.width, height: size.height)
        if let id = layout.detach(tab.id, frame: frame) {
            openWindow(value: id)
        }
    }

    private var helpText: String {
        if let serverState {
            switch serverState {
            case .connected:
                return catalog.label(forTabPath: tab.path, project: tab.project)?.fullPath ?? tab.path
            case .connecting:
                return l.string(.liveConnecting)
            case .needsSignIn:
                return l.string(.serversGateLoginTitle)
            case .expired:
                return l.string(.serversGateExpiredTitle)
            case .unavailable(let message):
                return message.isEmpty ? l.string(.serversGateUnavailableTitle) : l.string(.workspaceFailed, message)
            case .absent:
                return l.string(.serversGateUnavailableTitle)
            }
        }
        switch status ?? .absent {
        case .failed(let message): return l.string(.workspaceFailed, message)
        case .absent: return l.string(.workspaceAbsent)
        case .opening: return l.string(.workspaceOpening)
        case .open: return catalog.label(forTabPath: tab.path, project: tab.project)?.fullPath ?? tab.path
        }
    }
}

private struct WorkspaceTabMenu: View {
    let tab: UUID
    let window: WorkspaceWindow
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(WorkspaceSessions.self) private var sessions
    @Environment(ProjectCatalogModel.self) private var catalog
    @Environment(\.localizer) private var l
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        let layout = workspaces.layout
        Button(l.string(.tabDuplicate)) { layout.duplicate(tab) }
        Divider()
        Button(l.string(.tabMoveToNewWindow)) {
            if let id = layout.detach(tab) { openWindow(value: id) }
        }
        .disabled(window.tabs.count < 2)
        let others = layout.windows.filter { $0.id != window.id }
        if !others.isEmpty {
            Menu(l.string(.tabMoveToWindow)) {
                ForEach(others) { other in
                    Button(catalog.windowTitle(other, fallback: l.string(.appName))) { layout.move(tab, to: other.id) }
                }
            }
        }
        Divider()
        Button(l.string(.workspaceCloseTab)) { sessions.close(tab, l) }
    }
}

/// The "+" button next to the tab strip. A source is a local folder or a
/// server; every server is also managed in the separate Servers sheet.
private struct AddSourceButton: View {
    @Environment(WorkspaceController.self) private var workspaces
    @Environment(ServerUIModel.self) private var serverUI
    @Environment(\.workspaceWindow) private var window
    @Environment(\.localizer) private var l
    @State private var hovering = false

    var body: some View {
        Menu {
            Button(l.string(.workspaceOpen)) { openFolder() }
            Button(l.string(.serversConnect)) { serverUI.addServer(in: window) }
            Divider()
            Button(l.string(.serversMenu)) { serverUI.showServers(in: window) }
        } label: {
            label
        }
        .menuStyle(.button)
        .menuIndicator(.hidden)
        .buttonStyle(.plain)
        .fixedSize()
        .onHover { hovering = $0 }
        .help(l.string(.serversAddSource))
    }

    private var label: some View {
        Image(systemName: "plus")
            .font(.system(size: 11, weight: .semibold))
            .foregroundStyle(DesignColor.mut.color)
            .frame(width: 26, height: 26)
            .background(
                RoundedRectangle(cornerRadius: DesignRadius.chip)
                    .fill(hovering ? DesignColor.hov.color : .clear)
            )
            .contentShape(Rectangle())
    }

    private func openFolder() {
        Task { await workspaces.openFolder(l, window: window) }
    }
}
