import Foundation
import Observation
import TaskerAPI

typealias CatalogProvider = Components.Schemas.ProjectCatalogProvider
typealias CatalogProject = Components.Schemas.ProjectCatalogProject
typealias CatalogResponse = Components.Schemas.ProjectCatalogResponse

/// The provider-scoped identity of a project. Web keeps the same pair in
/// `tasker.lastProject.v2`: a project id alone is ambiguous now that several
/// folders can carry a project with the same id.
struct ProjectIdentity: Codable, Hashable, Sendable {
    var providerId: String
    var projectId: String

    init(providerId: String, projectId: String) {
        self.providerId = providerId
        // The catalog sends lowercase UUID strings; UUID.uuidString returns
        // uppercase. Normalize here so tab labels, tooltips and remembered
        // projects all compare through one representation.
        self.projectId = projectId.lowercased()
    }

    init(from decoder: Decoder) throws {

        let container = try decoder.container(keyedBy: CodingKeys.self)
        providerId = try container.decode(String.self, forKey: .providerId)
        projectId = try container.decode(String.self, forKey: .projectId).lowercased()
    }

    private enum CodingKeys: String, CodingKey { case providerId, projectId }

}

enum ProjectLabelBasis: String, Sendable {
    case name
    case path
    case provider
    case id
}

/// A project's visible name plus the shortest suffix that makes it unique.
struct ProjectLabel: Equatable, Hashable, Sendable {
    let providerId: String
    let projectId: String
    let name: String
    let label: String
    let suffix: [String]
    let basis: ProjectLabelBasis
    let providerLabel: String
    /// The whole provider path and project name, always available for a tooltip.
    let fullPath: String
    let shortId: String
}

/// Mirrors web `projectDisplayLabels` from `frontend/src/projectCatalog.ts`.
///
/// A unique name stays the label. For repeated names each project starts with
/// the last provider path segment and grows its suffix right-to-left until the
/// labels differ. Exhausted paths fall back to the provider name, then to the
/// stable 8-character project id. Comparisons use locale-independent case
/// folding, so the result does not depend on the UI language.
enum ProjectDisplayLabels {
    private struct State {
        let index: Int
        let project: CatalogProject
        let stages: [[String]]
        var stage: Int
        let pathDepth: Int
        let providerLabel: String
        let shortId: String
        let fullPath: String
    }

    private static func fold(_ value: String) -> String {
        value.precomposedStringWithCanonicalMapping.lowercased()
    }

    private static func suffixKey(_ parts: [String]) -> String {
        parts.map(fold).joined(separator: "\u{0}")
    }

    private static func providerLabel(_ provider: CatalogProvider?, project: CatalogProject) -> String {
        let name = provider?.name.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if !name.isEmpty { return name }
        if let id = provider?.id, !id.isEmpty { return id }
        return project.providerId
    }

    private static func fullPath(_ project: CatalogProject, provider: CatalogProvider?) -> String {
        let providerPath = provider?.path
            ?? (provider?.pathSegments.isEmpty == false ? "/" + (provider?.pathSegments ?? []).joined(separator: "/") : "")
        if providerPath.isEmpty { return project.name }
        let trimmed = providerPath.replacingOccurrences(of: "[\\\\/]+$", with: "", options: .regularExpression)
        return trimmed + "/" + project.name
    }

