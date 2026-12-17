import Foundation
import Testing
@testable import Tasker

private struct ActivityStub: AgentActivitySource {
    let pages: [Int64: AgentActivityPage]
    func activity(agent: UUID, cursor: Int64?, limit: Int) async throws -> AgentActivityPage {
        pages[cursor ?? 0]!
    }
}
private func event(_ id: Int64) -> AgentActivityEvent {
    AgentActivityEvent(id: id, project: nil, task: nil, operation: "update", outcome: "success", date: Date())
}

@Test @MainActor func activityUnavailableIsNotEmpty() async {
    let model = AgentActivityModel(agent: UUID(), source: nil)
    await model.load()
    #expect(model.state == .unavailable)
}

@Test @MainActor func activityLoadsAndDeduplicatesPages() async {
    let source = ActivityStub(pages: [
        0: AgentActivityPage(events: [event(1), event(2), event(3)], nextCursor: 3),
        3: AgentActivityPage(events: [event(3), event(4)], nextCursor: nil)
    ])
    let model = AgentActivityModel(agent: UUID(), source: source)
    await model.load()
    #expect(model.recent.map(\.id) == [1, 2, 3])
    #expect(model.hasMore)
    await model.loadMore()
    #expect(model.events.map(\.id) == [1, 2, 3, 4])
    #expect(model.recent.count == 3)
    #expect(model.nextCursor == nil)
}
