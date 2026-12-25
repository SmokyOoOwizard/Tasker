import assert from 'node:assert/strict'
import test from 'node:test'

import {
  catalogFromLegacyProjects,
  legacyProjectProvider,
  legacyWorkspaceRedirect,
  loadProjectCatalogWithFallback,
  normalizeBasePath,
  normalizeProjectCatalog,
  projectAtBasePath,
  projectDisplayLabelMap,
  projectDisplayLabels,
  projectForRoute,
  projectIdentityKey,
  projectRoutePath,
  providerAtBasePath,
  providerForKey,
  sameBasePath,
  type CatalogProject,
  type ProjectCatalog,
  type ProjectProvider,
} from '../src/projectCatalog.ts'
import { fetchProjectCatalog } from '../src/projectCatalogClient.ts'

function makeProvider(
  id: string,
  pathSegments: string[],
  overrides: Partial<ProjectProvider> = {},
): ProjectProvider {
  return {
    id,
    name: id,
    kind: 'local-folder',
    path: pathSegments.length ? `/${pathSegments.join('/')}` : null,
    pathSegments,
    basePath: `/w/${id}`,
    key: id,
    state: 'ready',
    error: null,
    ...overrides,
  }
}

function makeProject(providerId: string, id: string, name: string): CatalogProject {
  return { id, name, createdAt: '2026-01-01T00:00:00Z', version: '1', providerId }
}

function catalogOf(providers: ProjectProvider[], projects: CatalogProject[]): ProjectCatalog {
  return { providers, projects }
}

test('the catalog response is normalized and tolerates optional metadata', () => {
  const catalog = normalizeProjectCatalog({
    providers: [
      {
        id: 'work',
        name: 'Work',
        kind: 'local-folder',
        path: '/Users/ann/Work',
        basePath: '/w/Work/',
        state: 'ready',
        extra: 'ignored',
      },
      { id: 'server', kind: 'server', basePath: '' },
    ],
    projects: [
      { id: 'a', name: 'Alpha', createdAt: '2026-01-01T00:00:00Z', version: '3', providerId: 'work', extra: true },
      { id: 'b' },
    ],
  })

  assert.equal(catalog.providers[0].basePath, '/w/Work')
  assert.equal(catalog.providers[0].path, '/Users/ann/Work')
  assert.deepEqual(catalog.providers[0].pathSegments, ['Users', 'ann', 'Work'])
  assert.equal(catalog.providers[0].key, null)
  assert.equal(catalog.providers[0].error, null)
  assert.deepEqual(catalog.providers[1], {
    id: 'server',
    name: 'server',
    kind: 'server',
    path: null,
    pathSegments: [],
    basePath: '',
    key: null,
    state: 'ready',
    error: null,
  })
  assert.deepEqual(catalog.projects.map((project) => [project.id, project.providerId]), [['a', 'work']])
})

test('malformed catalogs are rejected so the rollout fallback can run', () => {
  assert.throws(() => normalizeProjectCatalog(null), /Invalid project catalog/)
  assert.throws(() => normalizeProjectCatalog({ providers: [], projects: {} }), /Invalid project catalog/)
  assert.throws(() => normalizeProjectCatalog({ projects: [] }), /Invalid project catalog/)
  assert.deepEqual(normalizeProjectCatalog({ providers: [], projects: [] }), { providers: [], projects: [] })
})

test('a single provider attributes projects that have no providerId', () => {
  const catalog = normalizeProjectCatalog({
    providers: [{ id: 'solo', kind: 'local-folder', basePath: '/w/solo', state: 'ready' }],
    projects: [{ id: 'p', name: 'P', version: '1', createdAt: '2026-01-01T00:00:00Z' }],
  })
  assert.equal(catalog.projects[0].providerId, 'solo')
})

