import { useState, type FormEvent } from 'react'
import { api } from '../api'
import { IconX } from '../components/Icons'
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
  const prefixById = new Map(settings.series.map((series) => [series.id, series.prefix]))
  const available = settings.series.filter((series) => !task.seriesNumbers.some((number) => number.seriesId === series.id))

  const add = async (event: FormEvent) => {
    event.preventDefault()
    if (!seriesId) return
    if (await run(() => api(`${base}/tasks/${task.id}/series`, { method: 'POST', body: { seriesId, version: task.version } }))) {
      setSeriesId('')
      toast(t('settings.seriesSaved'))
    }
  }

  const remove = async (seriesIdToRemove: string) => {
    if (await run(() => api(`${base}/tasks/${task.id}/series/${seriesIdToRemove}?version=${encodeURIComponent(task.version)}`, { method: 'DELETE' }))) {
      toast(t('taskDetail.seriesRemove'))
    }
  }

  return (
    <section className="task-card-section task-series" aria-labelledby="task-series-title">
      <h2 className="task-section-title" id="task-series-title">{t('taskDetail.series')}</h2>
      {task.seriesNumbers.length === 0 ? (
        <p className="task-card-muted">—</p>
      ) : (
        <ul className="task-series-list">
          {task.seriesNumbers.map((number) => (
            <li key={number.seriesId} className="task-series-row">
              <span className="task-series-ref">{(prefixById.get(number.seriesId) ?? '#') + '-' + number.number}</span>
              <span className="task-series-name">{settings.series.find((series) => series.id === number.seriesId)?.name ?? ''}</span>
              <button
                type="button"
                className="task-card-icon-button"
                title={t('taskDetail.seriesRemove')}
                aria-label={t('taskDetail.seriesRemove')}
                disabled={busy}
                onClick={() => void remove(number.seriesId)}
              >
                <IconX />
              </button>
            </li>
          ))}
        </ul>
      )}
      {available.length > 0 && (
        <form className="task-series-add" onSubmit={add}>
          <select className="select" value={seriesId} onChange={(event) => setSeriesId(event.target.value)} aria-label={t('taskDetail.seriesAdd')} disabled={busy}>
            <option value="">{t('taskDetail.seriesAdd')}</option>
            {available.map((series) => <option key={series.id} value={series.id}>{series.name} · {series.prefix}</option>)}
          </select>
          <button className="button button-small" type="submit" disabled={busy || !seriesId}>{t('web.common.add')}</button>
        </form>
      )}
      {error && <div className="task-card-error" role="alert">{error}</div>}
    </section>
  )
}

export default TaskSeriesSection
