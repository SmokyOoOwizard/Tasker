import Foundation
import Testing
@testable import Tasker

struct PersonFieldTests {
    @Test func vocabularyResolvesPeopleAndMarksTheCurrentUser() {
        let anna = UUID()
        let ivan = UUID()
        var vocabulary = TaskListVocabulary()
        vocabulary.people = [
            .init(id: anna, username: "Анна Петрова", isAgent: false),
            .init(id: ivan, username: "Сборщик", isAgent: true)
        ]
        vocabulary.currentUserName = "анна петрова"

        #expect(vocabulary.person(id: anna)?.username == "Анна Петрова")
        #expect(vocabulary.person(id: anna.uuidString.lowercased())?.id == anna)
        #expect(vocabulary.isCurrent(vocabulary.people[0]))
        #expect(!vocabulary.isCurrent(vocabulary.people[1]))

        vocabulary.currentUserName = nil
        #expect(!vocabulary.isCurrent(vocabulary.people[0]))
    }
}
