import Foundation

public struct AgentActivityItem: Decodable, Sendable {
    public struct Entry: Decodable, Sendable {
        public let agentId: UUID
        public let projectId: UUID?
        public let taskId: UUID?
        public let operation: String
        public let outcome: String
        public let at: Date
    }
    public let sequence: Int64
    public let entry: Entry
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
