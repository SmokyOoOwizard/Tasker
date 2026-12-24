import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import { createPortal } from 'react-dom'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { useSession } from '../auth'
import type { User } from '../auth'
import { api } from '../api'
import { Dialog } from '../components/Feedback.tsx'
import { IconArrowDown, IconArrowUp, IconPlus, IconSearch, IconX } from '../components/Icons'
import { LockBadge } from '../components/LockBadge'
import QueryInput from '../components/QueryInput'
import StatusGlyph from '../components/StatusGlyph'
import PersonCombobox from '../components/PersonCombobox'
import { EmptyState, ErrorState, LoadingState } from '../components/ui'
import { useT, useLocale } from '../i18n'
import { useAction } from '../hooks/useAction'
import { useLoad } from '../hooks/useLoad'
import { useLocks } from '../hooks/useLocks'
import { loadPersonPeople, loadProjectSettings, loadSeries, loadTaskTree, loadTasks } from '../reads'
import type { FieldDefinition, TaskListItem, TaskType } from '../types'
import { isDesktop, workspaceBase } from '../workspace'
import { loadTaskView, saveTaskView } from '../taskViewState'
import TaskPeekDialog from './TaskPeekDialog'
import '../styles/forms.css'
import '../styles/settings.css'
import '../styles/task-fields.css'
import '../styles/tasks.css'

const pageSize = 50

type PersonFieldDefinition = FieldDefinition & { required: boolean }
type NewTaskFieldValue = { fieldId: string; values: string[] }
type SortKey = { key: string; descending: boolean }
type TaskListView = 'groups' | 'flat' | 'tree'

const builtInSortKeys = ['status', 'type', 'title', 'created', 'updated', 'series'] as const
const tagColors = ['#5b8def', '#2fa36b', '#a06de8', '#c78b2e', '#cf6575', '#2d9da7']

function sortString(sort: SortKey[]): string {
  return sort.map((item) => `${item.descending ? '-' : ''}${item.key}`).join(',')
}

function tagColor(text: string): string {
  let hash = 0
  for (let index = 0; index < text.length; index += 1) hash = (hash * 31 + text.charCodeAt(index)) | 0
  return tagColors[Math.abs(hash) % tagColors.length]
}

function cycleSort(current: SortKey[], key: string): SortKey[] {
  const index = current.findIndex((item) => item.key === key)
  if (index < 0) return [...current, { key, descending: false }]
  if (!current[index].descending) return current.map((item, i) => (i === index ? { ...item, descending: true } : item))
  return current.filter((item) => item.key !== key)
}

function toggleSortDirection(current: SortKey[], key: string): SortKey[] {
  return current.map((item) => (item.key === key ? { ...item, descending: !item.descending } : item))
}

