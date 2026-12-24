import { useState, type FormEvent } from 'react'
import { api } from '../../api'
import { Dialog } from '../../components/Feedback.tsx'
import { IconEdit, IconTrash } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { EmptyState, IconButton } from '../../components/ui'
import { errorText } from '../../errors'
import { useAction } from '../../hooks/useAction'
import { useEditLock } from '../../hooks/useEditLock'
import { LockBadge } from '../../components/LockBadge'
import { useT } from '../../i18n'
import type { FullProjectSettings } from '../../reads'
import type { FieldDefinition, FieldEnum, FieldType, SettingsSectionProps, TaskListItem } from '../../types'
import { scanFieldTasks } from './settingsUsage'
import '../../styles/settings-extra.css'

const fieldName = /^[\p{L}\p{N}]+$/u
const fieldTypes: FieldType[] = ['string', 'int', 'float', 'bool', 'date', 'enum', 'person']

type FieldChangeChoice = {
  clearUnconvertible: boolean
  several?: 'keepFirst' | 'clear'
  mapping?: { from: string; to: string }[]
}

type PendingFieldChange = {
  field: FieldDefinition
  name: string
  type: FieldType
  multiple: boolean
  enumId: string | null
  affected: TaskListItem[]
  total: number
}

function changesValues(field: FieldDefinition, type: FieldType, multiple: boolean, enumId: string | null) {
  if (field.type !== type) return true
  if (field.multiple && !multiple) return true
  return type === 'enum' && (field.enumId ?? null) !== enumId
}

