import { useParams } from 'react-router'
import { IconAlert, IconCheck } from '../components/Icons'
import { ErrorState, LoadingState } from '../components/ui'
import { useLoad } from '../hooks/useLoad'
import { useT } from '../i18n'
import { loadWorkspaceHealth, workspaceProblemCount, type WorkspaceHealth } from '../reads'
import '../styles/settings.css'
import '../styles/problems.css'

type ProblemRow = { key: string; title: string; detail?: string }

function buildRows(health: WorkspaceHealth, t: ReturnType<typeof useT>): ProblemRow[] {
  const rows: ProblemRow[] = []
  for (const problem of health.workspaceProblems) {
    if (problem.error.startsWith('Second folder of the project')) {
      rows.push({
        key: `workspace:${problem.path}`,
        title: t('admin.problem.secondFolder'),
        detail: t('admin.problem.secondFolderHint', problem.path),
      })
    } else {
      rows.push({
        key: `workspace:${problem.path}`,
        title: t('admin.problem.unreadable'),
        detail: `${problem.path}: ${problem.error}`,
      })
    }
  }
  for (const conflict of health.seriesHealth.numberConflicts) {
    const prefix = health.seriesPrefixes[conflict.seriesId] ?? conflict.seriesId
    rows.push({
      key: `number:${conflict.seriesId}:${conflict.number}`,
      title: t('admin.problem.number', `${prefix}-${conflict.number}`, health.projectName),
    })
  }
  for (const conflict of health.seriesHealth.prefixConflicts) {
    rows.push({
      key: `prefix:${conflict.prefix}`,
      title: t('admin.problem.prefix', conflict.prefix, health.projectName),
    })
  }
  if (health.seriesHealth.tasksWithInvalidSeries > 0) {
    rows.push({
      key: 'invalid-series',
      title: t('admin.problem.invalidSeries', health.seriesHealth.tasksWithInvalidSeries, health.projectName),
    })
  }
  if (health.seriesHealth.unreadableSeriesFiles > 0) {
    rows.push({
      key: 'unreadable-series',
      title: t('admin.problem.unreadableSeries', String(health.seriesHealth.unreadableSeriesFiles), health.projectName),
    })
  }
  if (health.linkHealth.tasksWithInvalidLinks > 0) {
    rows.push({
      key: 'invalid-links',
      title: t('admin.problem.invalidLinks', health.linkHealth.tasksWithInvalidLinks, health.projectName),
    })
  }
  if (health.linkHealth.unreadableFiles > 0) {
    rows.push({
      key: 'unreadable-links',
      title: t('admin.problem.unreadableLinks', String(health.linkHealth.unreadableFiles), health.projectName),
    })
  }
  for (const cycle of health.linkHealth.cycles) {
    const path = cycle.path
      .map((task) => {
        const number = task.seriesNumbers[0]
        if (!number) return task.title
        const prefix = health.seriesPrefixes[number.seriesId]
        return prefix ? `${prefix}-${number.number}` : task.title
      })
      .join(' → ')
    rows.push({
      key: `cycle:${cycle.typeId}:${path}`,
      title: t('admin.problem.cycle', cycle.typeName, health.projectName),
      detail: path,
    })
  }
  return rows
}

function ProblemsPage() {
  const t = useT()
  const { projectId } = useParams()
  const health = useLoad(() => loadWorkspaceHealth(projectId!), [projectId])

  return (
    <div className="page problems-page">
      <header className="page-header problems-head">
        <h1 className="page-title">{t('admin.page.problems')}</h1>
        {health.data && (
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