function TasksPage() {
  const t = useT()
  const locale = useLocale()
  const { projectId } = useParams()
  const [searchParams, setSearchParams] = useSearchParams()
  const navigate = useNavigate()
  const base = `/projects/${projectId}`
  const newTaskRequested = searchParams.get('new') === '1'
  const [savedInitialView] = useState(() => loadTaskView(workspaceBase, projectId!))
  const [shown, setShown] = useState(pageSize)
  const [queryInput, setQueryInput] = useState(savedInitialView?.queryInput ?? '')
  const [query, setQuery] = useState(savedInitialView?.query ?? '')
  const [sort, setSort] = useState<SortKey[]>(savedInitialView?.sort ?? [])
  const [view, setView] = useState<TaskListView>(savedInitialView?.view ?? 'groups')
  const [viewProjectId, setViewProjectId] = useState(projectId)
  const [createOpen, setCreateOpen] = useState(false)
  const [sortOpen, setSortOpen] = useState(false)
  const [sortSearch, setSortSearch] = useState('')
  const [collapsed, setCollapsed] = useState<Set<string>>(new Set())
  const [actionsRoot, setActionsRoot] = useState<HTMLElement | null>(null)
  const [selectedTaskId, setSelectedTaskId] = useState<string | null>(null)
  const [peekTaskId, setPeekTaskId] = useState<string | null>(null)
  const [statusPickTaskId, setStatusPickTaskId] = useState<string | null>(null)
  const sortBoxRef = useRef<HTMLDivElement>(null)
  const queryInputRef = useRef<HTMLInputElement>(null)
  const locks = useLocks(projectId!)
  const me = useSession()?.user

  const settings = useLoad(() => loadProjectSettings(projectId!), [projectId])
  const people = useLoad(() => loadPersonPeople(projectId!), [projectId])
  const series = useLoad(() => loadSeries(projectId!), [projectId])
  const sortValue = sortString(sort)

  useEffect(() => {
    // Resetting the page-local view state when the project route changes is intentional.
    const saved = loadTaskView(workspaceBase, projectId!)
    // oxlint-disable-next-line react/set-state-in-effect
    setShown(pageSize)
    setQueryInput(saved?.queryInput ?? '')
    setQuery(saved?.query ?? '')
    setSort(saved?.sort ?? [])
    setView(saved?.view ?? 'groups')
    setViewProjectId(projectId)
    setCreateOpen(false)
    setSortOpen(false)
    setCollapsed(new Set())
  }, [projectId])

  useEffect(() => {
    const timer = window.setTimeout(() => {
      setQuery(queryInput.trim())
    }, 250)
    return () => window.clearTimeout(timer)
  }, [queryInput])

  useEffect(() => {
    if (viewProjectId !== projectId) return
    saveTaskView(workspaceBase, projectId!, { queryInput, query, sort, view })
  }, [queryInput, query, sort, view, projectId, viewProjectId])

  useEffect(() => {
    // A new query, sort or view starts a new page.
    // oxlint-disable-next-line react/set-state-in-effect
    setShown(pageSize)
  }, [query, sortValue, view])

  useEffect(() => {
    // The topbar action slot is owned by Layout and exists after its first commit.
    // oxlint-disable-next-line react/set-state-in-effect
    setActionsRoot(document.getElementById('app-topbar-actions'))
  }, [])

  useEffect(() => {
    if (!sortOpen) return
    const close = (event: PointerEvent) => {
      if (sortBoxRef.current && !sortBoxRef.current.contains(event.target as Node)) setSortOpen(false)
    }
    document.addEventListener('pointerdown', close)
    return () => document.removeEventListener('pointerdown', close)
  }, [sortOpen])

  useEffect(() => {
    if (!newTaskRequested) return
    // The palette "Create task" command arrives as a URL flag and opens the dialog once.
    // oxlint-disable-next-line react/set-state-in-effect
    setCreateOpen(true)
    setSearchParams((current) => {
      const next = new URLSearchParams(current)
      next.delete('new')
      return next
    }, { replace: true })
  }, [newTaskRequested, setSearchParams])

  const data = settings.data
  const statusIdsKey = data?.statuses.map((status) => status.id).join(',') ?? ''

  const tasks = useLoad(async () => {
    const request = { query: query || undefined, sort: sortValue || undefined }
    if (view === 'tree') {
      const page = await loadTaskTree(projectId!, 0, shown, request)
      return { items: page.data, total: page.totalCount }
    }
    if (view === 'groups' && data && data.statuses.length > 0) {
      const byStatus = await Promise.all(data.statuses.map(async (status) => {
        const items: TaskListItem[] = []
        let totalCount = 0
        do {
          const page = await loadTasks(projectId!, items.length, 200, { ...request, statusIds: [status.id] })
          items.push(...page.data)
          totalCount = page.totalCount
          if (page.data.length === 0) break
        } while (items.length < totalCount)
        return items
      }))
      const all = byStatus.flat()
      return { items: all, total: all.length }
    }
    const items: TaskListItem[] = []
    let total = 0
    do {
      const page = await loadTasks(projectId!, items.length, Math.max(1, Math.min(200, shown - items.length)), request)
      items.push(...page.data)
      total = page.totalCount
      if (page.data.length === 0) break
    } while (items.length < Math.min(shown, total))
    return { items, total }
  }, [projectId, shown, query, sortValue, view, statusIdsKey])

  const reload = () => {
    tasks.reload()
    settings.reload()
    people.reload()
    series.reload()
  }
  const { busy, error, run } = useAction(reload)

  const loadError = settings.error
  const allItems = useMemo(() => tasks.data?.items ?? [], [tasks.data])
  const effectiveSelectedId = allItems.some((task) => task.id === selectedTaskId)
    ? selectedTaskId
    : (allItems[0]?.id ?? null)

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.defaultPrevented) return
      const target = event.target as HTMLElement | null
      const typing = target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT' || target.isContentEditable)
      const interactive = Boolean(target && typeof target.closest === 'function' && target.closest('button, a, input, textarea, select, [contenteditable="true"]') !== null)
      const mod = event.metaKey || event.ctrlKey
      if (mod && event.altKey && ['1', '2', '3'].includes(event.key)) {
        event.preventDefault()
        setView(event.key === '1' ? 'groups' : event.key === '2' ? 'flat' : 'tree')
        return
      }
      if (mod && !event.altKey && !event.shiftKey && event.key.toLowerCase() === 'n') {
        event.preventDefault()
        setCreateOpen(true)
        return
      }
      if (!mod && !event.altKey && event.key === '/' && !typing) {
        event.preventDefault()
        queryInputRef.current?.focus()
        return
      }
      if (document.querySelector('.dialog-panel') || typing || interactive || mod || event.altKey) return
      const selected = allItems.find((task) => task.id === effectiveSelectedId)
      const key = event.key.toLowerCase()
      if ((key === 'j' || key === 'k') && allItems.length > 0) {
        event.preventDefault()
        const currentIndex = allItems.findIndex((task) => task.id === effectiveSelectedId)
        const nextIndex = key === 'j'
          ? (currentIndex < 0 ? 0 : Math.min(currentIndex + 1, allItems.length - 1))
          : (currentIndex < 0 ? 0 : Math.max(currentIndex - 1, 0))
        setSelectedTaskId(allItems[nextIndex].id)
        return
      }
      if (key === 'enter' && selected) {
        event.preventDefault()
        navigate(`${base}/tasks/${selected.id}`)
        return
      }
      if (event.code === 'Space' && selected) {
        event.preventDefault()
        setPeekTaskId(selected.id)
        return
      }
      if (key === 's' && selected && !event.shiftKey) {
        event.preventDefault()
        setStatusPickTaskId(selected.id)
        return
      }
      if (key === 'escape' && peekTaskId) {
        event.preventDefault()
        setPeekTaskId(null)
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [allItems, effectiveSelectedId, peekTaskId, base, navigate])

  useEffect(() => {
    if (!effectiveSelectedId) return
    document.querySelector('.tasks-row.is-selected')?.scrollIntoView({ block: 'nearest' })
  }, [effectiveSelectedId])

  if (!data) {
    return (
      <div className="page tasks-page">
        {loadError ? <ErrorState message={loadError} /> : <LoadingState />}
      </div>
    )
  }

  const typeById = new Map(data.taskTypes.map((item) => [item.id, item]))
  const setById = new Map(data.statusSets.map((item) => [item.id, item]))
  const statusById = new Map(data.statuses.map((item) => [item.id, item]))
  const fieldById = new Map(data.fields.map((field) => [field.id, field]))
  const enumById = new Map((data.enums ?? []).map((item) => [item.id, item]))
  const seriesById = new Map((series.data ?? []).map((item) => [item.id, item]))
  const peopleById = new Map((people.data ?? []).map((person) => [person.id, person]))
  const statusesOf = (typeId: string) =>
    (setById.get(typeById.get(typeId)?.statusSetId ?? '')?.statusIds ?? []).flatMap((id) => statusById.get(id) ?? [])

  const create = async (title: string, typeId: string, fieldValues: NewTaskFieldValue[]) => {
    const ok = await run(() =>
      api(`${base}/tasks`, {
        method: 'POST',
        body: { title, typeId, ...(fieldValues.length > 0 ? { fields: { values: fieldValues } } : {}) },
      }),
    )
    if (ok) setCreateOpen(false)
    return ok
  }

  const changeStatus = (task: TaskListItem, statusId: string) =>
    run(() => api(`${base}/tasks/${task.id}`, { method: 'PATCH', body: { statusId, version: task.version } }))

  const removeSort = (key: string) => setSort((current) => current.filter((item) => item.key !== key))
  const sortLocked = /\|\s*sort\b/i.test(query)
  const result = tasks.data
  const items = result?.items ?? []
  const total = result?.total
  const statusPickTask = items.find((task) => task.id === statusPickTaskId)
  const showEmptyQuery = Boolean(query || sortValue)

  const currentSortLabel = (key: string) =>
    (builtInSortKeys as readonly string[]).includes(key)
      ? t((`taskList.sort.${key === 'created' ? 'created' : key === 'updated' ? 'updated' : key}`) as 'taskList.sort.status')
      : key

  const sortSearchText = sortSearch.trim().toLowerCase()
  const allSortKeys = [...builtInSortKeys, ...(data?.fields.map((field) => field.name).filter((name) => /^[\p{L}\p{N}]+$/u.test(name)) ?? [])]
  const visibleSortKeys = allSortKeys.filter((key) => !sortSearchText || currentSortLabel(key).toLowerCase().includes(sortSearchText) || key.toLowerCase().includes(sortSearchText))

  const reference = (task: TaskListItem) => {
    if (task.seriesNumbers.length === 0) return '—'
    return task.seriesNumbers
      .map((entry) => {
        const prefix = seriesById.get(entry.seriesId)?.prefix
        return prefix ? `${prefix}-${entry.number}` : `#${entry.number}`
      })
      .join(' ')
  }

  const tagsFor = (task: TaskListItem) => {
    const values: { text: string; label: string; key: string }[] = []
    for (const field of task.fields) {
      const definition = field.own ?? fieldById.get(field.fieldId)
      const label = definition?.name ?? ''
      for (const value of field.values) {
        if (!value) continue
        let text = value
        if (definition?.type === 'person') text = peopleById.get(value)?.username ?? value
        else if (definition?.type === 'enum') text = enumById.get(definition.enumId ?? '')?.values.find((item) => item.id === value)?.name ?? value
        values.push({ text, label, key: `${field.fieldId}:${value}` })
      }
    }
    return { shown: values.slice(0, 3), extra: Math.max(0, values.length - 3) }
  }

  const toggleGroup = (statusId: string) => {
    setCollapsed((current) => {
      const next = new Set(current)
      if (next.has(statusId)) next.delete(statusId)
      else next.add(statusId)
      return next
    })
  }

  const renderRow = (task: TaskListItem, index: number) => {
    const selected = task.id === effectiveSelectedId
    const other = locks.byOther('task', task.id)
    const status = statusById.get(task.statusId)
    const typeName = typeById.get(task.typeId)?.name ?? '—'
    const statuses = statusesOf(task.typeId)
    const tags = tagsFor(task)
    const depth = view === 'tree' ? (task.depth ?? 0) : 0
    return (
      <div
        className={selected ? 'tasks-row is-selected' : 'tasks-row'}
        key={`${task.id}:${index}`}
        data-task-id={task.id}
        style={{ paddingLeft: 20 + depth * 18 }}
        onClick={(event) => {
          const target = event.target as HTMLElement
          if (target.closest('a, select, button, label')) return
          setSelectedTaskId(task.id)
        }}
      >
        <label className="tasks-status-toggle" title={status?.name ?? undefined}>
          <StatusGlyph status={status} settings={data} typeId={task.typeId} size={12} />
          <select
            value={task.statusId}
            disabled={busy || !!other}
            aria-label={t('taskList.statusTitle', status?.name ?? '')}
            onChange={(event) => changeStatus(task, event.target.value)}
          >
            {statuses.map((entry) => (
              <option key={entry.id} value={entry.id}>
                {entry.name}
              </option>
            ))}
          </select>
        </label>
        <span className="tasks-row-ref">{reference(task)}</span>
        <span className="tasks-row-title-wrap">
          <Link className="tasks-row-title" to={`${base}/tasks/${task.id}`} title={task.title}>
            {task.title}
          </Link>
          {task.repeated && <span className="tasks-row-repeated" title={t('taskList.repeatedHint')}>{t('taskList.repeated')}</span>}
          {other && <LockBadge lock={other} />}
        </span>
        <span className="tasks-row-tags">
          {tags.shown.map((tag) => (
            <span
              className="tasks-tag"
              key={tag.key}
              title={tag.label}
              style={{ color: tagColor(tag.label || tag.text), background: `color-mix(in srgb, ${tagColor(tag.label || tag.text)} 15%, transparent)` }}
            >
              {tag.text}
            </span>
          ))}
          {tags.extra > 0 && <span className="tasks-tag tasks-tag-more">+{tags.extra}</span>}
        </span>
        <span className="tasks-row-date" title={typeName}>{new Date(task.updatedAt).toLocaleDateString(locale, { day: 'numeric', month: 'short' })}</span>
      </div>
    )
  }

  const orderedStatuses = Array.from(new Set(data.statusSets.flatMap((set) => set.statusIds)))
    .map((id) => statusById.get(id))
    .filter((status): status is NonNullable<typeof status> => Boolean(status))
  const grouped = orderedStatuses
    .map((status) => ({ status, items: items.filter((task) => task.statusId === status.id) }))
    .filter((group) => group.items.length > 0)

  return (
    <div className="page tasks-page">
      {data.taskTypes.length === 0 ? (
        <div className="tasks-setup">
          <p>
            {t('web.tasks.setupBefore')}
            <Link to={`${base}/settings`}>{t('web.tasks.setupLink')}</Link>.
          </p>
        </div>
      ) : (
        <>
          {actionsRoot && createPortal(
          <div className="tasks-top-actions">
            <button type="button" className="tasks-action-button" onClick={() => setCreateOpen(true)}>
              <IconPlus />
              {t('taskCreate.action')}
            </button>
            <div className="tasks-sort-control" ref={sortBoxRef}>
              <button
                type="button"
                className={`tasks-action-button${sortOpen ? ' is-open' : ''}`}
                onClick={() => { setSortOpen((open) => !open); setSortSearch('') }}
                disabled={sortLocked}
                title={sortLocked ? t('taskList.querySortLocked') : t('taskList.sort')}
              >
                <IconArrowUp />
                {t('taskList.sort')}
              </button>
              {sortOpen && (
                <div className="tasks-sort-popover" role="dialog" aria-label={t('taskList.sort')}>
                  <p className="tasks-sort-hint">{t('taskList.sort.hint')}</p>
                  <input
                    className="tasks-sort-search"
                    value={sortSearch}
                    onChange={(event) => setSortSearch(event.target.value)}
                    placeholder={t('taskList.sort.search')}
                    aria-label={t('taskList.sort.search')}
                    autoFocus
                  />
                  <div className="tasks-sort-divider" />
                  <div className="tasks-sort-options">
                    {visibleSortKeys.map((key) => {
                      const index = sort.findIndex((item) => item.key === key)
                      const active = index >= 0
                      return (
                        <button
                          key={key}
                          type="button"
                          className={`tasks-sort-option${active ? ' is-active' : ''}`}
                          onClick={() => setSort((current) => cycleSort(current, key))}
                        >
                          <span className="tasks-sort-option-icon" aria-hidden="true">
                            {active ? (sort[index].descending ? <IconArrowDown /> : <IconArrowUp />) : null}
                          </span>
                          <span>{currentSortLabel(key)}</span>
                          {active && sort.length > 1 && <span className="tasks-sort-option-index">{index + 1}</span>}
                        </button>
                      )
                    })}
                  </div>
                  {sort.length > 0 && (
                    <button type="button" className="tasks-sort-reset" onClick={() => setSort([])}>
                      {t('taskList.sort.reset')}
                    </button>
                  )}
                </div>
              )}
            </div>
            <div className="tasks-view-switch" role="group" aria-label={t('taskList.view')}>
              {(['groups', 'flat', 'tree'] as const).map((mode) => (
                <button
                  key={mode}
                  type="button"
                  className={view === mode ? 'is-active' : undefined}
                  aria-pressed={view === mode}
                  onClick={() => setView(mode)}
                >
                  {t(`taskList.view.${mode}`)}
                </button>
              ))}
            </div>
          </div>,
          actionsRoot,
          )}

          <div className="tasks-querybar">
            <label className="tasks-querybox">
              <span className="tasks-query-icon" aria-hidden="true"><IconSearch /></span>
              <QueryInput
                inputRef={queryInputRef}
                value={queryInput}
                onChange={setQueryInput}
                onApply={() => {
                  setQuery(queryInput.trim())
                  setShown(pageSize)
                }}
              />
            </label>
            {!sortLocked && sort.length > 0 && (
              <div className="tasks-sort-pills">
                {sort.map((item) => (
                  <span className="tasks-sort-pill" key={item.key}>
                    <button
                      type="button"
                      className="tasks-sort-pill-main"
                      onClick={() => setSort((current) => toggleSortDirection(current, item.key))}
                      title={t('taskList.sort.toggle')}
                    >
                      {item.descending ? <IconArrowDown /> : <IconArrowUp />}
                      {currentSortLabel(item.key)}
                    </button>
                    <button
                      type="button"
                      className="tasks-sort-pill-remove"
                      onClick={() => removeSort(item.key)}
                      aria-label={t('taskList.sort.remove')}
                      title={t('taskList.sort.remove')}
                    >
                      <IconX />
                    </button>
                  </span>
                ))}
              </div>
            )}
            {total !== undefined && <span className="tasks-found">{t('taskList.found', total)}</span>}
          </div>

          {error && <div className="error-message" role="alert">{error}</div>}

          {tasks.error ? (
            <ErrorState message={query ? t('taskList.queryError', tasks.error) : t('taskList.loadFailed', tasks.error)}>
              <button type="button" className="button button-secondary" onClick={() => tasks.reload()}>
                {t('taskList.retry')}
              </button>
            </ErrorState>
          ) : !result ? (
            <div className="tasks-state"><LoadingState /></div>
          ) : items.length === 0 ? (
            <EmptyState>{showEmptyQuery ? t('taskList.empty') : t('taskList.emptyProject')}</EmptyState>
          ) : view === 'groups' ? (
            <div className="tasks-list">
              {grouped.map((group) => {
                const closed = collapsed.has(group.status.id)
                return (
                  <section className="tasks-group" key={group.status.id}>
                    <button
                      type="button"
                      className="tasks-group-header"
                      aria-expanded={!closed}
                      onClick={() => toggleGroup(group.status.id)}
                    >
                      <span className={`tasks-group-chevron${closed ? ' is-closed' : ''}`} aria-hidden="true">⌄</span>
                      <StatusGlyph status={group.status} settings={data} size={12} />
                      <span className="tasks-group-name">{group.status.name}</span>
                      <span className="tasks-group-count">{group.items.length}</span>
                    </button>
                    {!closed && group.items.map(renderRow)}
                  </section>
                )
              })}
            </div>
          ) : (
            <div className="tasks-list">{items.map(renderRow)}</div>
          )}

          {result && items.length > 0 && view !== 'groups' && (
            <div className="tasks-pager">
              {total !== undefined && total > pageSize && (
                <span>{t('taskList.pagination.loaded', items.length, total)}</span>
              )}
              {total !== undefined && items.length < total && (
                <button type="button" className="button button-secondary" onClick={() => setShown(shown + pageSize)}>
                  {t('taskList.pagination.loadMore')}
                </button>
              )}
            </div>
          )}

          <Dialog open={createOpen} title={t('taskCreate.action')} onClose={() => setCreateOpen(false)}>
            <NewTaskForm
              types={data.taskTypes}
              fields={data.fields}
              people={people.data ?? []}
              currentUserId={me?.id}
              catalogLabel={isDesktop ? t('web.person.localUsers') : t('web.person.members')}
              busy={busy}
              error={error}
              onCreate={create}
              onCancel={() => setCreateOpen(false)}
            />
          </Dialog>
          {peekTaskId && data && (
            <TaskPeekDialog
              projectId={projectId!}
              taskId={peekTaskId}
              title={t('shortcuts.listPeek')}
              settings={data}
              onClose={() => setPeekTaskId(null)}
            />
          )}
          {statusPickTask && (
            <Dialog
              open
              title={t('taskDetail.status')}
              onClose={() => setStatusPickTaskId(null)}
              footer={<button type="button" className="button button-secondary" onClick={() => setStatusPickTaskId(null)}>{t('web.common.cancel')}</button>}
            >
              <div className="tasks-status-picker">
                {statusesOf(statusPickTask.typeId).map((status) => (
                  <button
                    key={status.id}
                    type="button"
                    className={status.id === statusPickTask.statusId ? 'tasks-status-pick is-current' : 'tasks-status-pick'}
                    disabled={busy}
                    onClick={() => {
                      void changeStatus(statusPickTask, status.id).then((ok) => {
                        if (ok) setStatusPickTaskId(null)
                      })
                    }}
                  >
                    <StatusGlyph status={status} settings={data} typeId={statusPickTask.typeId} size={14} />
                    <span>{status.name}</span>
                  </button>
                ))}
              </div>
            </Dialog>
          )}
        </>
      )}
    </div>
  )
}

