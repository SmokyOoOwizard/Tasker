import Foundation

public struct AgentActivitySnapshot: Decodable, Equatable, Sendable {
    public struct SeriesNumber: Decodable, Equatable, Sendable { public let seriesId: UUID; public let number: Int }
    public struct SeriesReference: Decodable, Equatable, Sendable { public let seriesId: UUID; public let number: Int; public let prefix: String? }
    public struct Link: Decodable, Equatable, Sendable { public let typeId: UUID; public let targetId: UUID }
    public struct LinkReference: Decodable, Equatable, Sendable {
        public let typeId: UUID
        public let targetId: UUID
        public let typeName: String?
        public let targetTitle: String?
        public let targetSeriesReferences: [SeriesReference]?
    }
    public struct FieldReference: Decodable, Equatable, Sendable {
        public let fieldId: UUID
        public let name: String?
        public let type: String?
        public let required: Bool?
        public let multiple: Bool?
        public let enumId: UUID?
        public let texts: [String]?
    }
    public struct Field: Decodable, Equatable, Sendable {
        public struct Own: Decodable, Equatable, Sendable {
            public let name: String
            public let type: String
            public let required: Bool
            public let multiple: Bool
            public let enumId: UUID?
        }
        public let fieldId: UUID
        public let values: [String]
        public let own: Own?
    }
    public let projectId: UUID
    public let taskId: UUID
    public let title: String
    public let description: String?
    public let fields: [Field]
    public let typeId: UUID?
    public let statusId: UUID?
    public let seriesNumbers: [SeriesNumber]?
    public let links: [Link]?
    public let seriesReferences: [SeriesReference]?
    public let typeName: String?
    public let statusName: String?
    public let linkReferences: [LinkReference]?
    public let fieldReferences: [FieldReference]?
}

public struct AgentActivityItem: Decodable, Sendable {
    public struct Entry: Decodable, Sendable {
        public let agentId: UUID
        public let projectId: UUID?
        public let taskId: UUID?
        public let operation: String
        public let outcome: String
        public let at: Date
        public let tool: String?
        public let entityKind: String?
        public let entityId: UUID?
        public let commentBefore: String?
        public let commentAfter: String?
        public let entityBefore: JSONValue?
        public let entityAfter: JSONValue?
        public let before: AgentActivitySnapshot?
        public let after: AgentActivitySnapshot?
    }
    public let sequence: Int64
    public let entry: Entry
    public let projectName: String?
    public let taskTitle: String?
}

public extension TaskerAPIClient {
    func agentActivity(agent: UUID, beforeSequence: Int64?, limit: Int) async throws -> [AgentActivityItem] {
        var components = URLComponents(url: endpoint.baseURL.appending(path: "api/agents/\(agent.uuidString.lowercased())/activity"), resolvingAgainstBaseURL: false)!
        components.queryItems = [URLQueryItem(name: "limit", value: String(limit))]
        if let beforeSequence { components.queryItems?.append(URLQueryItem(name: "beforeSequence", value: String(beforeSequence))) }
        let (data, response) = try await TaskerHTTP(endpoint: endpoint, session: rest.session).data(for: URLRequest(url: components.url!))
        guard (200..<300).contains(response.statusCode) else { throw TaskerAPIError.from(status: response.statusCode, body: data) }
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { decoder in
            let value = try decoder.singleValueContainer().decode(String.self)
            guard let date = TaskerDate.parse(value) else { throw DecodingError.dataCorruptedError(in: try decoder.singleValueContainer(), debugDescription: "Invalid date") }
            return date
        }
        return try decoder.decode([AgentActivityItem].self, from: data)
    }
}