    static func make(providers: [CatalogProvider], projects: [CatalogProject]) -> [ProjectLabel] {
        var byId: [String: CatalogProvider] = [:]
        for provider in providers where byId[provider.id] == nil { byId[provider.id] = provider }

        var groups: [String: [State]] = [:]
        for (index, project) in projects.enumerated() {
            let provider = byId[project.providerId]
            let path = provider?.pathSegments ?? []
            var stages: [[String]] = []
            if !path.isEmpty {
                for depth in 1...path.count {
                    stages.append(Array(path.suffix(depth)))
                }
            }
            let label = providerLabel(provider, project: project)
            let shortId = String(project.id.prefix(8))
            stages.append([label])
            stages.append([shortId])
            let state = State(
                index: index, project: project, stages: stages, stage: 0,
                pathDepth: path.count, providerLabel: label, shortId: shortId,
                fullPath: fullPath(project, provider: provider))
            groups[fold(project.name), default: []].append(state)
        }

        var labels = Array<ProjectLabel?>(repeating: nil, count: projects.count)
        for var group in groups.values {
            if group.count == 1 {
                let state = group[0]
                labels[state.index] = ProjectLabel(
                    providerId: state.project.providerId, projectId: state.project.id, name: state.project.name,
                    label: state.project.name, suffix: [], basis: .name, providerLabel: state.providerLabel,
                    fullPath: state.fullPath, shortId: state.shortId)
                continue
            }

            // The shortest suffix grows one step at a time. Only projects whose
            // current suffix collides move on, so each gets its own minimal suffix.
            var progressed = true
            while progressed {
                progressed = false
                var counts: [String: Int] = [:]
                for state in group {
                    counts[suffixKey(state.stages[state.stage]), default: 0] += 1
                }
                for index in group.indices {
                    let state = group[index]
                    let key = suffixKey(state.stages[state.stage])
                    if (counts[key] ?? 0) > 1, state.stage < state.stages.count - 1 {
                        group[index].stage += 1
                        progressed = true
                    }
                }
            }

            for state in group {
                let suffix = state.stages[state.stage]
                let basis: ProjectLabelBasis = state.stage < state.pathDepth
                    ? .path : state.stage == state.pathDepth ? .provider : .id
                labels[state.index] = ProjectLabel(
                    providerId: state.project.providerId, projectId: state.project.id, name: state.project.name,
                    label: "\(state.project.name) — \(suffix.joined(separator: " / "))", suffix: suffix,
                    basis: basis, providerLabel: state.providerLabel, fullPath: state.fullPath,
                    shortId: state.shortId)
            }
        }
        // Every project belongs to exactly one name group and gets a label.
        return labels.compactMap { $0 }
    }
}

@MainActor
@Observable
final class ProjectCatalogModel {
    static let memoryKey = "lastProject.v2"
    static let recentsKey = "recentProjects.v2"
    static let maxRecents = 8
    static let refreshInterval: TimeInterval = 3

    private(set) var providers: [CatalogProvider] = []
    private(set) var projects: [CatalogProject] = []
    private(set) var labels: [ProjectLabel] = []
    private(set) var memory: ProjectIdentity?
    private(set) var recentProjects: [ProjectIdentity] = []
    private(set) var isLoaded = false
    private(set) var lastError: String?

    @ObservationIgnored private(set) var port: Int?
    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private let fetch: @Sendable (Int) async throws -> CatalogResponse
    @ObservationIgnored private weak var servers: ServersModel?
    @ObservationIgnored private var localResponse: CatalogResponse?
    @ObservationIgnored private var serverResponses: [CatalogResponse] = []
    @ObservationIgnored private var refreshTask: Task<Void, Never>?
    @ObservationIgnored private var generation = 0
    @ObservationIgnored private var lastAttempt: Date?
    @ObservationIgnored private var lastSignature: String?
    @ObservationIgnored private var migrated = false

    init(
        defaults: UserDefaults = .standard,
        fetch: @escaping @Sendable (Int) async throws -> CatalogResponse = ProjectCatalogModel.liveFetch
    ) {
        self.defaults = defaults
        self.fetch = fetch
        if let data = defaults.data(forKey: Self.memoryKey),
           let record = try? JSONDecoder().decode(ProjectIdentity.self, from: data) {
            memory = record
        }
        if let data = defaults.data(forKey: Self.recentsKey),
           let records = try? JSONDecoder().decode([ProjectIdentity].self, from: data) {
            recentProjects = records
        }
    }

    nonisolated static func liveFetch(port: Int) async throws -> CatalogResponse {
        let url = URL(string: "http://127.0.0.1:\(port)")!
        let client = TaskerAPIClient(endpoint: TaskerEndpoint(baseURL: url))
        return try await client.rest.perform { client in
            let output = try await client.getProjectCatalog(.init())
            return try output.ok.body.json
        }
    }

    var readyProviders: [CatalogProvider] {
        providers.filter { provider in
            guard provider.state == .ready else { return false }
            return provider.kind == .server || localPath(for: provider) != nil
        }
    }

    func provider(id: String) -> CatalogProvider? {
        providers.first { $0.id == id }
    }

    func provider(forPath path: String) -> CatalogProvider? {
        if ServerProviderPath.isServer(path) {
            return providers.first { provider in
                guard provider.kind == .server, let baseURL = serverBaseURL(for: provider) else { return false }
                return ServerProviderPath.matches(path, baseURL: baseURL)
            }
        }
        if let match = providers.first(where: { provider in
            provider.kind == .localFolder && provider.path.map { WorkspacePath.same($0, path) } == true
        }) { return match }
        return providers.first { provider in
            guard provider.kind == .localFolder, let local = localPath(for: provider) else { return false }
            return WorkspacePath.same(local, path)
        }
    }

