import Foundation

protocol DaemonTransport: Sendable {
    func status(of info: DaemonInfo) async throws -> DaemonStatus
    func stop(info: DaemonInfo) async throws
    func formatCounts(path: String, of info: DaemonInfo) async throws -> DaemonFormatCounts
}

struct DaemonTransportError: Error, Equatable {
    var statusCode: Int
}

struct URLSessionDaemonTransport: DaemonTransport {
    static let controlHeader = "X-Tasker-Control"

    func status(of info: DaemonInfo) async throws -> DaemonStatus {
        let (data, _) = try await send(info: info, path: "/daemon/status", method: "GET", timeout: 5)
        return try JSONDecoder().decode(DaemonStatus.self, from: data)
    }

    func stop(info: DaemonInfo) async throws {
        _ = try await send(info: info, path: "/daemon/stop", method: "POST", timeout: 5)
    }

    func formatCounts(path: String, of info: DaemonInfo) async throws -> DaemonFormatCounts {
        let (data, _) = try await send(
            info: info,
            path: "/daemon/formats",
            queryItems: [URLQueryItem(name: "path", value: path)],
            method: "GET",
            timeout: 60
        )
        return try JSONDecoder().decode(DaemonFormatCounts.self, from: data)
    }

    private func send(info: DaemonInfo, path: String, queryItems: [URLQueryItem] = [], method: String, timeout: TimeInterval, body: Data? = nil) async throws -> (Data, HTTPURLResponse) {
        var components = URLComponents()
        components.scheme = "http"
        components.host = "127.0.0.1"
        components.port = info.port
        components.path = path
        components.queryItems = queryItems
        guard let url = components.url else { throw URLError(.badURL) }
        var request = URLRequest(url: url, timeoutInterval: timeout)
        request.httpMethod = method
        request.setValue(info.token, forHTTPHeaderField: Self.controlHeader)
        if let body {
            request.httpBody = body
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        let (data, response) = try await URLSession(configuration: .ephemeral).data(for: request)
        guard let http = response as? HTTPURLResponse else { throw URLError(.badServerResponse) }
        guard (200..<300).contains(http.statusCode) else { throw DaemonTransportError(statusCode: http.statusCode) }
        return (data, http)
    }
}
