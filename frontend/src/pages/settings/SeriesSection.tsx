import { useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { api } from '../../api'
import { IconAlert, IconCheck, IconEdit, IconTrash } from '../../components/Icons'
import { LockBadge } from '../../components/LockBadge'
import SeriesResolveDialog, { type SeriesConflictAction } from '../../components/SeriesResolveDialog'
import { useConfirm, useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { EmptyState, IconButton } from '../../components/ui'
import { useAction } from '../../hooks/useAction'
import { useEditLock } from '../../hooks/useEditLock'
import { useLoad } from '../../hooks/useLoad'
import { useT } from '../../i18n'
import { loadProjectHealth, loadSeriesStats, type FullProjectSettings, type WorkspaceHealth } from '../../reads'
import type { LockIndex, Series } from '../../types'
import '../../styles/settings-extra.css'

const seriesPrefix = /^[A-Za-z0-9]{1,20}$/

function SeriesHealthBlock({ health, onResolve }: {
  health: WorkspaceHealth
  onResolve: (seriesId: string, prefix: string) => void
}) {
  const t = useT()
  const { numberConflicts, prefixConflicts, tasksWithInvalidSeries, unreadableSeriesFiles } = health.seriesHealth
  const clean = numberConflicts.length === 0 && prefixConflicts.length === 0 && tasksWithInvalidSeries === 0 && unreadableSeriesFiles === 0
  const conflictSeries = [...new Set(numberConflicts.map((conflict) => conflict.seriesId))]
    .sort((a, b) => (health.seriesPrefixes[a] ?? '').localeCompare(health.seriesPrefixes[b] ?? ''))

  return (
    <div className={clean ? 'settings-series-health' : 'settings-series-health is-problem'}>
      {clean ? (
        <div className="settings-series-health-row settings-series-health-clean" role="status">
          <IconCheck />
          <span>{t('settings.seriesHealthClean')}</span>
        </div>
      ) : (
        <>
          {numberConflicts.length > 0 && (
            <>
              <div className="settings-series-health-row settings-series-health-title">
                <IconAlert />
                <span>{t('settings.seriesConflicts', numberConflicts.length)}</span>
              </div>
              <ul className="settings-series-conflicts">
                {numberConflicts.map((conflict) => (
                  <li key={`${conflict.seriesId}:${conflict.number}`} className="settings-series-conflict-row">
                    <code className="settings-code">{`${health.seriesPrefixes[conflict.seriesId] ?? ''}-${conflict.number}`}</code>
                    <span className="settings-series-conflict-count">{t('count.tasks', conflict.taskIds.length)}</span>
                  </li>
                ))}
              </ul>
              {conflictSeries.length > 0 && (
                <div className="settings-series-health-actions">
                  {conflictSeries.map((seriesId) => (
                    <button
                      key={seriesId}
                      type="button"
                      className="button button-secondary button-small"
                      onClick={() => onResolve(seriesId, health.seriesPrefixes[seriesId] ?? '')}
                    >
                      {t('settings.seriesResolve', health.seriesPrefixes[seriesId] ?? '')}
                    </button>
                  ))}
                </div>
              )}
            </>
          )}
          {prefixConflicts.length > 0 && (
            <p className="settings-series-health-note">
              {t('settings.seriesPrefixConflicts', prefixConflicts.map((conflict) => conflict.prefix).join(', '))}
            </p>
          )}
          {tasksWithInvalidSeries > 0 && (
            <p className="settings-series-health-note">
              {t('settings.seriesInvalidTasks', tasksWithInvalidSeries)}
            </p>
          )}
          {unreadableSeriesFiles > 0 && (
            <p className="settings-series-health-note">
              {t('settings.seriesUnreadable', unreadableSeriesFiles)}
            </p>
          )}
        </>
      )}
    </div>
  )
}

function SeriesSection({ projectId, base, settings, reload, locks }: {
  projectId: string
  base: string
  settings: FullProjectSettings
  reload: () => void
  locks: LockIndex
}) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const health = useLoad(() => loadProjectHealth(projectId), [projectId])
  const stats = useLoad(
    () => loadSeriesStats(projectId, settings.series.map((series) => series.id)),
    [projectId, settings.series.map((series) => series.id)],
  )
  const refresh = () => {
    reload()
    health.reload()
    stats.reload()
  }
  const { busy, error, usages, setError, run } = useAction(refresh)
  const editLock = useEditLock(setError)
  const [name, setName] = useState('')
  const [prefix, setPrefix] = useState('')
  const [editing, setEditing] = useState<Series | null>(null)
  const [resolving, setResolving] = useState<SeriesConflictAction | null>(null)

  const validate = (nextName: string, nextPrefix: string, exceptId?: string) => {
    if (!nextName.trim()) return t('settings.seriesNameRequired')
    if (!seriesPrefix.test(nextPrefix.trim())) return t('settings.seriesPrefixInvalid')
    const duplicate = settings.series.some((item) => item.id !== exceptId && item.prefix.toLowerCase() === nextPrefix.trim().toLowerCase())
    return duplicate ? t('settings.seriesPrefixTaken', nextPrefix.trim()) : null
  }

  const add = async (event: FormEvent) => {
    event.preventDefault()
    const problem = validate(name, prefix)
    if (problem) { setError(problem); return }
    if (await run(() => api(`${base}/series`, { method: 'POST', body: { name: name.trim(), prefix: prefix.trim().toUpperCase() } }))) {
      setName('')
      setPrefix('')
      toast(t('settings.seriesSaved'))
    }
  }

  const remove = async (series: Series) => {
    const count = stats.data?.[series.id]?.count ?? 0
    const ok = await ask({
      title: t('settings.seriesDeleteTitle'),
      description: t('settings.seriesDeleteBody', series.prefix, count),
      confirmLabel: t('web.common.delete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!ok) return
    if (await run(() => api(`${base}/series/${series.id}?version=${encodeURIComponent(series.version)}`, { method: 'DELETE' }))) {
      toast(t('settings.seriesDeleted'))
    }
  }

  const startEdit = async (series: Series) => {
    const result = await editLock.lock(`${base}/series/${series.id}`)
    if ('cancelled' in result) return
    if (!result.ok) {
      setEditing(null)
      setError(result.problem)
    } else setEditing(series)
  }

  const stopEdit = () => {
    editLock.unlock()
    setEditing(null)
  }

  const openResolve = (seriesId: string, prefix: string) => {
    if (!health.data) return
    setResolving({ projectId, projectName: health.data.projectName, seriesId, prefix })
  }

  return (
    <section className="settings-section" aria-labelledby="series-section-title">
      <h2 className="settings-section-title" id="series-section-title">{t('settings.page.series')}</h2>
      <p className="settings-lead">{t('settings.seriesLead')}</p>
      {health.data && <SeriesHealthBlock health={health.data} onResolve={openResolve} />}
      {health.error && <div className="error-message" role="alert">{health.error}</div>}
      {settings.series.length === 0 ? (
        <EmptyState>{t('web.settings.seriesEmpty')}</EmptyState>
      ) : (
        <ul className="item-list">
          {settings.series.map((series) => {
            const other = locks.byOther('series', series.id)
            const tasksLink = `${base}/tasks?series=${series.id}`
            return (
              <li key={series.id} className={editing?.id === series.id ? 'item-row item-row-editor' : 'item-row'}>
                {editing?.id === series.id ? (
                  <SeriesEditForm
                    series={series}
                    busy={busy}
                    onCancel={stopEdit}
                    onSave={async (nextName, nextPrefix) => {
                      const problem = validate(nextName, nextPrefix, series.id)
                      if (problem) { setError(problem); return false }
                      const ok = await run(() => api(`${base}/series/${series.id}`, {
                        method: 'PATCH',
                        body: { name: nextName.trim(), prefix: nextPrefix.trim().toUpperCase(), version: series.version },
                      }))
                      if (ok) { toast(t('settings.seriesSaved')); stopEdit() }
                      return ok
                    }}
                  />
                ) : (
                  <>
                    <Link className="settings-series-open" to={tasksLink} title={t('settings.seriesOpen')}>
                      <span className="item-name">{series.name}</span>
                      <code className="settings-code">{series.prefix}</code>
                    </Link>
                    {other && <LockBadge lock={other} />}
                    <Link className="item-meta settings-series-meta settings-series-count" to={tasksLink} title={t('settings.seriesOpen')}>
                      {t('settings.seriesMeta', stats.data?.[series.id]?.count ?? 0, stats.data?.[series.id] ? stats.data[series.id].maxNumber + 1 : 1)}
                    </Link>
                    <span className="item-actions settings-series-actions">
                      <IconButton title={t('web.common.edit')} disabled={!!other} onClick={() => startEdit(series)}><IconEdit /></IconButton>
                      <IconButton title={t('web.common.delete')} danger disabled={busy || !!other} onClick={() => remove(series)}><IconTrash /></IconButton>
                    </span>
                  </>
                )}
              </li>
            )
          })}
        </ul>
      )}
      {error && <div className="error-message" role="alert">{error}</div>}
      <UsagesList usages={usages} />
      <form className="settings-add-form" onSubmit={add} aria-busy={busy || undefined}>
        <input className="input" value={name} onChange={(event) => setName(event.target.value)} placeholder={t('settings.seriesName')} aria-label={t('settings.seriesName')} />
        <input className="input settings-prefix-input" value={prefix} onChange={(event) => setPrefix(event.target.value)} placeholder={t('settings.seriesPrefix')} aria-label={t('settings.seriesPrefix')} maxLength={20} />
        <button className="button" type="submit" disabled={busy || !name.trim() || !prefix.trim()}>{t('web.common.add')}</button>
      </form>
      {resolving && (
        <SeriesResolveDialog
          action={resolving}
          onClose={() => setResolving(null)}
          onApplied={(count) => {
            toast(t('series.resolveDone', count))
            setResolving(null)
            refresh()
          }}
        />
      )}
    </section>
  )
}

function SeriesEditForm({ series, busy, onSave, onCancel }: {
  series: Series
  busy: boolean
  onSave: (name: string, prefix: string) => Promise<boolean>
  onCancel: () => void
}) {
  const t = useT()
  const [name, setName] = useState(series.name)
  const [prefix, setPrefix] = useState(series.prefix)
  return (
    <form className="settings-edit-form" onSubmit={(event) => { event.preventDefault(); void onSave(name, prefix) }} onKeyDown={(event) => event.key === 'Escape' && onCancel()}>
      <input className="input" value={name} onChange={(event) => setName(event.target.value)} placeholder={t('settings.seriesName')} aria-label={t('settings.seriesName')} autoFocus />
      <input className="input settings-prefix-input" value={prefix} onChange={(event) => setPrefix(event.target.value)} placeholder={t('settings.seriesPrefix')} aria-label={t('settings.seriesPrefix')} maxLength={20} />
      <button className="button button-small" type="submit" disabled={busy || !name.trim() || !prefix.trim()}>{t('web.common.save')}</button>
      <button className="button button-secondary button-small" type="button" onClick={onCancel}>{t('web.common.cancel')}</button>
    </form>
  )
}

export default SeriesSection
