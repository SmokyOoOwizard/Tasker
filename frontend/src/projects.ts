import { createContext, useCallback, useContext, useMemo } from 'react'
import { useMatch } from 'react-router'
import type { Loaded } from './hooks/useLoad'
import {
  activeProviderForRoute,
  lastProject,
  routeProject,
} from './projectState'
import type { CatalogProject, ProjectCatalog, ProjectProvider } from './projectCatalog'

export {
  activeProvider,
  activeProviderForRoute,
  activeProviderStorageKey,
  lastProject,
  lastProjectStorageKey,
  legacyLastProjectKeyPrefix,
  projectProviderStorageKey,
  readActiveProviderId,
  readLastProjectRecord,
  rememberActiveProvider,
  rememberProject,
  routeProject,
  type LastProjectRecord,
} from './projectState'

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

/** The provider of the project in the route, or the session's active provider. */
export function useCurrentProvider(): ProjectProvider | null {
  const { data: catalog } = useProjectCatalog()
  const projectId = useProjectId()
  if (!catalog) return null
  return activeProviderForRoute(catalog, projectId) ?? null
}

export function useProjectId(): string | null {
  return useMatch('/projects/:projectId/*')?.params.projectId ?? null
}

/** The catalog project addressed by the route (resolves same-id providers by the remembered choice). */
export function useCurrentProject(): CatalogProject | undefined {
  const { data: catalog } = useProjectCatalog()
  const projectId = useProjectId()
  return catalog && projectId ? routeProject(catalog, projectId) : undefined
}

/**
 * The project id for the current provider: the route's project, or the
 * active provider's last (then first) project on provider-less routes.
 * It is null while the catalog is loading so project-scoped API calls are
 * never fired before the active provider transport is resolved.
 */
export function useCurrentProjectId(): string | null {
  const { data: catalog } = useProjectCatalog()
  const projectId = useProjectId()
  if (!catalog) return null
  if (projectId) return routeProject(catalog, projectId)?.id ?? null

  const provider = activeProviderForRoute(catalog, null)
  if (!provider) return null
  const selected = lastProject(catalog)
  if (selected?.providerId === provider.id) return selected.id
  return catalog.projects.find((project) => project.providerId === provider.id)?.id ?? null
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
