import { useState, type FormEvent } from 'react'
import { IconPlus, IconTrash } from '../components/Icons'
import { useT } from '../i18n'
import type { FieldEnum, TaskFieldView } from '../types'

function TaskFieldEditor({ field, enums, busy, invalid, errorId, onSave }: {
  field: TaskFieldView
  enums: FieldEnum[]
  busy: boolean
  invalid: boolean
  errorId?: string
  onSave: (values: string[]) => void
}) {
  const t = useT()
  const [draft, setDraft] = useState<string[]>(() =>
    field.multiple ? (field.values.length > 0 ? [...field.values] : ['']) : [field.values[0] ?? ''],
  )
  const enumValues = field.type === 'enum' ? (enums.find((item) => item.id === field.enumId)?.values ?? []) : []
  const normalized = draft.map((value) => value.trim()).filter(Boolean)
  const dirty = JSON.stringify(normalized) !== JSON.stringify(field.values)

  const setAt = (index: number, value: string) =>
    setDraft((previous) => previous.map((item, itemIndex) => (itemIndex === index ? value : item)))
  const removeAt = (index: number) =>
    setDraft((previous) => previous.length <= 1 ? [''] : previous.filter((_, itemIndex) => itemIndex !== index))
  const add = () => setDraft((previous) => [...previous, ''])
  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (!dirty) return
    onSave(normalized)
  }

  const inputProps = (index: number) => ({
    id: index === 0 ? `task-field-${field.fieldId}` : undefined,
    className: 'input task-field-input',
    disabled: busy,
    'aria-invalid': invalid || undefined,
    'aria-describedby': errorId,
    'aria-label': field.multiple ? `${field.name} ${index + 1}` : field.name,
  })

  const control = (value: string, index: number) => {
    const onChange = (next: string) => setAt(index, next)
    if (field.type === 'bool') {
      return (
        <select {...inputProps(index)} className="select task-field-input" value={value} onChange={(event) => onChange(event.target.value)}>
          <option value="">—</option>
          <option value="true">{t('taskDetail.yes')}</option>
          <option value="false">{t('taskDetail.no')}</option>
        </select>
      )
    }
    if (field.type === 'enum') {
      return (
        <select {...inputProps(index)} className="select task-field-input" value={value} onChange={(event) => onChange(event.target.value)}>
          <option value="">—</option>
          {enumValues.map((option) => <option key={option.id} value={option.id}>{option.name}</option>)}
        </select>
      )
    }
    if (field.type === 'date') {
      return <input {...inputProps(index)} type="date" value={value} onChange={(event) => onChange(event.target.value)} />
    }
    if (field.type === 'int' || field.type === 'float') {
      return (
        <input
          {...inputProps(index)}
          type="text"
          inputMode={field.type === 'int' ? 'numeric' : 'decimal'}
          value={value}
          onChange={(event) => onChange(event.target.value)}
          placeholder={field.type === 'int' ? '0' : '0.0'}
        />
      )
    }
    return (
      <input
        {...inputProps(index)}
        type="text"
        maxLength={2000}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        placeholder={t('taskDetail.value')}
      />
    )
  }

  return (
    <form className="task-field-editor" onSubmit={submit}>
      {draft.map((value, index) => (
        <div key={index} className="task-field-editor-row">
          {control(value, index)}
          {field.multiple && (
            <button
              type="button"
              className="task-field-editor-remove"
              title={t('taskDetail.remove')}
              aria-label={`${t('taskDetail.remove')} ${field.name} ${index + 1}`}
              disabled={busy}
              onClick={() => removeAt(index)}
            >
              <IconTrash />
            </button>
          )}
        </div>
      ))}
      <div className="task-field-editor-actions">
        {field.multiple && (
          <button type="button" className="task-field-editor-add" onClick={add} disabled={busy}>
            <IconPlus />
            {t('taskDetail.addValue')}
          </button>
        )}
        {dirty && (
          <button className="button button-small" type="submit" disabled={busy}>
            {t('web.common.save')}
          </button>
        )}
      </div>
    </form>
  )
}

export default TaskFieldEditor
