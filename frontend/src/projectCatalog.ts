import type { Project } from './types'

export type ProjectProviderKind = 'local-folder' | 'server'
export type ProjectProviderState = 'ready' | 'opening' | 'error'

/** One project location: the server or a folder opened by the local daemon. */
export type ProjectProvider = {
  /** Stable identity of the provider; never derive it from the display name. */
  id: string
  name: string
  kind: ProjectProviderKind
  path: string | null
  pathSegments: string[]
  /** URL prefix of the provider. '' is the server; '/w/<key>' is a local folder. */
  basePath: string
  /** Local workspace registry key; null for the server provider. */
  key: string | null
  state: ProjectProviderState
  error: string | null
}

/** Existing project fields plus the provider which owns the project. */
export type CatalogProject = Project & { providerId: string }

export type ProjectCatalog = {
  providers: ProjectProvider[]
  projects: CatalogProject[]
}

/** The endpoint is rooted at the server origin, not below /w/<workspace>. */
export const projectCatalogApiPath = '/project-catalog'

function record(value: unknown): Record<string, unknown> | null {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
    ? value as Record<string, unknown>
    : null
}

function text(value: unknown): string | null {
  return typeof value === 'string' ? value : null
}

function pathSegmentsFromPath(path: string | null): string[] {
  return path ? path.split(/[\\/]+/).filter(Boolean) : []
}

function providerKind(value: unknown): ProjectProviderKind {
  return value === 'local-folder' ? 'local-folder' : 'server'
}

function providerState(value: unknown): ProjectProviderState {
  return value === 'opening' || value === 'error' ? value : 'ready'
}

/** Canonical form of a provider URL prefix: leading slash, no trailing slash, '' for the server. */
export function normalizeBasePath(basePath: string): string {
  const trimmed = basePath.trim().replace(/\/+$/, '')
  if (!trimmed || trimmed === '/') return ''
  return trimmed.startsWith('/') ? trimmed : `/${trimmed}`
}

/** Local workspace keys are matched case-insensitively by the registry. */
export function sameBasePath(left: string, right: string): boolean {
  return normalizeBasePath(left).toLowerCase() === normalizeBasePath(right).toLowerCase()
}

function parseProvider(value: unknown): ProjectProvider | null {
  const raw = record(value)
  if (!raw) return null
  const id = text(raw.id)?.trim()
  if (!id) return null
  const path = text(raw.path)
  return {
    id,
    name: text(raw.name)?.trim() || id,
    kind: providerKind(raw.kind),
    path,
    pathSegments: Array.isArray(raw.pathSegments)
      ? raw.pathSegments.filter((part): part is string => typeof part === 'string')
      : pathSegmentsFromPath(path),
    basePath: normalizeBasePath(text(raw.basePath) ?? ''),
    key: text(raw.key),
    state: providerState(raw.state),
    error: text(raw.error),
  }
}

/**
 * Accepts the catalog response defensively: extra fields are ignored, optional
 * metadata gets neutral defaults and unusable entries are skipped. A response
 * without both top-level arrays is not a catalog (the caller falls back).
 */
export function normalizeProjectCatalog(value: unknown): ProjectCatalog {
  const raw = record(value)
  if (!raw || !Array.isArray(raw.providers) || !Array.isArray(raw.projects)) {
    throw new Error('Invalid project catalog: providers and projects must be arrays')
  }

  const providers: ProjectProvider[] = []
  const seenProviders = new Set<string>()
  for (const entry of raw.providers) {
    const provider = parseProvider(entry)
    if (!provider || seenProviders.has(provider.id)) continue
    seenProviders.add(provider.id)
    providers.push(provider)
  }

  const projects: CatalogProject[] = []
  for (const entry of raw.projects) {
    const rawProject = record(entry)
    if (!rawProject) continue
    const id = text(rawProject.id)
    if (!id) continue
    // Servers from before the provider attribute are usable only when there
    // is a single provider to attribute their projects to.
    const providerId = text(rawProject.providerId) || (providers.length === 1 ? providers[0].id : null)
    if (!providerId) continue
    projects.push({
      id,
      name: text(rawProject.name) || id,
      createdAt: text(rawProject.createdAt) ?? '',
      version: text(rawProject.version) ?? '',
      providerId,
    })
  }

  return { providers, projects }
}

