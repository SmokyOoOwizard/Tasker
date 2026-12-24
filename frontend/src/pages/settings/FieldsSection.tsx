import { useState, type FormEvent } from 'react'
import { api } from '../../api'
import { IconEdit, IconTrash } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { EmptyState, IconButton } from '../../components/ui'
import { useAction } from '../../hooks/useAction'
import { useEditLock } from '../../hooks/useEditLock'
import { LockBadge } from '../../components/LockBadge'
import { useT } from '../../i18n'
import type { FullProjectSettings } from '../../reads'
import type { FieldDefinition, FieldType, SettingsSectionProps } from '../../types'
import '../../styles/settings-extra.css'

const fieldName = /^[\p{L}\p{N}]+$/u
const fieldTypes: FieldType[] = ['string', 'int', 'float', 'bool', 'date', 'enum', 'person']

function FieldsSection({ base, settings, reload, locks }: { base: string; settings: FullProjectSettings; reload: () => void; locks: SettingsSectionProps['locks'] }) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const { busy, error, usages, setError, run } = useAction(reload)
  const editLock = useEditLock(setError)
  const [editing, setEditing] = useState<FieldDefinition | null>(null)
  const [name, setName] = useState('')
  const [type, setType] = useState<FieldType>('string')
  const [multiple, setMultiple] = useState(false)
  const [enumId, setEnumId] = useState('')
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
                  busy={busy}
                  onCancel={stopEdit}
                  onSave={async (nextName, nextType, nextMultiple, nextEnumId) => {
                    const problem = validate(nextName, nextType, nextEnumId, field.id)
                    if (problem) { setError(problem); return false }
                    const ok = await run(() => api(`${base}/fields/${field.id}`, {
                      method: 'PATCH',
                      body: { name: nextName.trim(), type: nextType, multiple: nextMultiple, enumId: nextType === 'enum' ? nextEnumId : null, version: field.version },
                    }))
                    if (ok) { toast(t('settings.fieldSaved')); stopEdit() }
                    return ok
                  }}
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
      {error && <div className="error-message" role="alert">{error}</div>}
      <UsagesList usages={usages} />

      <form className="settings-field-form" onSubmit={add} aria-busy={busy || undefined}>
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
        <button className="button" type="submit" disabled={busy || !name.trim()}>{t('web.common.add')}</button>
      </form>
    </section>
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
