import { IconAlert, IconCheck } from '../components/Icons'
import { ErrorState, LoadingState } from '../components/ui'
import { useLoad } from '../hooks/useLoad'
import { useProjects } from '../projects'
import { useT } from '../i18n'
import { loadProjectHealth } from '../reads'
import { buildRows } from '../problemRows'
import '../styles/problems.css'

function AdminProblemsSection() {
  const t = useT()
  const projects = useProjects()
  const rows = useLoad(async () => {
    const list = projects.data ?? []
    const loaded = await Promise.all(list.map(async (project) => ({ projectId: project.id, health: await loadProjectHealth(project.id) })))
    return loaded.flatMap(({ projectId, health }) =>
      buildRows(health, t).map((row) => ({ ...row, key: `${projectId}:${row.key}` })),
    )
  }, [projects.data, t])
  const error = projects.error ?? rows.error

  if (error && (!projects.data || !rows.data)) return <ErrorState message={error} />
  if (!projects.data || !rows.data) return <LoadingState />

  return (
    <section className="admin-problems" aria-label={t('admin.page.problems')}>
      <p className="problems-lead">{t('admin.problems.lead')}</p>
      {rows.data.length === 0 ? (
        <div className="problems-clean" role="status">
          <IconCheck />
          <span>{t('admin.problems.clean')}</span>
        </div>
      ) : (
        <div className="problems-list">
          {rows.data.map((row) => (
            <article className="problem-row" key={row.key}>
              <span className="problem-icon" aria-hidden="true"><IconAlert /></span>
              <div className="problem-body">
                <div className="problem-title">{row.title}</div>
                {row.detail && <div className="problem-detail">{row.detail}</div>}
              </div>
            </article>
          ))}
        </div>
      )}
    </section>
  )
}

export default AdminProblemsSection
