import SwiftUI
import TaskerAPI

struct AdminSection: View {
    @Environment(WorkspaceTabSession.self) private var session
    @Environment(LiveWorkspace.self) private var live
    @Environment(\.localizer) private var l

    var body: some View {
        AdminHost(client: live.client)
    }
}

private struct AdminHost: View {
    let client: TaskerAPIClient?
    @Environment(WorkspaceTabSession.self) private var session
    @Environment(\.localizer) private var l

    var body: some View {
        let model = client.map { session.attachAdmin(client: $0, localizer: l) }
        AdminLayout(model: model, client: client)
            .id(model.map(ObjectIdentifier.init))
            .task(id: session.id) {
                guard let model else { return }
                await model.reload()
            }
    }
}

private struct AdminLayout: View {
    let model: AdminModel?
    let client: TaskerAPIClient?
    @Environment(WorkspaceTabSession.self) private var session
    @Environment(ServersModel.self) private var servers
    @Environment(\.localizer) private var l

    var body: some View {
        HStack(spacing: 0) {
            nav
            DesignDivider(vertical: true)
            ScrollView {
                page
                    .frame(maxWidth: 760, alignment: .leading)
                    .padding(.horizontal, DesignSpacing.pagePadX + 8)
                    .padding(.vertical, 22)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
        }
    }

    private var nav: some View {
        VStack(alignment: .leading, spacing: 2) {
            ForEach(visiblePages) { page in
                AdminNavRow(page: page, selected: page == session.adminPage, badge: page == .problems ? (model?.problemCount ?? 0) : 0) {
                    session.adminPage = page
                }
            }
            Spacer(minLength: 0)
        }
        .padding(DesignSpacing.sidebarPadX)
        .frame(width: 200)
        .background(DesignColor.side.color)
    }

    private var visiblePages: [AdminPage] {
        AdminPage.allCases.filter { $0 != .daemon || model?.mode != .server }
    }

    private var serverName: String {
        guard let path = session.path else { return "" }
        if let server = servers.server(forPath: path) { return server.name }
        return ServerProviderPath.displayName(path) ?? ""
    }

    @ViewBuilder
    private var page: some View {
        switch session.adminPage {
        case .daemon:
            AdminDaemonPage()
        case .agents:
            if let model { AdminAgentsPage(model: model) } else { unavailable }
        case .tokens:
            if let model { AdminTokensPage(model: model, serverName: serverName) } else { unavailable }
        case .problems:
            if let model, let client { AdminProblemsPage(model: model, client: client) } else { unavailable }
        }
    }

    private var unavailable: some View {
        switch model?.phase ?? .loading {
        case .loading:
            LiveMessageView(text: l.string(.settingsLoading))
        case .failed(let message):
            LiveMessageView(text: l.string(.settingsLoadFailed, message))
        case .ready:
            LiveMessageView(text: l.string(.settingsLoading))
        }
    }
}

private struct AdminNavRow: View {
    let page: AdminPage
    let selected: Bool
    let badge: Int
    let action: () -> Void
    @Environment(\.localizer) private var l
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            HStack {
                Text(l.string(page.titleKey))
                Spacer(minLength: 0)
                if badge > 0 { AdminCountBadge(count: badge) }
            }
            .foregroundStyle(selected ? DesignColor.tx.color : DesignColor.mut.color)
            .padding(.horizontal, DesignSpacing.rowPadX + 2)
            .padding(.vertical, DesignSpacing.rowPadY)
            .background(
                RoundedRectangle(cornerRadius: DesignRadius.control)
                    .fill(selected ? DesignColor.sel.color : hovering ? DesignColor.hov.color : .clear))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

struct AdminCountBadge: View {
    let count: Int
    @Environment(\.localizer) private var l

    var body: some View {
        Text(verbatim: count > 99 ? "99+" : String(count))
            .font(.design(DesignTypography.captionSize, weight: DesignTypography.semiboldWeight))
            .monospacedDigit()
            .foregroundStyle(DesignColor.onAcc.color)
            .padding(.horizontal, 6)
            .frame(minWidth: 18, minHeight: 16)
            .background(DesignColor.amber.color, in: Capsule())
            .accessibilityLabel(l.string(.adminProblemsBadge, String(count)))
    }
}

struct AdminSidebarBadge: View {
    @Environment(WorkspaceTabSession.self) private var session
    @Environment(LiveWorkspace.self) private var live
    @Environment(\.localizer) private var l
    @State private var model: AdminModel?

    var body: some View {
        ZStack {
            Color.clear.frame(width: 0, height: 0)
            if let model, model.problemCount > 0 {
                AdminCountBadge(count: model.problemCount)
            }
        }
        .task(id: live.client.map(ObjectIdentifier.init)) {
            guard let client = live.client else { return }
            let attached = session.attachAdmin(client: client, localizer: l)
            model = attached
            attached.load()
        }
        .onChange(of: live.revision) { model?.load() }
    }
}