function FieldsSection({ base, projectId, settings, reload, locks }: {
  base: string
  projectId: string
  settings: FullProjectSettings
  reload: () => void
  locks: SettingsSectionProps['locks']
}) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const { busy, error, usages, setError, run, runWithResult } = useAction(reload)
  const editLock = useEditLock(setError)
  const [editing, setEditing] = useState<FieldDefinition | null>(null)
  const [name, setName] = useState('')
  const [type, setType] = useState<FieldType>('string')
  const [multiple, setMultiple] = useState(false)
  const [enumId, setEnumId] = useState('')
  const [checking, setChecking] = useState(false)
  const [pending, setPending] = useState<PendingFieldChange | null>(null)
  const enumById = new Map(settings.enums.map((item) => [item.id, item]))

  const validate = (nextName: string, nextType: FieldType, nextEnumId: string, exceptId?: string) => {
    if (!fieldName.test(nextName.trim())) return t('settings.fieldNameInvalid')
    if (settings.fields.some((item) => item.id !== exceptId && item.name.toLowerCase() === nextName.trim().toLowerCase())) return t('settings.fieldNameTaken')
    if (nextType === 'enum' && !nextEnumId) return t('settings.fieldEnumRequired')
    return null
  }

  const startEdit = async (field: FieldDefinition) => {
    const result = await editLock.lock(`${base}/fields/${field.id}`)
    if ('cancelled' in result) return
    if (!result.ok) { setEditing(null); setError(result.problem) } else setEditing(field)
  }

  const stopEdit = () => {
    editLock.unlock()
    setEditing(null)
    setPending(null)
  }

  const closePending = () => {
    setPending(null)
    setError(null)
  }

  const commitField = async (
    field: FieldDefinition,
    nextName: string,
    nextType: FieldType,
    nextMultiple: boolean,
    nextEnumId: string | null,
    choice: FieldChangeChoice | null,
    affected: number,
  ) => {
    const result = await runWithResult(() => api(`${base}/fields/${field.id}`, {
      method: 'PATCH',
      body: {
        name: nextName.trim(),
        type: nextType,
        multiple: nextMultiple,
        enumId: nextType === 'enum' ? nextEnumId : null,
        version: field.version,
        ...(choice ? { choice } : {}),
      },
    }))
    if (!result.ok) return false
    toast(affected > 0 ? t('settings.fieldChanged', affected) : t('settings.fieldSaved'))
    setPending(null)
    stopEdit()
    return true
  }

  const saveField = async (field: FieldDefinition, nextName: string, nextType: FieldType, nextMultiple: boolean, nextEnumId: string) => {
    const problem = validate(nextName, nextType, nextEnumId, field.id)
    if (problem) { setError(problem); return false }
    const normalizedEnumId = nextType === 'enum' ? nextEnumId || null : null
    if (!changesValues(field, nextType, nextMultiple, normalizedEnumId)) {
      return commitField(field, nextName, nextType, nextMultiple, normalizedEnumId, null, 0)
    }
    setChecking(true)
    try {
      const scan = await scanFieldTasks(projectId, field.name)
      if (scan.total === 0) {
        return await commitField(field, nextName, nextType, nextMultiple, normalizedEnumId, null, 0)
      }
      setPending({ field, name: nextName.trim(), type: nextType, multiple: nextMultiple, enumId: normalizedEnumId, affected: scan.items, total: scan.total })
      return true
    } catch (err) {
      setError(errorText(err))
      return false
    } finally {
      setChecking(false)
    }
  }

  const add = async (event: FormEvent) => {
    event.preventDefault()
    const problem = validate(name, type, enumId)
    if (problem) { setError(problem); return }
    const body = {
      name: name.trim(),
      type,
      multiple,
      enumId: type === 'enum' ? enumId : null,
    }
    if (await run(() => api(`${base}/fields`, { method: 'POST', body }))) {
      setName('')
      setType('string')
      setMultiple(false)
      setEnumId('')
      toast(t('settings.fieldSaved'))
    }
  }

  const remove = async (field: FieldDefinition) => {
    const ok = await ask({
      title: t('settings.fieldDeleteTitle'),
      description: t('settings.fieldDeleteBody', field.name),
      confirmLabel: t('web.common.delete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!ok) return
    if (await run(() => api(`${base}/fields/${field.id}?version=${encodeURIComponent(field.version)}`, { method: 'DELETE' }))) {
      toast(t('settings.fieldDeleted'))
    }
  }

  const working = busy || checking
  return (
    <section className="settings-section" aria-labelledby="fields-section-title">
      <h2 className="settings-section-title" id="fields-section-title">{t('settings.page.fields')}</h2>
      <p className="settings-lead">{t('settings.fieldsLead')}</p>
      {settings.fields.length === 0 ? (
        <EmptyState>{t('web.settings.fieldsEmpty')}</EmptyState>
      ) : (
        <ul className="item-list">
          {settings.fields.map((field) => (
            <li key={field.id} className={editing?.id === field.id ? 'item-row item-row-editor' : 'item-row'}>
              {editing?.id === field.id ? (
                <FieldEditForm
                  field={field}
                  enums={settings.enums}
                  busy={working}
                  onCancel={stopEdit}
                  onSave={(nextName, nextType, nextMultiple, nextEnumId) => saveField(field, nextName, nextType, nextMultiple, nextEnumId)}
                />
              ) : (
                <>
                  <span className="item-name">{field.name}</span>
                  <span className="item-meta">{field.type}{field.multiple ? ` · ${t('settings.fieldMultiple')}` : ''}</span>
                  {field.enumId && <span className="item-meta">{t('settings.fieldEnumOf', enumById.get(field.enumId)?.name ?? '—')}</span>}
                  {locks.byOther('field', field.id) && <LockBadge lock={locks.byOther('field', field.id)!} />}
                  <span className="item-actions">
                    <IconButton title={t('web.common.edit')} disabled={!!locks.byOther('field', field.id)} onClick={() => void startEdit(field)}><IconEdit /></IconButton>
                    <IconButton title={t('web.common.delete')} danger disabled={busy || !!locks.byOther('field', field.id)} onClick={() => remove(field)}><IconTrash /></IconButton>
                  </span>
                </>
              )}
            </li>
          ))}
        </ul>
      )}
      {error && !pending && <div className="error-message" role="alert">{error}</div>}
      <UsagesList usages={usages} />

      <form className="settings-field-form" onSubmit={add} aria-busy={working || undefined}>
        <input className="input" value={name} onChange={(event) => setName(event.target.value)} placeholder={t('settings.fieldName')} aria-label={t('settings.fieldName')} />
        <select className="select" value={type} onChange={(event) => setType(event.target.value as FieldType)} aria-label={t('settings.fieldType')}>
          {fieldTypes.map((value) => <option key={value} value={value}>{value}</option>)}
        </select>
        {type === 'enum' && (
          <select className="select" value={enumId} onChange={(event) => setEnumId(event.target.value)} aria-label={t('settings.fieldEnum')}>
            <option value="">{t('settings.fieldEnumRequired')}</option>
            {settings.enums.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}
          </select>
        )}
        <label className="settings-checkbox">
          <input type="checkbox" checked={multiple} onChange={(event) => setMultiple(event.target.checked)} />
          {t('settings.fieldMultiple')}
        </label>
        <button className="button" type="submit" disabled={working || !name.trim()}>{t('web.common.add')}</button>
      </form>

      {pending && (
        <FieldChangeDialog
          key={pending.field.id}
          pending={pending}
          enums={settings.enums}
          series={settings.series}
          busy={working}
          error={error}
          onCancel={closePending}
          onApply={(choice) => void commitField(pending.field, pending.name, pending.type, pending.multiple, pending.enumId, choice, pending.total)}
        />
      )}
    </section>
  )
}

function taskReference(task: TaskListItem, series: FullProjectSettings['series']) {
  for (const number of task.seriesNumbers) {
    const prefix = series.find((item) => item.id === number.seriesId)?.prefix
    if (prefix) return `${prefix}-${number.number}`
  }
  return task.title
}

function FieldChangeDialog({ pending, enums, series, busy, error, onCancel, onApply }: {
  pending: PendingFieldChange
  enums: FieldEnum[]
  series: FullProjectSettings['series']
  busy: boolean
  error: string | null
  onCancel: () => void
  onApply: (choice: FieldChangeChoice) => void
}) {
  const t = useT()
  const [choice, setChoice] = useState<'clear' | 'map' | 'keepFirst'>('clear')
  const [mapping, setMapping] = useState<Record<string, string>>({})
  const toEnum = pending.type === 'enum'
  const multipleToSingle = pending.field.multiple && !pending.multiple
  const oldEnum = pending.field.enumId ? enums.find((item) => item.id === pending.field.enumId) : undefined
  const newEnum = pending.enumId ? enums.find((item) => item.id === pending.enumId) : undefined

  const shown = (raw: string) => {
    if (pending.field.type === 'enum' && oldEnum) {
      const value = oldEnum.values.find((candidate) => candidate.id.toLowerCase() === raw.toLowerCase())
      if (value) return value.name
    }
    return raw
  }

  const rawValues = new Set<string>()
  for (const task of pending.affected) {
    const entry = task.fields.find((candidate) => candidate.fieldId === pending.field.id)
    for (const value of entry?.values ?? []) rawValues.add(value)
  }
  const distinct = Array.from(rawValues)
    .sort((left, right) => shown(left).localeCompare(shown(right), undefined, { numeric: true }))
    .slice(0, 100)
  const refs = pending.affected.slice(0, 6).map((task) => taskReference(task, series)).join(', ') + (pending.total > 6 ? ' …' : '')
  const fromLabel = `${pending.field.type}${pending.field.multiple ? '[]' : ''}`
  const toLabel = `${pending.type}${pending.multiple ? '[]' : ''}`

  const submit = () => {
    const payload: FieldChangeChoice = { clearUnconvertible: true }
    if (multipleToSingle) payload.several = choice === 'keepFirst' ? 'keepFirst' : 'clear'
    if (toEnum && choice === 'map') {
      const entries = Object.entries(mapping).filter(([, to]) => to)
      if (entries.length > 0) payload.mapping = entries.map(([from, to]) => ({ from, to }))
    }
    onApply(payload)
  }

  return (
    <Dialog
      open
      title={t('settings.changeTitle', pending.field.name)}
      onClose={busy ? () => undefined : onCancel}
      footer={(
        <>
          <button type="button" className="button button-secondary" onClick={onCancel} disabled={busy}>{t('web.common.cancel')}</button>
          <button type="button" className="button button-primary" onClick={submit} disabled={busy}>{t('settings.changeApply')}</button>
        </>
      )}
    >
      {error && <div className="error-message" role="alert">{error}</div>}
      <p>{t('settings.changeBody', pending.total, refs, fromLabel, toLabel)}</p>
      <p className="settings-lead">{t('settings.changePrompt')}</p>
      <div className="settings-change-options" role="radiogroup" aria-label={t('settings.changeTitle', pending.field.name)}>
        <label className="settings-change-option">
          <input type="radio" name="field-change-choice" checked={choice === 'clear'} onChange={() => setChoice('clear')} disabled={busy} />
          <span>{t('settings.changeClear')}</span>
        </label>
        {toEnum && (
          <label className="settings-change-option">
            <input type="radio" name="field-change-choice" checked={choice === 'map'} onChange={() => setChoice('map')} disabled={busy} />
            <span>{t('settings.changeMap')}</span>
          </label>
        )}
        {multipleToSingle && (
          <label className="settings-change-option">
            <input type="radio" name="field-change-choice" checked={choice === 'keepFirst'} onChange={() => setChoice('keepFirst')} disabled={busy} />
            <span>{t('settings.changeFirst')}</span>
          </label>
        )}
      </div>
      {toEnum && choice === 'map' && newEnum && (
        <div className="settings-change-mapping-block">
          <p className="settings-lead">{t('settings.changeMapHint')}</p>
          <div className="settings-change-mapping">
            {distinct.map((raw) => (
              <label key={raw} className="settings-change-mapping-row">
                <span className="settings-change-mapping-from">{shown(raw)}</span>
                <select
                  className="select"
                  value={mapping[raw] ?? ''}
                  onChange={(event) => setMapping((current) => ({ ...current, [raw]: event.target.value }))}
                  aria-label={shown(raw)}
                  disabled={busy}
                >
                  <option value="">{t('settings.changeByName')}</option>
                  {newEnum.values.map((value) => <option key={value.id} value={value.id}>{value.name}</option>)}
                </select>
              </label>
            ))}
          </div>
        </div>
      )}
    </Dialog>
  )
}

function FieldEditForm({ field, enums, busy, onSave, onCancel }: {
  field: FieldDefinition
  enums: FullProjectSettings['enums']
  busy: boolean
  onSave: (name: string, type: FieldType, multiple: boolean, enumId: string) => Promise<boolean>
  onCancel: () => void
}) {
  const t = useT()
  const [name, setName] = useState(field.name)
  const [type, setType] = useState<FieldType>(field.type)
  const [multiple, setMultiple] = useState(field.multiple)
  const [enumId, setEnumId] = useState(field.enumId ?? '')
  return (
    <form className="settings-field-form" onSubmit={(event) => { event.preventDefault(); void onSave(name, type, multiple, enumId) }} onKeyDown={(event) => event.key === 'Escape' && onCancel()}>
      <input className="input" value={name} onChange={(event) => setName(event.target.value)} placeholder={t('settings.fieldName')} aria-label={t('settings.fieldName')} autoFocus />
      <select className="select" value={type} onChange={(event) => setType(event.target.value as FieldType)} aria-label={t('settings.fieldType')}>
        {fieldTypes.map((value) => <option key={value} value={value}>{value}</option>)}
      </select>
      {type === 'enum' && (
        <select className="select" value={enumId} onChange={(event) => setEnumId(event.target.value)} aria-label={t('settings.fieldEnum')}>
          <option value="">{t('settings.fieldEnumRequired')}</option>
          {enums.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}
        </select>
      )}
      <label className="settings-checkbox">
        <input type="checkbox" checked={multiple} onChange={(event) => setMultiple(event.target.checked)} />
        {t('settings.fieldMultiple')}
      </label>
      <button className="button button-small" type="submit" disabled={busy || !name.trim()}>{t('web.common.save')}</button>
      <button className="button button-secondary button-small" type="button" onClick={onCancel}>{t('web.common.cancel')}</button>
    </form>
  )
}

export default FieldsSection
