import { Fragment, useEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { api } from '../api'
import { errorText } from '../errors'
import { useT } from '../i18n'
import { useAction } from '../hooks/useAction'
import { useLoad } from '../hooks/useLoad'
import { useLocks } from '../hooks/useLocks'
import { LockBadge } from '../components/LockBadge'
import QueryInput from '../components/QueryInput'
import StatusGlyph from '../components/StatusGlyph'
import { IconBoards, IconChevronDown, IconEdit, IconPlus, IconSearch } from '../components/Icons'
import { Dialog } from '../components/Feedback.tsx'
import { useToast } from '../components/feedback'
import { EmptyState, ErrorState, LoadingState } from '../components/ui'
import { loadBoards, loadColumnTasks, loadPersonPeople, loadProjectSettings, loadProjectStats, loadSeries, loadTaskAncestors, loadTasks } from '../reads'
import type { Board, BoardColumn, ProjectSettings, TaskListItem, TaskRef } from '../types'
import { prefixedReference, taskReference } from '../taskReferences'
import BoardEditorDialog from './BoardEditorDialog'
import TaskPeekPanel from './TaskPeekPanel'
import { useCurrentProvider } from '../projects'
import { loadBoardQueries, saveBoardQueries } from '../taskViewState'
import { loadBoardTaskContext, saveBoardTaskContext } from '../taskNavigationState'
import { taskRoute } from '../taskOrigin'
import '../styles/settings.css'
import '../styles/tasks.css'
import '../styles/boards.css'

type LoadedColumn = {
  column: BoardColumn
  items: TaskListItem[]
  total: number
  error: string | null
  loadingAll: boolean
  allError: string | null
}

type BoardContents = {
  epoch: number
  columns: LoadedColumn[]
  ancestors: TaskRef[]
}

/** A column's show-all choice belongs to one board and one applied query. */
type BoardExpansion = { query: string; columns: string[] }

const NATIVE_TAG_COLORS = ['#8993a4', '#2684ff', '#f5a623', '#de350b', '#9b59b6', '#36b37e', '#e0568a', '#17a2b8']
const BOARD_PARENT_CHAINS = 2
const BOARD_PARENT_DEPTH = 10
const BOARD_PAGE_SIZE = 50
const BOARD_FETCH_SIZE = 200

/** The same two-chains-of-ten build as native BoardViewModel.parentChains. */
function buildParentChains(task: TaskListItem, refs: Map<string, TaskRef>): { chains: TaskRef[][]; more: number } {
  const all: TaskRef[][] = []
  for (const id of task.parentIds) {
    const first = refs.get(id)
    if (!first) continue
    const items = [first]
    const visited = new Set([first.id])
    let current = first
    while (items.length < BOARD_PARENT_DEPTH) {
      const next = current.parentIds
        .map((parentId) => refs.get(parentId))
        .find((candidate): candidate is TaskRef => candidate !== undefined && !visited.has(candidate.id))
      if (!next) break
      items.push(next)
      visited.add(next.id)
      current = next
    }
    all.push(items.reverse())
  }
  return { chains: all.slice(0, BOARD_PARENT_CHAINS), more: Math.max(0, all.length - BOARD_PARENT_CHAINS) }
}

function BoardsPage() {
  const t = useT()
  const toast = useToast()
  const provider = useCurrentProvider()!
  const { projectId } = useParams()
  const navigate = useNavigate()
  const [searchParams, setSearchParams] = useSearchParams()
  const base = `/projects/${projectId}`
  const locks = useLocks(projectId!)
  const requestedBoardId = searchParams.get('board')
  const newBoardRequested = searchParams.get('new') === '1'
  const editBoardId = searchParams.get('edit')
  const [editor, setEditor] = useState<{ board: Board | null } | null>(() => newBoardRequested ? { board: null } : null)
  const [queryInput, setQueryInput] = useState('')
  const [query, setQuery] = useState('')
  const [queryBoardId, setQueryBoardId] = useState<string | null>(null)
  const [pickerOpen, setPickerOpen] = useState(false)
  const [drag, setDrag] = useState<{ task: TaskListItem; fromColumnId: string } | null>(null)
  const [moving, setMoving] = useState<Record<string, { task: TaskListItem; fromColumnId: string; toColumnId: string }>>({})
  const [moveMenu, setMoveMenu] = useState<{ task: TaskListItem; fromColumnId: string; x: number; y: number } | null>(null)
  const [dragOver, setDragOver] = useState<string | null>(null)
  const [refreshKey, setRefreshKey] = useState(0)
  const [expandedByBoard, setExpandedByBoard] = useState<Record<string, BoardExpansion>>({})
  const [actionsRoot, setActionsRoot] = useState<HTMLElement | null>(null)
  const [outsideOpen, setOutsideOpen] = useState(false)
  const [peekTaskId, setPeekTaskId] = useState<string | null>(
    () => loadBoardTaskContext(provider, projectId!).peekTaskId,
  )
  const pickerRef = useRef<HTMLDivElement>(null)
  const queryInputRef = useRef<HTMLInputElement>(null)
  const moveMenuRef = useRef<HTMLDivElement>(null)
  const moveMenuReturnFocus = useRef<HTMLElement | null>(null)
  const contentsEpoch = useRef(0)
  const latestContents = useRef<BoardContents | undefined>(undefined)
  const loadingAllColumns = useRef(new Set<string>())
  const lastQueryRef = useRef<{ boardId: string; query: string } | null>(null)

  const source = useLoad(async () => {
    const [boards, settings, series, people, stats] = await Promise.all([
      loadBoards(projectId!),
      loadProjectSettings(projectId!),
      loadSeries(projectId!),
      loadPersonPeople(projectId!),
      loadProjectStats(projectId!),
    ])
    return { boards, settings, series, people, stats }
  }, [projectId])

  const data = source.data
  const board = source.data?.boards.find((item) => item.id === requestedBoardId) ?? source.data?.boards[0]
  const boardId = board?.id

  useEffect(() => {
    const saved = loadBoardTaskContext(provider, projectId!)
    // oxlint-disable-next-line react/set-state-in-effect
    setPeekTaskId(saved.peekTaskId)
  }, [projectId, provider])

  useEffect(() => {
    if (!data || requestedBoardId || newBoardRequested) return
    const saved = loadBoardTaskContext(provider, projectId!)
    if (!saved.boardId || !data.boards.some((item) => item.id === saved.boardId)) return
    setSearchParams((current) => {
      const next = new URLSearchParams(current)
      next.set('board', saved.boardId!)
      return next
    }, { replace: true })
  }, [data, requestedBoardId, newBoardRequested, projectId, setSearchParams, provider])

  useEffect(() => {
    if (!data) return
    saveBoardTaskContext(provider, projectId!, { boardId: boardId ?? null, peekTaskId })
  }, [data, boardId, peekTaskId, projectId, provider])

  useEffect(() => {
    if (!newBoardRequested) return
    // The sidebar "new board" action arrives as a URL flag and opens the editor once.
    // oxlint-disable-next-line react/set-state-in-effect
    setEditor({ board: null })
    setSearchParams((current) => {
      const next = new URLSearchParams(current)
      next.delete('new')
      return next
    }, { replace: true })
  }, [newBoardRequested, setSearchParams])

  useEffect(() => {
    if (!editBoardId || !data) return
    // The command palette's per-board Edit action arrives as ?board=<id>&edit=<id>.
    const target = data.boards.find((item) => item.id === editBoardId)
    if (!target) return
    // oxlint-disable-next-line react/set-state-in-effect
    setEditor((current) => (current?.board?.id === target.id ? current : { board: target }))
    setSearchParams((current) => {
      if (current.get('edit') !== editBoardId) return current
      const next = new URLSearchParams(current)
      next.set('board', target.id)
      next.delete('edit')
      return next
    }, { replace: true })
  }, [editBoardId, data, setSearchParams])

  const contents = useLoad(async (): Promise<BoardContents> => {
    const epoch = ++contentsEpoch.current
    if (!board || queryBoardId !== board.id) return { epoch, columns: [], ancestors: [] }
    const expansion = expandedByBoard[board.id]
    const expandedColumns = expansion?.query === query ? new Set(expansion.columns) : new Set<string>()
    const results = await Promise.all(board.columns.map(async (column): Promise<LoadedColumn> => {
      const failed = (error: string): LoadedColumn => ({
        column, items: [], total: 0, error, loadingAll: false, allError: null,
      })
      try {
        const page = await loadColumnTasks(projectId!, board.id, column.id, 0, BOARD_PAGE_SIZE, {
          query: query || undefined,
        })
        if (!page) return failed(t('board.missing'))
        let items = page.data
        let total = page.totalCount
        let allError: string | null = null
        if (expandedColumns.has(column.id)) {
          // A reload (move, refresh, editor save) refetches the remaining pages
          // of a column the user had already expanded, like native loadColumns.
          while (items.length < total) {
            try {
              const rest = await loadColumnTasks(projectId!, board.id, column.id, items.length, BOARD_FETCH_SIZE, {
                query: query || undefined,
              })
              if (!rest) throw new Error(t('board.missing'))
              if (rest.data.length === 0) break
              const known = new Set(items.map((task) => task.id))
              items = [...items, ...rest.data.filter((task) => !known.has(task.id))]
              total = rest.totalCount
            } catch (err) {
              allError = errorText(err)
              break
            }
          }
        }
        return { column, items, total, error: null, loadingAll: false, allError }
      } catch (err) {
        return failed(errorText(err))
      }
    }))
    const parentIds = Array.from(new Set(
      results.flatMap((column) => column.items).filter((task) => task.parentIds.length > 0).map((task) => task.id),
    ))
    let ancestors: TaskRef[] = []
    if (parentIds.length > 0) {
      try {
        ancestors = await loadTaskAncestors(projectId!, parentIds)
      } catch {
        // Parent chains are decoration: a failed lookup must not take the board down.
        ancestors = []
      }
    }
    return { epoch, columns: results, ancestors }
  }, [projectId, board?.id, board?.version, query, refreshKey, queryBoardId])

  useEffect(() => {
    latestContents.current = contents.data
  }, [contents.data])

  useEffect(() => {
    // An applied query invalidates the previous show-all view: the column
    // falls back to its first page. Board switches keep their own expansion.
    if (!boardId || queryBoardId !== boardId) return
    const previous = lastQueryRef.current
    if (previous && previous.boardId === boardId && previous.query !== query) {
      // oxlint-disable-next-line react/set-state-in-effect
      setExpandedByBoard((current) => {
        if (!(boardId in current)) return current
        const next = { ...current }
        delete next[boardId]
        return next
      })
    }
    lastQueryRef.current = { boardId, query }
  }, [boardId, query, queryBoardId])

  useEffect(() => {
    // After a reload an expanded column may have disappeared (the editor
    // removed it) or failed to load: forget that expansion and show page one.
    if (!board || !contents.data || queryBoardId !== board.id) return
    const expansion = expandedByBoard[board.id]
    if (!expansion || expansion.query !== query) return
    const loaded = new Map(contents.data.columns.map((item) => [item.column.id, item]))
    const valid = expansion.columns.filter((columnId) => {
      const column = loaded.get(columnId)
      return column !== undefined && !column.error && !column.allError
    })
    if (valid.length === expansion.columns.length) return
    // oxlint-disable-next-line react/set-state-in-effect
    setExpandedByBoard((current) => {
      const latest = current[board.id]
      if (!latest || latest.query !== expansion.query) return current
      const next = { ...current }
      if (valid.length === 0) delete next[board.id]
      else next[board.id] = { ...latest, columns: valid }
      return next
    })
  }, [contents.data, board, query, queryBoardId, expandedByBoard])

  const columnData = contents.data?.columns ?? []
  const ancestorsById = new Map((contents.data?.ancestors ?? []).map((ancestor) => [ancestor.id, ancestor]))
  const columnTotal = columnData.reduce((sum, column) => sum + column.total, 0)
  const outsideTypeIds = board && data
    ? data.settings.taskTypes.filter((type) => board.statusSetIds.includes(type.statusSetId)).map((type) => type.id)
    : []
  const outsideTypeKey = outsideTypeIds.join(',')
  const outsideCount = useLoad(async () => {
    if (!contents.data || !board || !outsideTypeIds.length || query) return 0
    const page = await loadTasks(projectId!, 0, 1, { typeIds: outsideTypeIds })
    return Math.max(0, page.totalCount - columnTotal)
  }, [projectId, board?.id, board?.statusSetIds.join(','), outsideTypeKey, columnTotal, query, refreshKey])
  const outsideRows = useLoad(async () => {
    if (!outsideOpen || !outsideTypeIds.length || !board) return [] as TaskListItem[]
    const inColumns = new Set<string>()
    await Promise.all(board.columns.map(async (column) => {
      let offset = 0
      while (true) {
        const page = await loadColumnTasks(projectId!, board.id, column.id, offset, BOARD_FETCH_SIZE)
        if (!page) throw new Error(t('board.missing'))
        for (const task of page.data) inColumns.add(task.id)
        offset += page.data.length
        if (page.data.length === 0 || offset >= page.totalCount) break
      }
    }))
    const rows: TaskListItem[] = []
    let total = 0
    do {
      const page = await loadTasks(projectId!, rows.length, 200, { typeIds: outsideTypeIds })
      rows.push(...page.data)
      total = page.totalCount
      if (page.data.length === 0) break
    } while (rows.length < total)
    return rows.filter((task) => !inColumns.has(task.id))
  }, [outsideOpen, projectId, board?.id, board?.version, outsideTypeKey, refreshKey])

  useEffect(() => {
    const timer = window.setTimeout(() => setQuery(queryInput.trim()), 250)
    return () => window.clearTimeout(timer)
  }, [queryInput])

  useEffect(() => {
    if (!boardId) return
    const saved = loadBoardQueries(provider, projectId!)[boardId] ?? ''
    // A board switch restores its own filter text and makes it the active query source.
    // oxlint-disable-next-line react/set-state-in-effect
    setQueryInput(saved)
    setQuery(saved)
    setQueryBoardId(boardId)
  }, [boardId, projectId, provider])

  useEffect(() => {
    if (!boardId || queryBoardId !== boardId) return
    const queries = loadBoardQueries(provider, projectId!)
    if ((queries[boardId] ?? '') === queryInput) return
    saveBoardQueries(provider, projectId!, { ...queries, [boardId]: queryInput })
  }, [queryInput, boardId, queryBoardId, projectId, provider])

  useEffect(() => {
    // The topbar action slot is owned by Layout and exists after its first commit.
    // oxlint-disable-next-line react/set-state-in-effect
    setActionsRoot(document.getElementById('app-topbar-actions'))
  }, [])

  useEffect(() => {
    if (!pickerOpen) return
    const close = (event: PointerEvent) => {
      if (pickerRef.current && !pickerRef.current.contains(event.target as Node)) setPickerOpen(false)
    }
    document.addEventListener('pointerdown', close)
    return () => document.removeEventListener('pointerdown', close)
  }, [pickerOpen])

  const reload = () => {
    source.reload()
    setRefreshKey((value) => value + 1)
  }
  const { error: moveError, run } = useAction(reload)

  const settings: ProjectSettings | undefined = data?.settings
  const typeById = new Map((settings?.taskTypes ?? []).map((type) => [type.id, type]))
  const statusById = new Map((settings?.statuses ?? []).map((status) => [status.id, status]))
  const enumById = new Map((settings?.enums ?? []).map((item) => [item.id, item]))
  const seriesList = data?.series ?? []

  const reference = (task: TaskListItem) => taskReference(task.id, task.seriesNumbers, seriesList)

  const tagsFor = (task: TaskListItem) => {
    const tags: { text: string; label: string; key: string; color: string }[] = []
    for (const field of settings?.fields ?? []) {
      if (field.type !== 'enum') continue
      const values = task.fields.find((item) => item.fieldId === field.id)?.values ?? []
      const options = enumById.get(field.enumId ?? '')?.values ?? []
      for (const value of values) {
        if (!value) continue
        const index = options.findIndex((item) => item.id.toLowerCase() === value.toLowerCase())
        const text = index >= 0 ? options[index].name : value
        tags.push({
          text,
          label: field.name,
          key: `${field.id}:${value}`,
          color: NATIVE_TAG_COLORS[(Math.max(index, 0) + 1) % NATIVE_TAG_COLORS.length],
        })
      }
      if (tags.length >= 2) break
    }
    return tags.slice(0, 2)
  }

  const moveTask = async (task: TaskListItem, fromColumnId: string, toColumn: BoardColumn) => {
    if (!board || fromColumnId === toColumn.id || moving[task.id]) return
    setMoving((current) => ({ ...current, [task.id]: { task, fromColumnId, toColumnId: toColumn.id } }))
    const ok = await run(() =>
      api(`${base}/boards/${board.id}/columns/${toColumn.id}/move`, {
        method: 'POST',
        body: { taskId: task.id, version: task.version },
      }),
    )
    setMoving((current) => {
      if (!(task.id in current)) return current
      const next = { ...current }
      delete next[task.id]
      return next
    })
    if (ok) toast(t('board.moved', reference(task), toColumn.name))
  }

  const loadAllColumn = (columnId: string) => {
    const contentsNow = contents.data
    const target = contentsNow?.columns.find((item) => item.column.id === columnId)
    if (!contentsNow || !target || !board || !projectId || target.error || target.loadingAll) return
    const epoch = contentsNow.epoch
    const loadingKey = `${epoch}:${columnId}`
    if (target.items.length >= target.total || loadingAllColumns.current.has(loadingKey)) return
    loadingAllColumns.current.add(loadingKey)
    const boardId = board.id
    const queryText = query || undefined

    setExpandedByBoard((current) => {
      const entry = current[boardId]
      if (entry && entry.query === query && entry.columns.includes(columnId)) return current
      const columns = entry && entry.query === query ? [...entry.columns, columnId] : [columnId]
      return { ...current, [boardId]: { query, columns } }
    })
    contents.mutate((value) => ({
      ...value,
      columns: value.columns.map((item) => (item.column.id === columnId ? { ...item, loadingAll: true, allError: null } : item)),
    }))

    void (async () => {
      try {
        let offset = target.items.length
        let total = target.total
        const known = new Set(target.items.map((task) => task.id))
        while (offset < total) {
          const page = await loadColumnTasks(projectId, boardId, columnId, offset, BOARD_FETCH_SIZE, { query: queryText })
          if (latestContents.current?.epoch !== epoch) return
          if (!page) throw new Error(t('board.missing'))
          const fresh = page.data.filter((task) => !known.has(task.id))
          for (const task of page.data) known.add(task.id)
          total = page.totalCount
          let ancestors: TaskRef[] = []
          const parentIds = Array.from(new Set(
            page.data.filter((task) => task.parentIds.length > 0).map((task) => task.id),
          ))
          if (parentIds.length > 0) {
            try {
              ancestors = await loadTaskAncestors(projectId, parentIds)
            } catch {
              // Parent chains are decoration: a failed lookup must not stop the page from rendering.
              ancestors = []
            }
            if (latestContents.current?.epoch !== epoch) return
          }
          contents.mutate((value) => {
            const column = value.columns.find((item) => item.column.id === columnId)
            // A reload of the board (first pages only) wins over a show-all request still in flight.
            if (!column || !column.loadingAll) return value
            const loaded = new Set(column.items.map((task) => task.id))
            const knownAncestors = new Set(value.ancestors.map((ancestor) => ancestor.id))
            return {
              ...value,
              ancestors: [...value.ancestors, ...ancestors.filter((ancestor) => !knownAncestors.has(ancestor.id))],
              columns: value.columns.map((item) => (item.column.id === columnId
                ? { ...item, items: [...item.items, ...fresh.filter((task) => !loaded.has(task.id))], total }
                : item)),
            }
          })
          if (latestContents.current?.epoch !== epoch) return
          if (page.data.length === 0) break
          offset += page.data.length
        }
        if (latestContents.current?.epoch !== epoch) return
        contents.mutate((value) => ({
          ...value,
          columns: value.columns.map((item) => (item.column.id === columnId && item.loadingAll ? { ...item, loadingAll: false } : item)),
        }))
      } catch (err) {
        if (latestContents.current?.epoch !== epoch) return
        contents.mutate((value) => ({
          ...value,
          columns: value.columns.map((item) => (item.column.id === columnId && item.loadingAll
            ? { ...item, loadingAll: false, allError: errorText(err) }
            : item)),
        }))
      } finally {
        loadingAllColumns.current.delete(loadingKey)
      }
    })()
  }

  const chooseBoard = (id: string) => {
    setPeekTaskId(null)
    setSearchParams((current) => {
      const next = new URLSearchParams(current)
      next.set('board', id)
      next.delete('new')
      return next
    }, { replace: true })
    setPickerOpen(false)
  }

  const openEditor = (target: Board | null) => {
    setPickerOpen(false)
    setEditor({ board: target })
  }

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.defaultPrevented) return
      const target = event.target as HTMLElement | null
      const typing = target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT' || target.isContentEditable)
      const mod = event.metaKey || event.ctrlKey
      if (mod && event.altKey && event.key.toLowerCase() === 'e') {
        event.preventDefault()
        if (board) setEditor({ board })
        return
      }
      if (!mod && !event.altKey && event.key === 'Escape' && peekTaskId) {
        event.preventDefault()
        setPeekTaskId(null)
        return
      }
      if (!mod && !event.altKey && event.key === '/' && !typing) {
        event.preventDefault()
        queryInputRef.current?.focus()
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [board, peekTaskId])

  useEffect(() => {
    if (!moveMenu) return
    const menu = moveMenuRef.current
    const first = menu?.querySelector<HTMLButtonElement>('button:not(:disabled)')
    ;(first ?? menu)?.focus()
    const closeOnOutside = (event: PointerEvent) => {
      if (menu?.contains(event.target as Node)) return
      setMoveMenu(null)
    }
    const closeOnScroll = (event: Event) => {
      if (menu?.contains(event.target as Node)) return
      setMoveMenu(null)
    }
    const onMenuKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        event.preventDefault()
        event.stopPropagation()
        setMoveMenu(null)
        return
      }
      if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp' && event.key !== 'Home' && event.key !== 'End') return
      event.preventDefault()
      const items = Array.from(menu?.querySelectorAll<HTMLButtonElement>('button:not(:disabled)') ?? [])
      if (items.length === 0) return
      const index = items.indexOf(document.activeElement as HTMLButtonElement)
      let nextIndex: number
      if (event.key === 'Home') nextIndex = 0
      else if (event.key === 'End') nextIndex = items.length - 1
      else if (index < 0) nextIndex = event.key === 'ArrowDown' ? 0 : items.length - 1
      else nextIndex = (index + (event.key === 'ArrowDown' ? 1 : -1) + items.length) % items.length
      items[nextIndex]?.focus()
    }
    document.addEventListener('pointerdown', closeOnOutside)
    window.addEventListener('scroll', closeOnScroll, true)
    window.addEventListener('resize', closeOnScroll)
    window.addEventListener('keydown', onMenuKeyDown, true)
    return () => {
      document.removeEventListener('pointerdown', closeOnOutside)
      window.removeEventListener('scroll', closeOnScroll, true)
      window.removeEventListener('resize', closeOnScroll)
      window.removeEventListener('keydown', onMenuKeyDown, true)
      moveMenuReturnFocus.current?.focus()
      moveMenuReturnFocus.current = null
    }
  }, [moveMenu])

  const boardLock = board ? locks.byOther('board', board.id) : undefined
  const boardTaskLink = (taskId: string, boardId: string) =>
    `${base}/tasks/${taskId}?from=boards&board=${encodeURIComponent(boardId)}`
  const peekTask = peekTaskId ? columnData.flatMap((column) => column.items).find((task) => task.id === peekTaskId) : undefined
  const cardCount = columnData.reduce((sum, column) => sum + column.items.length, 0)
  const outside = !query ? outsideCount.data ?? 0 : 0
  const loadedStatusNames = (column: BoardColumn) =>
    column.statusIds.map((id) => statusById.get(id)?.name ?? '—').join(' · ')
  const hasPendingMove = Object.keys(moving).length > 0

  const renderCard = (task: TaskListItem, column: BoardColumn, pending: boolean) => {
    const status = statusById.get(task.statusId)
    const type = typeById.get(task.typeId)
    const typeIndex = settings?.taskTypes.findIndex((item) => item.id === task.typeId) ?? -1
    const typeColor = NATIVE_TAG_COLORS[(Math.max(typeIndex, 0) + 1) % NATIVE_TAG_COLORS.length]
    const tags = tagsFor(task)
    const parents = buildParentChains(task, ancestorsById)
    const isDragging = !pending && drag?.task.id === task.id
    const isMoving = !pending && moving[task.id] !== undefined
    const classes = ['board-card']
    if (pending) classes.push('is-pending')
    else {
      if (isDragging) classes.push('is-dragging')
      if (isMoving) classes.push('is-moving')
      if (peekTaskId === task.id) classes.push('is-selected')
    }

    return (
      <article
        key={pending ? `pending-${task.id}` : task.id}
        className={classes.join(' ')}
        draggable={pending ? false : !isMoving}
        role={pending ? undefined : 'button'}
        tabIndex={pending ? undefined : 0}
        aria-pressed={pending ? undefined : peekTaskId === task.id}
        aria-busy={pending ? true : undefined}
        onDragStart={pending ? undefined : (event) => {
          event.dataTransfer.effectAllowed = 'move'
          event.dataTransfer.setData('text/plain', task.id)
          setDrag({ task, fromColumnId: column.id })
        }}
        onDragEnd={pending ? undefined : () => {
          setDrag(null)
          setDragOver(null)
        }}
        onClick={pending ? undefined : (event) => {
          if ((event.target as HTMLElement).closest('a, button, input, select, textarea')) return
          setPeekTaskId((current) => (current === task.id ? null : task.id))
        }}
        onDoubleClick={pending ? undefined : (event) => {
          if ((event.target as HTMLElement).closest('a, button, input, select, textarea')) return
          navigate(boardTaskLink(task.id, board!.id))
        }}
        onKeyDown={pending ? undefined : (event) => {
          if (event.target !== event.currentTarget || (event.key !== 'Enter' && event.key !== ' ')) return
          event.preventDefault()
          setPeekTaskId((current) => (current === task.id ? null : task.id))
        }}
        onContextMenu={pending ? undefined : (event) => {
          event.preventDefault()
          const rect = event.currentTarget.getBoundingClientRect()
          moveMenuReturnFocus.current = event.currentTarget
          setMoveMenu({
            task,
            fromColumnId: column.id,
            x: event.clientX || rect.left,
            y: event.clientY || rect.top,
          })
        }}
      >
        {parents.chains.length > 0 && (
          <div className="board-card-parents">
            {parents.chains.map((chain, chainIndex) => {
              const nearest = chain[chain.length - 1]
              const nearestReference = prefixedReference(nearest.seriesNumbers, seriesList)
              return (
                <button
                  key={`${nearest.id}:${chainIndex}`}
                  type="button"
                  className="board-card-parent"
                  title={nearest.title}
                  onClick={(event) => {
                    event.stopPropagation()
                    setPeekTaskId(nearest.id)
                  }}
                >
                  <span className="board-card-parent-icon" aria-hidden="true" />
                  {chain.slice(0, -1).map((parent) => {
                    const parentReference = prefixedReference(parent.seriesNumbers, seriesList)
                    return (
                      <Fragment key={parent.id}>
                        {parentReference && <span className="board-card-parent-ref">{parentReference}</span>}
                        <span className="board-card-parent-sep" aria-hidden="true">›</span>
                      </Fragment>
                    )
                  })}
                  {nearestReference && <span className="board-card-parent-ref">{nearestReference}</span>}
                  <span className="board-card-parent-title">{nearest.title}</span>
                  {chainIndex === parents.chains.length - 1 && parents.more > 0 && (
                    <span className="board-card-parent-more">+{parents.more}</span>
                  )}
                </button>
              )
            })}
          </div>
        )}
        <div className="board-card-top">
          <StatusGlyph status={status} settings={settings} typeId={task.typeId} size={13} className="board-card-status" color="var(--mut)" />
          <span className="board-card-ref">{reference(task)}</span>
          {pending && <span className="board-card-spinner" role="status" aria-label={t('board.dropHint')} />}
        </div>
        <span className="board-card-title" title={task.title}>
          {task.title}
        </span>
        <div className="board-card-tags">
          {tags.map((tag) => (
            <span
              key={tag.key}
              className="tasks-tag"
              title={tag.label}
              style={{ color: tag.color, background: `color-mix(in srgb, ${tag.color} 15%, transparent)` }}
            >
              {tag.text}
            </span>
          ))}
          <span
            className="tasks-tag"
            style={{ color: typeColor, background: `color-mix(in srgb, ${typeColor} 15%, transparent)` }}
          >
            {type?.name ?? '—'}
          </span>
        </div>
      </article>
    )
  }

  const actions = board ? (
    <div className="board-top-actions">
      <div className="board-picker" ref={pickerRef}>
        <button
          type="button"
          className="board-action-button"
          aria-haspopup="menu"
          aria-expanded={pickerOpen}
          onClick={() => setPickerOpen((open) => !open)}
        >
          <IconBoards />
          <span className="board-action-label">{board.name}</span>
          <IconChevronDown />
        </button>
        {pickerOpen && (
          <div className="board-menu" role="menu" aria-label={t('board.pick')}>
            {data?.boards.map((item) => (
              <button
                key={item.id}
                type="button"
                role="menuitemradio"
                aria-checked={item.id === board.id}
                className={item.id === board.id ? 'is-active' : undefined}
                onClick={() => chooseBoard(item.id)}
              >
                <span>{item.name}</span>
                {item.id === board.id && <span className="board-menu-check" aria-hidden="true">✓</span>}
              </button>
            ))}
            <div className="board-menu-separator" />
            <button type="button" role="menuitem" onClick={() => openEditor(null)}>
              <IconPlus />
              <span>{t('palette.newBoard')}</span>
            </button>
          </div>
        )}
      </div>
      <button type="button" className="board-action-button" onClick={() => openEditor(board)} title={t('board.editHelp')}>
        <IconEdit />
        <span>{t('board.edit')}</span>
      </button>
      {boardLock && <LockBadge lock={boardLock} />}
    </div>
  ) : null

  return (
    <div className="page boards-page" aria-busy={!data && !source.error ? true : undefined}>
      {source.error && !data && <ErrorState message={source.error} />}
      {!data && !source.error && <LoadingState />}

      {data && data.boards.length === 0 && (
        <div className="boards-empty">
          <span className="boards-empty-icon" aria-hidden="true"><IconBoards /></span>
          <EmptyState>{t('board.noBoards')}</EmptyState>
          <button type="button" className="button button-primary" onClick={() => openEditor(null)}>
            <IconPlus />
            {t('palette.newBoard')}
          </button>
        </div>
      )}

      {data && board && (
        <div className="board-layout">
          <div className="board-main">
          <div className="tasks-querybar boards-querybar">
            <label className="tasks-querybox">
              <span className="tasks-query-icon" aria-hidden="true"><IconSearch /></span>
              <QueryInput inputRef={queryInputRef} value={queryInput} onChange={setQueryInput} onApply={() => setQuery(queryInput.trim())} />
            </label>
            <span className="tasks-found">{t('board.cards', cardCount)}</span>
          </div>

          {outside > 0 && (
            <div className="board-outside-line">
              <span>{t('board.outside', outside)}</span>
              <button type="button" onClick={() => setOutsideOpen(true)}>{t('board.outsideShow')}</button>
            </div>
          )}

          {moveError && <div className="error-message boards-error" role="alert">{moveError}</div>}

          {!contents.data && !contents.error && <div className="boards-state"><LoadingState /></div>}
          {contents.error && <div className="boards-state"><ErrorState message={contents.error} /></div>}

          {contents.data && (
            <div className="board-canvas" aria-busy={hasPendingMove ? true : undefined}>
              <div className="board-columns">
                {columnData.map(({ column, items, total, error, loadingAll, allError }) => (
                  <section
                    key={column.id}
                    className={`board-column${dragOver === column.id ? ' is-over' : ''}`}
                    aria-label={column.name}
                    aria-busy={loadingAll ? true : undefined}
                    onDragOver={(event) => {
                      if (!drag || drag.fromColumnId === column.id) return
                      event.preventDefault()
                      event.dataTransfer.dropEffect = 'move'
                      if (dragOver !== column.id) setDragOver(column.id)
                    }}
                    onDrop={(event) => {
                      event.preventDefault()
                      if (drag && drag.fromColumnId !== column.id) void moveTask(drag.task, drag.fromColumnId, column)
                      setDrag(null)
                      setDragOver(null)
                    }}
                  >
                    <header className="board-column-head">
                      <span className="board-column-name" title={column.name}>{column.name}</span>
                      <span className="board-column-count">{total}</span>
                    </header>

                    {(column.query || column.statusIds.length > 1) && (
                      <div className="board-column-chips">
                        {column.query && <span className="board-chip board-chip-query" title={column.query}>{column.query}</span>}
                        <span className="board-chip" title={loadedStatusNames(column)}>{loadedStatusNames(column)}</span>
                      </div>
                    )}

                    {error && <p className="board-column-error" role="alert">{error}</p>}

                    <div className="board-card-list">
                      {Object.values(moving)
                        .filter((item) => item.toColumnId === column.id && item.fromColumnId !== column.id)
                        .map((item) => renderCard(item.task, column, true))}
                      {items.map((task) => renderCard(task, column, false))}
                    </div>

                    {allError && <p className="board-column-error" role="alert">{allError}</p>}

                    {loadingAll ? (
                      <div className="board-column-more board-column-more-loading" role="status">
                        <span className="board-column-more-spinner" aria-hidden="true" />
                        {t('web.common.loading')}
                      </div>
                    ) : !error && total > items.length ? (
                      <button type="button" className="board-column-more" onClick={() => loadAllColumn(column.id)}>
                        {t('board.showAll', total)}
                      </button>
                    ) : null}
                  </section>
                ))}
              </div>
            </div>
          )}
          </div>
          {peekTaskId && settings && (
            <TaskPeekPanel
              projectId={projectId!}
              taskId={peekTaskId}
              reference={peekTask ? reference(peekTask) : undefined}
              onOpenTask={setPeekTaskId}
              onClose={() => setPeekTaskId(null)}
              onDeleted={() => {
                setPeekTaskId(null)
                reload()
              }}
              origin={{ section: 'boards', boardId: board.id }}
            />
          )}
        </div>
      )}

      {actionsRoot && actions && createPortal(actions, actionsRoot)}

      {moveMenu && board && createPortal(
        <div
          ref={moveMenuRef}
          className="board-move-menu"
          role="menu"
          aria-label={t('board.moveTo')}
          tabIndex={-1}
          style={{
            left: Math.max(8, Math.min(moveMenu.x, window.innerWidth - 242)),
            top: Math.max(8, Math.min(moveMenu.y, window.innerHeight - 80)),
          }}
        >
          <div className="board-move-menu-label">{t('board.moveTo')}</div>
          {board.columns.map((column) => (
            <button
              key={column.id}
              type="button"
              role="menuitem"
              className="board-move-menu-item"
              disabled={column.id === moveMenu.fromColumnId || moving[moveMenu.task.id] !== undefined}
              onClick={() => {
                setMoveMenu(null)
                void moveTask(moveMenu.task, moveMenu.fromColumnId, column)
              }}
            >
              {column.name}
            </button>
          ))}
        </div>,
        document.body,
      )}

      <Dialog open={outsideOpen} title={t('board.outsideTitle')} onClose={() => setOutsideOpen(false)}>
        <div className="board-outside-body">
          {outsideRows.error ? (
            <ErrorState message={outsideRows.error} />
          ) : !outsideRows.data ? (
            <LoadingState />
          ) : outsideRows.data.length === 0 ? (
            <EmptyState>{t('board.outsideEmpty')}</EmptyState>
          ) : (
            <div className="board-outside-list">
              {outsideRows.data.map((task) => (
                <Link
                  key={task.id}
                  className="board-outside-row"
                  to={taskRoute(projectId!, task.id, { section: 'boards', boardId: board?.id })}
                  onClick={() => setOutsideOpen(false)}
                >
                  <span className="board-outside-ref">{reference(task)}</span>
                  <span className="board-outside-title">{task.title}</span>
                  <span className="board-outside-status">{statusById.get(task.statusId)?.name ?? '—'}</span>
                </Link>
              ))}
            </div>
          )}
          <p className="board-editor-hint">{t('board.outsideBody')}</p>
          <div className="dialog-footer">
            <button type="button" className="button button-secondary" onClick={() => setOutsideOpen(false)}>
              {t('board.close')}
            </button>
          </div>
        </div>
      </Dialog>

      {editor && data && (
        <BoardEditorDialog
          key={editor.board?.id ?? 'new'}
          board={editor.board}
          settings={data.settings}
          projectId={projectId!}
          lockedBy={editor.board ? locks.byOther('board', editor.board.id) : undefined}
          onClose={() => setEditor(null)}
          onSaved={(saved) => {
            setEditor(null)
            setSearchParams((current) => {
              const next = new URLSearchParams(current)
              next.set('board', saved.id)
              next.delete('new')
              return next
            }, { replace: true })
            source.reload()
            setRefreshKey((value) => value + 1)
          }}
          onDeleted={() => {
            setEditor(null)
            setSearchParams((current) => {
              const next = new URLSearchParams(current)
              next.delete('board')
              next.delete('new')
              return next
            }, { replace: true })
            source.reload()
            setRefreshKey((value) => value + 1)
          }}
        />
      )}
    </div>
  )
}

export default BoardsPage
