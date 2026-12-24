import { useEffect, useState, type FormEvent } from 'react'
import { api } from '../api'
import { errorText } from '../errors'
import { useT } from '../i18n'
import { useConfirm, useToast } from '../components/feedback'
import { LockBadge } from '../components/LockBadge'
import { Dialog } from '../components/Feedback.tsx'
import { IconArrowDown, IconArrowUp, IconPlus, IconTrash } from '../components/Icons'
import { useEditLock } from '../hooks/useEditLock'
import type { Board, EditLock, ProjectSettings } from '../types'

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
  const [draft, setDraft] = useState<BoardDraft>(() => initialDraft(board, settings))
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [lockReady, setLockReady] = useState(board === null)
  const { lock, unlock } = useEditLock(setError)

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

  const blocked = busy || !lockReady || !!lockedBy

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

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    const validation = validate()
    if (validation) {
      setError(validation)
      return
    }
    setBusy(true)
    setError(null)
    const columns = draft.columns.map((column) => ({
      ...(column.id ? { id: column.id } : {}),
      name: column.name.trim(),
      statusIds: column.statusIds,
      dropStatuses: Object.keys(column.dropStatuses).length > 0 ? column.dropStatuses : null,
      query: column.query.trim() || null,
    }))
    try {
      const saved = board
        ? await api<Board>(`${base}/boards/${board.id}`, {
            method: 'PATCH',
            body: {
              name: draft.name.trim(),
              statusSetIds: draft.statusSetIds,
              columns,
              version: board.version,
            },
          })
        : await api<Board>(`${base}/boards`, {
            method: 'POST',
            body: { name: draft.name.trim(), statusSetIds: draft.statusSetIds, columns },
          })
      toast(t('board.saved'))
      onSaved(saved)
    } catch (err) {
      setError(board ? t('board.saveFailed', errorText(err)) : t('board.saveFailed', errorText(err)))
    } finally {
      setBusy(false)
    }
  }

  const remove = async () => {
    if (!board) return
    const confirmed = await confirm({
      title: t('board.deleteTitle'),
      description: t('board.deleteBody', board.name),
      confirmLabel: t('web.common.delete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!confirmed) return
    setBusy(true)
    setError(null)
    try {
      await api(`${base}/boards/${board.id}?version=${encodeURIComponent(board.version)}`, { method: 'DELETE' })
      toast(t('board.deleted', board.name))
      onDeleted(board)
    } catch (err) {
      setError(t('board.deleteFailed', errorText(err)))
    } finally {
      setBusy(false)
    }
  }

  return (
    <Dialog open title={board ? t('board.titleEdit') : t('board.titleNew')} onClose={onClose} wide>
      <form className="board-editor" onSubmit={submit}>
        {error && <div className="error-message" role="alert">{error}</div>}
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
          {draft.columns.map((column, index) => (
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
                <input
                  className="input board-editor-query"
                  value={column.query}
                  placeholder={t('query.placeholder')}
                  onChange={(event) => updateColumn(column.key, { query: event.target.value })}
                  disabled={blocked}
                  spellCheck={false}
                />
                <span className="board-editor-hint board-editor-caption">{t('board.queryHint')}</span>
              </label>
            </section>
          ))}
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
          <button type="button" className="button button-secondary" onClick={onClose} disabled={busy}>
            {t('web.common.cancel')}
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
