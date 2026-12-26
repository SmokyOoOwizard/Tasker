import Foundation
import Observation
import TaskerAPI

enum LiveConnection: Equatable, Sendable {
    case connecting
    case live
    case offline
}

enum LiveWorkspaceBackend: Hashable, Sendable {
    case daemon(port: Int, key: String)
    case server(baseURL: URL, accountID: String)
}

struct LiveWorkspaceAddress: Hashable, Sendable {
    var backend: LiveWorkspaceBackend
    var name: String

    init(port: Int, key: String, name: String) {
        backend = .daemon(port: port, key: key)
        self.name = name
    }

    init(server baseURL: URL, accountID: String, name: String) {
        backend = .server(baseURL: baseURL, accountID: accountID)
        self.name = name
    }

    init?(status: DaemonStatus, path: String? = nil) {
        guard let workspace = status.workspaces.first(where: { workspace in
            workspace.state == "open" && workspace.key != nil && (path.map { WorkspacePath.same($0, workspace.path) } ?? true)
        }), let key = workspace.key else { return nil }
        self.init(port: status.port, key: key, name: WorkspacePath.name(workspace.path))
    }

    var port: Int {
        if case .daemon(let port, _) = backend { return port }
        return 0
    }

    var key: String {
        if case .daemon(_, let key) = backend { return key }
        return ""
    }

    /// The change author that means "my own edit" for this connection.
    var ownAuthorKey: String {
        switch backend {
        case .daemon: ChangeAuthor.localKey
        case .server(_, let accountID): "user:\(accountID.lowercased())"
        }
    }
}

struct LiveToast: Identifiable, Equatable, Sendable {
    let id: UUID
    let message: LiveToastMessage
}

@MainActor
@Observable
final class ToastQueue {
    static let maxToasts = 3

    private(set) var toasts: [LiveToast] = []

    @ObservationIgnored private let duration: Duration

    init(duration: Duration = .milliseconds(2600)) {
        self.duration = duration
    }

    func show(_ message: LiveToastMessage) {
        let toast = LiveToast(id: UUID(), message: message)
        toasts.append(toast)
        if toasts.count > Self.maxToasts { toasts.removeFirst(toasts.count - Self.maxToasts) }
        let duration = duration
        Task { [weak self] in
            try? await Task.sleep(for: duration)
            self?.dismiss(toast.id)
        }
    }

    func dismiss(_ id: UUID) {
        toasts.removeAll { $0.id == id }
    }
}

@MainActor
@Observable
final class LiveWorkspace {
    private(set) var address: LiveWorkspaceAddress?
    private(set) var client: TaskerAPIClient?
    private(set) var connection: LiveConnection = .connecting
    private(set) var projects: [ProjectFields]?
    private(set) var revision = 0
    private(set) var formatWarning: WorkspaceFormatWarning?

    @ObservationIgnored private let makeClient: (LiveWorkspaceAddress) -> TaskerAPIClient
    @ObservationIgnored private let reconnect: ReconnectPolicy
    @ObservationIgnored private let retryDelay: Duration
    let queue: ToastQueue
    @ObservationIgnored private let ownAuthorKey: String
    @ObservationIgnored private var task: Task<Void, Never>?
    @ObservationIgnored private var projectsTask: Task<Void, Never>?
    @ObservationIgnored private var formatSyncTask: Task<Void, Never>?
    @ObservationIgnored private var lastFormatCounts: DaemonFormatCounts?
    @ObservationIgnored private var daemonPid: Int?
    @ObservationIgnored private var everConnected = false
    @ObservationIgnored var onUpdate: ((LiveUpdate) -> Void)?

    static let maxToasts = ToastQueue.maxToasts

    var toasts: [LiveToast] { queue.toasts }

    init(
        makeClient: @escaping (LiveWorkspaceAddress) -> TaskerAPIClient = { TaskerAPIClient(endpoint: .local(port: $0.port, workspace: $0.key)) },
        reconnect: ReconnectPolicy = ReconnectPolicy(initialDelay: .milliseconds(500), maxDelay: .seconds(5)),
        retryDelay: Duration = .seconds(2),
        toastDuration: Duration = .milliseconds(2600),
        ownAuthorKey: String = ChangeAuthor.localKey
    ) {
        self.makeClient = makeClient
        self.reconnect = reconnect
        self.retryDelay = retryDelay
        queue = ToastQueue(duration: toastDuration)
        self.ownAuthorKey = ownAuthorKey
    }

