import SwiftUI
import TaskerAPI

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
        VStack(alignment: .leading, spacing: 0) {
            DesignDivider().padding(.bottom, 3)
            Button { expanded.toggle() } label: {
                HStack(spacing: 9) {
                    Image(systemName: expanded ? "chevron.down" : "chevron.right")
                        .font(.system(size: 10, weight: .semibold)).foregroundStyle(DesignColor.mut.color)
                    Text(l.string(.agentActivityTitle)).fontWeight(.medium)
                    Spacer(minLength: 0)
                }.frame(maxWidth: .infinity, minHeight: 34, alignment: .leading).contentShape(Rectangle())
            }.buttonStyle(.plain).accessibilityValue(expanded ? Text("Expanded") : Text("Collapsed"))
            if expanded {
                VStack(alignment: .leading, spacing: 8) {
                    ActivityContent(model: model, recent: true)
                    if model.hasMore { Button(l.string(.agentActivityMore)) { showAll(agent, model) }.controlSize(.small) }
                }.padding(.leading, 20).padding(.top, 4)
            }
        }.font(.design(DesignTypography.smallSize)).padding(.bottom, 10)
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
    @State private var expanded = false
    @Environment(\.localizer) private var l
    private var operation: String {
        switch event.operation {
        case "create": l.string(.agentActivityCreate)
        case "update": l.string(.agentActivityUpdate)
        case "delete": l.string(.agentActivityDelete)
        default: event.tool ?? event.operation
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
        VStack(alignment: .leading, spacing: 0) {
            Button { expanded.toggle() } label: {
                HStack(alignment: .top, spacing: 9) {
                    Image(systemName: expanded ? "chevron.down" : "chevron.right")
                        .font(.system(size: 10, weight: .semibold)).foregroundStyle(DesignColor.mut.color).padding(.top, 3)
                    HStack(alignment: .top) {
                        VStack(alignment: .leading, spacing: 3) {
                            HStack { Text(operation).fontWeight(.semibold); Text(outcome) }
                            if event.project != nil { Text(l.string(.agentActivityProject, event.projectName ?? "—")) }
                            if event.task != nil { Text(l.string(.agentActivityTask, event.taskTitle ?? "—")) }
                            if let kind = event.entityKind, let id = event.entityId, kind != "task" { Text(verbatim: "\(kind): \(id.uuidString.lowercased())") }
                            if let tool = event.tool { Text(verbatim: tool).foregroundStyle(DesignColor.mut.color) }
                        }
                        Spacer()
                        Text(event.date, format: .dateTime.day().month().year().hour().minute().second())
                    }
                }.frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle()).padding(.vertical, 8)
            }.buttonStyle(.plain).accessibilityValue(expanded ? Text("Expanded") : Text("Collapsed"))
            if expanded { VStack(alignment: .leading, spacing: 12) {
                if event.commentBefore != nil || event.commentAfter != nil {
                    HStack(alignment: .top, spacing: 16) {
                        VStack(alignment: .leading) { Text(l.string(.agentActivityBefore)).fontWeight(.semibold); Text(verbatim: event.commentBefore ?? "—").fixedSize(horizontal: false, vertical: true) }.frame(maxWidth: .infinity, alignment: .leading)
                        VStack(alignment: .leading) { Text(l.string(.agentActivityAfter)).fontWeight(.semibold); Text(verbatim: event.commentAfter ?? "—").fixedSize(horizontal: false, vertical: true) }.frame(maxWidth: .infinity, alignment: .leading)
                    }
                }
                if event.before != nil || event.after != nil {
                    HStack(alignment: .top, spacing: 16) {
                        Group { if let snapshot = event.before { ActivitySnapshotView(title: l.string(.agentActivityBefore), snapshot: snapshot) } else { Text(l.string(.agentActivityBefore)); Text(verbatim: "—") } }.frame(maxWidth: .infinity, alignment: .topLeading)
                        Group { if let snapshot = event.after { ActivitySnapshotView(title: l.string(.agentActivityAfter), snapshot: snapshot) } else { Text(l.string(.agentActivityAfter)); Text(verbatim: "—") } }.frame(maxWidth: .infinity, alignment: .topLeading)
                    }
                }
                if event.before == nil && event.after == nil && event.commentBefore == nil && event.commentAfter == nil { Text(l.string(.agentActivityNoSnapshot)).foregroundStyle(DesignColor.mut.color) }
            }.padding(.leading, 20).padding(.bottom, 8).textSelection(.enabled) }
            DesignDivider()
        }
    }
}

private struct ActivitySnapshotView: View {
    let title: String
    let snapshot: AgentActivitySnapshot
    @Environment(\.localizer) private var l
    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).fontWeight(.semibold)
            Text(l.string(.agentActivitySnapshotTitle)).foregroundStyle(DesignColor.mut.color)
            Text(snapshot.title).fixedSize(horizontal: false, vertical: true)
            Text(l.string(.agentActivityDescription)).foregroundStyle(DesignColor.mut.color)
            Text(snapshot.description ?? "—").fixedSize(horizontal: false, vertical: true)
            if let id = snapshot.typeId { Text(l.string(.agentActivityType)).foregroundStyle(DesignColor.mut.color); Text(verbatim: id.uuidString.lowercased()) }
            if let id = snapshot.statusId { Text(l.string(.agentActivityStatus)).foregroundStyle(DesignColor.mut.color); Text(verbatim: id.uuidString.lowercased()) }
            if let numbers = snapshot.seriesNumbers {
                Text(l.string(.agentActivitySeries)).foregroundStyle(DesignColor.mut.color)
                if numbers.isEmpty { Text(verbatim: "—") }
                ForEach(Array(numbers.enumerated()), id: \.offset) { _, item in Text(verbatim: "\(item.seriesId.uuidString.lowercased()) · \(item.number)") }
            }
            if let links = snapshot.links {
                Text(l.string(.agentActivityLinks)).foregroundStyle(DesignColor.mut.color)
                if links.isEmpty { Text(verbatim: "—") }
                ForEach(Array(links.enumerated()), id: \.offset) { _, link in Text(verbatim: "\(link.typeId.uuidString.lowercased()) → \(link.targetId.uuidString.lowercased())") }
            }
            Text(l.string(.agentActivityFields)).foregroundStyle(DesignColor.mut.color)
            if snapshot.fields.isEmpty { Text(verbatim: "—") }
            ForEach(snapshot.fields, id: \.fieldId) { field in
                Text(field.own?.name ?? field.fieldId.uuidString.lowercased()).fontWeight(.medium)
                if let own = field.own {
                    Text(verbatim: "\(field.fieldId.uuidString.lowercased()) · \(own.type) · \(own.required) · \(own.multiple) · \(own.enumId?.uuidString.lowercased() ?? "—")")
                        .foregroundStyle(DesignColor.mut.color)
                }
                ForEach(Array(field.values.enumerated()), id: \.offset) { _, value in
                    Text(verbatim: value).fixedSize(horizontal: false, vertical: true)
                }
            }
        }
    }
}
