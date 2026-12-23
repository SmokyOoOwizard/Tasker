import { useParams } from 'react-router'
import { IconAlert, IconCheck } from '../components/Icons'
import { ErrorState, LoadingState } from '../components/ui'
import { useLoad } from '../hooks/useLoad'
import { useT } from '../i18n'
import { buildRows } from '../problemRows'
import { loadWorkspaceHealth, workspaceProblemCount } from '../reads'
import '../styles/settings.css'
import '../styles/problems.css'

function ProblemsPage({ projectId: projectIdProp }: { projectId?: string } = {}) {
  const t = useT()
  const params = useParams()
  const projectId = projectIdProp ?? params.projectId
  const health = useLoad(() => loadWorkspaceHealth(projectId!), [projectId])

  return (
    <div className="page problems-page">
      <header className="page-header problems-head">
        <h1 className="page-title">{t('admin.page.problems')}</h1>
        {health.data && workspaceProblemCount(health.data) > 0 && (
          <span className="problems-count">{t('admin.problemsBadge', workspaceProblemCount(health.data))}</span>
        )}
      </header>
      <p className="problems-lead">{t('admin.problems.lead')}</p>
      {!health.data && health.error && <ErrorState message={health.error} />}
      {!health.data && !health.error && <LoadingState />}
      {health.data && (() => {
        const rows = buildRows(health.data, t)
        if (rows.length === 0) {
          return (
            <div className="problems-clean" role="status">
              <IconCheck />
              <span>{t('admin.problems.clean')}</span>
            </div>
          )
        }
        return (
          <div className="problems-list">
            {rows.map((row) => (
              <article className="problem-row" key={row.key}>
                <span className="problem-icon" aria-hidden="true"><IconAlert /></span>
                <div className="problem-body">
                  <div className="problem-title">{row.title}</div>
                  {row.detail && <div className="problem-detail">{row.detail}</div>}
                </div>
              </article>
            ))}
          </div>
        )
      })()}
    </div>
  )
}

export default ProblemsPage
