import SwiftUI
import TaskerAPI

private func taskReferenceLabel(title: String?, references: [AgentActivitySnapshot.SeriesReference]?) -> String? {
    var pieces = (references ?? []).compactMap { reference -> String? in
        guard let prefix = reference.prefix, !prefix.isEmpty else { return nil }
        return "\(prefix)-\(reference.number)"
    }
    if let title, !title.isEmpty { pieces.append(title) }
    return pieces.isEmpty ? nil : pieces.joined(separator: " · ")
}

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
                }.padding(.horizontal, 8).frame(maxWidth: .infinity, minHeight: 34, alignment: .leading).contentShape(Rectangle())
            }.buttonStyle(.plain).accessibilityValue(Text(l.string(expanded ? .agentActivityExpanded : .agentActivityCollapsed)))
            if expanded {
                VStack(alignment: .leading, spacing: 8) {
                    ActivityContent(model: model, recent: true)
                    if !model.events.isEmpty { Button(l.string(.agentActivityMore)) { showAll(agent, model) }.controlSize(.small) }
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
    @Environment(WorkspaceTabSession.self) private var session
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
    private var taskLabel: String? {
        let snapshot = event.after ?? event.before
        return taskReferenceLabel(title: snapshot?.title ?? event.taskTitle, references: snapshot?.seriesReferences)
    }
    private var metadata: String {
        var parts: [String] = []
        if event.task != nil { parts.append(taskLabel ?? "—") }
        if event.project != nil { parts.append(event.projectName ?? "—") }
        if let kind = event.entityKind, let id = event.entityId, kind != "task" { parts.append("\(kind): \(id.uuidString.lowercased())") }
        if let tool = event.tool { parts.append(tool) }
        return parts.joined(separator: " · ")
    }
    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Button { expanded.toggle() } label: {
                HStack(alignment: .top, spacing: 9) {
                    Image(systemName: expanded ? "chevron.down" : "chevron.right")
                        .font(.system(size: 10, weight: .semibold)).foregroundStyle(DesignColor.mut.color).padding(.top, 3)
                    HStack(alignment: .top) {
                        VStack(alignment: .leading, spacing: 2) {
                            HStack(spacing: 8) {
                                Text(operation).fontWeight(.semibold)
                                Text(outcome).font(.system(size: 11)).foregroundStyle(event.outcome == "error" ? DesignColor.red.color : DesignColor.green.color)
                            }
                            Text(metadata).foregroundStyle(DesignColor.mut.color).fixedSize(horizontal: false, vertical: true)
                        }
                        Spacer(minLength: 8)
                        Text(event.date, format: .dateTime.day().month().year().hour().minute().second())
                            .foregroundStyle(DesignColor.mut.color)

                    }
                }.padding(8).frame(maxWidth: .infinity, minHeight: 45, alignment: .leading).contentShape(Rectangle())
            }.buttonStyle(.plain).accessibilityValue(Text(l.string(expanded ? .agentActivityExpanded : .agentActivityCollapsed)))
            if expanded {
                if let project = event.project, let task = event.task, event.operation != "delete" {
                    Button(taskLabel ?? l.string(.webActivityOpenTask)) { openTask(project: project, task: task) }
                        .buttonStyle(.link).padding(.leading, 27).padding(.bottom, 8)
                }
                if event.before != nil || event.after != nil || event.commentBefore != nil || event.commentAfter != nil || event.entityBefore != nil || event.entityAfter != nil {
                    ActivityComparison(event: event).padding(.leading, 27).padding(.trailing, 8).padding(.bottom, 10).textSelection(.enabled)
                } else {
                    Text(l.string(.agentActivityNoSnapshot)).foregroundStyle(DesignColor.mut.color).padding(.leading, 27).padding(.bottom, 10)
                }
            }
            DesignDivider()
        }
    }
    private func openTask(project: UUID, task: UUID) {
        Task { @MainActor in
            guard let client = session.live.client,
                  let item = session.live.projects?.first(where: { $0.id == project }) else {
                session.failure(l.string(.linkNotFound)); return
            }
            let result = await LinkResolver.resolve(.taskID(task), projects: [LinkProject(id: item.id, name: item.name)], source: GraphQLLinkSource(client: client))
            switch result {
            case .found:
                if session.selection.current?.id != project {
                    session.selection.choose(project)
                    try? await Task.sleep(for: .milliseconds(400))
                }
                session.setSection(.tasks)
                session.navigator.open(task)
            case .notFound: session.failure(l.string(.linkNotFound))
            case .failed(let message): session.failure(message)
            }
        }
    }
}

