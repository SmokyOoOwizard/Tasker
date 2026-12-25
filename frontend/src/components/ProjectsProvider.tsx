import type { ReactNode } from 'react'
import { useLoad } from '../hooks/useLoad'
import { ProjectsContext } from '../projects'
import { loadProjectCatalog } from '../reads'

function ProjectsProvider({ children }: { children: ReactNode }) {
  const catalog = useLoad(() => loadProjectCatalog(), [])
  return <ProjectsContext.Provider value={catalog}>{children}</ProjectsContext.Provider>
}

export default ProjectsProvider
