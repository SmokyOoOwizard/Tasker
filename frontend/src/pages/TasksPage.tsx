import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { useSession } from '../auth'
import { api } from '../api'
import { Dialog } from '../components/Feedback.tsx'
import { IconArrowDown, IconArrowUp, IconChevronDown, IconPlus, IconSearch, IconX } from '../components/Icons'
import { LockBadge } from '../components/LockBadge'
import QueryInput from '../components/QueryInput'
import StatusGlyph from '../components/StatusGlyph'
import { useConfirm } from '../components/feedback'
import { EmptyState, ErrorState, LoadingState } from '../components/ui'
import { errorText, queryIssueText } from '../errors'
import { useT, useLocale } from '../i18n'
import { useAction } from '../hooks/useAction'
import { useLoad } from '../hooks/useLoad'
import { useLocks } from '../hooks/useLocks'
import { loadPersonPeople, loadProjectSettings, loadSeries, loadTaskQueryAnalysis, loadTaskTree, loadTasks } from '../reads'
import type { TaskListItem, TaskQueryIssue, TaskQuerySuggestion } from '../types'
import { isDesktop, workspaceBase } from '../workspace'
import { loadTaskListContext, loadTaskView, saveTaskListContext, saveTaskView } from '../taskViewState'
import SeriesPageHeader from './SeriesPageHeader'
import TaskPeekPanel from './TaskPeekPanel'
import NewTaskForm, { type NewTaskInput } from './TaskCreateForm'
import '../styles/forms.css'
import '../styles/settings.css'
import '../styles/task-fields.css'
import '../styles/tasks.css'

const pageSize = 50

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