private struct ActivityComparison: View {
    let event: AgentActivityEvent
    @Environment(\.localizer) private var l
    private struct Row: Identifiable { let id: String; let label: String; let before: String; let after: String }
    private func fieldValue(_ field: AgentActivitySnapshot.Field?, reference: AgentActivitySnapshot.FieldReference?) -> String {
        guard let field else { return "—" }
        return (reference?.texts ?? field.values).joined(separator: "\n")
    }
    private var rows: [Row] {
        let before = event.before, after = event.after
        var result: [Row] = []
        func add(_ id: String, _ label: String, _ a: String?, _ b: String?) {
            if a != nil || b != nil { result.append(Row(id: id, label: label, before: a ?? "—", after: b ?? "—")) }
        }
        if event.entityBefore != nil || event.entityAfter != nil {
            let beforeObject = event.entityBefore?.objectValue ?? [:]
            let afterObject = event.entityAfter?.objectValue ?? [:]
            let keys = Set(beforeObject.keys).union(afterObject.keys).sorted()
            if keys.isEmpty {
                add("entity", event.entityKind ?? "Entity", entityValue(event.entityBefore), entityValue(event.entityAfter))
            } else {
                for key in keys { add("entity:" + key, key, entityValue(beforeObject[key]), entityValue(afterObject[key])) }
            }
        }
        add("comment", l.string(.taskDetailComments), event.commentBefore, event.commentAfter)
        add("title", l.string(.agentActivitySnapshotTitle), before?.title, after?.title)
        add("description", l.string(.agentActivityDescription), before?.description, after?.description)
        add("type", l.string(.agentActivityType), nameOrID(before?.typeName, before?.typeId), nameOrID(after?.typeName, after?.typeId))
        add("status", l.string(.agentActivityStatus), nameOrID(before?.statusName, before?.statusId), nameOrID(after?.statusName, after?.statusId))
        let none = l.string(.agentActivityNone)
        add("series", l.string(.agentActivitySeries), seriesText(before, none: none), seriesText(after, none: none))
        add("links", l.string(.agentActivityLinks), linkText(before, none: none), linkText(after, none: none))
        let ids = Set((before?.fields ?? []).map(\.fieldId) + (after?.fields ?? []).map(\.fieldId)).sorted { $0.uuidString < $1.uuidString }
        for id in ids {
            let a = before?.fields.first { $0.fieldId == id }, b = after?.fields.first { $0.fieldId == id }
            let refA = before?.fieldReferences?.first { $0.fieldId == id }
            let refB = after?.fieldReferences?.first { $0.fieldId == id }
            let label = [refB?.name, refA?.name, b?.own?.name, a?.own?.name].compactMap { $0 }.first { !$0.isEmpty } ?? id.uuidString.lowercased()
            result.append(Row(id: id.uuidString, label: label, before: fieldValue(a, reference: refA), after: fieldValue(b, reference: refB)))
        }
        return result
    }
    private func nameOrID(_ name: String?, _ id: UUID?) -> String? {
        if let name, !name.isEmpty { return name }
        return id?.uuidString.lowercased()
    }
    private func seriesText(_ snapshot: AgentActivitySnapshot?, none: String) -> String? {
        if let references = snapshot?.seriesReferences {
            if references.isEmpty { return none }
            return references.map { reference in
                if let prefix = reference.prefix, !prefix.isEmpty { return "\(prefix)-\(reference.number)" }
                return "#\(reference.number)"
            }.joined(separator: "\n")
        }
        if let numbers = snapshot?.seriesNumbers {
            if numbers.isEmpty { return none }
            return numbers.map { "#\($0.number)" }.joined(separator: "\n")
        }
        return nil
    }
    private func linkText(_ snapshot: AgentActivitySnapshot?, none: String) -> String? {
        if let references = snapshot?.linkReferences {
            if references.isEmpty { return none }
            return references.map { reference in
                let type = nameOrID(reference.typeName, reference.typeId) ?? reference.typeId.uuidString.lowercased()
                let target = taskReferenceLabel(title: reference.targetTitle, references: reference.targetSeriesReferences) ?? reference.targetId.uuidString.lowercased()
                return "\(type) → \(target)"
            }.joined(separator: "\n")
        }
        if let links = snapshot?.links {
            if links.isEmpty { return none }
            return links.map { "\($0.typeId.uuidString.lowercased()) → \($0.targetId.uuidString.lowercased())" }.joined(separator: "\n")
        }
        return nil
    }
    private func entityValue(_ value: JSONValue?) -> String? {
        guard let value else { return nil }
        if case .string(let text) = value { return text }
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys, .prettyPrinted, .withoutEscapingSlashes]
        guard let data = try? encoder.encode(value) else { return nil }
        return String(decoding: data, as: UTF8.self)
    }
    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            columns(l.string(.agentActivityFields), l.string(.agentActivityBefore), l.string(.agentActivityAfter), header: true)
            ForEach(rows) { row in DesignDivider(); columns(row.label, row.before, row.after, header: false) }
        }
    }
    private func columns(_ label: String, _ before: String, _ after: String, header: Bool) -> some View {
        HStack(alignment: .top, spacing: 8) {
            Text(label).frame(width: 95, alignment: .leading)
            Text(before.isEmpty ? "\"\"" : before).frame(maxWidth: .infinity, alignment: .leading)
            Text(after.isEmpty ? "\"\"" : after).frame(maxWidth: .infinity, alignment: .leading)
        }.foregroundStyle(header ? DesignColor.mut.color : DesignColor.tx.color).padding(.vertical, 5).fixedSize(horizontal: false, vertical: true)
    }
}
