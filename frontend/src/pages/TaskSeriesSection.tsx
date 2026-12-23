import { useState, type FormEvent } from 'react'
import { api } from '../api'
import { IconPlus, IconX } from '../components/Icons'
import { useToast } from '../components/feedback'
import { useAction } from '../hooks/useAction'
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
  const { busy, error, run } = useAction(onChanged)
  const [seriesId, setSeriesId] = useState('')
  const [adding, setAdding] = useState(false)
  const prefixById = new Map(settings.series.map((series) => [series.id, series.prefix]))
  const available = settings.series.filter((series) => !task.seriesNumbers.some((number) => number.seriesId === series.id))

  const add = async (event: FormEvent) => {
    event.preventDefault()
    if (!seriesId) return
    if (await run(() => api(`${base}/tasks/${task.id}/series`, { method: 'POST', body: { seriesId, version: task.version } }))) {
      setSeriesId('')
      setAdding(false)
      toast(t('settings.seriesSaved'))
    }
  }

  const remove = async (seriesIdToRemove: string) => {
    if (await run(() => api(`${base}/tasks/${task.id}/series/${seriesIdToRemove}?version=${encodeURIComponent(task.version)}`, { method: 'DELETE' }))) {
      toast(t('taskDetail.seriesRemove'))
    }
  }

  return (
    <div className="task-property task-series">
      <span className="task-property-label">{t('taskDetail.series')}</span>
      <div className="task-series-value">
        {task.seriesNumbers.map((number) => (
          <span key={number.seriesId} className="task-series-chip">
            <span>{(prefixById.get(number.seriesId) ?? '#') + '-' + number.number}</span>
            <button
              type="button"
              className="task-series-chip-remove"
              title={t('taskDetail.seriesRemove')}
              aria-label={`${t('taskDetail.seriesRemove')}: ${(prefixById.get(number.seriesId) ?? '#') + '-' + number.number}`}
              disabled={busy}
              onClick={() => void remove(number.seriesId)}
            >
              <IconX />
            </button>
          </span>
        ))}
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