test('unique project names keep their name; the full path stays separate', () => {
  const provider = makeProvider('work', ['Users', 'ann', 'Work'])
  const project = makeProject('work', '11111111-1111-1111-1111-111111111111', 'Alpha')
  const labels = projectDisplayLabels(catalogOf([provider], [project]))
  assert.equal(labels.length, 1)
  assert.equal(labels[0].label, 'Alpha')
  assert.deepEqual(labels[0].suffix, [])
  assert.equal(labels[0].basis, 'name')
  assert.equal(labels[0].fullPath, '/Users/ann/Work/Alpha')
  assert.equal(labels[0].shortId, '11111111')
})

test('duplicate names grow the provider path suffix right-to-left until unique', () => {
  const providers = [
    makeProvider('ann', ['Users', 'ann', 'work', 'shared']),
    makeProvider('bob', ['Users', 'bob', 'work', 'shared']),
  ]
  const projects = [
    makeProject('ann', 'project-a', 'Tasker'),
    makeProject('bob', 'project-b', 'Tasker'),
  ]
  const labels = projectDisplayLabels(catalogOf(providers, projects))

  // One segment ("shared") and two ("work / shared") still collide; the
  // third segment separates the paths.
  assert.deepEqual(labels[0].suffix, ['ann', 'work', 'shared'])
  assert.equal(labels[0].label, 'Tasker — ann / work / shared')
  assert.equal(labels[0].basis, 'path')
  assert.deepEqual(labels[1].suffix, ['bob', 'work', 'shared'])
  assert.equal(labels[1].basis, 'path')
  // The full path is never shortened, only displayed separately.
  assert.equal(labels[0].fullPath, '/Users/ann/work/shared/Tasker')
})

test('a suffix stops growing once its own label is unique', () => {
  const providers = [
    makeProvider('ann', ['Users', 'ann', 'x', 'proj']),
    makeProvider('bob', ['Users', 'bob', 'x', 'proj']),
    makeProvider('other', ['Users', 'ann', 'other', 'proj']),
  ]
  const projects = [
    makeProject('ann', 'a', 'Tasker'),
    makeProject('bob', 'b', 'Tasker'),
    makeProject('other', 'c', 'Tasker'),
  ]
  const labels = projectDisplayLabels(catalogOf(providers, projects))

  assert.deepEqual(labels[0].suffix, ['ann', 'x', 'proj'])
  assert.deepEqual(labels[1].suffix, ['bob', 'x', 'proj'])
  // "other / proj" is already unique after the first growth step.
  assert.deepEqual(labels[2].suffix, ['other', 'proj'])
})

test('equal paths fall back to the provider label', () => {
  const providers = [
    makeProvider('laptop', ['Users', 'ann', 'same'], { name: 'Laptop' }),
    makeProvider('desktop', ['Users', 'ann', 'same'], { name: 'Desktop' }),
  ]
  const projects = [
    makeProject('laptop', 'a', 'Tasker'),
    makeProject('desktop', 'b', 'Tasker'),
  ]
  const labels = projectDisplayLabels(catalogOf(providers, projects))
  assert.equal(labels[0].basis, 'provider')
  assert.deepEqual(labels[0].suffix, ['Laptop'])
  assert.equal(labels[0].label, 'Tasker — Laptop')
  assert.equal(labels[1].label, 'Tasker — Desktop')
})

test('equal paths and provider labels fall back to the stable short project id', () => {
  const provider = makeProvider('work', ['Users', 'ann', 'same'], { name: 'Work' })
  const projects = [
    makeProject('work', 'abcdef01-0000-0000-0000-000000000000', 'Tasker'),
    makeProject('work', 'abcdef02-0000-0000-0000-000000000000', 'Tasker'),
  ]
  const labels = projectDisplayLabels(catalogOf([provider], projects))
  assert.equal(labels[0].basis, 'id')
  assert.deepEqual(labels[0].suffix, ['abcdef01'])
  assert.equal(labels[0].label, 'Tasker — abcdef01')
  assert.equal(labels[1].label, 'Tasker — abcdef02')
})

