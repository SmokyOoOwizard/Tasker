import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import { createPortal } from 'react-dom'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { ApiError, useSession } from '../auth'
import type { User } from '../auth'
import { api } from '../api'
import { Dialog } from '../components/Feedback.tsx'
import { IconArrowDown, IconArrowUp, IconChevronDown, IconPlus, IconSearch, IconX } from '../components/Icons'
import { LockBadge } from '../components/LockBadge'
import QueryInput from '../components/QueryInput'
import StatusGlyph from '../components/StatusGlyph'
import PersonCombobox from '../components/PersonCombobox'
import { useConfirm } from '../components/feedback'
import { EmptyState, ErrorState, LoadingState } from '../components/ui'
import { errorText } from '../errors'
import { useT, useLocale } from '../i18n'
import { useAction } from '../hooks/useAction'
import { useLoad } from '../hooks/useLoad'
import { useLocks } from '../hooks/useLocks'
import { loadPersonPeople, loadProjectSettings, loadSeries, loadTaskQueryAnalysis, loadTaskTree, loadTasks } from '../reads'
import type { FieldDefinition, ProjectSettings, TaskListItem, TaskQueryIssue, TaskQuerySuggestion, TaskType } from '../types'
import { isDesktop, workspaceBase } from '../workspace'
import { loadTaskListContext, loadTaskView, saveTaskListContext, saveTaskView } from '../taskViewState'
import TaskPeekDialog from './TaskPeekDialog'
import { TaskFieldInputs } from './TaskFieldEditor'
import '../styles/forms.css'
import '../styles/settings.css'
import '../styles/task-fields.css'
import '../styles/tasks.css'

const pageSize = 50

type NewTaskFieldValue = { fieldId: string; values: string[] }
type NewTaskInput = {
  title: string
  description: string
  typeId: string
  statusId: string
  fieldValues: NewTaskFieldValue[]
}
type SortKey = { key: string; descending: boolean }
type TaskListView = 'groups' | 'flat' | 'tree'
type TaskListData = { items: TaskListItem[]; total: number; topLevelCount: number }

const builtInSortKeys = ['status', 'type', 'title', 'created', 'updated', 'series'] as const
const NATIVE_TAG_COLORS = ['#8993a4', '#2684ff', '#f5a623', '#de350b', '#9b59b6', '#36b37e', '#e0568a', '#17a2b8']

