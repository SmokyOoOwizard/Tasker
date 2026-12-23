import { useState, type FormEvent } from 'react'
import { Dialog } from '../components/Feedback.tsx'
import { useT } from '../i18n'
import type { FullProjectSettings } from '../reads'
import type { FieldType, TaskDetail } from '../types'

export type OwnFieldInput = {
  name: string
  type: FieldType
  values: string[] | null
  multiple: boolean
  required: boolean
  enumId: string | null
}

const typeOptions: { value: FieldType; label: 'taskDetail.type.string' | 'taskDetail.type.int' | 'taskDetail.type.float' | 'taskDetail.type.bool' | 'taskDetail.type.date' | 'taskDetail.type.enum' | 'taskDetail.type.person' }[] = [
  { value: 'string', label: 'taskDetail.type.string' },
  { value: 'int', label: 'taskDetail.type.int' },
  { value: 'float', label: 'taskDetail.type.float' },
  { value: 'bool', label: 'taskDetail.type.bool' },
  { value: 'date', label: 'taskDetail.type.date' },
  { value: 'enum', label: 'taskDetail.type.enum' },
  { value: 'person', label: 'taskDetail.type.person' },
]

function TaskFieldAddDialog({ task, settings, busy, error, onClose, onAddCatalog, onAddOwn }: {
  task: TaskDetail
  settings: FullProjectSettings
  busy: boolean
  error: string | null
  onClose: () => void
  onAddCatalog: (fieldId: string) => Promise<boolean>
  onAddOwn: (field: OwnFieldInput) => Promise<boolean>
}) {
  const t = useT()
  const available = settings.fields.filter((field) => !task.fieldViews.some((view) => view.fieldId === field.id))
  const [choice, setChoice] = useState(available[0] ? `catalog:${available[0].id}` : 'own')
  const [name, setName] = useState('')
  const [type, setType] = useState<FieldType>('string')
  const [multiple, setMultiple] = useState(false)
  const [required, setRequired] = useState(false)
  const [enumId, setEnumId] = useState(settings.enums[0]?.id ?? '')
  const [initialValue, setInitialValue] = useState('')
  const own = choice === 'own'
  const enumOptions = settings.enums.find((item) => item.id === enumId)?.values ?? []
  const canSubmit = own
    ? Boolean(name.trim()) && (type !== 'enum' || Boolean(enumId)) && (!required || Boolean(initialValue.trim()))
    : true

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (!canSubmit || busy) return
    const ok = own
      ? await onAddOwn({
          name: name.trim(),
          type,
          values: initialValue.trim() ? [initialValue.trim()] : null,
          multiple,
          required,
          enumId: type === 'enum' ? enumId || null : null,
        })
      : await onAddCatalog(choice.slice('catalog:'.length))
    if (ok) onClose()
  }

  return (
    <Dialog
      open
      title={t('taskDetail.addField')}
      onClose={onClose}
      footer={(
        <>
          <button type="button" className="button button-secondary" onClick={onClose} disabled={busy}>{t('web.common.cancel')}</button>
          <button type="submit" form="task-field-add-form" className="button button-primary" disabled={busy || !canSubmit}>{t('taskDetail.addField')}</button>
        </>
      )}
    >
      <form id="task-field-add-form" className="task-field-add-form" onSubmit={submit}>
        {error && <div className="error-message" role="alert">{error}</div>}
        <label className="task-field-add-label">
          <span>{t('taskDetail.addField')}</span>
          <select className="select" value={choice} onChange={(event) => setChoice(event.target.value)} disabled={busy}>
            {available.map((field) => {
              const typeLabel = typeOptions.find((item) => item.value === field.type)?.label
              return <option key={field.id} value={`catalog:${field.id}`}>{field.name}{typeLabel ? ` · ${t(typeLabel)}` : ''}</option>
            })}
            <option value="own">{t('taskDetail.ownField')}</option>
          </select>
        </label>
        {own && (
          <>
            <label className="task-field-add-label">
              <span>{t('taskDetail.fieldName')}</span>
              <input className="input" value={name} onChange={(event) => setName(event.target.value)} autoFocus disabled={busy} />
            </label>
            <div className="task-field-add-row">
              <label className="task-field-add-label">
                <span>{t('taskDetail.fieldType')}</span>
                <select
                  className="select"
                  value={type}
                  onChange={(event) => {
                    const next = event.target.value as FieldType
                    setType(next)
                    setInitialValue('')
                  }}
                  disabled={busy}
                >
                  {typeOptions.map((option) => <option key={option.value} value={option.value}>{t(option.label)}</option>)}
                </select>
              </label>
              <div className="task-field-add-checks">
                <label className="task-field-add-check"><input type="checkbox" checked={multiple} onChange={(event) => setMultiple(event.target.checked)} disabled={busy} /><span>{t('taskDetail.multiple')}</span></label>
                <label className="task-field-add-check"><input type="checkbox" checked={required} onChange={(event) => setRequired(event.target.checked)} disabled={busy} /><span>{t('taskDetail.required')}</span></label>
              </div>
            </div>
            {type === 'enum' && (
              <label className="task-field-add-label">
                <span>{t('taskDetail.type.enum')}</span>
                <select className="select" value={enumId} onChange={(event) => { setEnumId(event.target.value); setInitialValue('') }} disabled={busy}>
                  {settings.enums.length === 0 && <option value="">—</option>}
                  {settings.enums.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}
                </select>
              </label>
            )}
            <label className="task-field-add-label">
              <span>{t('taskDetail.value')}</span>
              {type === 'enum' ? (
                <select className="select" value={initialValue} onChange={(event) => setInitialValue(event.target.value)} disabled={busy || !enumId}>
                  <option value="">—</option>
                  {enumOptions.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}
                </select>
              ) : type === 'bool' ? (
                <select className="select" value={initialValue} onChange={(event) => setInitialValue(event.target.value)} disabled={busy}>
                  <option value="">—</option>
                  <option value="true">{t('taskDetail.yes')}</option>
                  <option value="false">{t('taskDetail.no')}</option>
                </select>
              ) : type === 'date' ? (
                <input className="input" type="date" value={initialValue} onChange={(event) => setInitialValue(event.target.value)} disabled={busy} />
              ) : (
                <input
                  className="input"
                  type="text"
                  inputMode={type === 'int' ? 'numeric' : type === 'float' ? 'decimal' : undefined}
                  value={initialValue}
                  onChange={(event) => setInitialValue(event.target.value)}
                  placeholder={type === 'person' ? t('web.person.searchPlaceholder') : t('taskDetail.value')}
                  disabled={busy}
                />
              )}
            </label>
            {required && !initialValue.trim() && (
              <p className="task-field-error" role="status">{t('web.person.required', t('taskDetail.value'))}</p>
            )}
            <p className="task-field-add-hint">{t('taskDetail.ownFieldTitle')}</p>
          </>
        )}
        {!own && available.length === 0 && <p className="task-field-add-hint">{t('taskDetail.addFieldEmpty')}</p>}
      </form>
    </Dialog>
  )
}

export default TaskFieldAddDialog
