import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router'
import { api } from '../api'
import { IconPlus, IconX } from '../components/Icons'
import { useToast } from '../components/feedback'
import { useAction } from '../hooks/useAction'
import { useT } from '../i18n'
import { searchTasks, type TaskSearchHit } from '../reads'
import type { FullProjectSettings } from '../reads'
import type { TaskDetail, TaskLinkView } from '../types'
import { reference } from '../taskReferences'
import TaskLinkStatus from '../components/TaskLinkStatus'
import { isDoneStatus } from '../components/StatusGlyph'

function TaskHierarchySection({ base, task, settings, onChanged }: {
  base: string
  task: TaskDetail
  settings: FullProjectSettings
  onChanged: () => void
}) {
  const t = useT()
  const toast = useToast()
  const { busy, error, run } = useAction(onChanged)
  const hierarchical = settings.linkTypes.find((type) => type.hierarchical)
  const hierarchicalIds = new Set(settings.linkTypes.filter((type) => type.hierarchical).map((type) => type.id))
  const hierarchyLinks = task.linkViews.filter((link) => hierarchicalIds.has(link.typeId))
  const parents = hierarchyLinks.filter((link) => link.direction === 'inward')
  const children = hierarchyLinks.filter((link) => link.direction === 'outward')
  const doneChildren = children.filter((link) => isDoneStatus(
    settings.statuses.find((status) => status.id === link.task.statusId),
    settings,
  )).length
  const [mode, setMode] = useState<'parent' | 'subtask' | null>(null)
  const [search, setSearch] = useState('')
  const [hits, setHits] = useState<TaskSearchHit[]>([])
  const [searching, setSearching] = useState(false)
  const [searchFailed, setSearchFailed] = useState(false)
  const inputRef = useRef<HTMLInputElement>(null)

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
      const mode = (event as CustomEvent<{ mode?: 'parent' | 'subtask' }>).detail?.mode ?? 'parent'
      setMode(mode)
      setSearch('')
      setHits([])
      setSearchFailed(false)
    }
    window.addEventListener('tasker:task-hierarchy-form', onOpen)
    return () => window.removeEventListener('tasker:task-hierarchy-form', onOpen)
  }, [])

  useEffect(() => {
    if (!mode) return
    const timer = window.setTimeout(() => {
      document.querySelector('.task-hierarchy')?.scrollIntoView({ block: 'nearest' })
      inputRef.current?.focus()
    }, 0)
    return () => window.clearTimeout(timer)
  }, [mode])

  const openMode = (next: 'parent' | 'subtask') => {
    setMode((current) => current === next ? null : next)
    setSearch('')
    setHits([])
    setSearchFailed(false)
  }

  const connect = async (hit: TaskSearchHit) => {
    if (!mode || !hierarchical) return
    const ok = mode === 'subtask'
      ? await run(() => api(`${base}/tasks/${task.id}/links`, {
          method: 'POST',
          body: { typeId: hierarchical.id, targetId: hit.task.id },
        }))
      : await run(() => api(`${base}/tasks/${hit.task.id}/links`, {
          method: 'POST',
          body: { typeId: hierarchical.id, targetId: task.id },
        }))
    if (ok) {
      setMode(null)
      setSearch('')
      setHits([])
      toast(t('taskDetail.link'))
    }
  }

  const remove = async (link: TaskLinkView) => {
    const sourceId = link.direction === 'outward' ? task.id : link.task.id
    const targetId = link.direction === 'outward' ? link.task.id : task.id
    const query = new URLSearchParams({ typeId: link.typeId, targetId })
    await run(() => api(`${base}/tasks/${sourceId}/links?${query.toString()}`, { method: 'DELETE' }))
  }

  const row = (link: TaskLinkView) => (
    <li key={`${link.typeId}:${link.task.id}:${link.direction}`} className="task-link-row">
      <TaskLinkStatus statusId={link.task.statusId} settings={settings} />
      <Link className="task-link-task" to={`${base}/tasks/${link.task.id}`} title={link.task.title}>
        <span className="task-link-ref">{reference(link.task.seriesNumbers, settings)}</span>
        <span className="task-link-title">{link.task.title}</span>
      </Link>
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
    </li>
  )

  return (
    <section className="task-card-section task-hierarchy" aria-labelledby="task-hierarchy-title">
      <div className="task-section-head">
        <h2 className="task-section-title" id="task-hierarchy-title">{t('taskDetail.hierarchy')}</h2>
        {hierarchical && (
          <div className="task-section-actions">
            <button type="button" className="task-ghost-button" onClick={() => openMode('parent')} aria-expanded={mode === 'parent'}>
              <IconPlus />{t('taskDetail.parent')}
            </button>
            <button type="button" className="task-ghost-button" onClick={() => openMode('subtask')} aria-expanded={mode === 'subtask'}>
              <IconPlus />{t('taskDetail.subtask')}
            </button>
          </div>
        )}
      </div>
      {parents.length === 0 && children.length === 0 && !mode && <p className="task-empty-line">{t('taskDetail.noHierarchy')}</p>}
      {parents.length > 0 && (
        <div className="task-link-group">
          <div className="task-link-group-name">{t('taskDetail.partOf')}</div>
          <ul className="task-links-list">{parents.map(row)}</ul>
        </div>
      )}
      {children.length > 0 && (
        <div className="task-link-group">
          <div className="task-hierarchy-progress">
            <span>{t('taskDetail.includes')}</span>
            <div
              className="task-hierarchy-progress-bar"
              role="progressbar"
              aria-label={t('taskDetail.progress', doneChildren, children.length)}
              aria-valuemin={0}
              aria-valuemax={children.length}
              aria-valuenow={doneChildren}
            >
              <span style={{ width: `${children.length > 0 ? (doneChildren / children.length) * 100 : 0}%` }} />
            </div>
            <span className="task-hierarchy-progress-label">{t('taskDetail.progress', doneChildren, children.length)}</span>
          </div>
          <ul className="task-links-list">{children.map(row)}</ul>
        </div>
      )}
      {mode && hierarchical && (
        <div className="task-link-add task-hierarchy-add">
          <input
            ref={inputRef}
            className="input task-hierarchy-input"
            value={search}
            onChange={(event) => {
              setSearch(event.target.value)
              setHits([])
              setSearchFailed(false)
            }}
            placeholder={t('taskDetail.linkSearch')}
            aria-label={t('taskDetail.linkSearch')}
            disabled={busy}
          />
          {searching && <p className="task-card-muted">{t('palette.searching')}</p>}
          {searchFailed && <p className="task-card-error" role="alert">{t('palette.searchFailed')}</p>}
          {!searching && !searchFailed && search.trim() && hits.length === 0 && <p className="task-card-muted">{t('taskDetail.linkNothing')}</p>}
          {hits.length > 0 && (
            <div className="task-link-results" role="listbox" aria-label={t('taskDetail.linkSearch')}>
              {hits.slice(0, 6).map((hit) => (
                <button key={hit.task.id} type="button" className="task-link-result" onClick={() => void connect(hit)}>
                  <span className="task-link-ref">{reference(hit.task.seriesNumbers, settings)}</span>
                  <span>{hit.task.title}</span>
                </button>
              ))}
            </div>
          )}
        </div>
      )}
      {error && <div className="task-card-error" role="alert">{error}</div>}
    </section>
  )
}

export default TaskHierarchySection
