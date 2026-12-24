import { useEffect, useRef, useState, type FormEvent } from 'react'
import { api } from '../../api'
import { IconEdit, IconTrash } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { LockBadge } from '../../components/LockBadge'
import StatusGlyph from '../../components/StatusGlyph'
import { DescriptionInput, EmptyState, IconButton, ItemDescription } from '../../components/ui'
import { useAction } from '../../hooks/useAction'
import { useT } from '../../i18n'
import { useEditLock } from '../../hooks/useEditLock'
import type { SettingsSectionProps, Status } from '../../types'

const palette = ['#64748b', '#6366f1', '#f59e0b', '#14b8a6', '#e11d48', '#8b5cf6', '#0ea5e9', '#22c55e']
const nextColor = (count: number) => palette[count % palette.length]
const statusIcons = ['dashed', 'empty', 'quarter', 'half', 'three', 'review', 'pause', 'blocked', 'done', 'cancel', 'flag', 'star'] as const
const statusIconNames = {
  dashed: 'settings.statusIconName.dashed',
  empty: 'settings.statusIconName.empty',
  quarter: 'settings.statusIconName.quarter',
  half: 'settings.statusIconName.half',
  three: 'settings.statusIconName.three',
  review: 'settings.statusIconName.review',
  pause: 'settings.statusIconName.pause',
  blocked: 'settings.statusIconName.blocked',
  done: 'settings.statusIconName.done',
  cancel: 'settings.statusIconName.cancel',
  flag: 'settings.statusIconName.flag',
  star: 'settings.statusIconName.star',
} as const

function StatusesSection({ base, settings, reload, locks }: SettingsSectionProps) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const { busy, error, usages, setError, run } = useAction(reload)
  const editLock = useEditLock(setError)
  const [name, setName] = useState('')
  const [description, setDescription] = useState('')
  const [color, setColor] = useState(nextColor(settings.statuses.length))
  const [icon, setIcon] = useState('')
  const [editingId, setEditingId] = useState<string | null>(null)

  const add = async (e: FormEvent) => {
    e.preventDefault()
    if (await run(() => api(`${base}/statuses`, { method: 'POST', body: { name, color, description, icon } }))) {
      setName('')
      setDescription('')
      setColor(nextColor(settings.statuses.length + 1))
      setIcon('')
      toast(t('settings.statusSaved'))
    }
  }

  const startEdit = async (status: Status) => {
    const result = await editLock.lock(`${base}/statuses/${status.id}`)
    if ('cancelled' in result) return
    if (!result.ok) {
      setEditingId(null)
      setError(result.problem)
    } else setEditingId(status.id)
  }

  const stopEdit = () => {
    editLock.unlock()
    setEditingId(null)
  }

  const update = async (status: Status, changes: { name?: string; color?: string; description?: string; icon?: string }) => {
    const ok = await run(() => api(`${base}/statuses/${status.id}`, { method: 'PATCH', body: { ...changes, version: status.version } }))
    if (ok) toast(t('settings.statusSaved'))
    return ok
  }

  const remove = async (status: Status) => {
    const ok = await ask({
      title: t('web.statuses.confirmDelete', status.name),
      confirmLabel: t('web.common.delete'),
      danger: true,
    })
    if (!ok) return
    if (await run(() => api(`${base}/statuses/${status.id}?version=${encodeURIComponent(status.version)}`, { method: 'DELETE' })))
      toast(t('settings.statusDeleted'))
  }

  return (
    <section className="settings-section statuses-section" aria-labelledby="statuses-section-title">
      <h2 className="settings-section-title" id="statuses-section-title">
        {t('web.settings.statuses')}
      </h2>
      <p className="settings-lead">{t('settings.statusesLead')}</p>

      {settings.statuses.length === 0 ? (
        <div className="statuses-empty">
          <EmptyState>{t('web.statuses.empty')}</EmptyState>
        </div>
      ) : (
        <ul className="statuses-list">
          {settings.statuses.map((status) => {
            const other = locks.byOther('status', status.id)
            const editing = editingId === status.id
            return (
              <li key={status.id} className={editing ? 'status-row status-row-editing' : 'status-row'}>
                {editing ? (
                  <StatusEditForm
                    status={status}
                    settings={settings}
                    busy={busy}
                    onCancel={stopEdit}
                    onSave={async (changes) => (await update(status, changes)) && stopEdit()}
                  />
                ) : (
                  <>
                    <span className="status-mark"><StatusGlyph status={status} settings={settings} size={15} /></span>
                    <span className="status-text">
                      <span className="status-name">{status.name}</span>
                      <ItemDescription text={status.description} />
                    </span>
                    {other && <LockBadge lock={other} />}
                    <span className="status-actions">
                      <ColorInput key={status.version} value={status.color} onCommit={(next) => update(status, { color: next })} />
                      <IconButton title={t('web.common.edit')} disabled={!!other} onClick={() => startEdit(status)}>
                        <IconEdit />
                      </IconButton>
                      <IconButton title={t('web.common.delete')} danger disabled={busy || !!other} onClick={() => remove(status)}>
                        <IconTrash />
                      </IconButton>
                    </span>
                  </>
                )}
              </li>
            )
          })}
        </ul>
      )}

      {error && <div className="error-message statuses-error" role="alert">{error}</div>}
      <UsagesList usages={usages} />

      <form className="statuses-add" onSubmit={add} aria-busy={busy || undefined}>
        <div className="statuses-add-row">
          <input
            type="color"
            className="color-input statuses-add-color"
            title={t('web.statuses.color')}
            aria-label={t('web.statuses.color')}
            value={color}
            onChange={(e) => setColor(e.target.value)}
          />
          <input
            className="input statuses-add-name"
            placeholder={t('web.statuses.newPlaceholder')}
            aria-label={t('web.statuses.newPlaceholder')}
            value={name}
            onChange={(e) => setName(e.target.value)}
          />
          <button className="button" type="submit" disabled={busy || !name.trim()}>
            {t('web.common.add')}
          </button>
        </div>
        <StatusIconPicker
          status={{ id: '__new__', projectId: '', name: name || '…', description: '', color, icon, version: '' }}
          settings={settings}
          value={icon}
          onChange={setIcon}
        />
        <DescriptionInput value={description} onChange={setDescription} placeholder={t('web.statuses.descriptionPlaceholder')} />
      </form>
    </section>
  )
}