test('different providers with the same path and name also use the short id', () => {
  const providers = [
    makeProvider('a', ['Users', 'ann', 'same'], { name: 'Work' }),
    makeProvider('b', ['Users', 'ann', 'same'], { name: 'Work' }),
  ]
  const projects = [
    makeProject('a', 'aaaaaaaa-0000-0000-0000-000000000000', 'Tasker'),
    makeProject('b', 'bbbbbbbb-0000-0000-0000-000000000000', 'Tasker'),
  ]
  const labels = projectDisplayLabels(catalogOf(providers, projects))
  assert.equal(labels[0].basis, 'id')
  assert.equal(labels[0].label, 'Tasker — aaaaaaaa')
  assert.equal(labels[1].label, 'Tasker — bbbbbbbb')
})

test('labels are deterministic regardless of projects order and safe for case/unicode variants', () => {
  const providers = [
    makeProvider('ann', ['Users', 'ann', 'work', 'shared']),
    makeProvider('bob', ['Users', 'bob', 'work', 'shared']),
  ]
  const projects = [
    makeProject('ann', 'a', 'Tasker'),
    makeProject('bob', 'b', 'tasker'),
  ]
  const forward = projectDisplayLabels(catalogOf(providers, projects))
  const reverse = projectDisplayLabels(catalogOf([...providers].reverse(), [...projects].reverse()))
  const byKey = (labels: typeof forward) => new Map(labels.map((label) => [projectIdentityKey(label.providerId, label.projectId), label.label]))
  assert.deepEqual(byKey(forward), byKey(reverse))
  assert.notEqual(forward[0].label, forward[1].label)

  // NFC-equal names (composed vs decomposed) are one duplicate group too.
  const variants = projectDisplayLabels(catalogOf(
    [makeProvider('ann', ['a', 'x']), makeProvider('bob', ['b', 'x'])],
    [makeProject('ann', 'n1', 'Ångström'), makeProject('bob', 'n2', 'A\u030Angstro\u0308m')],
  ))
  assert.equal(variants[0].basis, 'path')
  assert.equal(variants[1].basis, 'path')
})

test('provider lookup is scoped by basePath and the server wins for the empty prefix', () => {
  const opening = { ...makeProvider('opening', []), basePath: '', state: 'opening' as const }
  const server: ProjectProvider = {
    id: 'server',
    name: 'Server',
    kind: 'server',
    path: null,
    pathSegments: [],
    basePath: '',
    key: null,
    state: 'ready',
    error: null,
  }
  const work = makeProvider('work', ['Users', 'ann', 'Work'], { basePath: '/w/Work', name: 'Work' })
  const catalog = catalogOf([opening, server, work], [
    makeProject('work', 'shared-id', 'Work project'),
    makeProject('server', 'shared-id', 'Server project'),
  ])

  assert.equal(providerAtBasePath(catalog, '')?.id, 'server')
  assert.equal(providerAtBasePath(catalog, '/')?.id, 'server')
  assert.equal(providerAtBasePath(catalog, '/w/Work/')?.id, 'work')
  assert.equal(providerAtBasePath(catalog, '/w/work')?.id, 'work')
  assert.equal(providerAtBasePath(catalog, '/w/missing'), undefined)
  assert.equal(sameBasePath('/w/Work/', '/w/work'), true)
  assert.equal(sameBasePath('/w/Work', '/w/Other'), false)
  assert.equal(projectAtBasePath(catalog, 'shared-id', '/w/Work')?.name, 'Work project')
  assert.equal(projectAtBasePath(catalog, 'shared-id', '')?.name, 'Server project')
  assert.equal(projectAtBasePath(catalog, 'other-id', '/w/Work'), undefined)
})

