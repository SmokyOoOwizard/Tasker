import Foundation
import Testing
import TaskerAPI
@testable import Tasker

private func isoDefaults() -> UserDefaults {
    UserDefaults(suiteName: "tasker-catalog-tests-\(UUID().uuidString)")!
}

private func makeProvider(
    _ id: String,
    name: String? = nil,
    pathSegments: [String],
    state: Components.Schemas.ProjectProviderState = .ready,
    basePath: String? = nil,
    key: String? = nil
) -> CatalogProvider {
    CatalogProvider(
        id: id, name: name ?? id, kind: .localFolder,
        path: pathSegments.isEmpty ? nil : "/" + pathSegments.joined(separator: "/"),
        pathSegments: pathSegments, basePath: basePath ?? "/w/" + id, state: state,
        error: nil, key: key ?? id)
}

private func makeProject(
    _ providerId: String,
    _ id: String,
    _ name: String
) -> CatalogProject {
    CatalogProject(id: id, name: name, createdAt: Date(timeIntervalSince1970: 0), version: "1", providerId: providerId)
}

private func makeResponse(_ providers: [CatalogProvider], _ projects: [CatalogProject]) -> CatalogResponse {
    CatalogResponse(providers: providers, projects: projects)
}

private func makeStatus(port: Int = 5719, workspaces: [(path: String, state: String, key: String)]) -> DaemonStatus {
    DaemonStatus(
        pid: 1, port: port, version: "1", build: "b",
        workspaces: workspaces.map { DaemonWorkspace(path: $0.path, state: $0.state, key: $0.key, error: nil) })
}

@Suite struct ProjectDisplayLabelsTests {
    @Test func uniqueProjectKeepsNameAndFullPath() {
        let provider = makeProvider("work", pathSegments: ["Users", "ann", "Work"])
        let project = makeProject("work", "11111111-1111-1111-1111-111111111111", "Alpha")
        let labels = ProjectDisplayLabels.make(providers: [provider], projects: [project])
        #expect(labels.count == 1)
        #expect(labels[0].label == "Alpha")
        #expect(labels[0].suffix.isEmpty)
        #expect(labels[0].basis == .name)
        #expect(labels[0].fullPath == "/Users/ann/Work/Alpha")
        #expect(labels[0].shortId == "11111111")
    }

    @Test func duplicateNamesGrowThePathSuffixRightToLeft() {
        let providers = [
            makeProvider("ann", pathSegments: ["Users", "ann", "work", "shared"]),
            makeProvider("bob", pathSegments: ["Users", "bob", "work", "shared"]),
        ]
        let projects = [
            makeProject("ann", "project-a", "Tasker"),
            makeProject("bob", "project-b", "Tasker"),
        ]
        let labels = ProjectDisplayLabels.make(providers: providers, projects: projects)
        #expect(labels[0].suffix == ["ann", "work", "shared"])
        #expect(labels[0].label == "Tasker — ann / work / shared")
        #expect(labels[0].basis == .path)
        #expect(labels[1].suffix == ["bob", "work", "shared"])
        #expect(labels[0].fullPath == "/Users/ann/work/shared/Tasker")
    }

    @Test func suffixStopsGrowingOnceItsOwnLabelIsUnique() {
        let providers = [
            makeProvider("ann", pathSegments: ["Users", "ann", "x", "proj"]),
            makeProvider("bob", pathSegments: ["Users", "bob", "x", "proj"]),
            makeProvider("other", pathSegments: ["Users", "ann", "other", "proj"]),
        ]
        let projects = [
            makeProject("ann", "a", "Tasker"),
            makeProject("bob", "b", "Tasker"),
            makeProject("other", "c", "Tasker"),
        ]
        let labels = ProjectDisplayLabels.make(providers: providers, projects: projects)
        #expect(labels[0].suffix == ["ann", "x", "proj"])
        #expect(labels[1].suffix == ["bob", "x", "proj"])
        #expect(labels[2].suffix == ["other", "proj"])
    }

    @Test func equalPathsFallBackToProviderLabel() {
        let providers = [
            makeProvider("laptop", name: "Laptop", pathSegments: ["Users", "ann", "same"]),
            makeProvider("desktop", name: "Desktop", pathSegments: ["Users", "ann", "same"]),
        ]
        let projects = [makeProject("laptop", "a", "Tasker"), makeProject("desktop", "b", "Tasker")]
        let labels = ProjectDisplayLabels.make(providers: providers, projects: projects)
        #expect(labels[0].basis == .provider)
        #expect(labels[0].suffix == ["Laptop"])
        #expect(labels[0].label == "Tasker — Laptop")
        #expect(labels[1].label == "Tasker — Desktop")
    }