function TasksPage() {
  const t = useT()
  const locale = useLocale()
  const { projectId, seriesId: routeSeriesId } = useParams()
  const [searchParams, setSearchParams] = useSearchParams()
  const navigate = useNavigate()
  const base = `/projects/${projectId}`
  const newTaskRequested = searchParams.get('new') === '1'
  const seriesPageId = routeSeriesId ?? null
  const seriesFilterId = seriesPageId ?? (searchParams.get('series') || null)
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
  const seriesPage = seriesPageId ? series.data?.find((item) => item.id === seriesPageId) : undefined
  const seriesFilter = seriesFilterId ? series.data?.find((item) => item.id === seriesFilterId) : undefined
  const seriesFilterMissing = Boolean(seriesFilterId && series.data && !seriesFilter)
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
    setPeekTaskId(null)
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
  }, [query, sortValue, view, seriesFilterId])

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
      // Router updates the URL before the old list is unmounted. A scroll
      // reset caused by the next (task) page must not overwrite the context
      // the list is about to restore when it comes back.
      if (!window.location.pathname.endsWith(`${base}/tasks`)) return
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
  }, [projectId, base])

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
  const listKey = `${projectId!}\u0000${query}\u0000${sortValue}\u0000${view}\u0000${statusIdsKey}\u0000${seriesFilterId ?? ''}`

  const tasks = useLoad<TaskListData>(async () => {
    const request = {
      query: query || undefined,
      sort: sortValue || undefined,
      seriesIds: seriesFilterId ? [seriesFilterId] : undefined,
    }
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
  }, [projectId, shown, query, sortValue, view, statusIdsKey, seriesFilterId])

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
      const dialogOpen = document.querySelector('.dialog-panel') !== null
      // Escape closes the side peek from focused controls/links too, but not
      // while typing in an inline editor or while a modal sits above it.
      if (!mod && !event.altKey && !event.shiftKey && event.key === 'Escape' && peekTaskId && !dialogOpen && !typing) {
        event.preventDefault()
        setPeekTaskId(null)
        return
      }
      if (dialogOpen || typing || interactive || mod || event.altKey) return
      const selected = visibleItems.find((task) => task.id === effectiveSelectedId)
      const key = event.key.toLowerCase()
      if ((key === 'j' || key === 'k') && visibleItems.length > 0) {
        event.preventDefault()
        const currentIndex = visibleItems.findIndex((task) => task.id === effectiveSelectedId)
        const nextIndex = key === 'j'
          ? (currentIndex < 0 ? 0 : Math.min(currentIndex + 1, visibleItems.length - 1))
          : (currentIndex < 0 ? 0 : Math.max(currentIndex - 1, 0))
        const nextId = visibleItems[nextIndex].id
        setSelectedTaskId(nextId)
        // Native changes the peeked task when the list selection moves while
        // the peek is open (TaskListModel.onSelect → TaskNavigator.showPeek).
        setPeekTaskId((current) => (current !== null ? nextId : current))
        return
      }
      if (key === 'enter' && selected) {
        event.preventDefault()
        navigate(`${base}/tasks/${selected.id}`)
        return
      }
      if (event.code === 'Space' && selected) {
        event.preventDefault()
        setPeekTaskId((current) => (current === selected.id ? null : selected.id))
        return
      }
      if (key === 's' && selected && !event.shiftKey) {
        event.preventDefault()
        setStatusPickTaskId(selected.id)
        return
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

  if (seriesPageId && !seriesPage) {
    if (series.data) {
      return (
        <div className="page tasks-page">
          <ErrorState message={t('series.missing')}>
            <Link className="button button-secondary" to={`${base}/tasks`}>{t('taskList.title')}</Link>
          </ErrorState>
        </div>
      )
    }
    return (
      <div className="page tasks-page">
        {series.error ? (
          <ErrorState message={t('series.loadFailed', series.error)}>
            <button type="button" className="button button-secondary" onClick={series.reload}>{t('taskList.retry')}</button>
          </ErrorState>
        ) : <LoadingState />}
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

  const create = async ({ title, description, typeId, statusId, fieldValues, seriesIds }: NewTaskInput) => {
    const ok = await run(() =>
      api(`${base}/tasks`, {
        method: 'POST',
        body: {
          title,
          typeId,
          ...(description ? { description } : {}),
          ...(statusId ? { statusId } : {}),
          ...(fieldValues.length > 0 ? { fields: { values: fieldValues } } : {}),
          ...(seriesIds.length > 0 ? { seriesIds } : {}),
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
  const peekTask = items.find((task) => task.id === peekTaskId)
  const showEmptyQuery = Boolean(query || sortValue || seriesFilterId)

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

  const clearSeriesFilter = () => {
    setSearchParams((current) => {
      const next = new URLSearchParams(current)
      next.delete('series')
      return next
    })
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
          setPeekTaskId((current) => (current !== null ? task.id : current))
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
      {seriesPage && (
        <SeriesPageHeader
          key={seriesPage.id}
          projectId={projectId!}
          series={seriesPage}
          allSeries={series.data ?? []}
          onChanged={reload}
        />
      )}
      {data.taskTypes.length === 0 ? (
        <div className="tasks-setup">
          <p>
            {t('web.tasks.setupBefore')}
            <Link to={`${base}/settings`}>{t('web.tasks.setupLink')}</Link>.
          </p>
        </div>
      ) : (
        <div className="tasks-layout">
          <div className="tasks-main">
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
            {seriesFilterId && !seriesPageId && (
              <span className={`tasks-series-filter${seriesFilterMissing ? ' is-missing' : ''}`}>
                <span className="tasks-series-filter-value" title={seriesFilter?.name}>
                  {seriesFilter ? t('palette.series', seriesFilter.prefix, seriesFilter.name) : seriesFilterId.slice(0, 8)}
                </span>
                <button
                  type="button"
                  className="tasks-series-filter-clear"
                  aria-label={t('taskList.filter.clear')}
                  title={t('taskList.filter.clear')}
                  onClick={clearSeriesFilter}
                >
                  <IconX />
                </button>
              </span>
            )}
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
            {seriesFilterMissing && (
              <div className="tasks-series-filter-missing" role="alert">{t('series.missing')}</div>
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
            <EmptyState>
              {seriesPageId && !query ? (
                <>
                  {t('series.empty')}
                  <button type="button" className="series-empty-action" onClick={() => setCreateOpen(true)}>
                    {t('taskCreate.action')}
                  </button>
                </>
              ) : showEmptyQuery ? t('taskList.empty') : t('taskList.emptyProject')}
            </EmptyState>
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
              projectId={projectId!}
              series={series.data ?? []}
              presetSeriesId={seriesPageId}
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
          {statusPickTask && (
            <Dialog
              open
              title={t('taskDetail.status')}
              onClose={() => setStatusPickTaskId(null)}
              footer={<button type="button" className="button button-secondary" onClick={() => setStatusPickTaskId(null)}>{t('web.common.cancel')}</button>}
            >
              <div className="tasks-status-picker">
                <button type="button" className="tasks-status-pick tasks-status-picker-head" disabled>
                  {t('taskList.statusTitle', reference(statusPickTask))}
                </button>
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
          </div>
          {peekTaskId && (
            <TaskPeekPanel
              projectId={projectId!}
              taskId={peekTaskId}
              reference={peekTask ? reference(peekTask) : undefined}
              onOpenTask={setPeekTaskId}
              onClose={() => setPeekTaskId(null)}
              onDeleted={() => {
                const deletedId = peekTaskId
                setPeekTaskId(null)
                setSelectedTaskId((current) => (current === deletedId ? null : current))
                reload()
              }}
            />
          )}
        </div>
      )}
    </div>
  )
}


export default TasksPage