    func serverBaseURL(for provider: CatalogProvider) -> URL? {
        guard provider.kind == .server, let path = provider.path else { return nil }
        return URL(string: path)
    }

    func localPath(for provider: CatalogProvider) -> String? {
        if let path = provider.path, !path.isEmpty { return path }
        guard !provider.pathSegments.isEmpty else { return nil }
        return "/" + provider.pathSegments.joined(separator: "/")
    }

    func project(_ identity: ProjectIdentity) -> CatalogProject? {
        if let exact = projects.first(where: { ProjectIdentity(providerId: $0.providerId, projectId: $0.id) == identity }) {
            return exact
        }
        // Before servers became a list the only server provider was "server".
        // A remembered project from that build still resolves by its id.
        guard identity.providerId == "server" else { return nil }
        return projects.first { project in
            project.id.lowercased() == identity.projectId && provider(id: project.providerId)?.kind == .server
        }
    }

    func project(providerId: String, projectId: String) -> CatalogProject? {
        let identity = ProjectIdentity(providerId: providerId, projectId: projectId)
        return projects.first { ProjectIdentity(providerId: $0.providerId, projectId: $0.id) == identity }
    }

    func label(for identity: ProjectIdentity) -> ProjectLabel? {
        if let exact = labels.first(where: { ProjectIdentity(providerId: $0.providerId, projectId: $0.projectId) == identity }) {
            return exact
        }
        guard identity.providerId == "server" else { return nil }
        return labels.first { label in
            label.projectId == identity.projectId && provider(id: label.providerId)?.kind == .server
        }
    }

    func label(for project: CatalogProject) -> ProjectLabel? {
        label(for: ProjectIdentity(providerId: project.providerId, projectId: project.id))
    }

    /// The catalog label of the project a tab shows. Tabs are project-scoped:
    /// an unset project means the default (first) project of its provider, the
    /// same default `ProjectChoice.resolve` picks. Nil when the provider or
    /// the project is not in the catalog (the caller falls back to the path).
    func label(forTabPath path: String?, project: UUID?) -> ProjectLabel? {
        guard let path, let provider = provider(forPath: path) else { return nil }
        let projectID = project?.uuidString
            ?? projects.first(where: { $0.providerId == provider.id })?.id
        guard let projectID else { return nil }
        return label(for: ProjectIdentity(providerId: provider.id, projectId: projectID))
    }

    /// The visible tab title: a tab is a source, so it is named after the
    /// local folder or the configured server name. The project lives inside.
    func sourceTitle(path: String?, fallback: String = "") -> String {
        guard let path, !path.isEmpty else { return fallback }
        if ServerProviderPath.isServer(path) {
            if let server = servers?.server(forPath: path) { return server.name }
            if let host = ServerProviderPath.displayName(path) { return host }
        }
        return WorkspacePath.name(path)
    }

    /// The tab title is the source title; `project` is kept for call sites that
    /// still pass it, the source no longer changes with the selected project.
    func tabTitle(path: String?, project: UUID?, fallback: String = "") -> String {
        sourceTitle(path: path, fallback: fallback)
    }

    func windowTitle(_ window: WorkspaceWindow, fallback: String) -> String {
        guard let tab = window.selectedTab else { return fallback }
        return tabTitle(path: tab.path, project: tab.project, fallback: fallback)
    }

    /// Recent projects in most-recently-used order, resolved to catalog labels.
    var recentLabels: [ProjectLabel] {
        recentProjects.compactMap { label(for: $0) }
    }

    func client(for provider: CatalogProvider) -> TaskerAPIClient? {
        if provider.kind == .server { return servers?.client(forProviderPath: provider.path) }
        guard let port, let url = URL(string: "http://127.0.0.1:\(port)\(provider.basePath)") else { return nil }
        return TaskerAPIClient(endpoint: TaskerEndpoint(baseURL: url))
    }

    /// Merges the catalogs of every signed-in server with the local daemon
    /// catalog. Each server contributes its own provider; a signed-out server
    /// simply contributes nothing and local folders keep working.
    func attach(servers: ServersModel) {
        self.servers = servers
        servers.onCatalogChange = { [weak self] in self?.serverDidChange() }
        serverDidChange()
    }