test('project routes are unprefixed for every provider', () => {
  assert.equal(projectRoutePath('abc'), '/projects/abc/tasks')
  assert.equal(projectRoutePath('abc', 'settings/statuses'), '/projects/abc/settings/statuses')
  assert.equal(projectRoutePath('a b'), '/projects/a%20b/tasks')
  assert.equal(normalizeBasePath(''), '')
  assert.equal(normalizeBasePath('/'), '')
  assert.equal(normalizeBasePath('/w/Work///'), '/w/Work')
})

test('a shared project id resolves to the preferred provider, then deterministically', () => {
  const work = makeProvider('work', ['Users', 'ann', 'Work'], { basePath: '/w/Work' })
  const home = makeProvider('home', ['Users', 'ann', 'Home'], { basePath: '/w/Home' })
  const catalog = catalogOf([work, home], [
    makeProject('work', 'shared-id', 'Work project'),
    makeProject('home', 'shared-id', 'Home project'),
  ])
  assert.equal(projectForRoute(catalog, 'shared-id'), catalog.projects[0])
  assert.equal(projectForRoute(catalog, 'shared-id', 'home')?.providerId, 'home')
  assert.equal(projectForRoute(catalog, 'missing'), undefined)
  assert.equal(projectForRoute(catalog, 'unique', 'home'), undefined)
})

test('an old /w URL selects its provider by key and preserves rest, query and hash', () => {
  const work = makeProvider('work', ['Users', 'ann', 'Work'], { key: 'Work', basePath: '/w/Work' })
  const home = makeProvider('home', ['Users', 'ann', 'Home'], { key: 'Home', basePath: '/w/Home' })
  const catalog = catalogOf([work, home], [
    makeProject('work', 'same', 'Work project'),
    makeProject('home', 'same', 'Home project'),
  ])

  const found = legacyWorkspaceRedirect(catalog, '/w/work/projects/same/tasks', '?board=b1', '#top')
  assert.equal(found?.provider.id, 'work')
  assert.equal(found?.projectId, 'same')
  assert.equal(found?.to, '/projects/same/tasks?board=b1#top')

  const root = legacyWorkspaceRedirect(catalog, '/w/Home/')
  assert.equal(root?.provider.id, 'home')
  assert.equal(root?.projectId, null)
  assert.equal(root?.to, '/')

  assert.equal(legacyWorkspaceRedirect(catalog, '/w/missing/projects/same/tasks'), null)
  assert.equal(legacyWorkspaceRedirect(catalog, '/projects/same/tasks'), null)
  assert.equal(legacyWorkspaceRedirect(catalog, '/w/Work/settings/statuses?x=1')?.to, '/settings/statuses?x=1')
})

test('provider lookup by key handles encoded and case-insensitive keys', () => {
  const spaced = makeProvider('spaced', ['Users', 'ann', 'My Work'], { key: 'My Work', basePath: '/w/My%20Work' })
  const catalog = catalogOf([spaced], [makeProject('spaced', 'p', 'P')])
  assert.equal(providerForKey(catalog, 'my work')?.id, 'spaced')
  assert.equal(providerForKey(catalog, 'My%20Work')?.id, 'spaced')
  assert.equal(providerForKey(catalog, 'spaced')?.id, 'spaced')
  assert.equal(providerForKey(catalog, 'nope'), undefined)
  assert.equal(legacyWorkspaceRedirect(catalog, '/w/My%20Work/projects/p/tasks')?.provider.id, 'spaced')
})

test('the catalog client reads the root path and normalizes a mocked response', async () => {
  const requested: string[] = []
  const catalog = await fetchProjectCatalog(async (path) => {
    requested.push(path)
    return {
      providers: [{ id: 'server', name: 'Server', kind: 'server', basePath: '', pathSegments: [], state: 'ready' }],
      projects: [{ id: 'p1', name: 'Tasker', createdAt: '2026-01-01T00:00:00Z', version: '1', providerId: 'server' }],
    }
  })
  assert.deepEqual(requested, ['/project-catalog'])
  assert.equal(catalog.providers[0].id, 'server')
  assert.equal(catalog.projects[0].providerId, 'server')
  assert.equal(catalog.projects[0].name, 'Tasker')
})