    @Test func equalPathsAndProviderLabelsFallBackToShortId() {
        let provider = makeProvider("work", name: "Work", pathSegments: ["Users", "ann", "same"])
        let projects = [
            makeProject("work", "abcdef01-0000-0000-0000-000000000000", "Tasker"),
            makeProject("work", "abcdef02-0000-0000-0000-000000000000", "Tasker"),
        ]
        let labels = ProjectDisplayLabels.make(providers: [provider], projects: projects)
        #expect(labels[0].basis == .id)
        #expect(labels[0].suffix == ["abcdef01"])
        #expect(labels[0].label == "Tasker — abcdef01")
        #expect(labels[1].label == "Tasker — abcdef02")
    }

    @Test func differentProvidersWithSamePathAndNameUseShortId() {
        let providers = [
            makeProvider("a", name: "Work", pathSegments: ["Users", "ann", "same"]),
            makeProvider("b", name: "Work", pathSegments: ["Users", "ann", "same"]),
        ]
        let projects = [
            makeProject("a", "aaaaaaaa-0000-0000-0000-000000000000", "Tasker"),
            makeProject("b", "bbbbbbbb-0000-0000-0000-000000000000", "Tasker"),
        ]
        let labels = ProjectDisplayLabels.make(providers: providers, projects: projects)
        #expect(labels[0].basis == .id)
        #expect(labels[0].label == "Tasker — aaaaaaaa")
        #expect(labels[1].label == "Tasker — bbbbbbbb")
    }

    @Test func labelsAreIndependentOfOrderAndCase() {
        let providers = [
            makeProvider("ann", pathSegments: ["Users", "ann", "work", "shared"]),
            makeProvider("bob", pathSegments: ["Users", "bob", "work", "shared"]),
        ]
        let projects = [makeProject("ann", "a", "Tasker"), makeProject("bob", "b", "tasker")]
        let forward = ProjectDisplayLabels.make(providers: providers, projects: projects)
        let reverse = ProjectDisplayLabels.make(providers: Array(providers.reversed()), projects: Array(projects.reversed()))
        let byKey: (ProjectLabel) -> String = { "\($0.providerId)|\($0.projectId)" }
        let forwardMap = Dictionary(uniqueKeysWithValues: forward.map { (byKey($0), $0.label) })
        let reverseMap = Dictionary(uniqueKeysWithValues: reverse.map { (byKey($0), $0.label) })
        #expect(forwardMap == reverseMap)
        #expect(forward[0].label != forward[1].label)

        let variants = ProjectDisplayLabels.make(
            providers: [
                makeProvider("ann", pathSegments: ["a", "x"]),
                makeProvider("bob", pathSegments: ["b", "x"]),
            ],
            projects: [
                makeProject("ann", "n1", "Ångström"),
                makeProject("bob", "n2", "A\u{030A}ngstro\u{0308}m"),
            ])
        #expect(variants[0].basis == .path)
        #expect(variants[1].basis == .path)
    }

    @Test func fullPathFallsBackToPathSegmentsAndStripsTrailingSlashes() {
        let provider = makeProvider("work", pathSegments: ["Users", "ann", "Work"])
        let project = makeProject("work", "a", "Alpha")
        let label = ProjectDisplayLabels.make(providers: [provider], projects: [project])[0]
        #expect(label.fullPath == "/Users/ann/Work/Alpha")
        var withSlash = provider
        withSlash.path = "/Users/ann/Work/"
        #expect(ProjectDisplayLabels.make(providers: [withSlash], projects: [project])[0].fullPath == "/Users/ann/Work/Alpha")
    }
}

@MainActor
@Suite struct ProjectCatalogModelTests {
    private let alphaProvider = makeProvider("p1", pathSegments: ["tmp", "one"], basePath: "/w/one")
    private let betaProvider = makeProvider("p2", pathSegments: ["tmp", "two"], basePath: "/w/two")
    private let alpha = makeProject("p1", "11111111-1111-1111-1111-111111111111", "Alpha")
    private let beta = makeProject("p2", "22222222-2222-2222-2222-222222222222", "Beta")
    private var response: CatalogResponse {
        makeResponse([alphaProvider, betaProvider], [alpha, beta])
    }

    @Test func loadsCatalogAndBuildsLabels() async {
        let response = makeResponse([alphaProvider, betaProvider], [alpha, beta])
        let model = ProjectCatalogModel(defaults: isoDefaults(), fetch: { _ in response })
        model.follow(.running(makeStatus(workspaces: [
            (path: "/tmp/one", state: "open", key: "one"),
            (path: "/tmp/two", state: "open", key: "two"),
        ])))
        #expect(model.port == 5719)
        #expect(await model.refreshNow())
        #expect(model.isLoaded)
        #expect(model.projects.map(\.name) == ["Alpha", "Beta"])
        #expect(model.labels.map(\.label) == ["Alpha", "Beta"])
        #expect(model.readyProviders.map(\.id) == ["p1", "p2"])
        #expect(model.provider(forPath: "/tmp/one")?.id == "p1")
        #expect(model.project(providerId: "p2", projectId: beta.id)?.name == "Beta")
        #expect(model.label(for: ProjectIdentity(providerId: "p2", projectId: beta.id))?.label == "Beta")
        #expect(model.localPath(for: alphaProvider) == "/tmp/one")
    }

