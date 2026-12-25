import {
  projectForRoute,
  providerAtBasePath,
  providerForProject,
  type CatalogProject,
  type ProjectCatalog,
  type ProjectProvider,
} from './projectCatalog.ts'
import { defaultStateStorage, readLegacyWorkspaceState, type StateStorage } from './stateStorage.ts'

export const lastProjectStorageKey = 'tasker.lastProject.v2'
export const activeProviderStorageKey = 'tasker.activeProvider.v1'
export const projectProviderStorageKey = 'tasker.projectProvider.v1'
const legacyLastProjectStatePrefix = 'tasker.lastProject'
export const legacyLastProjectKeyPrefix = `${legacyLastProjectStatePrefix}:`

export type LastProjectRecord = { projectId: string; providerId: string }

function parseRecord(value: unknown): LastProjectRecord | null {
  if (!value || typeof value !== 'object') return null
  const record = value as Partial<LastProjectRecord>
  if (typeof record.projectId !== 'string' || !record.projectId) return null
  if (typeof record.providerId !== 'string' || !record.providerId) return null
  return { projectId: record.projectId, providerId: record.providerId }
}

export function readLastProjectRecord(storage: StateStorage | null = defaultStateStorage()): LastProjectRecord | null {
  if (!storage) return null
  try {
    const raw = storage.getItem(lastProjectStorageKey)
    if (!raw) return null
    return parseRecord(JSON.parse(raw))
  } catch {
    return null
  }
}

function writeLastProjectRecord(storage: StateStorage, record: LastProjectRecord): void {
  try {
    storage.setItem(lastProjectStorageKey, JSON.stringify(record))
  } catch {
    // Storage may be unavailable in private mode.
  }
}

export function readActiveProviderId(storage: StateStorage | null = defaultStateStorage()): string | null {
  if (!storage) return null
  try {
    const value = storage.getItem(activeProviderStorageKey)
    return value && value.trim() ? value : null
  } catch {
    return null
  }
}

export function rememberActiveProvider(providerId: string, storage: StateStorage | null = defaultStateStorage()): void {
  if (!storage) return
  try {
    storage.setItem(activeProviderStorageKey, providerId)
  } catch {
    // Storage may be unavailable in private mode.
  }
}

function readProjectProviderChoices(storage: StateStorage): Record<string, string> {
  try {
    const raw = storage.getItem(projectProviderStorageKey)
    if (!raw) return {}
    const value = JSON.parse(raw) as unknown
    if (!value || typeof value !== 'object' || Array.isArray(value)) return {}
    const choices: Record<string, string> = {}
    for (const [projectId, providerId] of Object.entries(value)) {
      if (typeof providerId === 'string' && providerId) choices[projectId] = providerId
    }
    return choices
  } catch {
    return {}
  }
}

function writeProjectProviderChoice(storage: StateStorage, projectId: string, providerId: string): void {
  try {
    const choices = readProjectProviderChoices(storage)
    choices[projectId] = providerId
    storage.setItem(projectProviderStorageKey, JSON.stringify(choices))
  } catch {
    // Storage may be unavailable in private mode.
  }
}

/** Remembers a project and its provider, so ambiguous project ids resolve to the chosen one. */
export function rememberProject(projectId: string, providerId: string, storage: StateStorage | null = defaultStateStorage()): void {
  if (!storage) return
  writeLastProjectRecord(storage, { projectId, providerId })
  writeProjectProviderChoice(storage, projectId, providerId)
  rememberActiveProvider(providerId, storage)
}

function readLegacyScope(storage: StateStorage, prefix: string, provider: ProjectProvider): string | null {
  try {
    return readLegacyWorkspaceState(storage, prefix, provider)
  } catch {
    return null
  }
}

/**
 * Reads the old `tasker.lastProject:<workspace>` keys. They were per provider
 * and had no global order; the active provider (or the catalog order) breaks
 * the tie when several carry a project. The old keys are left untouched.
 */
function migrateLegacyLastProject(catalog: ProjectCatalog, storage: StateStorage): CatalogProject | undefined {
  const activeId = readActiveProviderId(storage)
  const ordered = activeId
    ? [
        ...catalog.providers.filter((provider) => provider.id === activeId),
        ...catalog.providers.filter((provider) => provider.id !== activeId),
      ]
    : catalog.providers

  for (const provider of ordered) {
    const value = readLegacyScope(storage, legacyLastProjectStatePrefix, provider)
    if (!value) continue
    const projectId = value.trim()
    const found = catalog.projects.find((project) => project.providerId === provider.id && project.id === projectId)
    if (!found) continue
    writeLastProjectRecord(storage, { projectId: found.id, providerId: found.providerId })
    return found
  }
  return undefined
}