    func follow(_ state: DaemonConnectionState) {
        guard case .running(let status) = state else { return }
        noteDaemon(status.pid)
        follow(LiveWorkspaceAddress(status: status))
    }

    func follow(_ state: DaemonConnectionState, selected path: String?) {
        guard case .running(let status) = state else { return }
        noteDaemon(status.pid)
        follow(path.flatMap { LiveWorkspaceAddress(status: status, path: $0) })
    }

    private func noteDaemon(_ pid: Int) {
        if let daemonPid, daemonPid != pid {
            formatSyncTask?.cancel()
            formatSyncTask = nil
            lastFormatCounts = nil
        }
        daemonPid = pid
    }

    private func follow(_ address: LiveWorkspaceAddress?) {
        guard let address else {
            clearConnection()
            return
        }
        guard address != self.address else { return }
        start(address)
    }

    /// Rebinds a server-provider tab to the signed-in server client. Stops and
    /// clears when there is no matching server session: a local folder never
    /// resolves here.
    func follow(server: ServerConnectionModel?, path: String) {
        guard let server, let baseURL = server.baseURL, ServerProviderPath.matches(path, baseURL: baseURL),
              let account = server.account, let client = server.client else {
            clearConnection()
            return
        }
        let address = LiveWorkspaceAddress(
            server: baseURL, accountID: account.id, name: ServerAddress.displayName(baseURL))
        guard address != self.address || self.client !== client else { return }
        start(address, client: client)
    }

    private func clearConnection() {
        stop()
        address = nil
        client = nil
        projects = nil
    }

    func start(_ address: LiveWorkspaceAddress) {
        start(address, client: makeClient(address))
    }

    func start(_ address: LiveWorkspaceAddress, client: TaskerAPIClient) {
        stop()
        self.address = address
        self.client = client
        connection = .connecting
        everConnected = false
        projects = nil
        formatWarning = nil
        lastFormatCounts = nil
        task = Task { [weak self] in
            await self?.run(client)
        }
        projectsTask = Task { [weak self] in
            await LiveQuery.follow(client, ProjectsQuery(limit: 200)) { data in
                self?.projects = data.projects.data
            }
        }
    }

    func stop() {
        task?.cancel()
        task = nil
        projectsTask?.cancel()
        projectsTask = nil
        formatSyncTask?.cancel()
        formatSyncTask = nil
    }

    func refreshFormatWarning(_ fetch: @escaping @Sendable () async -> DaemonFormatCounts?) {
        guard address != nil, formatSyncTask == nil else { return }
        formatSyncTask = Task { [weak self] in
            let counts = await fetch()
            guard !Task.isCancelled, let self else { return }
            formatSyncTask = nil
            guard let counts else { return }
            if counts != lastFormatCounts {
                lastFormatCounts = counts
                applyFormatCounts(counts)
            }
        }
    }

    func applyFormatCounts(_ counts: DaemonFormatCounts) {
        formatWarning = WorkspaceFormatWarning(oldFormatCount: counts.oldFormatCount, newerFormatCount: counts.newerFormatCount)
    }

    func dismissFormatWarning() {
        formatWarning = nil
    }

    func dismiss(_ id: UUID) {
        queue.dismiss(id)
    }

    func handle(_ event: LiveEvent, client: TaskerAPIClient) async {
        switch event {
        case .connected(let reconnected, let at):
            if everConnected, !reconnected { await client.cache.evictAll() }
            let restored = everConnected
            everConnected = true
            connection = .live
            if restored {
                revision += 1
                show(.reconnected)
            }
        case .disconnected:
            connection = .offline
        case .update(let update):
            revision += 1
            if let message = LiveToastMessage(update, ownAuthorKey: address?.ownAuthorKey ?? ownAuthorKey) { show(message) }
            onUpdate?(update)
        }
    }

    func show(_ message: LiveToastMessage) {
        queue.show(message)
    }

    private func run(_ client: TaskerAPIClient) async {
        while !Task.isCancelled {
            do {
                for try await event in client.liveUpdates(reconnect: reconnect) {
                    await handle(event, client: client)
                }
            } catch {}
            if Task.isCancelled { return }
            connection = .offline
            try? await Task.sleep(for: retryDelay)
        }
    }
}
