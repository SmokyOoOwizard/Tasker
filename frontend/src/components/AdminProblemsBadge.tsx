import { useLoad } from '../hooks/useLoad'
import { useT } from '../i18n'
import { useProjects } from '../projects'
import { loadProjectHealth, loadWorkspaceHealth, workspaceProblemCount } from '../reads'
import '../styles/admin.css'

/** Native AdminCountBadge: the number of problems shown by the matching Problems page. */
function AdminProblemsBadge({ projectId, allProjects = false }: { projectId?: string | null; allProjects?: boolean }) {
  const t = useT()
  const projects = useProjects()
  const problems = useLoad(async () => {
    if (allProjects) {
      const health = await Promise.all((projects.data ?? []).map((project) => loadProjectHealth(project.id)))
      return health.reduce((total, item) => total + workspaceProblemCount(item), 0)
    }
    if (!projectId) return 0
    return workspaceProblemCount(await loadWorkspaceHealth(projectId))
  }, [allProjects, projectId, projects.data])
  const count = problems.data ?? 0
  if (count <= 0) return null
  const label = t('admin.problemsBadge', count)
  return (
    <span className="admin-problem-count" aria-label={label} title={label}>
      {count > 99 ? '99+' : count}
    </span>
  )
}

export default AdminProblemsBadge