function StatusEditForm({
  status,
  settings,
  busy,
  onSave,
  onCancel,
}: {
  status: Status
  settings: import('../../types').ProjectSettings
  busy: boolean
  onSave: (changes: { name: string; description: string; color: string; icon: string }) => void
  onCancel: () => void
}) {
  const t = useT()
  const [name, setName] = useState(status.name)
  const [description, setDescription] = useState(status.description)
  const [color, setColor] = useState(status.color)
  const [icon, setIcon] = useState(status.icon)
  return (
    <form
      className="status-edit"
      onSubmit={(e) => {
        e.preventDefault()
        onSave({ name, description, color, icon })
      }}
      onKeyDown={(e) => e.key === 'Escape' && onCancel()}
    >
      <div className="status-edit-fields">
        <input
          className="input"
          value={name}
          placeholder={t('web.statuses.newPlaceholder')}
          aria-label={t('web.statuses.newPlaceholder')}
          onChange={(e) => setName(e.target.value)}
          autoFocus
        />
        <DescriptionInput value={description} onChange={setDescription} placeholder={t('web.statuses.descriptionOptional')} />
        <StatusIconPicker status={status} settings={settings} value={icon} onChange={setIcon} color={color} />
      </div>
      <div className="status-edit-actions">
        <input
          type="color"
          className="color-input"
          title={t('web.statuses.color')}
          aria-label={t('web.statuses.color')}
          value={color}
          onChange={(e) => setColor(e.target.value)}
        />
        <button className="button button-small" type="submit" disabled={busy || !name.trim()}>
          {t('web.common.save')}
        </button>
        <button className="button button-secondary button-small" type="button" onClick={onCancel}>
          {t('web.common.cancel')}
        </button>
      </div>
    </form>
  )
}

function StatusIconPicker({
  status,
  settings,
  value,
  onChange,
  color,
}: {
  status: Status
  settings: import('../../types').ProjectSettings
  value: string
  onChange: (icon: string) => void
  color?: string
}) {
  const t = useT()
  const preview = { ...status, icon: value, color: color ?? status.color }
  const choices = [{ icon: '', label: t('settings.statusIconAuto'), title: t('settings.statusIconAutoHelp') }, ...statusIcons.map((name) => ({ icon: name, label: t(statusIconNames[name]), title: t(statusIconNames[name]) }))]
  return (
    <fieldset className="status-icon-picker">
      <legend>{t('settings.statusIcon')}</legend>
      <div className="status-icon-choices" role="radiogroup" aria-label={t('settings.statusIcon')}>
        {choices.map((choice) => (
          <button
            key={choice.icon || 'auto'}
            type="button"
            role="radio"
            aria-checked={value === choice.icon}
            className={value === choice.icon ? 'status-icon-choice is-active' : 'status-icon-choice'}
            title={choice.title}
            onClick={() => onChange(choice.icon)}
          >
            <StatusGlyph status={{ ...preview, icon: choice.icon }} settings={settings} size={15} />
            <span>{choice.label}</span>
          </button>
        ))}
      </div>
      <p className="status-icon-help">{t('settings.statusIconAutoHelp')}</p>
    </fieldset>
  )
}

function ColorInput({ value, onCommit }: { value: string; onCommit: (color: string) => void }) {
  const t = useT()
  const [color, setColor] = useState(value)
  const timer = useRef<number | undefined>(undefined)
  useEffect(() => () => window.clearTimeout(timer.current), [])

  return (
    <input
      type="color"
      className="color-input status-color-input"
      title={t('web.statuses.color')}
      aria-label={t('web.statuses.color')}
      value={color}
      onChange={(e) => {
        const next = e.target.value
        setColor(next)
        window.clearTimeout(timer.current)
        timer.current = window.setTimeout(() => next !== value && onCommit(next), 600)
      }}
    />
  )
}

export default StatusesSection