    func serverDidChange() {
        serverResponses = servers?.catalogs ?? []
        rebuild()
    }

    func setServerCatalogs(_ responses: [CatalogResponse]) {
        serverResponses = responses
        rebuild()
    }

    private func rebuild() {
        var providers = localResponse?.providers ?? []
        var projects = localResponse?.projects ?? []
        for response in serverResponses {
            providers.append(contentsOf: response.providers)
            projects.append(contentsOf: response.projects)
        }
        self.providers = providers
        self.projects = projects
        labels = ProjectDisplayLabels.make(providers: providers, projects: projects)
    }

    /// Records the globally last chosen project as a providerId + projectId pair.
    func remember(providerId: String, projectId: String) {
        guard !providerId.isEmpty, !projectId.isEmpty else { return }
        let record = ProjectIdentity(providerId: providerId, projectId: projectId)
        if memory != record {
            memory = record
            if let data = try? JSONEncoder().encode(record) {
                defaults.set(data, forKey: Self.memoryKey)
            }
        }
        if recentProjects.first != record {
            var recents = recentProjects.filter { $0 != record }
            recents.insert(record, at: 0)
            if recents.count > Self.maxRecents { recents.removeLast(recents.count - Self.maxRecents) }
            recentProjects = recents
            if let data = try? JSONEncoder().encode(recents) {
                defaults.set(data, forKey: Self.recentsKey)
            }
        }
    }

    func remember(_ project: CatalogProject) {
        remember(providerId: project.providerId, projectId: project.id)
    }

    /// Derives the global memory from the old per-window tab selection after
    /// the first catalog load. Old `workspaceLayout`/`workspaceTabs` data is
    /// read by `WorkspaceLayout` itself; the chosen tab carries the project.
    func migrateMemory(from layout: WorkspaceLayout) {
        guard isLoaded, !migrated else { return }
        migrated = true
        guard memory == nil else { return }
        let window = layout.state.active.flatMap { layout.window($0) } ?? layout.windows.first
        guard let tab = window?.selectedTab ?? window?.tabs.first,
              let project = tab.project,
              let provider = provider(forPath: tab.path) else { return }
        remember(providerId: provider.id, projectId: project.uuidString)
    }

    func follow(_ state: DaemonConnectionState) {
        guard case .running(let status) = state else { return }
        let changedPort = port != status.port
        port = status.port
        let signature = Self.signature(status)
        if changedPort || signature != lastSignature {
            lastSignature = signature
            refresh(force: true)
        }
    }

    func refresh(force: Bool = false) {
        guard let port else { return }
        if refreshTask != nil, !force { return }
        refreshTask?.cancel()
        generation += 1
        let current = generation
        refreshTask = Task { [weak self] in
            guard let self else { return }
            do {
                let response = try await self.fetch(port)
                guard !Task.isCancelled, current == self.generation else { return }
                self.apply(response)
            } catch {
                guard !Task.isCancelled, current == self.generation else { return }
                self.lastError = error.localizedDescription
                self.lastAttempt = Date()
                self.refreshTask = nil
            }
        }
    }

    func refreshIfStale() {
        guard port != nil, refreshTask == nil else { return }
        if let lastAttempt, Date().timeIntervalSince(lastAttempt) < Self.refreshInterval { return }
        refresh(force: false)
    }

    @discardableResult
    func refreshNow() async -> Bool {
        let local = await refreshLocalNow()
        for connection in servers?.connections ?? [] {
            _ = await connection.refreshCatalog()
        }
        return local
    }

    private func refreshLocalNow() async -> Bool {
        guard let port else { return false }
        refreshTask?.cancel()
        refreshTask = nil
        generation += 1
        let current = generation
        do {
            let response = try await fetch(port)
            guard current == generation else { return false }
            apply(response)
            return true
        } catch {
            guard current == generation else { return false }
            lastError = error.localizedDescription
            lastAttempt = Date()
            return false
        }
    }

    private func apply(_ response: CatalogResponse) {
        localResponse = response
        rebuild()
        isLoaded = true
        lastError = nil
        lastAttempt = Date()
        refreshTask = nil
    }

    private static func signature(_ status: DaemonStatus) -> String {
        let workspaces = status.workspaces
            .map { "\($0.path)|\($0.state)|\($0.key ?? "")" }
            .sorted()
            .joined(separator: "\n")
        return "\(status.pid)\n\(workspaces)"
    }
}
