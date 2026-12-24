import { createContext, useContext } from 'react'
import { useMatch } from 'react-router'
import type { Loaded } from './hooks/useLoad'
import type { Project } from './types'
import { workspaceBase } from './workspace'

export const ProjectsContext = createContext<Loaded<Project[]> | null>(null)

export function useProjects(): Loaded<Project[]> {
  const value = useContext(ProjectsContext)
  if (!value) throw new Error('useProjects outside ProjectsProvider')
  return value
}

export function useProjectId(): string | null {
  return useMatch('/projects/:projectId/*')?.params.projectId ?? null
}

export function useCurrentProjectId(): string | null {
  const fromUrl = useProjectId()
  const { data: projects } = useProjects()
  if (fromUrl) return fromUrl
  return projects ? (lastProject(projects)?.id ?? null) : null
}

const lastProjectKey = `tasker.lastProject:${workspaceBase || 'server'}`

export function rememberProject(id: string) {
  try {
    localStorage.setItem(lastProjectKey, id)
  } catch {
  }
}

export function lastProject(projects: Project[]): Project | undefined {
  let id: string | null = null
  try {
    id = localStorage.getItem(lastProjectKey)
  } catch {
  }
  return projects.find((p) => p.id === id) ?? projects[0]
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
