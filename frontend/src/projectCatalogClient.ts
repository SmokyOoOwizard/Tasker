import { normalizeProjectCatalog, projectCatalogApiPath, type ProjectCatalog } from './projectCatalog.ts'

/** Performs GET <root>/api<path>; injectable so tests can mock the response. */
export type ProjectCatalogFetcher = (path: string) => Promise<unknown>

/** Reads the provider catalog from the server root (never from a /w/<workspace> scope). */
export async function fetchProjectCatalog(fetcher: ProjectCatalogFetcher): Promise<ProjectCatalog> {
  return normalizeProjectCatalog(await fetcher(projectCatalogApiPath))
}
