import Foundation
import Observation
import TaskerAPI

struct AgentActivityEvent: Identifiable, Equatable, Sendable {
    let id: Int64
    let project: UUID?
    let task: UUID?
    let operation: String
    let outcome: String
    let date: Date
    var projectName: String? = nil
    var taskTitle: String? = nil
    var tool: String? = nil
    var entityKind: String? = nil
    var entityId: UUID? = nil
    var commentBefore: String? = nil
    var commentAfter: String? = nil
    var entityBefore: JSONValue? = nil
    var entityAfter: JSONValue? = nil
    var before: AgentActivitySnapshot? = nil
    var after: AgentActivitySnapshot? = nil
}
struct AgentActivityPage: Sendable {
    let events: [AgentActivityEvent]
    let nextCursor: Int64?
}
protocol AgentActivitySource: Sendable {
    func activity(agent: UUID, cursor: Int64?, limit: Int) async throws -> AgentActivityPage
}
struct RESTAgentActivitySource: AgentActivitySource {
    let client: TaskerAPIClient
    func activity(agent: UUID, cursor: Int64?, limit: Int) async throws -> AgentActivityPage {
        let items = try await client.agentActivity(agent: agent, beforeSequence: cursor, limit: limit)
        let events = items.map { AgentActivityEvent(id: $0.sequence, project: $0.entry.projectId, task: $0.entry.taskId, operation: $0.entry.operation, outcome: $0.entry.outcome, date: $0.entry.at, projectName: $0.projectName, taskTitle: $0.taskTitle, tool: $0.entry.tool, entityKind: $0.entry.entityKind, entityId: $0.entry.entityId, commentBefore: $0.entry.commentBefore, commentAfter: $0.entry.commentAfter, entityBefore: $0.entry.entityBefore, entityAfter: $0.entry.entityAfter, before: $0.entry.before, after: $0.entry.after) }
        return AgentActivityPage(events: events, nextCursor: items.count == limit ? items.last?.sequence : nil)
    }
}
@MainActor @Observable
final class AgentActivityModel {
    enum State: Equatable { case unavailable, idle, loading, ready, failed(String) }
    private(set) var state: State
    private(set) var events: [AgentActivityEvent] = []
    private(set) var nextCursor: Int64?
    private(set) var loadingMore = false
    private(set) var moreError: String?
    private let source: (any AgentActivitySource)?
    let agent: UUID
    init(agent: UUID, source: (any AgentActivitySource)?) {
        self.agent = agent; self.source = source
        state = source == nil ? .unavailable : .idle
    }
    var recent: [AgentActivityEvent] { Array(events.prefix(3)) }
    var hasMore: Bool { events.count > 3 || nextCursor != nil }
    func load() async {
        guard let source, state != .loading else { return }
        state = .loading
        do {
            let page = try await source.activity(agent: agent, cursor: nil, limit: 3)
            events = page.events; nextCursor = page.nextCursor; moreError = nil; state = .ready
        } catch is CancellationError { state = .idle }
        catch { state = .failed(error.localizedDescription) }
    }
    func loadMore() async {
        guard let source, let cursor = nextCursor, !loadingMore else { return }
        loadingMore = true
        defer { loadingMore = false }
        do {
            let page = try await source.activity(agent: agent, cursor: cursor, limit: 30)
            var ids = Set(events.map(\.id))
            events.append(contentsOf: page.events.filter { ids.insert($0.id).inserted })
            nextCursor = page.nextCursor == cursor ? nil : page.nextCursor
            moreError = nil
        } catch is CancellationError {} catch { moreError = error.localizedDescription }
    }
}