    @Test func partialProviderReturnsOnlyReadyLocalFolders() async {
        let broken = makeProvider("broken", pathSegments: ["tmp", "broken"], state: .error)
        let opening = makeProvider("opening", pathSegments: ["tmp", "opening"], state: .opening)
        let response = makeResponse([alphaProvider, broken, opening], [alpha])
        let model = ProjectCatalogModel(defaults: isoDefaults(), fetch: { _ in response })
        model.follow(.running(makeStatus(workspaces: [(path: "/tmp/one", state: "open", key: "one")])))
        #expect(await model.refreshNow())
        #expect(model.readyProviders.map(\.id) == ["p1"])
        #expect(model.provider(forPath: "/tmp/broken")?.state == .error)
    }

    @Test func rememberStoresProviderScopedIdentityInDefaults() async {
        let defaults = isoDefaults()
        let response = makeResponse([alphaProvider, betaProvider], [alpha, beta])
        let model = ProjectCatalogModel(defaults: defaults, fetch: { _ in response })
        model.follow(.running(makeStatus(workspaces: [(path: "/tmp/one", state: "open", key: "one")])))
        #expect(await model.refreshNow())
        model.remember(providerId: "p2", projectId: beta.id)
        #expect(model.memory == ProjectIdentity(providerId: "p2", projectId: beta.id))
        let reloaded = ProjectCatalogModel(defaults: defaults, fetch: { _ in response })
        #expect(reloaded.memory == ProjectIdentity(providerId: "p2", projectId: beta.id))
    }

    @Test func migratesOldTabSelectionWhenMemoryIsMissing() async {
        let defaults = isoDefaults()
        let layout = WorkspaceLayout(defaults: defaults)
        let window = layout.claimWindow(requested: nil)
        layout.open("/tmp/one", in: window)
        let tab = layout.window(window)!.selectedTab!
        layout.setProject(UUID(uuidString: alpha.id), tab: tab.id)

        let response = makeResponse([alphaProvider, betaProvider], [alpha, beta])
        let model = ProjectCatalogModel(defaults: defaults, fetch: { _ in response })
        model.follow(.running(makeStatus(workspaces: [(path: "/tmp/one", state: "open", key: "one")])))
        #expect(await model.refreshNow())
        model.migrateMemory(from: layout)
        #expect(model.memory == ProjectIdentity(providerId: "p1", projectId: alpha.id))
    }

    @Test func migrationDoesNotOverrideExistingGlobalMemory() async {
        let defaults = isoDefaults()
        let layout = WorkspaceLayout(defaults: defaults)
        let window = layout.claimWindow(requested: nil)
        layout.open("/tmp/one", in: window)
        let tab = layout.window(window)!.selectedTab!
        layout.setProject(UUID(uuidString: alpha.id), tab: tab.id)

        let response = makeResponse([alphaProvider, betaProvider], [alpha, beta])
        let model = ProjectCatalogModel(defaults: defaults, fetch: { _ in response })
        model.follow(.running(makeStatus(workspaces: [(path: "/tmp/one", state: "open", key: "one")])))
        #expect(await model.refreshNow())
        model.remember(providerId: "p2", projectId: beta.id)
        model.migrateMemory(from: layout)
        #expect(model.memory == ProjectIdentity(providerId: "p2", projectId: beta.id))
    }

    @Test func ignoringNonRunningStatesKeepsLastCatalog() async {
        let response = makeResponse([alphaProvider, betaProvider], [alpha, beta])
        let model = ProjectCatalogModel(defaults: isoDefaults(), fetch: { _ in response })
        model.follow(.running(makeStatus(workspaces: [(path: "/tmp/one", state: "open", key: "one")])))
        #expect(await model.refreshNow())
        model.follow(.starting)
        #expect(model.port == 5719)
        #expect(model.isLoaded)
        #expect(model.projects.count == 2)
    }

