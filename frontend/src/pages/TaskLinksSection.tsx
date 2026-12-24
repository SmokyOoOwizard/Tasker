import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { api } from '../api'
import { IconPlus, IconX } from '../components/Icons'
import { useToast } from '../components/feedback'
import { useTaskEditAction } from '../hooks/useTaskEditAction'
import { useT } from '../i18n'
import { searchTasks, type TaskSearchHit } from '../reads'
import type { FullProjectSettings } from '../reads'
import type { TaskDetail, TaskLinkView } from '../types'
import { reference } from '../taskReferences'
import { originSearch } from '../taskOrigin'
import { useTaskTrail } from '../taskTrailContext'
import TaskLinkStatus from '../components/TaskLinkStatus'

type LinkSide = { id: string; typeId: string; outward: boolean; name: string }

function linkSides(settings: FullProjectSettings): LinkSide[] {
  const sides: LinkSide[] = []
  for (const type of settings.linkTypes) {
    if (type.hierarchical) continue
    sides.push({ id: `${type.id}:out`, typeId: type.id, outward: true, name: type.outwardName || type.name })
    if (!type.isSymmetric && type.inwardName && type.inwardName !== type.outwardName) {
      sides.push({ id: `${type.id}:in`, typeId: type.id, outward: false, name: type.inwardName })
    }
  }
  return sides
}

function TaskLinksSection({ base, task, settings, onChanged }: {
  base: string
  task: TaskDetail
  settings: FullProjectSettings
  onChanged: () => void
}) {
  const t = useT()
  const toast = useToast()
  const { origin } = useTaskTrail()
  const { busy, error, run } = useTaskEditAction(onChanged)
  const taskSearch = originSearch(origin)
  const sides = linkSides(settings)
  const [sideId, setSideId] = useState(() => sides[0]?.id ?? '')
  const side = sides.find((candidate) => candidate.id === sideId) ?? sides[0]
  const typeId = side?.typeId ?? ''
  const [adding, setAdding] = useState(false)
  const inputRef = useRef<HTMLInputElement>(null)
  const [search, setSearch] = useState('')
  const [hits, setHits] = useState<TaskSearchHit[]>([])
  const [searching, setSearching] = useState(false)
  const [searchFailed, setSearchFailed] = useState(false)
  const [target, setTarget] = useState<TaskSearchHit | null>(null)
  const hierarchicalIds = new Set(settings.linkTypes.filter((type) => type.hierarchical).map((type) => type.id))
  const links = task.linkViews.filter((link) => !hierarchicalIds.has(link.typeId))
  const groupNames = Array.from(new Set(links.map((link) => link.name)))
  const connectedIds = new Set(task.linkViews.filter((link) => link.typeId === typeId).map((link) => link.task.id))
  const results = hits.filter((hit) => hit.task.id !== task.id && !connectedIds.has(hit.task.id))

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

  useEffect(() => {
    const onOpen = (event: Event) => {
      setAdding(true)
      const detail = (event as CustomEvent<{ typeId?: string }>).detail
      if (detail?.typeId) setSideId(`${detail.typeId}:out`)
    }
    window.addEventListener('tasker:task-link-form', onOpen)
    return () => window.removeEventListener('tasker:task-link-form', onOpen)
  }, [])

  useEffect(() => {
    if (!adding) return
    const timer = window.setTimeout(() => {
      inputRef.current?.scrollIntoView({ block: 'nearest' })
      inputRef.current?.focus()
    }, 0)
    return () => window.clearTimeout(timer)
  }, [adding])

  const add = async (event: FormEvent) => {
    event.preventDefault()
    if (!side || !target) return
    const sourceId = side.outward ? task.id : target.task.id
    const targetId = side.outward ? target.task.id : task.id
    if (await run((version) => api(`${base}/tasks/${sourceId}/links`, {
      method: 'POST',
      body: { typeId: side.typeId, targetId, ...(side.outward ? { version } : {}) },
    }))) {
      setSearch('')
      setHits([])
      setTarget(null)
      setAdding(false)
      toast(t('taskDetail.link'))
    }
  }

  const remove = async (link: TaskLinkView) => {
    const sourceId = link.direction === 'outward' ? task.id : link.task.id
    const targetId = link.direction === 'outward' ? link.task.id : task.id
    await run((version) => {
      const query = new URLSearchParams({ typeId: link.typeId, targetId })
      if (link.direction === 'outward') query.set('version', version)
      return api(`${base}/tasks/${sourceId}/links?${query.toString()}`, { method: 'DELETE' })
    })
  }

  const removeButton = (link: TaskLinkView) => (
    <button
      type="button"
      className="task-link-remove"
      title={t('taskDetail.remove')}
      aria-label={t('taskDetail.remove')}
      disabled={busy}
      onClick={() => void remove(link)}
    >
      <IconX />
    </button>
  )

  return (
    <section className="task-card-section task-links" aria-labelledby="task-links-title">
      <div className="task-section-head">
        <h2 className="task-section-title" id="task-links-title">{t('taskDetail.links')}</h2>
        {sides.length > 0 && (
          <button type="button" className="task-ghost-button" onClick={() => setAdding((open) => !open)} aria-expanded={adding}>
            <IconPlus />
            {t('taskDetail.link')}
          </button>
        )}
      </div>
      {links.length === 0 && !adding && <p className="task-empty-line">{t('taskDetail.noLinks')}</p>}
      {groupNames.map((name) => (
        <div key={name} className="task-link-group">
          <div className="task-link-group-name">{name}</div>
          <ul className="task-links-list">
            {links.filter((link) => link.name === name).map((link) => (
              <li key={`${link.typeId}:${link.task.id}:${link.direction}`} className="task-link-row">
                <TaskLinkStatus statusId={link.task.statusId} settings={settings} />
                <Link className="task-link-task" to={`${base}/tasks/${link.task.id}${taskSearch}`} title={link.task.title}>
                  <span className="task-link-ref">{reference(link.task.seriesNumbers, settings)}</span>
                  <span className="task-link-title">{link.task.title}</span>
                </Link>
                {removeButton(link)}
              </li>
            ))}
          </ul>
        </div>
      ))}
      {adding && sides.length > 0 && (
        <form className="task-link-add" onSubmit={add}>
          <div className="task-link-fields">
            <select
              className="select"
              value={side?.id ?? ''}
              onChange={(event) => {
                setSideId(event.target.value)
                setTarget(null)
              }}
              aria-label={t('taskDetail.linkType')}
              disabled={busy}
            >
              {sides.map((candidate) => <option key={candidate.id} value={candidate.id}>{candidate.name}</option>)}
            </select>
            <input
              ref={inputRef}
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
          {!searching && !searchFailed && search.trim() && results.length === 0 && <p className="task-card-muted">{t('taskDetail.linkNothing')}</p>}
          {results.length > 0 && !target && (
            <div className="task-link-results" role="listbox" aria-label={t('taskDetail.linkSearch')}>
              {results.slice(0, 6).map((hit) => (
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
          <button className="button button-small task-link-submit" type="submit" disabled={busy || !side || !target}>{t('taskDetail.link')}</button>
        </form>
      )}
      {error && <div className="task-card-error" role="alert">{error}</div>}
    </section>
  )
}

export default TaskLinksSection