test('the catalog client rejects malformed mocked responses', async () => {
  await assert.rejects(
    fetchProjectCatalog(async () => ({ providers: [], projects: 'nope' })),
    /Invalid project catalog/,
  )
})

test('loadProjectCatalogWithFallback uses the old query only when the catalog is unavailable', async () => {
  const legacyProject = { id: 'old', name: 'Old', createdAt: '2026-01-01T00:00:00Z', version: '1' }
  let legacyCalls = 0
  const loadLegacy = async () => {
    legacyCalls += 1
    return [legacyProject]
  }
  const result = await loadProjectCatalogWithFallback({
    fetchCatalog: async () => { throw new Error('404') },
    loadLegacy,
    legacyProvider: () => legacyProjectProvider('/w/Work'),
  })
  assert.equal(legacyCalls, 1)
  assert.equal(result.providers.length, 1)
  assert.equal(result.providers[0].basePath, '/w/Work')
  assert.equal(result.providers[0].kind, 'local-folder')
  assert.equal(result.projects.length, 1)
  assert.equal(result.projects[0].providerId, result.providers[0].id)
  assert.equal(result.projects[0].name, 'Old')

  legacyCalls = 0
  const serverFallback = await loadProjectCatalogWithFallback({
    fetchCatalog: async () => { throw new Error('404') },
    loadLegacy,
    legacyProvider: () => legacyProjectProvider(''),
  })
  assert.equal(serverFallback.providers[0].id, 'server')
  assert.equal(serverFallback.providers[0].basePath, '')
  assert.equal(serverFallback.providers[0].name, 'Server')
})

test('a malformed catalog response counts as unavailable and a healthy one skips the fallback', async () => {
  let legacyCalls = 0
  const loadLegacy = async () => {
    legacyCalls += 1
    return []
  }
  const fromFallback = await loadProjectCatalogWithFallback({
    fetchCatalog: async () => ({ providers: [] }),
    loadLegacy,
    legacyProvider: () => legacyProjectProvider(''),
  })
  assert.equal(legacyCalls, 1)
  assert.equal(fromFallback.providers.length, 1)

  const fromCatalog = await loadProjectCatalogWithFallback({
    fetchCatalog: async () => ({
      providers: [{ id: 'server', kind: 'server', basePath: '', state: 'ready' }],
      projects: [],
    }),
    loadLegacy,
    legacyProvider: () => {
      throw new Error('must not be called')
    },
  })
  assert.equal(legacyCalls, 1)
  assert.equal(fromCatalog.providers[0].id, 'server')
})

test('legacy catalogs carry the current provider id on every project', () => {
  const provider = legacyProjectProvider('/w/Work')
  const catalog = catalogFromLegacyProjects(
    [{ id: 'p', name: 'P', createdAt: '2026-01-01T00:00:00Z', version: '1' }],
    provider,
  )
  assert.equal(catalog.projects[0].providerId, provider.id)
  assert.equal(catalog.providers.length, 1)
})

test('the label map is keyed by both provider and project id', () => {
  const providers = [makeProvider('work', ['a', 'Tasker']), makeProvider('home', ['b', 'Tasker'])]
  const projects = [makeProject('work', 'same', 'Tasker'), makeProject('home', 'same', 'Tasker')]
  const labels = projectDisplayLabels(catalogOf(providers, projects))
  const map = projectDisplayLabelMap(labels)
  assert.equal(map.size, 2)
  assert.equal(map.get(projectIdentityKey('work', 'same'))?.label, 'Tasker — a / Tasker')
  assert.equal(map.get(projectIdentityKey('home', 'same'))?.label, 'Tasker — b / Tasker')
})