function NewTaskForm({
  types,
  fields,
  people,
  currentUserId,
  catalogLabel,
  busy,
  error,
  onCreate,
  onCancel,
}: {
  types: TaskType[]
  fields: FieldDefinition[]
  people: User[]
  currentUserId?: string
  catalogLabel: string
  busy: boolean
  error: string | null
  onCreate: (title: string, typeId: string, fieldValues: NewTaskFieldValue[]) => Promise<boolean>
  onCancel: () => void
}) {
  const t = useT()
  const [title, setTitle] = useState('')
  const [typeId, setTypeId] = useState(types[0].id)
  const [values, setValues] = useState<Record<string, string[]>>({})
  const [attempted, setAttempted] = useState(false)

  const selectedType = types.find((item) => item.id === typeId)
  const personFields: PersonFieldDefinition[] = (selectedType?.fields ?? [])
    .map((entry) => {
      const definition = fields.find((field) => field.id === entry.fieldId)
      return definition?.type === 'person' ? { ...definition, required: entry.required } : undefined
    })
    .filter((field): field is PersonFieldDefinition => field !== undefined)

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setAttempted(true)
    if (!title.trim()) return
    if (personFields.some((field) => field.required && (values[field.id]?.length ?? 0) === 0)) return
    const fieldValues = personFields
      .map((field) => ({ fieldId: field.id, values: values[field.id] ?? [] }))
      .filter((field) => field.values.length > 0)
    await onCreate(title.trim(), typeId, fieldValues)
  }

  return (
    <form className="task-create-form tasks-create-dialog" onSubmit={submit}>
      <label className="tasks-dialog-field">
        <span>{t('web.tasks.newPlaceholder')}</span>
        <input
          className="input tasks-create-title"
          placeholder={t('web.tasks.newPlaceholder')}
          value={title}
          onChange={(event) => setTitle(event.target.value)}
          disabled={busy}
          autoFocus
        />
      </label>
      <label className="tasks-dialog-field">
        <span>{t('web.tasks.typeTitle')}</span>
        <select
          className="input select tasks-create-type"
          value={typeId}
          onChange={(event) => {
            setTypeId(event.target.value)
            setValues({})
            setAttempted(false)
          }}
          disabled={busy}
        >
          {types.map((item) => (
            <option key={item.id} value={item.id}>{item.name}</option>
          ))}
        </select>
      </label>
      {personFields.length > 0 && (
        <div className="task-create-fields">
          {personFields.map((field) => {
            const fieldError = attempted && field.required && (values[field.id]?.length ?? 0) === 0
              ? t('web.person.required', field.name)
              : undefined
            return (
              <div className="task-create-field" key={field.id}>
                <span className="task-field-label">
                  {field.name}
                  {field.required && <span className="task-field-required"> *</span>}
                </span>
                <PersonCombobox
                  fieldName={field.name}
                  values={values[field.id] ?? []}
                  options={people}
                  multiple={field.multiple}
                  required={field.required}
                  invalid={!!fieldError}
                  disabled={busy}
                  currentUserId={currentUserId}
                  catalogLabel={catalogLabel}
                  onChange={(next) => setValues((previous) => ({ ...previous, [field.id]: next }))}
                />
                {fieldError && <div className="task-field-error">{fieldError}</div>}
              </div>
            )
          })}
        </div>
      )}
      {error && <div className="error-message" role="alert">{error}</div>}
      <div className="dialog-footer">
        <button type="button" className="button button-secondary" onClick={onCancel} disabled={busy}>
          {t('web.common.cancel')}
        </button>
        <button className="button button-primary" type="submit" disabled={busy || !title.trim()}>
          {t('web.common.create')}
        </button>
      </div>
    </form>
  )
}

export default TasksPage
