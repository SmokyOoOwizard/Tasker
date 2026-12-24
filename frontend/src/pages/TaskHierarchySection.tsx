import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router'
import type { User } from '../auth'
import { api } from '../api'
import { Dialog } from '../components/Feedback.tsx'
import { IconPlus, IconX } from '../components/Icons'
import { useConfirm, useToast } from '../components/feedback'
import { useAction } from '../hooks/useAction'
import { useTaskEditAction } from '../hooks/useTaskEditAction'
import { useT } from '../i18n'
import { searchTasks, type TaskSearchHit } from '../reads'
import type { FullProjectSettings } from '../reads'
import type { TaskDetail, TaskLinkView } from '../types'
import { reference } from '../taskReferences'
import { originSearch } from '../taskOrigin'
import { useTaskTrail } from '../taskTrailContext'
import TaskLinkStatus from '../components/TaskLinkStatus'
import { isDoneStatus } from '../components/StatusGlyph'
import NewTaskForm, { type NewTaskInput } from './TaskCreateForm'
import '../styles/tasks.css'

function TaskHierarchySection({ base, task, settings, onChanged, people, currentUserId, catalogLabel }: {
  base: string
  task: TaskDetail
  settings: FullProjectSettings
  onChanged: () => void
  people: User[]
  currentUserId?: string
  catalogLabel: string
}) {
  const t = useT()
  const toast = useToast()
  const confirm = useConfirm()
  const { origin } = useTaskTrail()
  const taskSearch = originSearch(origin)
  const { busy, error, run } = useTaskEditAction(onChanged)
  const createAction = useAction(onChanged)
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
  const [createOpen, setCreateOpen] = useState(false)
  const [createDirty, setCreateDirty] = useState(false)
  const createClosingRef = useRef(false)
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
      ? await run((version) => api(`${base}/tasks/${task.id}/links`, {
          method: 'POST',
          body: { typeId: hierarchical.id, targetId: hit.task.id, version },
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

  const openCreateSubtask = () => {
    if (!hierarchical) return
    createAction.setError(null)
    setCreateDirty(false)
    setCreateOpen(true)
    setMode(null)
    setSearch('')
    setHits([])
    setSearchFailed(false)
  }

  const createSubtask = async (input: NewTaskInput) => {
    if (!hierarchical) return false
    const result = await createAction.runWithResult(() => api<TaskDetail>(`${base}/tasks`, {
      method: 'POST',
      body: {
        title: input.title,
        ...(input.description ? { description: input.description } : {}),
        typeId: input.typeId,
        ...(input.statusId ? { statusId: input.statusId } : {}),
        ...(input.fieldValues.length > 0 ? { fields: { values: input.fieldValues } } : {}),
        ...(input.seriesIds.length > 0 ? { seriesIds: input.seriesIds } : {}),
        // The new task is the child: an inward link means "this task is part of the current one".
        links: [{ typeId: hierarchical.id, taskId: task.id, direction: 'inward' }],
      },
    }))
    if (!result.ok) return false
    setCreateDirty(false)
    setCreateOpen(false)
    const createdReference = reference(result.value.seriesNumbers, settings) || `#${result.value.id.slice(0, 8)}`
    toast(t('taskCreate.created', createdReference))
    return true
  }

  const requestCloseCreate = async () => {
    if (createClosingRef.current) return
    createClosingRef.current = true
    try {
      if (createDirty) {
        const discard = await confirm({
          title: t('taskCreate.discardTitle'),
          description: t('taskCreate.discardMessage'),
          confirmLabel: t('taskCreate.discard'),
          cancelLabel: t('taskCreate.keepEditing'),
          danger: true,
        })
        if (!discard) return
      }
      setCreateDirty(false)
      setCreateOpen(false)
    } finally {
      createClosingRef.current = false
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

  const row = (link: TaskLinkView) => (
    <li key={`${link.typeId}:${link.task.id}:${link.direction}`} className="task-link-row">
      <TaskLinkStatus statusId={link.task.statusId} settings={settings} />
      <Link className="task-link-task" to={`${base}/tasks/${link.task.id}${taskSearch}`} title={link.task.title}>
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
          {(hits.length > 0 || mode === 'subtask') && (
            <div className="task-link-results" role="listbox" aria-label={t('taskDetail.linkSearch')}>
              {mode === 'subtask' && (
                <button type="button" className="task-link-result task-hierarchy-create" onClick={openCreateSubtask}>
                  <IconPlus />
                  <span>{t('taskCreate.newSubtask')}</span>
                </button>
              )}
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
      <Dialog open={createOpen} title={t('taskCreate.title')} onClose={requestCloseCreate} wide>
        <NewTaskForm
          types={settings.taskTypes}
          fields={settings.fields}
          settings={settings}
          projectId={task.projectId}
          series={settings.series}
          people={people}
          currentUserId={currentUserId}
          catalogLabel={catalogLabel}
          busy={createAction.busy}
          error={createAction.error}
          onCreate={createSubtask}
          onCancel={requestCloseCreate}
          onDirtyChange={setCreateDirty}
          idPrefix="task-subtask-field"
        />
      </Dialog>
    </section>
  )
}

export default TaskHierarchySection
