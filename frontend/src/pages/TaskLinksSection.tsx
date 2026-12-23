import { useEffect, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { api } from '../api'
import { IconTrash } from '../components/Icons'
import { useToast } from '../components/feedback'
import { useAction } from '../hooks/useAction'
import { useT } from '../i18n'
import { searchTasks, type TaskSearchHit } from '../reads'
import type { FullProjectSettings } from '../reads'
import type { TaskDetail, TaskLinkView } from '../types'

function reference(numbers: { seriesId: string; number: number }[], settings: FullProjectSettings) {
  const prefixes = new Map(settings.series.map((series) => [series.id, series.prefix]))
  return numbers.map((entry) => `${prefixes.get(entry.seriesId) ?? '#'}-${entry.number}`).join(' ')
}

function TaskLinksSection({ base, task, settings, onChanged }: {
  base: string
  task: TaskDetail
  settings: FullProjectSettings
  onChanged: () => void
}) {
  const t = useT()
  const toast = useToast()
  const { busy, error, run } = useAction(onChanged)
  const [typeId, setTypeId] = useState(settings.linkTypes[0]?.id ?? '')
  const [search, setSearch] = useState('')
  const [hits, setHits] = useState<TaskSearchHit[]>([])
  const [searching, setSearching] = useState(false)
  const [searchFailed, setSearchFailed] = useState(false)
  const [target, setTarget] = useState<TaskSearchHit | null>(null)

  useEffect(() => {
    const needle = search.trim()
    if (!needle) return
    const timer = window.setTimeout(() => {
      setSearching(true)
      searchTasks(task.projectId, needle, 12)
        .then((rows) => {
          setHits(rows.filter((hit) => hit.task.id !== task.id))
          setSearchFailed(false)
        })
        .catch(() => {
          setHits([])
          setSearchFailed(true)
        })
        .finally(() => setSearching(false))
    }, 180)
    return () => window.clearTimeout(timer)
  }, [search, task.projectId, task.id])

  const add = async (event: FormEvent) => {
    event.preventDefault()
    if (!typeId || !target) return
    if (await run(() => api(`${base}/tasks/${task.id}/links`, { method: 'POST', body: { typeId, targetId: target.task.id } }))) {
      setSearch('')
      setHits([])
      setTarget(null)
      toast(t('taskDetail.link'))
    }
  }

  const remove = async (link: TaskLinkView) => {
    const sourceId = link.direction === 'outward' ? task.id : link.task.id
    const targetId = link.direction === 'outward' ? link.task.id : task.id
    const query = new URLSearchParams({ typeId: link.typeId, targetId })
    await run(() => api(`${base}/tasks/${sourceId}/links?${query.toString()}`, { method: 'DELETE' }))
  }

  return (
    <section className="task-card-section task-links" aria-labelledby="task-links-title">
      <h2 className="task-section-title" id="task-links-title">{t('taskDetail.links')}</h2>
      {task.linkViews.length > 0 && (
        <ul className="task-links-list">
          {task.linkViews.map((link) => (
            <li key={`${link.typeId}:${link.task.id}:${link.direction}`} className="task-link-row">
              <span className="task-link-name">{link.name}</span>
              <Link className="task-link-task" to={`${base}/tasks/${link.task.id}`} title={link.task.title}>
                <span className="task-link-ref">{reference(link.task.seriesNumbers, settings)}</span>
                <span>{link.task.title}</span>
              </Link>
              <button
                type="button"
                className="task-card-icon-button is-danger"
                title={t('taskDetail.remove')}
                aria-label={t('taskDetail.remove')}
                disabled={busy}
                onClick={() => void remove(link)}
              >
                <IconTrash />
              </button>
            </li>
          ))}
        </ul>
      )}
      {settings.linkTypes.length > 0 && (
        <form className="task-link-add" onSubmit={add}>
          <div className="task-link-fields">
            <select className="select" value={typeId} onChange={(event) => setTypeId(event.target.value)} aria-label={t('taskDetail.linkType')} disabled={busy}>
              {settings.linkTypes.map((type) => <option key={type.id} value={type.id}>{type.name}</option>)}
            </select>
            <input
              className="input"
              value={search}
              onChange={(event) => {
                setSearch(event.target.value)
                setTarget(null)
                setHits([])
                setSearchFailed(false)
              }}
              placeholder={t('taskDetail.linkSearch')}
              aria-label={t('taskDetail.linkSearch')}
              disabled={busy}
            />
          </div>
          {searching && <p className="task-card-muted">{t('palette.searching')}</p>}
          {searchFailed && <p className="task-card-error" role="alert">{t('palette.searchFailed')}</p>}
          {!searching && !searchFailed && search.trim() && hits.length === 0 && <p className="task-card-muted">{t('taskDetail.linkNothing')}</p>}
          {hits.length > 0 && !target && (
            <div className="task-link-results" role="listbox" aria-label={t('taskDetail.linkSearch')}>
              {hits.slice(0, 6).map((hit) => (
                <button key={hit.task.id} type="button" className="task-link-result" onClick={() => { setTarget(hit); setHits([]); setSearch(hit.task.title) }}>
                  <span className="task-link-ref">{reference(hit.task.seriesNumbers, settings)}</span>
                  <span>{hit.task.title}</span>
                </button>
              ))}
            </div>
          )}
          {target && (
            <p className="task-link-target">
              <span>{target.task.title}</span>
              <button type="button" className="task-link-target-clear" onClick={() => { setTarget(null); setSearch('') }}>{t('web.common.cancel')}</button>
            </p>
          )}
          <button className="button button-small task-link-submit" type="submit" disabled={busy || !typeId || !target}>{t('taskDetail.link')}</button>
        </form>
      )}
      {error && <div className="task-card-error" role="alert">{error}</div>}
    </section>
  )
}

export default TaskLinksSection
