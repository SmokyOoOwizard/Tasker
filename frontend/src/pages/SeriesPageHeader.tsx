import { useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { api } from '../api'
import { Dialog } from '../components/Feedback.tsx'
import { IconAlert, IconEdit } from '../components/Icons'
import SeriesResolveDialog, { type SeriesConflictAction } from '../components/SeriesResolveDialog'
import { useToast } from '../components/feedback'
import { useAction } from '../hooks/useAction'
import { useEditLock } from '../hooks/useEditLock'
import { useLoad } from '../hooks/useLoad'
import { useT } from '../i18n'
import { loadProjectHealth, loadSeriesStats } from '../reads'
import type { Series } from '../types'
import '../styles/series-page.css'

const seriesPrefix = /^[A-Za-z0-9]{1,20}$/

/**
 * Native SeriesPageHeader for the task list: prefix, name, task count, next
 * number, conflict entry point, series switcher and series editing. The list
 * below stays the shared TasksPage list, filtered by the route's series id.
 */
export default function SeriesPageHeader({
  projectId,
  series,
  allSeries,
  onChanged,
}: {
  projectId: string
  series: Series
  allSeries: Series[]
  onChanged: () => void
}) {
  const t = useT()
  const toast = useToast()
  const base = `/projects/${projectId}`
  const health = useLoad(() => loadProjectHealth(projectId), [projectId])
  const stats = useLoad(() => loadSeriesStats(projectId, [series.id]), [projectId, series.id])
  const [resolving, setResolving] = useState<SeriesConflictAction | null>(null)
  const [editing, setEditing] = useState(false)
  const refresh = () => {
    onChanged()
    health.reload()
    stats.reload()
  }
  const { busy, error, setError, run } = useAction(refresh)
  const editLock = useEditLock(setError)

  const numberConflicts = health.data?.seriesHealth.numberConflicts.filter((conflict) => conflict.seriesId === series.id) ?? []
  const prefixConflict = health.data?.seriesHealth.prefixConflicts.find((conflict) => conflict.seriesIds.includes(series.id))
  const invalidTasks = health.data?.seriesHealth.tasksWithInvalidSeries ?? 0
  const unreadableFiles = health.data?.seriesHealth.unreadableSeriesFiles ?? 0
  const otherHealth = Boolean(prefixConflict) || invalidTasks > 0 || unreadableFiles > 0
  const stat = stats.data?.[series.id]
  const count = stat?.count ?? 0
  const nextNumber = (stat?.maxNumber ?? 0) + 1

  const openResolve = () => {
    if (!health.data || numberConflicts.length === 0) return
    setError(null)
    setResolving({
      projectId,
      projectName: health.data.projectName,
      seriesId: series.id,
      prefix: series.prefix,
    })
  }

  const startEdit = async () => {
    setError(null)
    const result = await editLock.lock(`${base}/series/${series.id}`)
    if ('cancelled' in result) return
    if (!result.ok) {
      setError(result.problem)
      return
    }
    setEditing(true)
  }

  const closeEdit = () => {
    editLock.unlock()
    setEditing(false)
    setError(null)
  }

  const saveEdit = async (name: string, prefix: string) => {
    const ok = await run(() => api(`${base}/series/${series.id}`, {
      method: 'PATCH',
      body: { name, prefix, version: series.version },
    }))
    if (!ok) return
    toast(t('series.saved'))
    closeEdit()
  }

  return (
    <>
      <header className="series-page-header">
        <div className="series-page-main">
          <span className="series-page-prefix">{series.prefix}</span>
          <div className="series-page-heading">
            <h1 className="series-page-name">{series.name}</h1>
            <div className="series-page-meta">
              <span>{t('count.tasks', count)}</span>
              <span aria-hidden="true">·</span>
              <span>{t('series.nextNumber', `${series.prefix}-${nextNumber}`)}</span>
              {numberConflicts.length > 0 && (
                <>
                  <span aria-hidden="true">·</span>
                  <button type="button" className="series-page-conflicts" onClick={openResolve}>
                    <IconAlert />
                    <span>{t('series.conflicts', numberConflicts.length)}</span>
                  </button>
                </>
              )}
            </div>
          </div>
        </div>
        <div className="series-page-tools">
          <nav className="series-page-switch" aria-label={t('settings.page.series')}>
            {allSeries.map((item) => (
              <Link
                key={item.id}
                to={`${base}/series/${item.id}`}
                className={item.id === series.id ? 'is-current' : undefined}
                aria-current={item.id === series.id ? 'page' : undefined}
                title={t('series.switch', item.name)}
              >
                {item.prefix}
              </Link>
            ))}
          </nav>
          <Link className="series-page-settings-link" to={`${base}/settings/series`}>{t('settings.page.series')}</Link>
          <button type="button" className="button button-secondary button-small series-page-edit" onClick={() => void startEdit()} disabled={busy}>
            <IconEdit />
            <span>{t('series.edit')}</span>
          </button>
        </div>
      </header>
      {otherHealth && health.data && (
        <div className="series-page-health" role="status">
          <span className="series-page-health-icon" aria-hidden="true"><IconAlert /></span>
          <div className="series-page-health-notes">
            {prefixConflict && <p>{t('settings.seriesPrefixConflicts', prefixConflict.prefix)}</p>}
            {invalidTasks > 0 && <p>{t('settings.seriesInvalidTasks', invalidTasks)}</p>}
            {unreadableFiles > 0 && <p>{t('settings.seriesUnreadable', unreadableFiles)}</p>}
          </div>
        </div>
      )}
      {(health.error || stats.error) && (
        <div className="series-page-health is-problem" role="alert">
          <span>{health.error ?? stats.error}</span>
          <button
            type="button"
            className="button button-secondary button-small"
            onClick={() => {
              if (health.error) health.reload()
              if (stats.error) stats.reload()
            }}
          >
            {t('taskList.retry')}
          </button>
        </div>
      )}
      {error && <div className="error-message series-page-error" role="alert">{error}</div>}
      {resolving && (
        <SeriesResolveDialog
          action={resolving}
          onClose={() => setResolving(null)}
          onApplied={(applied) => {
            toast(t('series.resolveDone', applied))
            setResolving(null)
            refresh()
          }}
        />
      )}
      {editing && (
        <SeriesEditDialog
          series={series}
          allSeries={allSeries}
          busy={busy}
          error={error}
          onSave={saveEdit}
          onClose={closeEdit}
        />
      )}
    </>
  )
}

function SeriesEditDialog({
  series,
  allSeries,
  busy,
  error,
  onSave,
  onClose,
}: {
  series: Series
  allSeries: Series[]
  busy: boolean
  error: string | null
  onSave: (name: string, prefix: string) => void
  onClose: () => void
}) {
  const t = useT()
  const [name, setName] = useState(series.name)
  const [prefix, setPrefix] = useState(series.prefix)
  const [problem, setProblem] = useState<string | null>(null)

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (busy) return
    const nextName = name.trim()
    const nextPrefix = prefix.trim()
    if (!nextName) {
      setProblem(t('series.nameRequired'))
      return
    }
    if (!seriesPrefix.test(nextPrefix)) {
      setProblem(t('series.prefixInvalid'))
      return
    }
    if (allSeries.some((item) => item.id !== series.id && item.prefix.toLowerCase() === nextPrefix.toLowerCase())) {
      setProblem(t('series.prefixTaken', nextPrefix))
      return
    }
    setProblem(null)
    onSave(nextName, nextPrefix.toUpperCase())
  }

  const failure = problem ?? error

  return (
    <Dialog
      open
      title={t('series.editTitle')}
      onClose={() => { if (!busy) onClose() }}
      footer={(
        <>
          <button type="button" className="button button-secondary" onClick={onClose} disabled={busy}>
            {t('web.common.cancel')}
          </button>
          <button type="submit" form="series-edit-form" className="button button-primary" disabled={busy}>
            {t('web.common.save')}
          </button>
        </>
      )}
    >
      <form id="series-edit-form" className="series-edit-form" onSubmit={submit}>
        <label className="series-edit-field">
          <span>{t('series.name')}</span>
          <input
            className="input"
            value={name}
            onChange={(event) => { setName(event.target.value); setProblem(null) }}
            disabled={busy}
            autoFocus
          />
        </label>
        <label className="series-edit-field">
          <span>{t('series.prefix')}</span>
          <input
            className="input series-edit-prefix"
            value={prefix}
            onChange={(event) => { setPrefix(event.target.value); setProblem(null) }}
            disabled={busy}
            maxLength={20}
          />
        </label>
        {failure && <div className="error-message" role="alert">{failure}</div>}
      </form>
    </Dialog>
  )
}
