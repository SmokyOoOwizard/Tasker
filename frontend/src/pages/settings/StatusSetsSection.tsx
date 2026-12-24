import { useState, type FormEvent } from 'react'
import { api } from '../../api'
import { IconArrowDown, IconArrowUp, IconEdit, IconPlus, IconTrash } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { LockBadge } from '../../components/LockBadge'
import { EmptyState, IconButton, StatusChip } from '../../components/ui'
import StatusGlyph from '../../components/StatusGlyph'
import { useAction } from '../../hooks/useAction'
import { useLoad } from '../../hooks/useLoad'
import { useT } from '../../i18n'
import { useEditLock } from '../../hooks/useEditLock'
import { loadBoards } from '../../reads'
import type { ProjectSettings, SettingsSectionProps, Status, StatusSet } from '../../types'
import '../../styles/settings-status-sets.css'

function StatusSetsSection({ base, projectId, settings, reload, locks }: SettingsSectionProps & { projectId: string }) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const { busy, error, usages, setError, run } = useAction(reload)
  const editLock = useEditLock(setError)
  const { data: boards } = useLoad(() => loadBoards(projectId), [projectId])
  const [editing, setEditing] = useState<string | null>(null)
  const statusById = new Map(settings.statuses.map((s) => [s.id, s]))

  const usedBy = (set: StatusSet) => [
    ...settings.taskTypes
      .filter((type) => type.statusSetId === set.id)
      .map((type) => t('settings.statusSetUsedType', type.name)),
    ...(boards ?? [])
      .filter((board) => board.statusSetIds.includes(set.id))
      .map((board) => t('settings.statusSetUsedBoard', board.name)),
  ]

  const startEdit = async (set: StatusSet) => {
    const result = await editLock.lock(`${base}/status-sets/${set.id}`)
    if ('cancelled' in result) return
    if (!result.ok) {
      setEditing(null)
      setError(result.problem)
    } else setEditing(set.id)
  }

  const stopEdit = () => {
    editLock.unlock()
    setEditing(null)
  }

  const save = async (set: StatusSet | null, name: string, statusIds: string[]) => {
    const ok = await run(() =>
      set
        ? api(`${base}/status-sets/${set.id}`, { method: 'PATCH', body: { name, statusIds, version: set.version } })
        : api(`${base}/status-sets`, { method: 'POST', body: { name, statusIds } }),
    )
    if (ok) {
      stopEdit()
      toast(t('settings.statusSetSaved'))
    }
  }

  const remove = async (set: StatusSet) => {
    const ok = await ask({
      title: t('web.statusSets.confirmDelete', set.name),
      confirmLabel: t('web.common.delete'),
      danger: true,
    })
    if (!ok) return
    if (await run(() => api(`${base}/status-sets/${set.id}?version=${encodeURIComponent(set.version)}`, { method: 'DELETE' })))
      toast(t('settings.statusSetDeleted'))
  }

  return (
    <section className="settings-section status-sets-section" aria-labelledby="status-sets-section-title">
      <h2 className="settings-section-title" id="status-sets-section-title">
        {t('web.statusSets.title')}
      </h2>
      <p className="settings-lead">{t('settings.statusSetsLead')}</p>

      {settings.statusSets.length === 0 && editing !== 'new' && (
        <div className="status-sets-empty">
          <EmptyState>{t('web.statusSets.empty')}</EmptyState>
        </div>
      )}

      {settings.statusSets.length > 0 && (
        <ul className="status-sets-list">
          {settings.statusSets.map((set) => {
            const other = locks.byOther('statusSet', set.id)
            return editing === set.id ? (
              <li key={set.id} className="status-sets-row status-sets-row-editing">
                <StatusSetEditor
                  statuses={settings.statuses}
                  settings={settings}
                  initialName={set.name}
                  initialStatusIds={set.statusIds}
                  usedBy={usedBy(set)}
                  busy={busy}
                  onSave={(name, ids) => save(set, name, ids)}
                  onCancel={stopEdit}
                />
              </li>
            ) : (
              <li key={set.id} className="status-sets-row">
                <div className="status-sets-main">
                  <span className="status-sets-name">{set.name}</span>
                  <span className="chips status-sets-chips">
                    {set.statusIds.map((id) => (
                      <StatusChip key={id} status={statusById.get(id)} settings={settings} statusSetId={set.id} />
                    ))}
                  </span>
                </div>
                {other && <LockBadge lock={other} />}
                <span className="status-sets-actions">
                  <IconButton title={t('web.common.edit')} disabled={!!other} onClick={() => startEdit(set)}>
                    <IconEdit />
                  </IconButton>
                  <IconButton title={t('web.common.delete')} danger disabled={busy || !!other} onClick={() => remove(set)}>
                    <IconTrash />
                  </IconButton>
                </span>
              </li>
            )
          })}
        </ul>
      )}

      {error && (
        <div className="error-message status-sets-error" role="alert">
          {error}
        </div>
      )}
      <UsagesList usages={usages} />

      {editing === 'new' ? (
        <div className="status-sets-editor-wrap">
          <StatusSetEditor
            statuses={settings.statuses}
            settings={settings}
            initialName=""
            initialStatusIds={[]}
            usedBy={[]}
            busy={busy}
            onSave={(name, ids) => save(null, name, ids)}
            onCancel={stopEdit}
          />
        </div>
      ) : (
        <button
          type="button"
          className="button button-secondary button-small status-sets-add"
          disabled={settings.statuses.length === 0}
          title={settings.statuses.length === 0 ? t('web.statusSets.needStatuses') : undefined}
          onClick={() => setEditing('new')}
        >
          <IconPlus />
          {t('web.statusSets.new')}
        </button>
      )}
    </section>
  )
}