/** A synthetic provider for the rollout fallback (the legacy projects query). */
export function legacyProjectProvider(basePath: string): ProjectProvider {
  const normalized = normalizeBasePath(basePath)
  if (!normalized) {
    return {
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
  }
  const key = normalized.replace(/^\/w\//, '')
  let name = key
  try {
    name = decodeURIComponent(key)
  } catch {
    // Keep the raw address component for malformed escapes.
  }
  return {
    id: `legacy:${normalized}`,
    name: name || normalized,
    kind: 'local-folder',
    path: null,
    pathSegments: [],
    basePath: normalized,
    key: key || null,
    state: 'ready',
    error: null,
  }
}

export function catalogFromLegacyProjects(
  projects: readonly Project[],
  provider: ProjectProvider,
): ProjectCatalog {
  return {
    providers: [provider],
    projects: projects.map((project) => ({ ...project, providerId: provider.id })),
  }
}

export type ProjectCatalogLoader = {
  fetchCatalog: () => Promise<unknown>
  loadLegacy: () => Promise<readonly Project[]>
  legacyProvider: () => ProjectProvider
}

/**
 * Reads the new root catalog and, while it is not deployed yet, falls back to
 * the old workspace-scoped GraphQL projects query. Both a network error and a
 * malformed response count as "unavailable".
 */
export async function loadProjectCatalogWithFallback(loader: ProjectCatalogLoader): Promise<ProjectCatalog> {
  try {
    return normalizeProjectCatalog(await loader.fetchCatalog())
  } catch {
    const projects = await loader.loadLegacy()
    return catalogFromLegacyProjects(projects, loader.legacyProvider())
  }
}

export function projectIdentityKey(providerId: string, projectId: string): string {
  return `${providerId}\u0000${projectId}`
}

export function projectKey(project: Pick<CatalogProject, 'providerId' | 'id'>): string {
  return projectIdentityKey(project.providerId, project.id)
}

/**
 * The provider whose URL scope is `basePath`. A not-yet-ready local provider
 * also has basePath '', so the server provider wins for the empty prefix.
 */
export function providerAtBasePath(catalog: ProjectCatalog, basePath: string): ProjectProvider | undefined {
  const target = normalizeBasePath(basePath)
  const matches = catalog.providers.filter((provider) => sameBasePath(provider.basePath, target))
  if (!matches.length) return undefined
  if (!target) {
    return matches.find((provider) => provider.kind === 'server' && provider.state === 'ready')
      ?? matches.find((provider) => provider.kind === 'server')
      ?? matches.find((provider) => provider.state === 'ready')
  }
  return matches.find((provider) => provider.state === 'ready') ?? matches[0]
}

export function providerForProject(
  catalog: ProjectCatalog,
  project: Pick<CatalogProject, 'providerId'>,
): ProjectProvider | undefined {
  return catalog.providers.find((provider) => provider.id === project.providerId)
}

/** Resolves a route's project inside the provider that owns the current URL scope. */
export function projectAtBasePath(
  catalog: ProjectCatalog,
  projectId: string,
  basePath: string,
): CatalogProject | undefined {
  const provider = providerAtBasePath(catalog, basePath)
  if (!provider) return undefined
  return catalog.projects.find((project) => project.id === projectId && project.providerId === provider.id)
}

export function projectRoutePath(projectId: string, target = 'tasks'): string {
  const suffix = target.replace(/^\/+/, '')
  return `/projects/${encodeURIComponent(projectId)}${suffix ? `/${suffix}` : ''}`
}

/**
 * The project's provider is no longer part of the browser URL. When the same
 * project id exists in several providers, `preferredProviderId` (the last
 * choice for this id, or the active provider) breaks the tie.
 */
export function projectForRoute(
  catalog: ProjectCatalog,
  projectId: string,
  preferredProviderId?: string | null,
): CatalogProject | undefined {
  const matches = catalog.projects.filter((project) => project.id === projectId)
  if (matches.length === 0) return undefined
  if (matches.length === 1) return matches[0]
  if (preferredProviderId) {
    const preferred = matches.find((project) => project.providerId === preferredProviderId)
    if (preferred) return preferred
  }
  return matches[0]
}

/** Finds the provider named by an old `/w/<key>` URL scope. */
export function providerForKey(catalog: ProjectCatalog, key: string): ProjectProvider | undefined {
  const raw = key.trim()
  if (!raw) return undefined
  let decoded = raw
  try {
    decoded = decodeURIComponent(raw)
  } catch {
    // Keep the raw scope component for malformed escapes.
  }
  const names = [raw.toLowerCase(), decoded.toLowerCase()]
  return catalog.providers.find((provider) => provider.key !== null && names.includes(provider.key.toLowerCase()))
    ?? catalog.providers.find((provider) => provider.basePath.toLowerCase() === `/w/${raw.toLowerCase()}`)
    ?? catalog.providers.find((provider) => provider.id.toLowerCase() === decoded.toLowerCase())
}

export type LegacyWorkspaceRedirect = {
  provider: ProjectProvider
  /** The project in the rest of the path, when there is one (needed to select its provider). */
  projectId: string | null
  /** The unprefixed path with the original query and hash. */
  to: string
}

/**
 * `/w/<providerKey>/rest?query#hash` was the old browser URL. After the
 * catalog is loaded it resolves to `/rest?query#hash`; the caller remembers
 * the provider (through the catalog's provider key) before navigating.
 */
export function legacyWorkspaceRedirect(
  catalog: ProjectCatalog,
  pathname: string,
  search = '',
  hash = '',
): LegacyWorkspaceRedirect | null {
  const match = /^\/w\/([^/]+)(\/.*)?$/.exec(pathname)
  if (!match) return null
  const provider = providerForKey(catalog, match[1])
  if (!provider) return null
  const rest = match[2] ?? '/'
  const query = search && !search.startsWith('?') ? `?${search}` : search
  const suffix = hash && !hash.startsWith('#') ? `#${hash}` : hash
  const projectMatch = /^\/projects\/([^/]+)(?:\/|$)/.exec(rest)
  let projectId: string | null = null
  if (projectMatch) {
    try {
      projectId = decodeURIComponent(projectMatch[1])
    } catch {
      projectId = projectMatch[1]
    }
  }
  return { provider, projectId, to: `${rest}${query}${suffix}` }
}

export type ProjectLabelBasis = 'name' | 'path' | 'provider' | 'id'

/** A project's visible name plus the shortest suffix that makes it unique. */
export type ProjectLabel = {
  projectId: string
  providerId: string
  /** The name exactly as stored, without a distinguishing suffix. */
  name: string
  /** Text for a project list: the name, or "name — suffix" when it repeats. */
  label: string
  /** Distinguishing parts after the name; empty for a unique name. */
  suffix: string[]
  basis: ProjectLabelBasis
  /** Display name of the provider (its id when it has no name). */
  providerLabel: string
  /** The whole provider path and project name, always available for a tooltip. */
  fullPath: string
  /** Stable short project id used when neither path nor provider is unique. */
  shortId: string
}

/**
 * Case folding for comparisons only. `toLowerCase` (unlike `toLocaleLowerCase`)
 * does not depend on the UI or host locale and NFC makes canonically equal
 * names compare equal, so labels are stable in every language.
 */
function fold(value: string): string {
  return value.normalize('NFC').toLowerCase()
}

function suffixKey(tokens: readonly string[]): string {
  return fold(tokens.join('\u0000'))
}

function projectFullPath(project: CatalogProject, provider: ProjectProvider | undefined): string {
  const providerPath = provider?.path ?? (provider?.pathSegments.length ? `/${provider.pathSegments.join('/')}` : '')
  if (!providerPath) return project.name
  return `${providerPath.replace(/[\\/]+$/, '')}/${project.name}`
}

type LabelState = {
  index: number
  project: CatalogProject
  stages: string[][]
  stage: number
  pathDepth: number
  providerLabel: string
  shortId: string
}

/**
 * Computes labels for a project list in one pass over its name groups.
 *
 * A unique name stays the label. For repeated names each project starts with
 * the last provider path segment and grows its suffix right-to-left until the
 * labels differ. Exhausted paths fall back to the provider name, then to the
 * stable 8-character project id. Comparisons use locale-independent case
 * folding, so the result does not depend on the browser language (or on the
 * order of the input list).
 */
export function projectDisplayLabels(
  catalog: Pick<ProjectCatalog, 'projects' | 'providers'>,
): ProjectLabel[] {
  const providers = new Map<string, ProjectProvider>()
  for (const provider of catalog.providers) {
    if (!providers.has(provider.id)) providers.set(provider.id, provider)
  }

  const groups = new Map<string, LabelState[]>()
  catalog.projects.forEach((project, index) => {
    const provider = providers.get(project.providerId)
    const providerLabel = provider?.name.trim() || provider?.id || project.providerId
    const path = provider?.pathSegments ?? []
    const stages: string[][] = []
    for (let depth = 1; depth <= path.length; depth += 1) stages.push(path.slice(-depth))
    stages.push([providerLabel])
    stages.push([project.id.slice(0, 8)])
    const state: LabelState = {
      index,
      project,
      stages,
      stage: 0,
      pathDepth: path.length,
      providerLabel,
      shortId: project.id.slice(0, 8),
    }
    const group = groups.get(fold(project.name))
    if (group) group.push(state)
    else groups.set(fold(project.name), [state])
  })

  const labels: (ProjectLabel | null)[] = new Array(catalog.projects.length).fill(null)
  for (const group of groups.values()) {
    if (group.length === 1) {
      const state = group[0]
      labels[state.index] = {
        projectId: state.project.id,
        providerId: state.project.providerId,
        name: state.project.name,
        label: state.project.name,
        suffix: [],
        basis: 'name',
        providerLabel: state.providerLabel,
        fullPath: projectFullPath(state.project, providers.get(state.project.providerId)),
        shortId: state.shortId,
      }
      continue
    }

    // The shortest suffix grows one step at a time. Only projects whose
    // current suffix collides move on, so each gets its own minimal suffix.
    let progressed = true
    while (progressed) {
      progressed = false
      const counts = new Map<string, number>()
      for (const state of group) {
        const key = suffixKey(state.stages[state.stage])
        counts.set(key, (counts.get(key) ?? 0) + 1)
      }
      for (const state of group) {
        const key = suffixKey(state.stages[state.stage])
        if ((counts.get(key) ?? 0) > 1 && state.stage < state.stages.length - 1) {
          state.stage += 1
          progressed = true
        }
      }
    }

    for (const state of group) {
      const suffix = state.stages[state.stage]
      const basis: ProjectLabelBasis = state.stage < state.pathDepth
        ? 'path'
        : state.stage === state.pathDepth ? 'provider' : 'id'
      labels[state.index] = {
        projectId: state.project.id,
        providerId: state.project.providerId,
        name: state.project.name,
        label: `${state.project.name} — ${suffix.join(' / ')}`,
        suffix: [...suffix],
        basis,
        providerLabel: state.providerLabel,
        fullPath: projectFullPath(state.project, providers.get(state.project.providerId)),
        shortId: state.shortId,
      }
    }
  }

  return labels as ProjectLabel[]
}

export function projectDisplayLabelMap(labels: readonly ProjectLabel[]): Map<string, ProjectLabel> {
  return new Map(labels.map((label) => [projectIdentityKey(label.providerId, label.projectId), label]))
}

export function projectDisplayLabelFor(
  labels: readonly ProjectLabel[],
  project: Pick<CatalogProject, 'providerId' | 'id'>,
): ProjectLabel | undefined {
  const key = projectIdentityKey(project.providerId, project.id)
  return labels.find((label) => projectIdentityKey(label.providerId, label.projectId) === key)
}
