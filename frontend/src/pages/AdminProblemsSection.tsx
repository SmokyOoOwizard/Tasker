import { useState } from 'react'
import { api } from '../api'
import { errorText } from '../errors'
import { useConfirm, useToast } from '../components/feedback'
import { IconAlert, IconCheck } from '../components/Icons'
import SeriesResolveDialog, { type SeriesConflictAction } from '../components/SeriesResolveDialog'
import { ErrorState, LoadingState } from '../components/ui'
import { useLoad } from '../hooks/useLoad'
import { useCurrentProvider, useProjects } from '../projects'
import { useT } from '../i18n'
import { loadProjectHealth } from '../reads'
import { buildRows } from '../problemRows'
import '../styles/problems.css'
import '../styles/admin.css'

type CleanupAction = { projectId: string; projectName: string }

function AdminProblemsSection() {
  const t = useT()
  const toast = useToast()
  const ask = useConfirm()
  const projects = useProjects()
  const providerId = useCurrentProvider()?.id
  const [resolving, setResolving] = useState<SeriesConflictAction | null>(null)
  const data = useLoad(async () => {
    // Project health is queried through the current URL scope; projects of
    // other providers are listed by the switcher, not by this admin section.
    const list = (projects.data ?? []).filter((project) => project.providerId === providerId)
    const loaded = await Promise.all(list.map(async (project) => ({ project, health: await loadProjectHealth(project.id) })))
    const rows = loaded.flatMap(({ project, health }) =>
      buildRows(health, t).map((row) => ({ ...row, key: `${project.id}:${row.key}` })),
    )
    const conflicts: SeriesConflictAction[] = []
    const cleanups: CleanupAction[] = []
    const seenSeries = new Set<string>()
    for (const { project, health } of loaded) {
      for (const conflict of health.seriesHealth.numberConflicts) {
        const key = `${project.id}:${conflict.seriesId}`
        if (seenSeries.has(key)) continue
        seenSeries.add(key)
        conflicts.push({
          projectId: project.id,
          projectName: project.name,
          seriesId: conflict.seriesId,
          prefix: health.seriesPrefixes[conflict.seriesId] ?? '',
        })
      }
      if (health.linkHealth.tasksWithInvalidLinks > 0) {
        cleanups.push({ projectId: project.id, projectName: health.projectName })
      }
    }
    return { rows, conflicts, cleanups }
  }, [projects.data, t, providerId])
  const error = projects.error ?? data.error

  const cleanup = async (action: CleanupAction) => {
    const confirmed = await ask({
      title: t('admin.cleanup.title'),
      description: t('admin.cleanup.body', action.projectName),
      confirmLabel: t('admin.cleanup.action'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!confirmed) return
    try {
      const report = await api<{ changes: unknown[]; skipped: boolean }>(`/projects/${action.projectId}/cleanup`, { method: 'POST' })
      const message = report.skipped
        ? t('admin.cleanup.skipped')
        : report.changes.length === 0
          ? t('admin.cleanup.nothing')
          : t('admin.cleanup.done', report.changes.length)
      toast(message, report.skipped ? 'error' : undefined)
      data.reload()
    } catch (err) {
      toast(errorText(err), 'error')
    }
  }

  if (error && (!projects.data || !data.data)) return <ErrorState message={error} />
  if (!projects.data || !data.data) return <LoadingState />

  const allClean = data.data.rows.length === 0
  return (
    <section className="admin-problems" aria-label={t('admin.page.problems')}>
      <p className="problems-lead">{t('admin.problems.lead')}</p>
      {!allClean && data.data.rows.length > 0 && (
        <div className="admin-problem-actions">
          {data.data.conflicts.map((action) => (
            <button key={`${action.projectId}:${action.seriesId}`} type="button" className="button button-secondary button-small" onClick={() => setResolving(action)}>
              {t('admin.resolveConflicts', action.prefix)}
            </button>
          ))}
          {data.data.cleanups.map((action) => (
            <button key={action.projectId} type="button" className="button button-secondary button-small" onClick={() => void cleanup(action)}>
              {t('admin.cleanup.button', action.projectName)}
            </button>
          ))}
        </div>
      )}
      {allClean ? (
        <div className="problems-clean" role="status">
          <IconCheck />
          <span>{t('admin.problems.clean')}</span>
        </div>
      ) : (
        <div className="problems-list">
          {data.data.rows.map((row) => (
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
      {resolving && (
        <SeriesResolveDialog
          action={resolving}
          onClose={() => setResolving(null)}
          onApplied={(count) => {
            toast(t('series.resolveDone', count))
            setResolving(null)
            data.reload()
          }}
        />
      )}
    </section>
  )
}

export default AdminProblemsSection
