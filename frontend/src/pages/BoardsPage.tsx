import { useEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { Link, useParams, useSearchParams } from 'react-router'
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
import { loadBoards, loadColumnTasks, loadPersonPeople, loadProjectSettings, loadProjectStats, loadSeries, loadTasks } from '../reads'
import type { Board, BoardColumn, FieldDefinition, ProjectSettings, TaskListItem } from '../types'
import BoardEditorDialog from './BoardEditorDialog'
import BoardTaskPeekPanel from './BoardTaskPeekPanel'
import { workspaceBase } from '../workspace'
import { loadBoardQueries, saveBoardQueries } from '../taskViewState'
import '../styles/settings.css'
import '../styles/tasks.css'
import '../styles/boards.css'

type LoadedColumn = {
  column: BoardColumn
  items: TaskListItem[]
  total: number
  error: string | null
}

const tagColors = ['#5b8def', '#2fa36b', '#a06de8', '#c78b2e', '#cf6575', '#2d9da7']

function tagColor(text: string): string {
  let hash = 0
  for (let index = 0; index < text.length; index += 1) hash = (hash * 31 + text.charCodeAt(index)) | 0
  return tagColors[Math.abs(hash) % tagColors.length]
}

function BoardsPage() {
  const t = useT()
  const toast = useToast()
  const { projectId } = useParams()
  const [searchParams, setSearchParams] = useSearchParams()
  const base = `/projects/${projectId}`
  const locks = useLocks(projectId!)
  const requestedBoardId = searchParams.get('board')
  const newBoardRequested = searchParams.get('new') === '1'
  const [editor, setEditor] = useState<{ board: Board | null } | null>(() => newBoardRequested ? { board: null } : null)
  const [queryInput, setQueryInput] = useState('')
  const [query, setQuery] = useState('')
  const [queryBoardId, setQueryBoardId] = useState<string | null>(null)
  const [pickerOpen, setPickerOpen] = useState(false)
  const [drag, setDrag] = useState<{ task: TaskListItem; fromColumnId: string } | null>(null)
  const [dragOver, setDragOver] = useState<string | null>(null)
  const [refreshKey, setRefreshKey] = useState(0)
  const [actionsRoot, setActionsRoot] = useState<HTMLElement | null>(null)
  const [outsideOpen, setOutsideOpen] = useState(false)
  const [peekTaskId, setPeekTaskId] = useState<string | null>(null)
  const pickerRef = useRef<HTMLDivElement>(null)
  const queryInputRef = useRef<HTMLInputElement>(null)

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

  const columns = useLoad(async () => {
    if (!board || queryBoardId !== board.id) return [] as LoadedColumn[]
    const results = await Promise.all(board.columns.map(async (column): Promise<LoadedColumn> => {
      const items: TaskListItem[] = []
      let total = 0
      try {
        do {
          const page = await loadColumnTasks(projectId!, board.id, column.id, items.length, 200, {
            query: query || undefined,
          })
          if (!page) return { column, items: [], total: 0, error: t('board.missing') }
          items.push(...page.data)
          total = page.totalCount
          if (page.data.length === 0) break
        } while (items.length < total)
        return { column, items, total, error: null }
      } catch (err) {
        return { column, items: [], total: 0, error: errorText(err) }
      }
    }))
    return results
  }, [projectId, board?.id, board?.version, query, refreshKey, queryBoardId])

  const outsideIds = (columns.data ?? []).flatMap((column) => column.items.map((task) => task.id))
  const outsideIdsKey = outsideIds.join(',')
  const outsideTypeIds = board && data
    ? data.settings.taskTypes.filter((type) => board.statusSetIds.includes(type.statusSetId)).map((type) => type.id)
    : []
  const outsideTypeKey = outsideTypeIds.join(',')
  const outsideCount = useLoad(async () => {
    if (!columns.data || !board || !outsideTypeIds.length || query) return 0
    const page = await loadTasks(projectId!, 0, 1, { typeIds: outsideTypeIds })
    return Math.max(0, page.totalCount - new Set(outsideIds).size)
  }, [projectId, board?.id, board?.statusSetIds.join(','), outsideTypeKey, outsideIdsKey, query, refreshKey])
  const outsideRows = useLoad(async () => {
    if (!outsideOpen || !outsideTypeIds.length) return [] as TaskListItem[]
    const rows: TaskListItem[] = []
    let total = 0
    do {
      const page = await loadTasks(projectId!, rows.length, 200, { typeIds: outsideTypeIds })
      rows.push(...page.data)
      total = page.totalCount
      if (page.data.length === 0) break
    } while (rows.length < total)
    const inColumns = new Set(outsideIdsKey ? outsideIdsKey.split(',') : [])
    return rows.filter((task) => !inColumns.has(task.id))
  }, [outsideOpen, projectId, outsideIdsKey, outsideTypeKey, refreshKey])

  useEffect(() => {
    const timer = window.setTimeout(() => setQuery(queryInput.trim()), 250)
    return () => window.clearTimeout(timer)
  }, [queryInput])

  useEffect(() => {
    if (!boardId) return
    const saved = loadBoardQueries(workspaceBase, projectId!)[boardId] ?? ''
    // A board switch restores its own filter text and makes it the active query source.
    // oxlint-disable-next-line react/set-state-in-effect
    setQueryInput(saved)
    setQuery(saved)
    setQueryBoardId(boardId)
  }, [boardId, projectId])

  useEffect(() => {
    if (!boardId || queryBoardId !== boardId) return
    const queries = loadBoardQueries(workspaceBase, projectId!)
    if ((queries[boardId] ?? '') === queryInput) return
    saveBoardQueries(workspaceBase, projectId!, { ...queries, [boardId]: queryInput })
  }, [queryInput, boardId, queryBoardId, projectId])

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
  const { busy: moving, error: moveError, run } = useAction(reload)

  const settings: ProjectSettings | undefined = data?.settings
  const typeById = new Map((settings?.taskTypes ?? []).map((type) => [type.id, type]))
  const statusById = new Map((settings?.statuses ?? []).map((status) => [status.id, status]))
  const fieldById = new Map((settings?.fields ?? []).map((field) => [field.id, field]))
  const enumById = new Map((settings?.enums ?? []).map((item) => [item.id, item]))
  const seriesById = new Map((data?.series ?? []).map((series) => [series.id, series]))
  const peopleById = new Map((data?.people ?? []).map((person) => [person.id, person]))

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
    const tags: { text: string; label: string; key: string }[] = []
    for (const field of task.fields) {
      const definition: Pick<FieldDefinition, 'name' | 'type' | 'enumId'> | undefined =
        field.own ?? fieldById.get(field.fieldId)
      for (const value of field.values) {
        if (!value) continue
        let text = value
        if (definition?.type === 'person') text = peopleById.get(value)?.username ?? value
        else if (definition?.type === 'enum') text = enumById.get(definition.enumId ?? '')?.values.find((item) => item.id === value)?.name ?? value
        tags.push({ text, label: definition?.name ?? '', key: `${field.fieldId}:${value}` })
      }
    }
    return tags.slice(0, 2)
  }

  const moveTask = async (task: TaskListItem, fromColumnId: string, toColumn: BoardColumn) => {
    if (!board || fromColumnId === toColumn.id) return
    const ok = await run(() =>
      api(`${base}/boards/${board.id}/columns/${toColumn.id}/move`, {
        method: 'POST',
        body: { taskId: task.id, version: task.version },
      }),
    )
    if (ok) toast(t('board.moved', reference(task), toColumn.name))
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

  const boardLock = board ? locks.byOther('board', board.id) : undefined
  const columnData = columns.data ?? []
  const peekTask = peekTaskId ? columnData.flatMap((column) => column.items).find((task) => task.id === peekTaskId) : undefined
  const cardCount = columnData.reduce((sum, column) => sum + column.items.length, 0)
  const outside = !query ? outsideCount.data ?? 0 : 0
  const loadedStatusNames = (column: BoardColumn) =>
    column.statusIds.map((id) => statusById.get(id)?.name ?? '—').join(' · ')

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

          {!columns.data && !columns.error && <div className="boards-state"><LoadingState /></div>}
          {columns.error && <div className="boards-state"><ErrorState message={columns.error} /></div>}

          {columns.data && (
            <div className="board-canvas" aria-busy={moving ? true : undefined}>
              <div className="board-columns">
                {columnData.map(({ column, items, total, error }) => (
                  <section
                    key={column.id}
                    className={`board-column${dragOver === column.id ? ' is-over' : ''}`}
                    aria-label={column.name}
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
                      {items.map((task) => {
                        const status = statusById.get(task.statusId)
                        const type = typeById.get(task.typeId)
                        const tags = tagsFor(task)
                        return (
                          <article
                            key={task.id}
                            className={`board-card${drag?.task.id === task.id ? ' is-dragging' : ''}${peekTaskId === task.id ? ' is-selected' : ''}`}
                            draggable={!moving}
                            role="button"
                            tabIndex={0}
                            aria-pressed={peekTaskId === task.id}
                            onDragStart={(event) => {
                              event.dataTransfer.effectAllowed = 'move'
                              event.dataTransfer.setData('text/plain', task.id)
                              setDrag({ task, fromColumnId: column.id })
                            }}
                            onDragEnd={() => {
                              setDrag(null)
                              setDragOver(null)
                            }}
                            onClick={(event) => {
                              if ((event.target as HTMLElement).closest('a, button, input, select, textarea')) return
                              setPeekTaskId((current) => (current === task.id ? null : task.id))
                            }}
                            onKeyDown={(event) => {
                              if (event.target !== event.currentTarget || (event.key !== 'Enter' && event.key !== ' ')) return
                              event.preventDefault()
                              setPeekTaskId((current) => (current === task.id ? null : task.id))
                            }}
                          >
                            <div className="board-card-top">
                              <StatusGlyph status={status} settings={settings} typeId={task.typeId} size={12} className="board-card-status" />
                              <span className="board-card-ref">{reference(task)}</span>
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
                                  style={{ color: tagColor(tag.label || tag.text), background: `color-mix(in srgb, ${tagColor(tag.label || tag.text)} 15%, transparent)` }}
                                >
                                  {tag.text}
                                </span>
                              ))}
                              <span
                                className="tasks-tag"
                                style={{ color: tagColor(type?.name ?? ''), background: `color-mix(in srgb, ${tagColor(type?.name ?? '')} 15%, transparent)` }}
                              >
                                {type?.name ?? '—'}
                              </span>
                            </div>
                          </article>
                        )
                      })}
                    </div>
                  </section>
                ))}
              </div>
            </div>
          )}
          </div>
          {peekTaskId && settings && (
            <BoardTaskPeekPanel
              projectId={projectId!}
              taskId={peekTaskId}
              reference={peekTask ? reference(peekTask) : '—'}
              onClose={() => setPeekTaskId(null)}
            />
          )}
        </div>
      )}

      {actionsRoot && actions && createPortal(actions, actionsRoot)}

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
                <Link key={task.id} className="board-outside-row" to={`${base}/tasks/${task.id}`} onClick={() => setOutsideOpen(false)}>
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
