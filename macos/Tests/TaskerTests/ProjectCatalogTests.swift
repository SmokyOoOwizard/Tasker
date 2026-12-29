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

    @Test func tabTitleIsTheSourceNameNotTheProject() async {
        let response = makeResponse([alphaProvider, betaProvider], [alpha, beta])
        let model = ProjectCatalogModel(defaults: isoDefaults(), fetch: { _ in response })
        model.follow(.running(makeStatus(workspaces: [(path: "/tmp/one", state: "open", key: "one")])))
        #expect(await model.refreshNow())
        // A tab is a source: its title stays the folder name whichever project
        // is selected inside it. Project labels still disambiguate in menus.
        #expect(model.tabTitle(path: "/tmp/one", project: UUID(uuidString: alpha.id)) == "one")
        #expect(model.tabTitle(path: "/tmp/one", project: nil) == "one")
        #expect(model.tabTitle(path: "/tmp/one", project: UUID()) == "one")
        #expect(model.tabTitle(path: "/tmp/unknown", project: nil) == "unknown")
        #expect(model.sourceTitle(path: "/tmp/one") == "one")

        let sibling = makeProject("p2", "33333333-3333-3333-3333-333333333333", "Alpha")
        let duplicate = makeResponse([alphaProvider, betaProvider], [alpha, sibling])
        let duplicateModel = ProjectCatalogModel(defaults: isoDefaults(), fetch: { _ in duplicate })
        duplicateModel.follow(.running(makeStatus(workspaces: [
            (path: "/tmp/one", state: "open", key: "one"),
            (path: "/tmp/two", state: "open", key: "two"),
        ])))
        #expect(await duplicateModel.refreshNow())
        #expect(duplicateModel.tabTitle(path: "/tmp/one", project: UUID(uuidString: alpha.id)) == "one")
        let label = duplicateModel.label(for: ProjectIdentity(providerId: "p1", projectId: alpha.id))?.label
        #expect(label?.hasPrefix("Alpha — ") == true)
    }

    @Test func catalogProjectsWithLowercaseUUIDsStillResolveIdentityLabels() async throws {
        // UUID.uuidString is uppercase while the catalog sends lowercase ids.
        // Tab titles, full-path tooltips and remembered projects all also go
        // through the catalog identity lookup.
        let id = "c24cad56-b4fe-46ca-90d2-21988fe3ffae"
        let project = makeProject("p1", id, "DentaCRM")
        let model = ProjectCatalogModel(defaults: isoDefaults(), fetch: { _ in makeResponse([alphaProvider], [project]) })
        model.follow(.running(makeStatus(workspaces: [(path: "/tmp/one", state: "open", key: "one")])))
        #expect(await model.refreshNow())

        let uuid = UUID(uuidString: id)!
        #expect(model.label(forTabPath: "/tmp/one", project: uuid)?.projectId == id)
        #expect(model.tabTitle(path: "/tmp/one", project: uuid) == "one")

        model.remember(providerId: "p1", projectId: uuid.uuidString)
        #expect(model.memory == ProjectIdentity(providerId: "p1", projectId: id))
        #expect(model.project(model.memory!) != nil)

        // Old memory records were saved from UUID.uuidString (uppercase).
        let oldMemory = Data(#"{"providerId":"p1","projectId":"C24CAD56-B4FE-46CA-90D2-21988FE3FFAE"}"#.utf8)
        #expect(try JSONDecoder().decode(ProjectIdentity.self, from: oldMemory)
            == ProjectIdentity(providerId: "p1", projectId: id))
    }

    @Test func remembersRecentProjectsAndResolvesTheirLabels() async {
        let defaults = isoDefaults()
        let response = makeResponse([alphaProvider, betaProvider], [alpha, beta])
        let model = ProjectCatalogModel(defaults: defaults, fetch: { _ in response })
        model.follow(.running(makeStatus(workspaces: [(path: "/tmp/one", state: "open", key: "one")])))
        #expect(await model.refreshNow())
        model.remember(providerId: "p1", projectId: alpha.id)
        model.remember(providerId: "p2", projectId: beta.id)
        #expect(model.recentLabels.map(\.label) == ["Beta", "Alpha"])
        model.remember(providerId: "p1", projectId: alpha.id)
        #expect(model.recentLabels.map(\.label) == ["Alpha", "Beta"])

        let reloaded = ProjectCatalogModel(defaults: defaults, fetch: { _ in response })
        #expect(reloaded.recentProjects == model.recentProjects)
        #expect(reloaded.memory == model.memory)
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

    private func fixtureWithSessions() async
        -> (WorkspaceLayout, WorkspaceSessions, ProjectCatalogModel, UUID) {
        let defaults = isoDefaults()
        let layout = WorkspaceLayout(defaults: defaults)
        let sessions = WorkspaceSessions(layout: layout, defaults: defaults)
        let window = layout.claimWindow(requested: nil)
        let response = makeResponse([one, two], [alpha, beta])
        let model = ProjectCatalogModel(defaults: defaults, fetch: { _ in response })
        model.follow(.running(makeStatus(workspaces: [
            (path: "/tmp/one", state: "open", key: "one"),
            (path: "/tmp/two", state: "open", key: "two"),
        ])))
        #expect(await model.refreshNow())
        return (layout, sessions, model, window)
    }

    @Test func openingProjectInEmptyWindowAddsAProjectTab() async {
        let (layout, model, window) = await fixture()
        let opener = ProjectOpener(layout: layout, catalog: model)
        let first = opener.open(alpha, in: window, section: .boards)
        #expect(first != nil)
        #expect(layout.window(window)?.tabs.count == 1)
        #expect(layout.window(window)?.selectedTab?.id == first)
        #expect(layout.window(window)?.selectedTab?.path == "/tmp/one")
        #expect(layout.window(window)?.selectedTab?.project?.uuidString == alpha.id)
        #expect(layout.window(window)?.selectedTab?.section == AppSection.boards.rawValue)
    }

    @Test func selectingProjectOfAnotherSourceOpensThatSourceTab() async {
        let (layout, model, window) = await fixture()
        let opener = ProjectOpener(layout: layout, catalog: model)
        let first = opener.open(alpha, in: window, section: .boards)!
        let second = opener.open(beta, in: window, section: .tasks)
        #expect(second != first)
        #expect(layout.window(window)?.tabs.count == 2)
        #expect(layout.window(window)?.selectedTab?.path == "/tmp/two")
        #expect(layout.window(window)?.selectedTab?.project?.uuidString == beta.id)
        #expect(layout.window(window)?.selectedTab?.section == AppSection.tasks.rawValue)
        // The first source tab never changed its source or project.
        #expect(layout.tab(first)?.path == "/tmp/one")
        #expect(layout.tab(first)?.project?.uuidString == alpha.id)

        let back = opener.open(alpha, in: window, section: .tasks)
        #expect(back == first)
        #expect(layout.window(window)?.tabs.count == 2)
        #expect(layout.window(window)?.selected == first)
        #expect(layout.window(window)?.selectedTab?.path == "/tmp/one")
        #expect(layout.window(window)?.selectedTab?.project?.uuidString == alpha.id)
    }

    @Test func switchingProjectInSameProviderRetargetsWithoutChangingPath() async {
        let (layout, model, window) = await fixture()
        let gamma = makeProject("p1", "33333333-3333-3333-3333-333333333333", "Gamma")
        let response = makeResponse([one, two], [alpha, gamma])
        let sameProviderModel = ProjectCatalogModel(defaults: isoDefaults(), fetch: { _ in response })
        sameProviderModel.follow(.running(makeStatus(workspaces: [
            (path: "/tmp/one", state: "open", key: "one"),
            (path: "/tmp/two", state: "open", key: "two"),
        ])))
        #expect(await sameProviderModel.refreshNow())
        let opener = ProjectOpener(layout: layout, catalog: sameProviderModel)
        let first = opener.open(alpha, in: window, section: .tasks)!
        let second = opener.open(gamma, in: window, section: .tasks)
        #expect(second == first)
        #expect(layout.window(window)?.tabs.count == 1)
        #expect(layout.window(window)?.selectedTab?.path == "/tmp/one")
        #expect(layout.window(window)?.selectedTab?.project?.uuidString == gamma.id)
        _ = model
    }

    @Test func selectingProjectOfAnotherOpenSourceSelectsThatSourceTab() async {
        let (layout, model, window) = await fixture()
        let opener = ProjectOpener(layout: layout, catalog: model)
        let alphaTab = opener.open(alpha, in: window, section: .boards)!
        let betaTab = layout.newTab(
            "/tmp/two", project: UUID(uuidString: beta.id), section: .boards, in: window)!
        layout.select(alphaTab)

        // The current tab shows Alpha while another tab already shows Beta.
        #expect(layout.window(window)?.selected == alphaTab)
        #expect(layout.tab(alphaTab)?.project?.uuidString == alpha.id)
        #expect(layout.tab(betaTab)?.project?.uuidString == beta.id)

        let selected = opener.open(beta, in: window, section: .tasks)
        #expect(selected == betaTab)
        #expect(layout.window(window)?.selected == betaTab)
        #expect(layout.window(window)?.tabs.map(\.id) == [alphaTab, betaTab])
        // The current source tab stays exactly where it was.
        #expect(layout.tab(alphaTab)?.path == "/tmp/one")
        #expect(layout.tab(alphaTab)?.project?.uuidString == alpha.id)
        #expect(layout.tab(alphaTab)?.section == AppSection.boards.rawValue)
        #expect(layout.tab(betaTab)?.path == "/tmp/two")
        #expect(layout.tab(betaTab)?.project?.uuidString == beta.id)
        #expect(layout.tab(betaTab)?.section == AppSection.tasks.rawValue)
    }

    @Test func selectingTheCurrentProjectIsANoOp() async {
        let (layout, sessions, model, window) = await fixtureWithSessions()
        let opener = ProjectOpener(layout: layout, catalog: model, sessions: sessions)
        let tabID = opener.open(alpha, in: window, section: .boards)!
        let session = sessions.session(for: layout.tab(tabID)!)
        let card = UUID()
        session.navigator.open(card)
        session.drafts.set("keep", task: card, slot: "title")
        let state = layout.state

        #expect(opener.open(alpha, in: window, section: .boards) == tabID)
        #expect(layout.state == state)
        #expect(layout.window(window)?.selected == tabID)
        #expect(layout.window(window)?.tabs.count == 1)
        #expect(session.navigator.card == card)
        #expect(session.drafts.text(task: card, slot: "title") == "keep")
    }

    @Test func openTabsMenuSelectionStillSelectsThatTab() async {
        let (layout, model, window) = await fixture()
        let opener = ProjectOpener(layout: layout, catalog: model)
        let alphaTab = opener.open(alpha, in: window, section: .tasks)!
        let betaTab = layout.newTab(
            "/tmp/two", project: UUID(uuidString: beta.id), section: .tasks, in: window)!
        layout.select(alphaTab)

        // The "Open tabs" menu items call WorkspaceLayout.select(tab.id).
        layout.select(betaTab)
        #expect(layout.window(window)?.selected == betaTab)
        #expect(layout.window(window)?.tabs.count == 2)
        #expect(layout.tab(alphaTab)?.project?.uuidString == alpha.id)
        #expect(layout.tab(betaTab)?.project?.uuidString == beta.id)
    }

    @Test func legacyPathOnlyTabAdoptsTheChosenProject() async {
        let (layout, model, window) = await fixture()
        layout.newTab("/tmp/one", in: window)
        let legacy = layout.window(window)!.selected!
        #expect(layout.tab(legacy)?.project == nil)
        let opener = ProjectOpener(layout: layout, catalog: model)
        #expect(opener.open(alpha, in: window, section: .tasks) == legacy)
        #expect(layout.window(window)?.tabs.count == 1)
        #expect(layout.tab(legacy)?.project?.uuidString == alpha.id)
    }

    @Test func switchingProjectKeepsOtherSourceTabsAndTheirDrafts() async {
        let (layout, sessions, model, window) = await fixtureWithSessions()
        let opener = ProjectOpener(layout: layout, catalog: model, sessions: sessions)
        let alphaTabID = opener.open(alpha, in: window, section: .boards)!
        let alphaTab = layout.tab(alphaTabID)!
        let alphaSession = sessions.session(for: alphaTab)
        let card = UUID()
        alphaSession.navigator.open(card)
        alphaSession.drafts.set("keep", task: card, slot: "title")
        let farTabID = layout.duplicate(alphaTabID)!
        let farTab = layout.tab(farTabID)!
        let switched = sessions.session(for: farTab)
        switched.navigator.open(card)
        switched.drafts.set("keep too", task: card, slot: "title")

        let betaTabID = opener.open(beta, in: window, section: .tasks)!
        #expect(betaTabID != farTabID)
        #expect(layout.window(window)?.tabs.count == 3)
        #expect(layout.window(window)?.selected == betaTabID)
        #expect(layout.tab(betaTabID)?.path == "/tmp/two")
        #expect(layout.tab(alphaTabID)?.project?.uuidString == alpha.id)
        #expect(sessions.session(for: layout.tab(alphaTabID)!).navigator.card == card)
        #expect(alphaSession.drafts.text(task: card, slot: "title") == "keep")
        #expect(switched.path == "/tmp/one")
        #expect(switched.live === sessions.live(for: "/tmp/one"))
        #expect(switched.navigator.card == card)
        #expect(switched.drafts.text(task: card, slot: "title") == "keep too")
        #expect(sessions.hasUnsaved(farTabID))
        #expect(sessions.unsavedTabs(in: window).filter { $0 == "one" }.count == 2)
        #expect(sessions.session(for: layout.tab(betaTabID)!).path == "/tmp/two")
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

@MainActor
@Suite struct TabCommandTests {
    private let one = makeProvider("p1", pathSegments: ["tmp", "one"], basePath: "/w/one")
    private let two = makeProvider("p2", pathSegments: ["tmp", "two"], basePath: "/w/two")
    private let alpha = makeProject("p1", "11111111-1111-1111-1111-111111111111", "Alpha")
    private let beta = makeProject("p2", "22222222-2222-2222-2222-222222222222", "Beta")

    private func fixture() -> (WorkspaceLayout, WorkspaceSessions, CommandRunner, UUID) {
        let defaults = isoDefaults()
        let layout = WorkspaceLayout(defaults: defaults)
        let sessions = WorkspaceSessions(layout: layout, defaults: defaults)
        let directory = FileManager.default.temporaryDirectory.appending(path: "tasker-tab-\(UUID().uuidString)")
        let workspaces = WorkspaceController(layout: layout, settings: WorkspaceSettingsFile(directory: directory))
        let catalog = ProjectCatalogModel(defaults: defaults, fetch: { _ in makeResponse([], []) })
        let runner = CommandRunner(
            layout: layout, sessions: sessions, workspaces: workspaces, catalog: catalog, defaults: defaults)
        return (layout, sessions, runner, layout.claimWindow(requested: nil))
    }

    @Test func newTabDuplicatesSelectedProjectAndCloseTabClosesIt() {
        let (layout, _, runner, window) = fixture()
        let first = layout.newTab("/tmp/one", project: UUID(uuidString: alpha.id), section: .boards, in: window)!
        runner.perform(.newTab, window: window)
        #expect(layout.window(window)?.tabs.count == 2)
        #expect(layout.window(window)?.selectedTab?.project?.uuidString == alpha.id)
        #expect(layout.window(window)?.selectedTab?.section == AppSection.boards.rawValue)
        #expect(layout.window(window)?.selectedTab?.id != first)

        runner.perform(.closeTab, window: window)
        #expect(layout.window(window)?.tabs.map(\.id) == [first])
    }

    @Test func nextPreviousTabsCycleInTheWindow() {
        let (layout, _, runner, window) = fixture()
        let first = layout.newTab("/tmp/one", in: window)!
        let second = layout.newTab("/tmp/two", in: window)!
        #expect(layout.window(window)?.selected == second)

        runner.perform(.nextTab, window: window)
        #expect(layout.window(window)?.selected == first)
        runner.perform(.previousTab, window: window)
        #expect(layout.window(window)?.selected == second)
    }

    @Test func movesSelectedTabToNewWindowAndMergesWindows() throws {
        let (layout, _, runner, window) = fixture()
        layout.newTab("/tmp/one", in: window)
        layout.newTab("/tmp/two", in: window)
        var opened: UUID?
        runner.openWindow = { opened = $0 }
        runner.perform(.moveTabToNewWindow, window: window)
        let detached = try #require(opened)
        #expect(layout.window(window)?.tabs.count == 1)
        #expect(layout.window(detached)?.tabs.count == 1)

        runner.perform(.mergeWindows, window: window)
        #expect(layout.windows.map(\.id) == [window])
        #expect(layout.window(window)?.tabs.count == 2)
    }

    @Test func newTabInEmptyWindowOpensTheRememberedProject() async {
        let defaults = isoDefaults()
        let layout = WorkspaceLayout(defaults: defaults)
        let sessions = WorkspaceSessions(layout: layout, defaults: defaults)
        let directory = FileManager.default.temporaryDirectory.appending(path: "tasker-tab-\(UUID().uuidString)")
        let workspaces = WorkspaceController(layout: layout, settings: WorkspaceSettingsFile(directory: directory))
        let catalog = ProjectCatalogModel(
            defaults: defaults, fetch: { _ in makeResponse([one, two], [alpha, beta]) })
        catalog.follow(.running(makeStatus(workspaces: [
            (path: "/tmp/one", state: "open", key: "one"),
            (path: "/tmp/two", state: "open", key: "two"),
        ])))
        #expect(await catalog.refreshNow())
        catalog.remember(providerId: "p1", projectId: alpha.id)
        let runner = CommandRunner(
            layout: layout, sessions: sessions, workspaces: workspaces, catalog: catalog, defaults: defaults)
        let window = layout.claimWindow(requested: nil)

        runner.perform(.newTab, window: window)
        #expect(layout.window(window)?.tabs.count == 1)
        #expect(layout.window(window)?.selectedTab?.path == "/tmp/one")
        #expect(layout.window(window)?.selectedTab?.project?.uuidString == alpha.id)
    }
}
