import { useState, type FormEvent } from 'react'
import { api } from '../../api'
import { IconArrowDown, IconArrowUp, IconEdit, IconTrash } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { LockBadge } from '../../components/LockBadge'
import { EmptyState, IconButton, StatusChip } from '../../components/ui'
import { useAction } from '../../hooks/useAction'
import { useT } from '../../i18n'
import { useEditLock } from '../../hooks/useEditLock'
import type { SettingsSectionProps, Status, StatusSet } from '../../types'

function StatusSetsSection({ base, settings, reload, locks }: SettingsSectionProps) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const { busy, error, usages, setError, run } = useAction(reload)
  const editLock = useEditLock()
  const [editing, setEditing] = useState<string | null>(null)
  const statusById = new Map(settings.statuses.map((s) => [s.id, s]))

  const startEdit = async (set: StatusSet) => {
    const problem = await editLock.lock(`${base}/status-sets/${set.id}`)
    if (problem) setError(problem)
    else setEditing(set.id)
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
    <section className="card">
      <h2 className="card-title">{t('web.statusSets.title')}</h2>
      <p className="card-hint">{t('web.statusSets.hint')}</p>

      {settings.statusSets.length === 0 && editing !== 'new' && <EmptyState>{t('web.statusSets.empty')}</EmptyState>}

      <ul className="item-list">
        {settings.statusSets.map((set) => {
          const other = locks.byOther('statusSet', set.id)
          return editing === set.id ? (
            <li key={set.id} className="item-row item-row-editor">
              <StatusSetEditor
                statuses={settings.statuses}
                initialName={set.name}
                initialStatusIds={set.statusIds}
                busy={busy}
                onSave={(name, ids) => save(set, name, ids)}
                onCancel={stopEdit}
              />
            </li>
          ) : (
            <li key={set.id} className="item-row">
              <span className="item-name">{set.name}</span>
              {other && <LockBadge lock={other} />}
              <span className="chips">
                {set.statusIds.map((id) => (
                  <StatusChip key={id} status={statusById.get(id)} />
                ))}
              </span>
              <span className="item-actions">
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

      {error && <div className="error-message">{error}</div>}
      <UsagesList usages={usages} />

      {editing === 'new' ? (
        <div className="item-row item-row-editor">
          <StatusSetEditor
            statuses={settings.statuses}
            initialName=""
            initialStatusIds={[]}
            busy={busy}
            onSave={(name, ids) => save(null, name, ids)}
            onCancel={() => setEditing(null)}
          />
        </div>
      ) : (
        <button
          type="button"
          className="button button-secondary"
          disabled={settings.statuses.length === 0}
          title={settings.statuses.length === 0 ? t('web.statusSets.needStatuses') : undefined}
          onClick={() => setEditing('new')}
        >
          {t('web.statusSets.new')}
        </button>
      )}
    </section>
  )
}

function StatusSetEditor({
  statuses,
  initialName,
  initialStatusIds,
  busy,
  onSave,
  onCancel,
}: {
  statuses: Status[]
  initialName: string
  initialStatusIds: string[]
  busy: boolean
  onSave: (name: string, statusIds: string[]) => void
  onCancel: () => void
}) {
  const t = useT()
  const [name, setName] = useState(initialName)
  const [ids, setIds] = useState(initialStatusIds)
  const statusById = new Map(statuses.map((s) => [s.id, s]))
  const available = statuses.filter((s) => !ids.includes(s.id))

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
    <form className="set-editor" onSubmit={submit} onKeyDown={(e) => e.key === 'Escape' && onCancel()}>
      <input className="input" placeholder={t('web.statusSets.namePlaceholder')} value={name} onChange={(e) => setName(e.target.value)} autoFocus />

      <ol className="set-editor-list">
        {ids.map((id, index) => (
          <li key={id} className="set-editor-item">
            <span className="set-editor-index">{index + 1}</span>
            <StatusChip status={statusById.get(id)} />
            <span className="item-actions">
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

      {available.length > 0 && (
        <div className="set-editor-add">
          <span className="muted">{t('web.statusSets.addLabel')}</span>
          {available.map((status) => (
            <button key={status.id} type="button" className="chip chip-button" onClick={() => setIds([...ids, status.id])}>
              <span className="color-dot" style={{ background: status.color }} />
              {status.name}
            </button>
          ))}
        </div>
      )}

      <div className="inline-form-row">
        <button className="button" type="submit" disabled={busy || !name.trim() || ids.length === 0}>
          {t('web.common.save')}
        </button>
        <button className="button button-secondary" type="button" onClick={onCancel}>
          {t('web.common.cancel')}
        </button>
      </div>
    </form>
  )
}

export default StatusSetsSection