function StatusSetEditor({
  statuses,
  settings,
  initialName,
  initialStatusIds,
  usedBy,
  busy,
  onSave,
  onCancel,
}: {
  statuses: Status[]
  settings: ProjectSettings
  initialName: string
  initialStatusIds: string[]
  usedBy: string[]
  busy: boolean
  onSave: (name: string, statusIds: string[]) => void
  onCancel: () => void
}) {
  const t = useT()
  const [name, setName] = useState(initialName)
  const [ids, setIds] = useState(initialStatusIds)
  const [query, setQuery] = useState('')
  const statusById = new Map(statuses.map((s) => [s.id, s]))
  const available = statuses.filter((s) => !ids.includes(s.id))
  const needle = query.trim().toLocaleLowerCase()
  const visible = needle
    ? available.filter((s) => s.name.toLocaleLowerCase().includes(needle) || s.description.toLocaleLowerCase().includes(needle))
    : available

  const move = (index: number, delta: number) => {
    const next = [...ids]
    ;[next[index], next[index + delta]] = [next[index + delta], next[index]]
    setIds(next)
  }

  const submit = (e: FormEvent) => {
    e.preventDefault()
    onSave(name, ids)
  }

  return (
    <form
      className="status-sets-editor"
      onSubmit={submit}
      onKeyDown={(e) => e.key === 'Escape' && onCancel()}
      aria-busy={busy || undefined}
    >
      <input
        className="input status-sets-editor-name"
        placeholder={t('web.statusSets.namePlaceholder')}
        aria-label={t('web.statusSets.namePlaceholder')}
        value={name}
        onChange={(e) => setName(e.target.value)}
        autoFocus
      />

      {ids.length > 0 ? (
        <ol className="status-sets-editor-list">
          {ids.map((id, index) => (
            <li key={id} className="status-sets-editor-item">
              <span className="status-sets-editor-lead">
                <span className="status-sets-editor-index" aria-hidden="true">
                  {index + 1}
                </span>
                <span className="status-sets-editor-status">
                  <StatusChip status={statusById.get(id)} settings={settings} statusIds={ids} />
                  {statusById.get(id)?.description && (
                    <span className="status-sets-editor-desc">{statusById.get(id)!.description}</span>
                  )}
                </span>
              </span>
              <span className="status-sets-editor-itemactions">
                <IconButton title={t('web.statusSets.moveUp')} disabled={index === 0} onClick={() => move(index, -1)}>
                  <IconArrowUp />
                </IconButton>
                <IconButton title={t('web.statusSets.moveDown')} disabled={index === ids.length - 1} onClick={() => move(index, 1)}>
                  <IconArrowDown />
                </IconButton>
                <IconButton title={t('web.statusSets.removeFromSet')} danger onClick={() => setIds(ids.filter((x) => x !== id))}>
                  <IconTrash />
                </IconButton>
              </span>
            </li>
          ))}
        </ol>
      ) : (
        <p className="status-sets-editor-empty">{t('web.statusSets.needStatuses')}</p>
      )}

      {available.length > 0 && (
        <div className="status-sets-editor-add">
          <span className="status-sets-editor-caption">{t('settings.statusSetAdd')}</span>
          <input
            className="input status-sets-editor-search"
            placeholder={t('settings.statusSetSearch')}
            aria-label={t('settings.statusSetSearch')}
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            disabled={busy}
          />
          {visible.length > 0 ? (
            <ul className="status-sets-editor-options">
              {visible.map((status) => (
                <li key={status.id}>
                  <button
                    type="button"
                    className="status-sets-editor-option"
                    disabled={busy}
                    onClick={() => setIds([...ids, status.id])}
                  >
                    <StatusGlyph status={status} settings={settings} statusIds={[...ids, status.id]} size={12} />
                    <span className="status-sets-editor-optionname">{status.name}</span>
                    {status.description && (
                      <span className="status-sets-editor-optiondesc">{status.description}</span>
                    )}
                  </button>
                </li>
              ))}
            </ul>
          ) : (
            <p className="status-sets-editor-empty">{t('settings.enumNoMatch')}</p>
          )}
        </div>
      )}

      {usedBy.length > 0 && (
        <p className="status-sets-editor-usage">{t('settings.statusSetUsedBy', usedBy.join(', '))}</p>
      )}

      <div className="status-sets-editor-actions">
        <button className="button button-small" type="submit" disabled={busy || !name.trim() || ids.length === 0}>
          {t('web.common.save')}
        </button>
        <button className="button button-secondary button-small" type="button" onClick={onCancel}>
          {t('web.common.cancel')}
        </button>
      </div>
    </form>
  )
}

export default StatusSetsSection