function sameProject(catalog: ProjectCatalog, providerId: string, projectId: string): CatalogProject | undefined {
  return catalog.projects.find((project) => project.providerId === providerId && project.id === projectId)
}

/**
 * The globally last project (providerId + projectId). Old per-workspace
 * records are migrated on first read so an upgrade keeps the previous
 * selection. Falls back to the active provider's first project, then to the
 * catalog's first project.
 */
export function lastProject(
  catalog: ProjectCatalog,
  storage: StateStorage | null = defaultStateStorage(),
): CatalogProject | undefined {
  if (!storage) return catalog.projects[0]

  const stored = readLastProjectRecord(storage)
  if (stored) {
    const found = sameProject(catalog, stored.providerId, stored.projectId)
    if (found) return found
    // A selection made during the rollout fallback used the synthetic
    // `legacy:<basePath>` provider id. Once the catalog arrives, map it to the
    // real provider that owns the same base path.
    if (stored.providerId.startsWith('legacy:')) {
      const provider = providerAtBasePath(catalog, stored.providerId.slice('legacy:'.length))
      const migrated = provider && sameProject(catalog, provider.id, stored.projectId)
      if (migrated) {
        writeLastProjectRecord(storage, { projectId: migrated.id, providerId: migrated.providerId })
        return migrated
      }
    }
    const providerStillExists = catalog.providers.some((provider) => provider.id === stored.providerId)
    if (providerStillExists) {
      const first = catalog.projects.find((project) => project.providerId === stored.providerId)
      if (first) {
        writeLastProjectRecord(storage, { projectId: first.id, providerId: first.providerId })
        return first
      }
    }
  }

  const migrated = migrateLegacyLastProject(catalog, storage)
  if (migrated) return migrated

  const activeId = readActiveProviderId(storage)
  const activeFirst = activeId ? catalog.projects.find((project) => project.providerId === activeId) : undefined
  return activeFirst ?? catalog.projects[0]
}

/** Chooses the project when a bare `/projects/:projectId` route is ambiguous. */
export function preferredProviderForProject(
  projectId: string,
  storage: StateStorage | null = defaultStateStorage(),
): string | null {
  if (!storage) return null
  const choice = readProjectProviderChoices(storage)[projectId]
  if (choice) return choice
  const last = readLastProjectRecord(storage)
  if (last?.projectId === projectId) return last.providerId
  return readActiveProviderId(storage)
}

export function routeProject(
  catalog: ProjectCatalog,
  projectId: string,
  storage: StateStorage | null = defaultStateStorage(),
): CatalogProject | undefined {
  return projectForRoute(catalog, projectId, preferredProviderForProject(projectId, storage))
}

/**
 * The session's active provider on provider-less routes (profile, admin,
 * new project). It is remembered with the last project; the provider of the
 * last project, then a ready provider from the catalog, are the fallbacks.
 */
export function activeProvider(
  catalog: ProjectCatalog,
  storage: StateStorage | null = defaultStateStorage(),
): ProjectProvider | undefined {
  if (!storage) return catalog.providers.find((provider) => provider.state === 'ready') ?? catalog.providers[0]
  const isReady = (provider: ProjectProvider | undefined): provider is ProjectProvider => provider?.state === 'ready'

  const activeId = readActiveProviderId(storage)
  const byActive = activeId ? catalog.providers.find((provider) => provider.id === activeId) : undefined
  if (isReady(byActive)) return byActive

  const last = readLastProjectRecord(storage)
  const byLast = last ? catalog.providers.find((provider) => provider.id === last.providerId) : undefined
  if (isReady(byLast)) return byLast

  const project = lastProject(catalog, storage)
  const byProject = project ? providerForProject(catalog, project) : undefined
  if (isReady(byProject)) return byProject

  return catalog.providers.find((provider) => provider.state === 'ready') ?? catalog.providers[0]
}

/** The provider that owns the current route, or the session's active provider. */
export function activeProviderForRoute(
  catalog: ProjectCatalog,
  projectId: string | null | undefined,
  storage: StateStorage | null = defaultStateStorage(),
): ProjectProvider | undefined {
  if (projectId) {
    const project = routeProject(catalog, projectId, storage)
    const provider = project ? providerForProject(catalog, project) : undefined
    if (provider) return provider
  }
  return activeProvider(catalog, storage)
}
