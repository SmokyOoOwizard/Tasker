import { createContext, useCallback, useContext, useMemo } from 'react'
import { useMatch } from 'react-router'
import type { Loaded } from './hooks/useLoad'
import {
  providerAtBasePath,
  type CatalogProject,
  type ProjectCatalog,
  type ProjectProvider,
} from './projectCatalog'
import { workspaceBase } from './workspace'

export const ProjectsContext = createContext<Loaded<ProjectCatalog> | null>(null)

export function useProjectCatalog(): Loaded<ProjectCatalog> {
  const value = useContext(ProjectsContext)
  if (!value) throw new Error('useProjectCatalog outside ProjectsProvider')
  return value
}

/** The catalog's projects; the pre-provider API most readers use. */
export function useProjects(): Loaded<CatalogProject[]> {
  const catalog = useProjectCatalog()
  const data = catalog.data?.projects
  const updateCatalog = catalog.mutate
  const mutate = useCallback(
    (update: (value: CatalogProject[]) => CatalogProject[]) =>
      updateCatalog((value) => ({ ...value, projects: update(value.projects) })),
    [updateCatalog],
  )
  return useMemo(
    () => ({ data, error: catalog.error, reload: catalog.reload, mutate }),
    [data, catalog.error, catalog.reload, mutate],
  )
}

/** The provider that owns the URL scope the app is currently loaded in. */
export function useCurrentProvider(): ProjectProvider | null {
  const { data: catalog } = useProjectCatalog()
  return catalog ? providerAtBasePath(catalog, workspaceBase) ?? null : null
}

export function useProjectId(): string | null {
  return useMatch('/projects/:projectId/*')?.params.projectId ?? null
}

export function useCurrentProjectId(): string | null {
  const fromUrl = useProjectId()
  const { data: catalog } = useProjectCatalog()
  if (!catalog) return fromUrl
  const provider = providerAtBasePath(catalog, workspaceBase)
  if (!provider) return null
  if (fromUrl) return catalog.projects.some((p) => p.id === fromUrl && p.providerId === provider.id) ? fromUrl : null
  const selected = lastProject(catalog)
  if (selected?.providerId === provider.id) return selected.id
  return catalog.projects.find((p) => p.providerId === provider.id)?.id ?? null
}

// The provider catalog made the old per-workspace keys ambiguous: the same
// project id may exist in two providers. One global record now remembers both.
export const lastProjectStorageKey = 'tasker.lastProject.v2'
export const legacyLastProjectKeyPrefix = 'tasker.lastProject:'

export type LastProjectRecord = { projectId: string; providerId: string }

function readLastProjectRecord(): LastProjectRecord | null {
  try {
    const raw = localStorage.getItem(lastProjectStorageKey)
    if (!raw) return null
    const value = JSON.parse(raw) as unknown
    if (!value || typeof value !== 'object') return null
    const record = value as Partial<LastProjectRecord>
    if (!record.projectId || !record.providerId) return null
    return { projectId: record.projectId, providerId: record.providerId }
  } catch {
    return null
  }
}

function writeLastProjectRecord(record: LastProjectRecord) {
  try {
    localStorage.setItem(lastProjectStorageKey, JSON.stringify(record))
  } catch {
  }
}

export function rememberProject(projectId: string, providerId: string) {
  writeLastProjectRecord({ projectId, providerId })
}

function readLegacyLastProjectId(): string | null {
  try {
    return localStorage.getItem(`${legacyLastProjectKeyPrefix}${workspaceBase || 'server'}`)
  } catch {
    return null
  }
}

/**
 * The last project picked in any provider, or the first project of the
 * current provider (then of the catalog) when nothing was stored yet.
 * A pre-provider bare-id record is migrated: it belonged to the provider of
 * the current URL scope. The old keys are left untouched.
 */
export function lastProject(catalog: ProjectCatalog): CatalogProject | undefined {
  const stored = readLastProjectRecord()
  if (stored) {
    const found = catalog.projects.find((p) => p.providerId === stored.providerId && p.id === stored.projectId)
    if (found) return found
    // A selection made during the rollout fallback used the synthetic
    // `legacy:<basePath>` provider id. Once the catalog arrives, map it to the
    // real provider that owns the same base path.
    if (stored.providerId.startsWith('legacy:')) {
      const provider = providerAtBasePath(catalog, stored.providerId.slice('legacy:'.length))
      const migrated = provider && catalog.projects.find((p) => p.id === stored.projectId && p.providerId === provider.id)
      if (migrated) {
        writeLastProjectRecord({ projectId: migrated.id, providerId: migrated.providerId })
        return migrated
      }
    }
  }

  const legacyId = readLegacyLastProjectId()
  if (legacyId) {
    const provider = providerAtBasePath(catalog, workspaceBase)
    const matches = catalog.projects.filter((p) => p.id === legacyId)
    const migrated = (provider && matches.find((p) => p.providerId === provider.id)) || (matches.length === 1 ? matches[0] : undefined)
    if (migrated) {
      writeLastProjectRecord({ projectId: migrated.id, providerId: migrated.providerId })
      return migrated
    }
  }

  const provider = providerAtBasePath(catalog, workspaceBase)
  return catalog.projects.find((p) => p.providerId === provider?.id) ?? catalog.projects[0]
}

/**
 * The project-relative route to open after a project switch: keep the
 * section and, for settings, the selected tab. Detail pages and the series
 * list belong to the old project, so they fall back to the task list.
 */
export function projectSwitchTarget(pathname: string): string {
  const match = /^\/projects\/[^/]+\/([^/]+)(?:\/([^/]+))?/.exec(pathname)
  if (!match) return 'tasks'
  const [, section, tab] = match
  if (section === 'settings') return tab ? `settings/${tab}` : 'settings'
  if (section === 'tasks' || section === 'boards' || section === 'problems') return section
  return 'tasks'
}
