import { useEffect, useRef, useState, type FormEvent, type KeyboardEvent as ReactKeyboardEvent } from 'react'
import { api } from '../api'
import { IconPlus } from '../components/Icons'
import { useToast } from '../components/feedback'
import { useTaskEditAction } from '../hooks/useTaskEditAction'
import { useT } from '../i18n'
import type { FullProjectSettings } from '../reads'
import type { TaskDetail } from '../types'

function TaskSeriesSection({ base, task, settings, onChanged }: {
  base: string
  task: TaskDetail
  settings: FullProjectSettings
  onChanged: () => void
}) {
  const t = useT()
  const toast = useToast()
  const { busy, error, run } = useTaskEditAction(onChanged)
  const [seriesId, setSeriesId] = useState('')
  const [adding, setAdding] = useState(false)
  const [openSeriesId, setOpenSeriesId] = useState<string | null>(null)
  const [number, setNumber] = useState('')
  const popoverRef = useRef<HTMLSpanElement>(null)
  const prefixById = new Map(settings.series.map((series) => [series.id, series.prefix]))
  const available = settings.series.filter((series) => !task.seriesNumbers.some((number) => number.seriesId === series.id))

  useEffect(() => {
    if (!openSeriesId) return
    const onPointerDown = (event: MouseEvent) => {
      if (popoverRef.current && !popoverRef.current.contains(event.target as Node)) {
        setOpenSeriesId(null)
      }
    }
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setOpenSeriesId(null)
    }
    document.addEventListener('mousedown', onPointerDown)
    document.addEventListener('keydown', onKeyDown)
    return () => {
      document.removeEventListener('mousedown', onPointerDown)
      document.removeEventListener('keydown', onKeyDown)
    }
  }, [openSeriesId])

  const add = async (event: FormEvent) => {
    event.preventDefault()
    if (!seriesId) return
    if (await run((version) => api(`${base}/tasks/${task.id}/series`, { method: 'POST', body: { seriesId, version } }))) {
      setSeriesId('')
      setAdding(false)
      toast(t('settings.seriesSaved'))
    }
  }

  const remove = async (seriesIdToRemove: string) => {
    if (await run(
      (version) => api(`${base}/tasks/${task.id}/series/${seriesIdToRemove}?version=${encodeURIComponent(version)}`, { method: 'DELETE' }),
      { onDiscard: () => setOpenSeriesId(null) },
    )) {
      setOpenSeriesId(null)
      toast(t('taskDetail.seriesRemove'))
    }
  }

  const renumber = async (seriesIdToRenumber: string, to: number | null) => {
    if (busy) return
    if (await run((version) => api(`${base}/tasks/${task.id}/series/${seriesIdToRenumber}/renumber`, {
      method: 'POST',
      body: { to, version },
    }), { onDiscard: () => setOpenSeriesId(null) })) {
      setOpenSeriesId(null)
      toast(t('settings.seriesSaved'))
    }
  }

  const targetNumber = /^\d+$/.test(number.trim()) ? Number(number.trim()) : null

  const toggleNumber = (entry: { seriesId: string; number: number }) => {
    if (openSeriesId === entry.seriesId) {
      setOpenSeriesId(null)
      return
    }
    setOpenSeriesId(entry.seriesId)
    setNumber(String(entry.number))
  }

  return (
    <div className="task-property task-series">
      <span className="task-property-label">{t('taskDetail.series')}</span>
      <div className="task-series-value">
        {task.seriesNumbers.map((entry) => {
          const prefix = prefixById.get(entry.seriesId) ?? '#'
          const reference = `${prefix}-${entry.number}`
          const open = openSeriesId === entry.seriesId
          const series = settings.series.find((candidate) => candidate.id === entry.seriesId)
          const seriesName = series?.name ?? prefix
          const canApply = targetNumber !== null && targetNumber >= 1 && targetNumber !== entry.number
          return (
            <span
              key={entry.seriesId}
              ref={open ? popoverRef : undefined}
              className="task-series-chip-wrap"
            >
              <button
                type="button"
                className="task-series-chip"
                onClick={() => toggleNumber(entry)}
                title={t('taskDetail.seriesNumber', seriesName)}
                aria-haspopup="dialog"
                aria-expanded={open}
                disabled={busy}
              >
                {reference}
              </button>
              {open && (
                <form
                  className="task-series-popover"
                  role="dialog"
                  aria-label={t('taskDetail.seriesNumber', seriesName)}
                  onSubmit={(event) => {
                    event.preventDefault()
                    if (canApply) void renumber(entry.seriesId, targetNumber)
                  }}
                >
                  <label className="task-series-popover-label" htmlFor={`task-series-number-${entry.seriesId}`}>
                    {t('taskDetail.seriesNumber', seriesName)}
                  </label>
                  <input
                    id={`task-series-number-${entry.seriesId}`}
                    className="input task-series-number-input"
                    value={number}
                    onChange={(event) => setNumber(event.target.value)}
                    onKeyDown={(event: ReactKeyboardEvent<HTMLInputElement>) => {
                      if (event.key === 'Escape') setOpenSeriesId(null)
                    }}
                    inputMode="numeric"
                    autoComplete="off"
                    autoFocus
                    disabled={busy}
                  />
                  <div className="task-series-popover-actions">
                    <button
                      type="button"
                      className="button button-secondary button-small"
                      onClick={() => void renumber(entry.seriesId, null)}
                      disabled={busy}
                    >
                      {t('taskDetail.seriesNext')}
                    </button>
                    <button
                      type="submit"
                      className="button button-small"
                      disabled={busy || !canApply}
                    >
                      {t('taskDetail.seriesApply')}
                    </button>
                  </div>
                  <hr className="task-series-popover-divider" />
                  <button
                    type="button"
                    className="task-series-popover-remove"
                    onClick={() => void remove(entry.seriesId)}
                    disabled={busy}
                  >
                    {t('taskDetail.seriesRemove')}
                  </button>
                </form>
              )}
            </span>
          )
        })}
        <button type="button" className="task-series-add-toggle" onClick={() => setAdding((open) => !open)} title={t('taskDetail.seriesAdd')} aria-label={t('taskDetail.seriesAdd')} aria-expanded={adding} disabled={available.length === 0}>
          <IconPlus />
        </button>
      </div>
      {adding && available.length > 0 && (
        <form className="task-series-add" onSubmit={add}>
          <select className="select" value={seriesId} onChange={(event) => setSeriesId(event.target.value)} aria-label={t('taskDetail.seriesAdd')} disabled={busy}>
            <option value="">{t('taskDetail.seriesAdd')}</option>
            {available.map((series) => <option key={series.id} value={series.id}>{series.name} · {series.prefix}</option>)}
          </select>
          <button className="button button-small" type="submit" disabled={busy || !seriesId}>{t('web.common.add')}</button>
        </form>
      )}
      {error && <div className="task-card-error" role="alert">{error}</div>}
    </div>
  )
}

export default TaskSeriesSection
