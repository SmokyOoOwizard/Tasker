import SwiftUI

struct AgentActivitySection: View {
    let agent: AdminAgent
    let showAll: (AdminAgent, AgentActivityModel) -> Void
    @Environment(\.localizer) private var l
    @State private var expanded = false
    @State private var model: AgentActivityModel
    init(agent: AdminAgent, source: (any AgentActivitySource)?, showAll: @escaping (AdminAgent, AgentActivityModel) -> Void) {
        self.agent = agent; self.showAll = showAll
        _model = State(initialValue: AgentActivityModel(agent: agent.id, source: source))
    }
    var body: some View {
        DisclosureGroup(isExpanded: $expanded) {
            VStack(alignment: .leading, spacing: 8) {
                ActivityContent(model: model, recent: true)
                if model.hasMore { Button(l.string(.agentActivityMore)) { showAll(agent, model) }.controlSize(.small) }
            }.padding(.leading, 12).padding(.top, 8)
        } label: { Text(l.string(.agentActivityTitle)).foregroundStyle(DesignColor.acc.color) }
        .font(.design(DesignTypography.smallSize)).padding(.bottom, 10)
        .onChange(of: expanded) { if expanded && model.state == .idle { Task { await model.load() } } }
    }
}
struct AgentActivityFullPage: View {
    let agent: AdminAgent
    let model: AgentActivityModel
    let back: () -> Void
    @Environment(\.localizer) private var l
    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Button(l.string(.agentActivityBack), action: back).buttonStyle(.plain).foregroundStyle(DesignColor.mut.color)
            HStack { Text(l.string(.agentActivityTitle)).font(.title2.weight(.semibold)); SettingsChip(text: agent.name) }
            ActivityContent(model: model, recent: false)
            if model.nextCursor != nil {
                Button(l.string(model.loadingMore ? .settingsLoading : .agentActivityMore)) { Task { await model.loadMore() } }
                    .disabled(model.loadingMore).controlSize(.small)
            }
            if let error = model.moreError { Text(error).foregroundStyle(DesignColor.red.color).textSelection(.enabled) }
        }
    }
}
private struct ActivityContent: View {
    let model: AgentActivityModel
    let recent: Bool
    @Environment(\.localizer) private var l
    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(l.string(.agentActivityLead)).foregroundStyle(DesignColor.mut.color)
            switch model.state {
            case .unavailable: Text(l.string(.agentActivityUnavailable)).foregroundStyle(DesignColor.mut.color)
            case .idle, .loading: Text(l.string(.settingsLoading)).foregroundStyle(DesignColor.mut.color)
            case .failed(let error):
                Text(l.string(.agentActivityFailed, error)).foregroundStyle(DesignColor.red.color)
                Button(l.string(.taskListRetry)) { Task { await model.load() } }.controlSize(.small)
            case .ready:
                if model.events.isEmpty { Text(l.string(.agentActivityEmpty)).foregroundStyle(DesignColor.mut.color) }
                ForEach(recent ? model.recent : model.events) { ActivityEventRow(event: $0) }
            }
        }.font(.design(DesignTypography.smallSize))
    }
}
private struct ActivityEventRow: View {
    let event: AgentActivityEvent
    @Environment(\.localizer) private var l
    private var operation: String {
        switch event.operation {
        case "create": l.string(.agentActivityCreate)
        case "update": l.string(.agentActivityUpdate)
        case "delete": l.string(.agentActivityDelete)
        default: event.operation
        }
    }
    private var outcome: String {
        switch event.outcome {
        case "success": l.string(.agentActivitySuccess)
        case "error": l.string(.agentActivityError)
        default: event.outcome
        }
    }
    var body: some View {
        HStack(alignment: .top) {
            VStack(alignment: .leading, spacing: 3) {
                HStack { Text(operation).fontWeight(.semibold); Text(outcome) }
                if let project = event.project { Text(l.string(.agentActivityProject, project.uuidString.lowercased())) }
                if let task = event.task { Text(l.string(.agentActivityTask, task.uuidString.lowercased())) }
            }
            Spacer()
            Text(event.date, format: .dateTime.day().month().year().hour().minute().second())
        }.padding(.vertical, 8).overlay(alignment: .bottom) { DesignDivider() }
    }
}