function sortString(sort: SortKey[]): string {
  return sort.map((item) => `${item.descending ? '-' : ''}${item.key}`).join(',')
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

function toggleCollapsed(current: Set<string>, id: string): Set<string> {
  const next = new Set(current)
  if (next.has(id)) next.delete(id)
  else next.add(id)
  return next
}

/**
 * The server returns tree rows depth-first. Rows below a collapsed node have a
 * greater depth until the next row at the same or a shallower level.
 */
function visibleTreeItems(items: TaskListItem[], collapsed: Set<string>): TaskListItem[] {
  const visible: TaskListItem[] = []
  const hiddenDepths: number[] = []
  for (const item of items) {
    const depth = item.depth ?? 0
    while (hiddenDepths.length > 0 && hiddenDepths[hiddenDepths.length - 1] >= depth) hiddenDepths.pop()
    if (hiddenDepths.length > 0) continue
    visible.push(item)
    if ((item.treeChildCount ?? 0) > 0 && collapsed.has(item.id)) hiddenDepths.push(depth)
  }
  return visible
}

function queryIssueText(issue: TaskQueryIssue): string {
  const params = Object.fromEntries(issue.params.map((param) => [param.name, param.value]))
  return errorText(new ApiError(400, issue.message, issue.code, params))
}

function statusOptionsFor(settings: ProjectSettings, typeId: string) {
  const type = settings.taskTypes.find((item) => item.id === typeId)
  const statusSet = settings.statusSets.find((item) => item.id === type?.statusSetId)
  return (statusSet?.statusIds ?? []).flatMap((id) => settings.statuses.find((status) => status.id === id) ?? [])
}

function normalizedFieldValues(values: string[] | undefined): string[] {
  return (values ?? []).map((value) => value.trim()).filter(Boolean)
}

function fieldValuesInvalid(field: FieldDefinition, values: string[]): boolean {
  if (values.length === 0) return false
  if (field.type === 'int') return values.some((value) => !/^[+-]?\d+$/.test(value))
  if (field.type === 'float') return values.some((value) => !/^[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?$/.test(value))
  return false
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
  const [createDirty, setCreateDirty] = useState(false)
  const [sortOpen, setSortOpen] = useState(false)
  const [sortSearch, setSortSearch] = useState('')
  const [collapsedGroups, setCollapsedGroups] = useState<Set<string>>(() => new Set(savedInitialView?.collapsedGroups ?? []))
  const [collapsedTree, setCollapsedTree] = useState<Set<string>>(() => new Set(savedInitialView?.collapsedTree ?? []))
  const [queryIssues, setQueryIssues] = useState<TaskQueryIssue[]>([])
  const [queryHints, setQueryHints] = useState<TaskQuerySuggestion[]>([])
  const [queryCursor, setQueryCursor] = useState<number | null>(null)
  const [queryHasSort, setQueryHasSort] = useState(() => /\|\s*sort\b/i.test(savedInitialView?.query ?? ''))
  const [actionsRoot, setActionsRoot] = useState<HTMLElement | null>(null)
  const [selectedTaskId, setSelectedTaskId] = useState<string | null>(() => loadTaskListContext(workspaceBase, projectId!).selectedTaskId)
  const [peekTaskId, setPeekTaskId] = useState<string | null>(null)
  const [statusPickTaskId, setStatusPickTaskId] = useState<string | null>(null)
  const sortBoxRef = useRef<HTMLDivElement>(null)
  const queryInputRef = useRef<HTMLInputElement>(null)
  const pagerRef = useRef<HTMLDivElement>(null)
  const queryAnalysisRequest = useRef(0)
  const createClosingRef = useRef(false)
  const restoredListContext = useRef(false)
  const contextAtMount = useRef(loadTaskListContext(workspaceBase, projectId!))
  const locks = useLocks(projectId!)
  const me = useSession()?.user
  const confirm = useConfirm()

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
    setCreateDirty(false)
    createClosingRef.current = false
    setCollapsedGroups(new Set(saved?.collapsedGroups ?? []))
    setCollapsedTree(new Set(saved?.collapsedTree ?? []))
    setQueryIssues([])
    setQueryHints([])
    setQueryCursor(null)
    setQueryHasSort(/\|\s*sort\b/i.test(saved?.query ?? ''))
    contextAtMount.current = loadTaskListContext(workspaceBase, projectId!)
    setSelectedTaskId(contextAtMount.current.selectedTaskId)
    restoredListContext.current = false
    queryAnalysisRequest.current += 1
  }, [projectId])

  const analyzeQuery = useCallback((text: string, cursor: number) => {
    const request = ++queryAnalysisRequest.current
    void loadTaskQueryAnalysis(projectId!, text, cursor).then(
      (report) => {
        if (request !== queryAnalysisRequest.current) return
        setQueryIssues(report.errors)
        setQueryHints(report.suggestions)
        if (report.valid) {
          setQuery(text.trim())
          setQueryHasSort(report.hasSort)
        }
      },
      (failure: unknown) => {
        if (request !== queryAnalysisRequest.current) return
        setQueryIssues([{ code: 'analysis.unavailable', message: errorText(failure), params: [], start: 0, end: text.length }])
        setQueryHints([])
      },
    )
  }, [projectId])

  useEffect(() => {
    const request = ++queryAnalysisRequest.current
    if (!queryInput.trim()) {
      // oxlint-disable-next-line react/set-state-in-effect
      setQueryIssues([])
      setQueryHints([])
      setQueryHasSort(false)
      setQuery('')
      return
    }
    const text = queryInput
    const cursor = queryCursor ?? text.length
    const timer = window.setTimeout(() => {
      if (request === queryAnalysisRequest.current) analyzeQuery(text, cursor)
    }, 250)
    return () => window.clearTimeout(timer)
  }, [queryInput, queryCursor, projectId, analyzeQuery])

  useEffect(() => {
    if (viewProjectId !== projectId) return
    saveTaskView(workspaceBase, projectId!, {
      queryInput,
      query,
      sort,
      view,
      collapsedGroups: [...collapsedGroups],
      collapsedTree: [...collapsedTree],
    })
  }, [queryInput, query, sort, view, projectId, viewProjectId, collapsedGroups, collapsedTree])

  useEffect(() => {
    // A new query, sort or view starts a new page.
    // oxlint-disable-next-line react/set-state-in-effect
    setShown(pageSize)
  }, [query, sortValue, view])

  useEffect(() => {
    const onListMode = (event: Event) => {
      const mode = (event as CustomEvent<string>).detail
      if (mode === 'groups' || mode === 'flat' || mode === 'tree') setView(mode)
    }
    window.addEventListener('tasker:list-mode', onListMode)
    return () => window.removeEventListener('tasker:list-mode', onListMode)
  }, [])

  useEffect(() => {
    const context = loadTaskListContext(workspaceBase, projectId!)
    saveTaskListContext(workspaceBase, projectId!, { ...context, selectedTaskId })
  }, [projectId, selectedTaskId])

  useEffect(() => {
    const scroller = document.querySelector('.app-content')
    if (!scroller) return
    let frame = 0
    const write = () => {
      frame = 0
      const context = loadTaskListContext(workspaceBase, projectId!)
      saveTaskListContext(workspaceBase, projectId!, { ...context, scrollY: scroller.scrollTop })
    }
    const onScroll = () => {
      if (frame === 0) frame = window.requestAnimationFrame(write)
    }
    scroller.addEventListener('scroll', onScroll, { passive: true })
    return () => {
      scroller.removeEventListener('scroll', onScroll)
      if (frame !== 0) window.cancelAnimationFrame(frame)
    }
  }, [projectId])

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
  const listKey = `${projectId!}\u0000${query}\u0000${sortValue}\u0000${view}\u0000${statusIdsKey}`

  const tasks = useLoad<TaskListData>(async () => {
    const request = { query: query || undefined, sort: sortValue || undefined }
    if (view === 'tree') {
      const page = await loadTaskTree(projectId!, 0, shown, request)
      return { items: page.data, total: page.totalCount, topLevelCount: page.topLevelCount }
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
      return { items: all, total: all.length, topLevelCount: all.length }
    }
    const items: TaskListItem[] = []
    let total = 0
    do {
      const page = await loadTasks(projectId!, items.length, Math.max(1, Math.min(200, shown - items.length)), request)
      items.push(...page.data)
      total = page.totalCount
      if (page.data.length === 0) break
    } while (items.length < Math.min(shown, total))
    return { items, total, topLevelCount: total }
  }, [projectId, shown, query, sortValue, view, statusIdsKey])

  // Keep the current page on screen while a "load more" request is in flight,
  // so the scroll position does not jump to the top when the list is replaced.
  const [pageCache, setPageCache] = useState<{ key: string; value: TaskListData } | null>(null)
  useEffect(() => {
    // oxlint-disable-next-line react/set-state-in-effect
    if (tasks.data) setPageCache({ key: listKey, value: tasks.data })
  }, [tasks.data, listKey])
  const result = tasks.data ?? (pageCache?.key === listKey ? pageCache.value : undefined)

  useEffect(() => {
    if (restoredListContext.current || tasks.data === undefined) return
    restoredListContext.current = true
    const scroller = document.querySelector('.app-content')
    const context = contextAtMount.current
    if (!scroller || context.scrollY <= 0) return
    // Wait for the restored rows to have height before scrolling them back.
    const frame = window.requestAnimationFrame(() => {
      window.requestAnimationFrame(() => { scroller.scrollTop = context.scrollY })
    })
    return () => window.cancelAnimationFrame(frame)
  }, [tasks.data, projectId])


  const reload = () => {
    tasks.reload()
    settings.reload()
    people.reload()
    series.reload()
  }
  const { busy, error, run } = useAction(reload)

  const loadError = settings.error
  const allItems = useMemo(() => result?.items ?? [], [result])
  const orderedStatuses = Array.from(new Set((data?.statusSets ?? []).flatMap((set) => set.statusIds)))
    .map((id) => data?.statuses.find((status) => status.id === id))
    .filter((status): status is NonNullable<typeof status> => Boolean(status))
  const grouped = orderedStatuses
    .map((status) => ({ status, items: allItems.filter((task) => task.statusId === status.id) }))
    .filter((group) => group.items.length > 0)
  const visibleItems = view === 'groups'
    ? grouped.flatMap((group) => (collapsedGroups.has(group.status.id) ? [] : group.items))
    : view === 'tree'
      ? visibleTreeItems(allItems, collapsedTree)
      : allItems
  const canLoadMore = tasks.data !== undefined && (view === 'tree'
    ? shown < tasks.data.topLevelCount
    : allItems.length < tasks.data.total)
  const effectiveSelectedId = visibleItems.some((task) => task.id === selectedTaskId)
    ? selectedTaskId
    : (visibleItems[0]?.id ?? null)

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
      const selected = visibleItems.find((task) => task.id === effectiveSelectedId)
      const key = event.key.toLowerCase()
      if ((key === 'j' || key === 'k') && visibleItems.length > 0) {
        event.preventDefault()
        const currentIndex = visibleItems.findIndex((task) => task.id === effectiveSelectedId)
        const nextIndex = key === 'j'
          ? (currentIndex < 0 ? 0 : Math.min(currentIndex + 1, visibleItems.length - 1))
          : (currentIndex < 0 ? 0 : Math.max(currentIndex - 1, 0))
        setSelectedTaskId(visibleItems[nextIndex].id)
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
  }, [visibleItems, effectiveSelectedId, peekTaskId, base, navigate])

  useEffect(() => {
    if (!effectiveSelectedId) return
    document.querySelector('.tasks-row.is-selected')?.scrollIntoView({ block: 'nearest' })
  }, [effectiveSelectedId])

  useEffect(() => {
    if (!canLoadMore || typeof IntersectionObserver === 'undefined') return
    const node = pagerRef.current
    if (!node) return
    let fired = false
    const observer = new IntersectionObserver((entries) => {
      if (fired || !entries.some((entry) => entry.isIntersecting)) return
      fired = true
      setShown((current) => current + pageSize)
    }, { rootMargin: '200px 0px' })
    observer.observe(node)
    return () => observer.disconnect()
  }, [canLoadMore, shown, view, query, sortValue])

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
  const enumById = new Map((data.enums ?? []).map((item) => [item.id, item]))
  const seriesById = new Map((series.data ?? []).map((item) => [item.id, item]))
  const statusesOf = (typeId: string) =>
    (setById.get(typeById.get(typeId)?.statusSetId ?? '')?.statusIds ?? []).flatMap((id) => statusById.get(id) ?? [])

  const create = async ({ title, description, typeId, statusId, fieldValues }: NewTaskInput) => {
    const ok = await run(() =>
      api(`${base}/tasks`, {
        method: 'POST',
        body: {
          title,
          typeId,
          ...(description ? { description } : {}),
          ...(statusId ? { statusId } : {}),
          ...(fieldValues.length > 0 ? { fields: { values: fieldValues } } : {}),
        },
      }),
    )
    if (ok) {
      setCreateDirty(false)
      setCreateOpen(false)
    }
    return ok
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

  const changeStatus = (task: TaskListItem, statusId: string) =>
    run(() => api(`${base}/tasks/${task.id}`, { method: 'PATCH', body: { statusId, version: task.version } }))

  const removeSort = (key: string) => setSort((current) => current.filter((item) => item.key !== key))
  const sortLocked = queryHasSort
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
    if (task.seriesNumbers.length === 0) return `#${task.id.slice(0, 8)}`
    return task.seriesNumbers
      .map((entry) => {
        const prefix = seriesById.get(entry.seriesId)?.prefix
        return prefix ? `${prefix}-${entry.number}` : `#${entry.number}`
      })
      .join(' ')
  }

  const tagsFor = (task: TaskListItem) => {
    const values: { text: string; label: string; key: string; color: string }[] = []
    for (const field of data.fields) {
      if (field.type !== 'enum') continue
      const taskField = task.fields.find((item) => item.fieldId === field.id)
      if (!taskField) continue
      const options = enumById.get(field.enumId ?? '')?.values ?? []
      for (const value of taskField.values) {
        if (!value) continue
        const index = options.findIndex((item) => item.id.toLowerCase() === value.toLowerCase())
        const text = index >= 0 ? options[index].name : value
        values.push({
          text,
          label: field.name,
          key: `${field.id}:${value}`,
          color: NATIVE_TAG_COLORS[(Math.max(index, 0) + 1) % NATIVE_TAG_COLORS.length],
        })
      }
      if (values.length >= 3) break
    }
    return { shown: values.slice(0, 3), extra: Math.max(0, values.length - 3) }
  }

  const toggleGroup = (statusId: string) => {
    setCollapsedGroups((current) => toggleCollapsed(current, statusId))
  }

  const toggleTree = (taskId: string) => {
    setCollapsedTree((current) => toggleCollapsed(current, taskId))
  }

  const clearQuery = () => {
    queryAnalysisRequest.current += 1
    setQueryInput('')
    setQueryCursor(null)
    setQueryIssues([])
    setQueryHints([])
    setQueryHasSort(false)
    setQuery('')
    queryInputRef.current?.focus()
  }

  const applyQueryInput = () => {
    const text = queryInput
    if (!text.trim()) {
      clearQuery()
      return
    }
    analyzeQuery(text, queryCursor ?? text.length)
  }

  const renderRow = (task: TaskListItem, index: number) => {
    const selected = task.id === effectiveSelectedId
    const other = locks.byOther('task', task.id)
    const status = statusById.get(task.statusId)
    const typeName = typeById.get(task.typeId)?.name ?? '—'
    const statuses = statusesOf(task.typeId)
    const tags = tagsFor(task)
    const depth = view === 'tree' ? (task.depth ?? 0) : 0
    const hasChildren = view === 'tree' && (task.treeChildCount ?? 0) > 0
    const treeCollapsed = hasChildren && collapsedTree.has(task.id)
    const twistyLabel = treeCollapsed ? t('taskList.treeExpand') : t('taskList.treeCollapse')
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
        {view === 'tree' && (hasChildren ? (
          <button
            type="button"
            className={`tasks-twisty${treeCollapsed ? ' is-collapsed' : ''}`}
            aria-expanded={!treeCollapsed}
            aria-label={`${twistyLabel}: ${task.title}`}
            title={twistyLabel}
            onClick={() => toggleTree(task.id)}
          >
            <IconChevronDown />
          </button>
        ) : (
          <span className="tasks-twisty-spacer" aria-hidden="true" />
        ))}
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
              style={{ color: tag.color, background: `color-mix(in srgb, ${tag.color} 15%, transparent)` }}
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

          <div className={`tasks-querybar${queryIssues.length > 0 ? ' has-error' : ''}`}>
            <label className={`tasks-querybox${queryIssues.length > 0 ? ' is-invalid' : ''}`}>
              <span className="tasks-query-icon" aria-hidden="true"><IconSearch /></span>
              <QueryInput
                inputRef={queryInputRef}
                value={queryInput}
                onChange={setQueryInput}
                onApply={applyQueryInput}
                hints={queryHints}
                invalid={queryIssues.length > 0}
                describedBy="tasks-query-error"
                onCursorChange={setQueryCursor}
              />
              {queryInput !== '' && (
                <button
                  type="button"
                  className="tasks-query-clear"
                  aria-label={t('query.clear')}
                  title={t('query.clear')}
                  onMouseDown={(event) => event.preventDefault()}
                  onClick={clearQuery}
                >
                  <IconX />
                </button>
              )}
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
            {queryIssues.length > 0 && (
              <div className="tasks-query-error" id="tasks-query-error" role="alert">{queryIssueText(queryIssues[0])}</div>
            )}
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
                const closed = collapsedGroups.has(group.status.id)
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
            <div className="tasks-list">{visibleItems.map(renderRow)}</div>
          )}

          {result && items.length > 0 && view !== 'groups' && (
            <div className="tasks-pager" ref={pagerRef}>
              {(view === 'tree' ? result.topLevelCount > pageSize : (total ?? 0) > pageSize) && (
                <span>
                  {t(
                    'taskList.pagination.loaded',
                    view === 'tree' ? Math.min(shown, result.topLevelCount) : items.length,
                    view === 'tree' ? result.topLevelCount : (total ?? 0),
                  )}
                </span>
              )}
              {canLoadMore && (
                <button type="button" className="button button-secondary" onClick={() => setShown(shown + pageSize)}>
                  {t('taskList.pagination.loadMore')}
                </button>
              )}
            </div>
          )}

          <Dialog open={createOpen} title={t('taskCreate.action')} onClose={requestCloseCreate} wide>
            <NewTaskForm
              types={data.taskTypes}
              fields={data.fields}
              settings={data}
              people={people.data ?? []}
              currentUserId={me?.id}
              catalogLabel={isDesktop ? t('web.person.localUsers') : t('web.person.members')}
              busy={busy}
              error={error}
              onCreate={create}
              onCancel={requestCloseCreate}
              onDirtyChange={setCreateDirty}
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
  settings,
  people,
  currentUserId,
  catalogLabel,
  busy,
  error,
  onCreate,
  onCancel,
  onDirtyChange,
}: {
  types: TaskType[]
  fields: FieldDefinition[]
  settings: ProjectSettings
  people: User[]
  currentUserId?: string
  catalogLabel: string
  busy: boolean
  error: string | null
  onCreate: (input: NewTaskInput) => Promise<boolean>
  onCancel: () => void
  onDirtyChange: (dirty: boolean) => void
}) {
  const t = useT()
  const [initial] = useState(() => {
    const firstTypeId = types[0].id
    return { typeId: firstTypeId, statusId: statusOptionsFor(settings, firstTypeId)[0]?.id ?? '' }
  })
  const [title, setTitle] = useState('')
  const [description, setDescription] = useState('')
  const [typeId, setTypeId] = useState(initial.typeId)
  const [statusId, setStatusId] = useState(initial.statusId)
  const [values, setValues] = useState<Record<string, string[]>>({})
  const [attempted, setAttempted] = useState(false)

  const selectedType = types.find((item) => item.id === typeId) ?? types[0]
  const statusOptions = statusOptionsFor(settings, typeId)
  const typeFields = (selectedType?.fields ?? []).flatMap((entry) => {
    const definition = fields.find((field) => field.id === entry.fieldId)
    return definition ? [{ definition, required: entry.required }] : []
  })
  const dirty = title !== '' || description !== '' || typeId !== initial.typeId || statusId !== initial.statusId
    || Object.values(values).some((entries) => entries.some((entry) => entry.trim() !== ''))

  useEffect(() => {
    onDirtyChange(dirty)
  }, [dirty, onDirtyChange])

  useEffect(() => () => onDirtyChange(false), [onDirtyChange])

  const setFieldValue = (fieldId: string, next: string[]) =>
    setValues((previous) => ({ ...previous, [fieldId]: next }))

  const submit = async (event?: FormEvent) => {
    event?.preventDefault()
    if (busy) return
    setAttempted(true)
    if (!title.trim()) return
    const incomplete = typeFields.some(({ definition, required }) =>
      required && normalizedFieldValues(values[definition.id]).length === 0)
    const invalid = typeFields.some(({ definition }) =>
      fieldValuesInvalid(definition, normalizedFieldValues(values[definition.id])))
    if (incomplete || invalid) return
    const fieldValues = typeFields
      .map(({ definition }) => ({ fieldId: definition.id, values: normalizedFieldValues(values[definition.id]) }))
      .filter((field) => field.values.length > 0)
    await onCreate({
      title: title.trim(),
      description: description.trim() ? description : '',
      typeId,
      statusId,
      fieldValues,
    })
  }

  const titleError = attempted && !title.trim() ? t('taskCreate.titleRequired') : undefined

  return (
    <form
      className="task-create-form tasks-create-dialog"
      onSubmit={submit}
      onKeyDown={(event) => {
        if (event.key === 'Enter' && (event.metaKey || event.ctrlKey)) {
          event.preventDefault()
          void submit()
        }
      }}
    >
      <label className="tasks-dialog-field">
        <span>{t('taskDetail.titlePlaceholder')}</span>
        <input
          className="input tasks-create-title"
          placeholder={t('taskDetail.titlePlaceholder')}
          value={title}
          onChange={(event) => setTitle(event.target.value)}
          disabled={busy}
          autoFocus
          aria-invalid={titleError ? true : undefined}
          aria-describedby={titleError ? 'task-create-title-error' : undefined}
        />
        {titleError && <span className="task-field-error" id="task-create-title-error" role="alert">{titleError}</span>}
      </label>
      <label className="tasks-dialog-field">
        <span>{t('web.common.description')}</span>
        <textarea
          className="input textarea tasks-create-description"
          rows={4}
          placeholder={t('taskDetail.descriptionPlaceholder')}
          value={description}
          onChange={(event) => setDescription(event.target.value)}
          disabled={busy}
        />
      </label>
      <div className="tasks-create-properties">
        <label className="tasks-dialog-field">
          <span>{t('web.tasks.typeTitle')}</span>
          <select
            className="input select tasks-create-type"
            value={typeId}
            onChange={(event) => {
              const nextTypeId = event.target.value
              setTypeId(nextTypeId)
              setValues({})
              setAttempted(false)
              const nextStatuses = statusOptionsFor(settings, nextTypeId)
              if (!nextStatuses.some((status) => status.id === statusId)) setStatusId(nextStatuses[0]?.id ?? '')
            }}
            disabled={busy}
          >
            {types.map((item) => (
              <option key={item.id} value={item.id}>{item.name}</option>
            ))}
          </select>
        </label>
        <label className="tasks-dialog-field">
          <span>{t('taskDetail.status')}</span>
          <select
            className="input select tasks-create-status"
            value={statusOptions.some((status) => status.id === statusId) ? statusId : (statusOptions[0]?.id ?? '')}
            onChange={(event) => setStatusId(event.target.value)}
            disabled={busy || statusOptions.length === 0}
          >
            {statusOptions.map((status) => (
              <option key={status.id} value={status.id}>{status.name}</option>
            ))}
          </select>
        </label>
      </div>
      {typeFields.length > 0 && (
        <div className="task-create-fields">
          {typeFields.map(({ definition, required }) => {
            const fieldValues = values[definition.id] ?? []
            const normalized = normalizedFieldValues(fieldValues)
            const fieldError = attempted && required && normalized.length === 0
              ? t('web.person.required', definition.name)
              : attempted && fieldValuesInvalid(definition, normalized)
                ? t('taskDetail.invalid')
                : undefined
            const errorId = `task-create-field-${definition.id}-error`
            const controlId = `task-field-${definition.id}`
            return (
              <div className="task-create-field" key={definition.id}>
                <label className="task-field-label" htmlFor={controlId}>
                  {definition.name}
                  {required && <span className="task-field-required"> *</span>}
                </label>
                {definition.type === 'person' ? (
                  <PersonCombobox
                    fieldName={definition.name}
                    controlId={controlId}
                    values={fieldValues}
                    options={people}
                    multiple={definition.multiple}
                    required={required}
                    invalid={!!fieldError}
                    disabled={busy}
                    currentUserId={currentUserId}
                    catalogLabel={catalogLabel}
                    describedBy={fieldError ? errorId : undefined}
                    onChange={(next) => setFieldValue(definition.id, next)}
                  />
                ) : (
                  <TaskFieldInputs
                    field={{
                      fieldId: definition.id,
                      name: definition.name,
                      type: definition.type,
                      multiple: definition.multiple,
                      enumId: definition.enumId,
                      required,
                      source: 'type',
                      values: fieldValues,
                      texts: [],
                    }}
                    enums={settings.enums}
                    busy={busy}
                    invalid={!!fieldError}
                    errorId={fieldError ? errorId : undefined}
                    value={fieldValues}
                    onChange={(next) => setFieldValue(definition.id, next)}
                  />
                )}
                {fieldError && <div className="task-field-error" id={errorId} role="alert">{fieldError}</div>}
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
        <button className="button button-primary" type="submit" disabled={busy}>
          {t('web.common.create')}
        </button>
      </div>
    </form>
  )
}

export default TasksPage
