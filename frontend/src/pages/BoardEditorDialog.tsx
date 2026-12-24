import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { useBlocker } from 'react-router'
import { api, ApiError } from '../api'
import { errorText, queryIssueText } from '../errors'
import { useT } from '../i18n'
import { useConfirm, useToast } from '../components/feedback'
import { LockBadge } from '../components/LockBadge'
import { Dialog } from '../components/Feedback.tsx'
import QueryInput from '../components/QueryInput'
import { IconArrowDown, IconArrowUp, IconPlus, IconTrash } from '../components/Icons'
import { useEditLock } from '../hooks/useEditLock'
import { loadBoard, loadTaskQueryAnalysis } from '../reads'
import type { Board, EditLock, ProjectSettings, TaskQueryAnalysis, TaskQueryIssue } from '../types'

type ColumnDraft = {
  key: string
  id: string | null
  name: string
  statusIds: string[]
  dropStatuses: Record<string, string>
  query: string
}

type BoardDraft = {
  name: string
  statusSetIds: string[]
  columns: ColumnDraft[]
}

type ColumnQueryCheck = {
  text: string
  cursor: number
  analysis: TaskQueryAnalysis | null
  unavailable: string | null
}

let draftSequence = 0
const nextKey = () => `draft-${++draftSequence}`

function initialDraft(board: Board | null, settings: ProjectSettings): BoardDraft {
  if (board) {
    return {
      name: board.name,
      statusSetIds: [...board.statusSetIds],
      columns: board.columns.map((column) => ({
        key: column.id,
        id: column.id,
        name: column.name,
        statusIds: [...column.statusIds],
        dropStatuses: { ...column.dropStatuses },
        query: column.query ?? '',
      })),
    }
  }
  const firstSet = settings.statusSets[0]
  const statusById = new Map(settings.statuses.map((status) => [status.id, status]))
  return {
    name: '',
    statusSetIds: firstSet ? [firstSet.id] : [],
    columns: firstSet
      ? firstSet.statusIds.map((statusId) => ({
          key: nextKey(),
          id: null,
          name: statusById.get(statusId)?.name ?? '',
          statusIds: [statusId],
          dropStatuses: {},
          query: '',
        }))
      : [],
  }
}

function sameIdSet(left: string[], right: string[]): boolean {
  if (left.length !== right.length) return false
  const ids = new Set(left)
  return right.every((id) => ids.has(id))
}

/** Compares drafts semantically: display order of columns matters, order inside a set of ids does not. */
function sameDraft(left: BoardDraft, right: BoardDraft): boolean {
  if (left.name !== right.name || !sameIdSet(left.statusSetIds, right.statusSetIds)) return false
  if (left.columns.length !== right.columns.length) return false
  return left.columns.every((column, index) => {
    const other = right.columns[index]
    if (column.id !== other.id || column.name !== other.name || column.query !== other.query) return false
    if (!sameIdSet(column.statusIds, other.statusIds)) return false
    const keys = Object.keys(column.dropStatuses)
    return keys.length === Object.keys(other.dropStatuses).length
      && keys.every((key) => column.dropStatuses[key] === other.dropStatuses[key])
  })
}