    @Test func layoutProjectChangeUpdatesGlobalMemory() async {
        let defaults = isoDefaults()
        let layout = WorkspaceLayout(defaults: defaults)
        let window = layout.claimWindow(requested: nil)
        layout.open("/tmp/one", in: window)
        let response = makeResponse([alphaProvider, betaProvider], [alpha, beta])
        let model = ProjectCatalogModel(defaults: defaults, fetch: { _ in response })
        model.follow(.running(makeStatus(workspaces: [(path: "/tmp/one", state: "open", key: "one")])))
        #expect(await model.refreshNow())
        layout.onProjectChanged = { [weak model] tab in
            guard let model, let project = tab.project?.uuidString,
                  let provider = model.provider(forPath: tab.path) else { return }
            model.remember(providerId: provider.id, projectId: project)
        }

        let tab = layout.window(window)!.selectedTab!
        layout.setProject(UUID(uuidString: alpha.id), tab: tab.id)
        #expect(model.memory == ProjectIdentity(providerId: "p1", projectId: alpha.id))
    }
}

@MainActor
@Suite struct ProjectOpenerTests {
    private let one = makeProvider("p1", pathSegments: ["tmp", "one"], basePath: "/w/one")
    private let two = makeProvider("p2", pathSegments: ["tmp", "two"], basePath: "/w/two")
    private let alpha = makeProject("p1", "11111111-1111-1111-1111-111111111111", "Alpha")
    private let beta = makeProject("p2", "22222222-2222-2222-2222-222222222222", "Beta")

    private func fixture() async -> (WorkspaceLayout, ProjectCatalogModel, UUID) {
        let defaults = isoDefaults()
        let layout = WorkspaceLayout(defaults: defaults)
        let window = layout.claimWindow(requested: nil)
        let response = makeResponse([one, two], [alpha, beta])
        let model = ProjectCatalogModel(defaults: defaults, fetch: { _ in response })
        model.follow(.running(makeStatus(workspaces: [
            (path: "/tmp/one", state: "open", key: "one"),
            (path: "/tmp/two", state: "open", key: "two"),
        ])))
        #expect(await model.refreshNow())
        return (layout, model, window)
    }

    @Test func switchingProviderReusesOrAddsHiddenTabsWithoutDroppingState() async {
        let (layout, model, window) = await fixture()
        let opener = ProjectOpener(layout: layout, catalog: model)
        let first = opener.open(alpha, in: window, section: .boards)
        #expect(first != nil)
        #expect(layout.window(window)?.tabs.count == 1)
        #expect(layout.window(window)?.selectedTab?.path == "/tmp/one")
        #expect(layout.window(window)?.selectedTab?.project?.uuidString == alpha.id)
        #expect(layout.window(window)?.selectedTab?.section == AppSection.boards.rawValue)

        let second = opener.open(beta, in: window, section: .tasks)
        #expect(second != nil)
        #expect(layout.window(window)?.tabs.count == 2)
        #expect(layout.window(window)?.selectedTab?.path == "/tmp/two")
        #expect(layout.window(window)?.selectedTab?.project?.uuidString == beta.id)
        #expect(layout.tab(first!)?.path == "/tmp/one")

        // Going back to the first provider reuses its hidden tab; its project
        // and session state are still there.
        let back = opener.open(alpha, in: window, section: .tasks)
        #expect(back == first)
        #expect(layout.window(window)?.tabs.count == 2)
        #expect(layout.window(window)?.selectedTab?.path == "/tmp/one")
        #expect(layout.tab(first!)?.project?.uuidString == alpha.id)
    }

    @Test func openingNewWindowUsesRememberedProject() async {
        let (layout, model, window) = await fixture()
        let opener = ProjectOpener(layout: layout, catalog: model)
        _ = opener.open(alpha, in: window, section: .tasks)
        model.remember(providerId: "p2", projectId: beta.id)

        let fresh = layout.createWindow()
        #expect(opener.openRemembered(in: fresh))
        #expect(layout.window(fresh)?.selectedTab?.path == "/tmp/two")
        #expect(layout.window(fresh)?.selectedTab?.project?.uuidString == beta.id)
        #expect(layout.window(fresh)?.selectedTab?.section == AppSection.tasks.rawValue)
    }

    @Test func projectSwitchKeepsProjectScopedSectionButNotAdmin() {
        #expect(ProjectOpener.targetSection(current: .boards, hasProject: true) == .boards)
        #expect(ProjectOpener.targetSection(current: .settings, hasProject: true) == .settings)
        #expect(ProjectOpener.targetSection(current: .admin, hasProject: true) == .tasks)
        #expect(ProjectOpener.targetSection(current: .boards, hasProject: false) == .tasks)
        #expect(ProjectOpener.targetSection(current: nil, hasProject: false) == .tasks)
    }

    @Test func providerClientUsesProviderBasePath() async {
        let (_, model, _) = await fixture()
        let client = model.client(for: one)
        #expect(client?.endpoint.baseURL.absoluteString == "http://127.0.0.1:5719/w/one")
        #expect(client?.endpoint.baseURL.path == "/w/one")
    }
}
