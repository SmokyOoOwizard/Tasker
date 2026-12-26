import Foundation

/// The live updater transport. Release checks use an ephemeral URLSession so
/// GitHub's "latest release" answer is never served from a local cache.
struct URLSessionUpdateTransport: UpdateTransport {
    private let session: URLSession

    init(session: URLSession? = nil) {
        self.session = session ?? Self.makeSession()
    }

    static func makeSession() -> URLSession {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 30
        configuration.timeoutIntervalForResource = 600
        configuration.requestCachePolicy = .reloadIgnoringLocalCacheData
        configuration.httpCookieStorage = nil
        configuration.urlCache = nil
        return URLSession(configuration: configuration)
    }

    func send(_ request: URLRequest) async throws -> UpdateHTTPResponse {
        let (data, response) = try await session.data(for: request)
        guard let http = response as? HTTPURLResponse else {
            throw UpdateError.unexpectedResponse("HTTP response expected")
        }
        var headers: [String: String] = [:]
        for (key, value) in http.allHeaderFields {
            guard let key = key as? String, let value = value as? String else { continue }
            headers[key.lowercased()] = value
        }
        return UpdateHTTPResponse(data: data, statusCode: http.statusCode, headers: headers)
    }

    func download(
        _ request: URLRequest,
        progress: @escaping @Sendable (Double?) -> Void
    ) async throws -> DownloadedUpdate {
        let operation = UpdateDownloadOperation(progress: progress)
        return try await operation.start(request: request, configuration: session.configuration)
    }
}

/// One delegate-driven download. A dedicated URLSession per download keeps the
/// progress of concurrent downloads apart; the download task's temporary file
/// is copied before the delegate callback returns.
private final class UpdateDownloadOperation: NSObject, URLSessionDownloadDelegate, @unchecked Sendable {
    private let progress: @Sendable (Double?) -> Void
    private let lock = NSLock()
    private var continuation: CheckedContinuation<DownloadedUpdate, Error>?
    private var session: URLSession?
    private var finished = false
    private var lastPercent = -1

    init(progress: @escaping @Sendable (Double?) -> Void) {
        self.progress = progress
    }

    func start(request: URLRequest, configuration: URLSessionConfiguration) async throws -> DownloadedUpdate {
        let session = URLSession(configuration: configuration, delegate: self, delegateQueue: nil)
        lock.withLock { self.session = session }
        return try await withCheckedThrowingContinuation { continuation in
            lock.withLock { self.continuation = continuation }
            session.downloadTask(with: request).resume()
        }
    }

    func urlSession(
        _ session: URLSession,
        downloadTask: URLSessionDownloadTask,
        didWriteData bytesWritten: Int64,
        totalBytesWritten: Int64,
        totalBytesExpectedToWrite: Int64
    ) {
        guard totalBytesExpectedToWrite > 0 else { return }
        let fraction = min(max(Double(totalBytesWritten) / Double(totalBytesExpectedToWrite), 0), 1)
        let percent = Int(fraction * 100)
        let shouldReport = lock.withLock {
            guard percent != lastPercent else { return false }
            lastPercent = percent
            return true
        }
        if shouldReport { progress(fraction) }
    }

    func urlSession(
        _ session: URLSession,
        downloadTask: URLSessionDownloadTask,
        didFinishDownloadingTo location: URL
    ) {
        let status = (downloadTask.response as? HTTPURLResponse)?.statusCode ?? 0
        let owned = FileManager.default.temporaryDirectory
            .appending(path: "TaskerUpdateDownload-\(UUID().uuidString).zip")
        do {
            try FileManager.default.copyItem(at: location, to: owned)
            finish(.success(DownloadedUpdate(fileURL: owned, statusCode: status)))
        } catch {
            finish(.failure(UpdateError.storage(error.localizedDescription)))
        }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        if let error {
            finish(.failure(UpdateError.transport(error.localizedDescription)))
        } else {
            finish(.failure(UpdateError.unexpectedResponse("The download ended without a file.")))
        }
    }

    private func finish(_ result: Result<DownloadedUpdate, Error>) {
        let callback: (CheckedContinuation<DownloadedUpdate, Error>, URLSession?)? = lock.withLock {
            guard !finished else { return nil }
            finished = true
            let continuation = self.continuation
            self.continuation = nil
            let session = self.session
            self.session = nil
            return continuation.map { ($0, session) }
        }
        guard let callback else { return }
        callback.1?.invalidateAndCancel()
        callback.0.resume(with: result)
    }
}