function BoardEditorDialog({
  board,
  settings,
  projectId,
  onClose,
  onSaved,
  onDeleted,
  lockedBy,
}: {
  board: Board | null
  settings: ProjectSettings
  projectId: string
  lockedBy?: EditLock
  onClose: () => void
  onSaved: (board: Board) => void
  onDeleted: (board: Board) => void
}) {
  const t = useT()
  const confirm = useConfirm()
  const toast = useToast()
  const base = `/projects/${projectId}`
  const [baseline, setBaseline] = useState<BoardDraft>(() => initialDraft(board, settings))
  const [draft, setDraft] = useState<BoardDraft>(baseline)
  const [record, setRecord] = useState<Board | null>(() => board)
  const [error, setError] = useState<string | null>(null)
  const [conflict, setConflict] = useState<'save' | 'delete' | null>(null)
  const [busy, setBusy] = useState(false)
  const [queryChecks, setQueryChecks] = useState<Record<string, ColumnQueryCheck>>({})
  const queryChecksRef = useRef<Record<string, ColumnQueryCheck>>({})
  const [queryCursors, setQueryCursors] = useState<Record<string, number>>({})
  const querySequences = useRef<Record<string, number>>({})
  const closingRef = useRef(false)
  const busyRef = useRef(false)
  const savedRef = useRef(false)
  const blockerPromptRef = useRef(false)
  const discardPromptRef = useRef<Promise<boolean> | null>(null)
  const [lockReady, setLockReady] = useState(board === null)
  const { lock, unlock } = useEditLock(setError)

  const storeQueryCheck = (key: string, check: ColumnQueryCheck) => {
    const next = { ...queryChecksRef.current, [key]: check }
    queryChecksRef.current = next
    setQueryChecks(next)
  }

  useEffect(() => {
    if (!board) return
    let cancelled = false
    void lock(`/projects/${projectId}/boards/${board.id}`).then((result) => {
      if (cancelled || 'cancelled' in result) return
      if (!result.ok) {
        setError(result.problem)
        return
      }
      setLockReady(true)
    })
    return () => {
      cancelled = true
      unlock()
    }
  }, [board, projectId, lock, unlock])

  // The same TaskQueryAnalysis as the task list, per column and debounced while typing.
  useEffect(() => {
    const timers: number[] = []
    for (const column of draft.columns) {
      if (!column.query.trim()) continue
      const cursor = queryCursors[column.key] ?? column.query.length
      const current = queryChecksRef.current[column.key]
      if (current && current.text === column.query && current.cursor === cursor) continue
      const sequence = (querySequences.current[column.key] ?? 0) + 1
      querySequences.current[column.key] = sequence
      timers.push(window.setTimeout(() => {
        void loadTaskQueryAnalysis(projectId, column.query, cursor).then(
          (analysis) => {
            if (querySequences.current[column.key] !== sequence) return
            storeQueryCheck(column.key, { text: column.query, cursor, analysis, unavailable: null })
          },
          (cause: unknown) => {
            if (querySequences.current[column.key] !== sequence) return
            storeQueryCheck(column.key, { text: column.query, cursor, analysis: null, unavailable: errorText(cause) })
          },
        )
      }, 250))
    }
    return () => {
      for (const timer of timers) window.clearTimeout(timer)
    }
  }, [draft.columns, queryCursors, projectId])

  const blocked = busy || !lockReady || !!lockedBy
  const dirty = !sameDraft(draft, baseline)

  const askDiscard = useCallback((): Promise<boolean> => {
    if (!dirty) return Promise.resolve(true)
    if (discardPromptRef.current) return discardPromptRef.current
    const pending = confirm({
      title: t('taskCreate.discardTitle'),
      description: t('board.discardBody'),
      confirmLabel: t('taskCreate.discard'),
      cancelLabel: t('taskCreate.keepEditing'),
      danger: true,
    }).finally(() => {
      discardPromptRef.current = null
    })
    discardPromptRef.current = pending
    return pending
  }, [confirm, dirty, t])

  // Any in-app navigation (sidebar, a link, browser history, a board replacement
  // through the URL/search params) waits for the same discard confirmation as
  // Cancel. A clean, submitting or just-saved form is never blocked.
  const blocker = useBlocker(({ currentLocation, nextLocation }) =>
    dirty
    && !busyRef.current
    && !savedRef.current
    && (currentLocation.pathname !== nextLocation.pathname
      || currentLocation.search !== nextLocation.search
      || currentLocation.hash !== nextLocation.hash),
  )

  useEffect(() => {
    if (blocker.state !== 'blocked') {
      blockerPromptRef.current = false
      return
    }
    if (blockerPromptRef.current) return
    blockerPromptRef.current = true
    void (async () => {
      try {
        const discard = await askDiscard()
        if (discard) blocker.proceed()
        else blocker.reset()
      } finally {
        blockerPromptRef.current = false
      }
    })()
  }, [askDiscard, blocker])

  useEffect(() => {
    if (!dirty) return
    const onBeforeUnload = (event: BeforeUnloadEvent) => {
      if (busyRef.current || savedRef.current) return
      event.preventDefault()
      event.returnValue = ''
    }
    window.addEventListener('beforeunload', onBeforeUnload)
    return () => window.removeEventListener('beforeunload', onBeforeUnload)
  }, [dirty])

  const setById = new Map(settings.statusSets.map((set) => [set.id, set]))
  const statusById = new Map(settings.statuses.map((status) => [status.id, status]))
  const allowedStatuses = Array.from(new Set(draft.statusSetIds.flatMap((id) => setById.get(id)?.statusIds ?? [])))
    .map((id) => statusById.get(id))
    .filter((status): status is ProjectSettings['statuses'][number] => Boolean(status))

  const updateColumn = (key: string, patch: Partial<ColumnDraft>) => {
    setDraft((current) => ({
      ...current,
      columns: current.columns.map((column) => (column.key === key ? { ...column, ...patch } : column)),
    }))
  }

  const setQueryCursor = (key: string, cursor: number) => {
    setQueryCursors((current) => (current[key] === cursor ? current : { ...current, [key]: cursor }))
  }

  const toggleSet = (id: string) => {
    setDraft((current) => {
      const statusSetIds = current.statusSetIds.includes(id)
        ? current.statusSetIds.filter((entry) => entry !== id)
        : [...current.statusSetIds, id]
      const selected = new Set(statusSetIds)
      const allowed = new Set(statusSetIds.flatMap((entry) => setById.get(entry)?.statusIds ?? []))
      return {
        ...current,
        statusSetIds,
        columns: current.columns.map((column) => {
          const statusIds = column.statusIds.filter((statusId) => allowed.has(statusId))
          const dropStatuses = Object.fromEntries(
            Object.entries(column.dropStatuses).filter(([setId, statusId]) => selected.has(setId) && statusIds.includes(statusId)),
          )
          return { ...column, statusIds, dropStatuses }
        }),
      }
    })
  }

  const toggleStatus = (key: string, statusId: string) => {
    setDraft((current) => ({
      ...current,
      columns: current.columns.map((column) => {
        if (column.key !== key) return column
        const statusIds = column.statusIds.includes(statusId)
          ? column.statusIds.filter((entry) => entry !== statusId)
          : [...column.statusIds, statusId]
        return {
          ...column,
          statusIds,
          dropStatuses: Object.fromEntries(Object.entries(column.dropStatuses).filter(([, value]) => statusIds.includes(value))),
        }
      }),
    }))
  }

  const setDrop = (key: string, setId: string, statusId: string) => {
    setDraft((current) => ({
      ...current,
      columns: current.columns.map((column) => {
        if (column.key !== key) return column
        const dropStatuses = { ...column.dropStatuses }
        if (statusId) dropStatuses[setId] = statusId
        else delete dropStatuses[setId]
        return { ...column, dropStatuses }
      }),
    }))
  }

  const moveColumn = (key: string, direction: -1 | 1) => {
    setDraft((current) => {
      const index = current.columns.findIndex((column) => column.key === key)
      const target = index + direction
      if (index < 0 || target < 0 || target >= current.columns.length) return current
      const columns = [...current.columns]
      ;[columns[index], columns[target]] = [columns[target], columns[index]]
      return { ...current, columns }
    })
  }

  const addColumn = () => {
    setDraft((current) => ({
      ...current,
      columns: [
        ...current.columns,
        { key: nextKey(), id: null, name: t('board.newColumn'), statusIds: [], dropStatuses: {}, query: '' },
      ],
    }))
  }

  const validate = () => {
    if (!draft.name.trim()) return t('board.nameRequired')
    if (draft.statusSetIds.length === 0) return t('board.setRequired')
    if (draft.columns.length === 0) return t('board.columnRequired')
    if (draft.columns.some((column) => !column.name.trim())) return t('board.columnNameRequired')
    return null
  }

  const queryCheckOf = (column: ColumnDraft): ColumnQueryCheck | undefined => {
    const check = queryChecks[column.key]
    return check?.text === column.query ? check : undefined
  }

  const queryIssuesOf = (column: ColumnDraft): TaskQueryIssue[] => queryCheckOf(column)?.analysis?.errors ?? []

  /** Runs the analysis for queries that have not been checked yet, so a quick Save cannot skip validation. */
  const analyzeQueriesNow = async (): Promise<Record<string, ColumnQueryCheck>> => {
    const results: Record<string, ColumnQueryCheck> = {}
    await Promise.all(draft.columns.map(async (column) => {
      if (!column.query.trim()) return
      const current = queryChecksRef.current[column.key]
      if (current && current.text === column.query && current.unavailable === null) {
        results[column.key] = current
        return
      }
      const cursor = queryCursors[column.key] ?? column.query.length
      const sequence = (querySequences.current[column.key] ?? 0) + 1
      querySequences.current[column.key] = sequence
      try {
        const analysis = await loadTaskQueryAnalysis(projectId, column.query, cursor)
        const check = { text: column.query, cursor, analysis, unavailable: null }
        results[column.key] = check
        storeQueryCheck(column.key, check)
      } catch (cause) {
        const check = { text: column.query, cursor, analysis: null, unavailable: errorText(cause) }
        results[column.key] = check
        storeQueryCheck(column.key, check)
      }
    }))
    return results
  }

  const queriesValid = async (): Promise<boolean> => {
    const results = await analyzeQueriesNow()
    const invalid = draft.columns.find((column) => (results[column.key]?.analysis?.errors.length ?? 0) > 0)
    if (!invalid) return true
    setError(queryIssueText(results[invalid.key]!.analysis!.errors[0]))
    return false
  }

  const startBusy = () => {
    busyRef.current = true
    setBusy(true)
  }

  const stopBusy = () => {
    busyRef.current = false
    setBusy(false)
  }

  const persistDraft = async (target: Board | null) => {
    const columns = draft.columns.map((column) => ({
      ...(column.id ? { id: column.id } : {}),
      name: column.name.trim(),
      statusIds: column.statusIds,
      dropStatuses: Object.keys(column.dropStatuses).length > 0 ? column.dropStatuses : null,
      query: column.query.trim() || null,
    }))
    try {
      const saved = target
        ? await api<Board>(`${base}/boards/${target.id}`, {
            method: 'PATCH',
            body: {
              name: draft.name.trim(),
              statusSetIds: draft.statusSetIds,
              columns,
              version: target.version,
            },
          })
        : await api<Board>(`${base}/boards`, {
            method: 'POST',
            body: { name: draft.name.trim(), statusSetIds: draft.statusSetIds, columns },
          })
      savedRef.current = true
      toast(t('board.saved'))
      onSaved(saved)
    } catch (err) {
      if (err instanceof ApiError && err.code === 'entity.modified') {
        // The server rejected our stale version. Keep the draft and let the user decide what to do next.
        setConflict('save')
        setError(null)
        return
      }
      setConflict(null)
      setError(t('board.saveFailed', errorText(err)))
    }
  }

  const reloadLatest = async (retry: boolean) => {
    if (!record || busyRef.current) return
    const conflictKind = conflict
    startBusy()
    setError(null)
    try {
      const fresh = await loadBoard(projectId, record.id)
      if (!fresh) {
        if (conflictKind === 'delete' && retry) {
          // Somebody already deleted the board (or it disappeared). The goal of
          // the retry is reached, so close the editor as a successful delete.
          toast(t('board.deleted', record.name))
          onDeleted(record)
          return
        }
        setError(t('board.missing'))
        return
      }
      setRecord(fresh)
      if (!retry) {
        const next = initialDraft(fresh, settings)
        setDraft(next)
        setBaseline(next)
        queryChecksRef.current = {}
        setQueryChecks({})
        setQueryCursors({})
        querySequences.current = {}
        setConflict(null)
        return
      }
      if (conflictKind === 'delete') {
        await deleteRecord(fresh)
        return
      }
      const validation = validate()
      if (validation) {
        setError(validation)
        return
      }
      if (!(await queriesValid())) return
      await persistDraft(fresh)
    } catch (err) {
      setError(t('board.saveFailed', errorText(err)))
    } finally {
      stopBusy()
    }
  }

  const requestClose = async () => {
    if (busy || closingRef.current) return
    closingRef.current = true
    try {
      if (!(await askDiscard())) return
      onClose()
    } finally {
      closingRef.current = false
    }
  }

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (busy) return
    const validation = validate()
    if (validation) {
      setError(validation)
      return
    }
    startBusy()
    setError(null)
    try {
      if (!(await queriesValid())) return
      await persistDraft(record)
    } finally {
      stopBusy()
    }
  }

  /** DELETE using the given record version; a 409 goes into the same recovery as a save conflict. */
  const deleteRecord = async (target: Board) => {
    setError(null)
    try {
      await api(`${base}/boards/${target.id}?version=${encodeURIComponent(target.version)}`, { method: 'DELETE' })
      toast(t('board.deleted', target.name))
      onDeleted(target)
    } catch (err) {
      if (err instanceof ApiError && err.code === 'entity.modified') {
        setConflict('delete')
        setError(null)
        return
      }
      setConflict(null)
      setError(t('board.deleteFailed', errorText(err)))
    }
  }

  const remove = async () => {
    if (!board || !record || busyRef.current) return
    const confirmed = await confirm({
      title: t('board.deleteTitle'),
      description: t('board.deleteBody', record.name),
      confirmLabel: t('web.common.delete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!confirmed) return
    startBusy()
    setError(null)
    try {
      await deleteRecord(record)
    } finally {
      stopBusy()
    }
  }

  return (
    <Dialog open title={board ? t('board.titleEdit') : t('board.titleNew')} onClose={() => void requestClose()} wide>
      <form className="board-editor" onSubmit={submit}>
        {error && <div className="error-message" role="alert">{error}</div>}
        {conflict && (
          <div className="error-message board-editor-conflict" role="alert">
            <span>{t(conflict === 'delete' ? 'board.deleteModified' : 'board.modified')}</span>
            <div className="board-editor-conflict-actions">
              <button
                type="button"
                className="button button-secondary"
                onClick={() => void reloadLatest(true)}
                disabled={blocked}
              >
                {t('board.retry')}
              </button>
              <button
                type="button"
                className="button button-secondary"
                onClick={() => void reloadLatest(false)}
                disabled={blocked}
              >
                {t('board.reload')}
              </button>
            </div>
          </div>
        )}
        {lockedBy && <div className="board-editor-lock"><LockBadge lock={lockedBy} /></div>}

        <label className="board-editor-field">
          <span>{t('board.name')}</span>
          <input
            className="input"
            value={draft.name}
            placeholder={t('board.namePlaceholder')}
            onChange={(event) => setDraft((current) => ({ ...current, name: event.target.value }))}
            disabled={blocked}
            autoFocus
          />
        </label>

        <fieldset className="board-editor-fieldset">
          <legend>{t('board.sets')}</legend>
          {settings.statusSets.length === 0 ? (
            <p className="board-editor-hint">{t('board.noSets')}</p>
          ) : (
            <div className="board-editor-checks">
              {settings.statusSets.map((set) => (
                <label key={set.id} className="board-editor-check">
                  <input
                    type="checkbox"
                    checked={draft.statusSetIds.includes(set.id)}
                    onChange={() => toggleSet(set.id)}
                    disabled={blocked}
                  />
                  <span>{set.name}</span>
                </label>
              ))}
            </div>
          )}
        </fieldset>

        <div className="board-editor-columns">
          {draft.columns.map((column, index) => {
            const queryCheck = queryCheckOf(column)
            const queryIssues = queryIssuesOf(column)
            const queryErrorId = `board-editor-query-error-${column.key}`
            return (
              <section className="board-editor-column" key={column.key}>
                <div className="board-editor-column-head">
                  <input
                    className="input"
                    value={column.name}
                    aria-label={t('board.columnName')}
                    placeholder={t('board.columnName')}
                    onChange={(event) => updateColumn(column.key, { name: event.target.value })}
                    disabled={blocked}
                  />
                  <button
                    type="button"
                    className="board-editor-icon"
                    title={t('board.columnMoveUp')}
                    aria-label={t('board.columnMoveUp')}
                    disabled={blocked || index === 0}
                    onClick={() => moveColumn(column.key, -1)}
                  >
                    <IconArrowUp />
                  </button>
                  <button
                    type="button"
                    className="board-editor-icon"
                    title={t('board.columnMoveDown')}
                    aria-label={t('board.columnMoveDown')}
                    disabled={blocked || index === draft.columns.length - 1}
                    onClick={() => moveColumn(column.key, 1)}
                  >
                    <IconArrowDown />
                  </button>
                  <button
                    type="button"
                    className="board-editor-icon is-danger"
                    title={t('board.columnRemove')}
                    aria-label={t('board.columnRemove')}
                    disabled={blocked}
                    onClick={() => setDraft((current) => ({ ...current, columns: current.columns.filter((entry) => entry.key !== column.key) }))}
                  >
                    <IconTrash />
                  </button>
                </div>

                <div className="board-editor-field">
                  <span>{t('board.columnStatuses')}</span>
                  {allowedStatuses.length === 0 ? (
                    <span className="board-editor-hint">{t('board.noStatuses')}</span>
                  ) : (
                    <div className="board-editor-checks">
                      {allowedStatuses.map((status) => {
                        const active = column.statusIds.includes(status.id)
                        return (
                          <button
                            key={status.id}
                            type="button"
                            className={`board-editor-status${active ? ' is-active' : ''}`}
                            aria-pressed={active}
                            disabled={blocked}
                            onClick={() => toggleStatus(column.key, status.id)}
                          >
                            <span className="board-editor-status-dot" style={{ background: status.color }} />
                            {status.name}
                          </button>
                        )
                      })}
                    </div>
                  )}
                </div>

                {draft.statusSetIds.length > 0 && (
                  <div className="board-editor-field">
                    <span>{t('board.drop')}</span>
                    <div className="board-editor-drops">
                      {draft.statusSetIds.map((setId) => {
                        const set = setById.get(setId)
                        if (!set) return null
                        const options = column.statusIds.filter((id) => set.statusIds.includes(id))
                        return (
                          <label key={setId} className="board-editor-drop">
                            <span>{set.name}:</span>
                            <select
                              className="select"
                              value={column.dropStatuses[setId] ?? ''}
                              onChange={(event) => setDrop(column.key, setId, event.target.value)}
                              disabled={blocked}
                            >
                              <option value="">{t('board.dropAuto')}</option>
                              {options.map((id) => (
                                <option key={id} value={id}>{statusById.get(id)?.name ?? '—'}</option>
                              ))}
                            </select>
                          </label>
                        )
                      })}
                    </div>
                  </div>
                )}

                <label className="board-editor-field">
                  <span>{t('board.query')}</span>
                  <QueryInput
                    value={column.query}
                    onChange={(value) => updateColumn(column.key, { query: value })}
                    onApply={() => undefined}
                    hints={queryCheck?.analysis?.suggestions}
                    invalid={queryIssues.length > 0}
                    describedBy={queryErrorId}
                    onCursorChange={(cursor) => setQueryCursor(column.key, cursor)}
                    disabled={blocked}
                    className="input board-editor-query"
                    ariaLabel={t('board.query')}
                  />
                  {queryIssues.length > 0 && (
                    <span className="board-editor-query-error" id={queryErrorId} role="alert">
                      {queryIssueText(queryIssues[0])}
                    </span>
                  )}
                  {queryCheck?.unavailable && (
                    <span className="board-editor-query-error">{queryCheck.unavailable}</span>
                  )}
                  <span className="board-editor-hint board-editor-caption">{t('board.queryHint')}</span>
                </label>
              </section>
            )
          })}
        </div>

        <button type="button" className="button button-secondary board-editor-add" onClick={addColumn} disabled={blocked || settings.statusSets.length === 0}>
          <IconPlus />
          {t('board.addColumnButton')}
        </button>

        <div className="dialog-footer">
          {board && (
            <button type="button" className="button board-editor-delete" onClick={remove} disabled={blocked}>
              <IconTrash />
              {t('board.delete')}
            </button>
          )}
          <span className="board-editor-spacer" />
          <button type="button" className="button button-secondary" onClick={() => void requestClose()} disabled={busy}>
            {dirty ? t('web.common.cancel') : t('board.close')}
          </button>
          <button type="submit" className="button button-primary" disabled={blocked}>
            {t('web.common.save')}
          </button>
        </div>
      </form>
    </Dialog>
  )
}

export default BoardEditorDialog
