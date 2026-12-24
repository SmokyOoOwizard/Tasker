import { useState, type FormEvent, type ReactNode } from 'react'
import { IconPlus, IconTrash } from '../components/Icons'
import { useT } from '../i18n'
import type { FieldEnum, TaskFieldView } from '../types'

/**
 * The editable controls of one task field. The task page keeps a local draft and
 * saves it with the button; the create-task dialog owns the draft itself and
 * passes `onChange` for every keystroke.
 */
export function TaskFieldInputs({ field, enums, busy, invalid, errorId, value, onChange, action, controlId }: {
  field: TaskFieldView
  enums: FieldEnum[]
  busy: boolean
  invalid: boolean
  errorId?: string
  value: string[]
  onChange: (next: string[]) => void
  action?: ReactNode
  controlId?: string
}) {
  const t = useT()
  const enumValues = field.type === 'enum' ? (enums.find((item) => item.id === field.enumId)?.values ?? []) : []
  const draft = field.multiple ? (value.length > 0 ? value : ['']) : [value[0] ?? '']

  const setAt = (index: number, next: string) =>
    onChange(draft.map((item, itemIndex) => (itemIndex === index ? next : item)))
  const removeAt = (index: number) =>
    onChange(draft.length <= 1 ? [''] : draft.filter((_, itemIndex) => itemIndex !== index))
  const add = () => onChange([...draft, ''])

  const inputProps = (index: number) => ({
    id: index === 0 ? controlId ?? `task-field-${field.fieldId}` : undefined,
    className: 'input task-field-input',
    disabled: busy,
    'aria-invalid': invalid || undefined,
    'aria-describedby': errorId,
    'aria-label': field.multiple ? `${field.name} ${index + 1}` : field.name,
  })

  const control = (entry: string, index: number) => {
    if (field.type === 'bool') {
      return (
        <select {...inputProps(index)} className="select task-field-input" value={entry} onChange={(event) => setAt(index, event.target.value)}>
          <option value="">—</option>
          <option value="true">{t('taskDetail.yes')}</option>
          <option value="false">{t('taskDetail.no')}</option>
        </select>
      )
    }
    if (field.type === 'enum') {
      return (
        <select {...inputProps(index)} className="select task-field-input" value={entry} onChange={(event) => setAt(index, event.target.value)}>
          <option value="">—</option>
          {enumValues.map((option) => <option key={option.id} value={option.id}>{option.name}</option>)}
        </select>
      )
    }
    if (field.type === 'date') {
      return <input {...inputProps(index)} type="date" value={entry} onChange={(event) => setAt(index, event.target.value)} />
    }
    if (field.type === 'int' || field.type === 'float') {
      return (
        <input
          {...inputProps(index)}
          type="text"
          inputMode={field.type === 'int' ? 'numeric' : 'decimal'}
          value={entry}
          onChange={(event) => setAt(index, event.target.value)}
          placeholder={field.type === 'int' ? '0' : '0.0'}
        />
      )
    }
    return (
      <input
        {...inputProps(index)}
        type="text"
        maxLength={2000}
        value={entry}
        onChange={(event) => setAt(index, event.target.value)}
        placeholder={t('taskDetail.value')}
      />
    )
  }

  return (
    <>
      {draft.map((entry, index) => (
        <div key={index} className="task-field-editor-row">
          {control(entry, index)}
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
      {(field.multiple || action) && (
        <div className="task-field-editor-actions">
          {field.multiple && (
            <button type="button" className="task-field-editor-add" onClick={add} disabled={busy}>
              <IconPlus />
              {t('taskDetail.addValue')}
            </button>
          )}
          {action}
        </div>
      )}
    </>
  )
}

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
  const normalized = draft.map((value) => value.trim()).filter(Boolean)
  const dirty = JSON.stringify(normalized) !== JSON.stringify(field.values)

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (!dirty) return
    onSave(normalized)
  }

  return (
    <form className="task-field-editor" onSubmit={submit}>
      <TaskFieldInputs
        field={field}
        enums={enums}
        busy={busy}
        invalid={invalid}
        errorId={errorId}
        value={draft}
        onChange={setDraft}
        action={dirty ? (
          <button className="button button-small" type="submit" disabled={busy}>
            {t('web.common.save')}
          </button>
        ) : undefined}
      />
    </form>
  )
}

export default TaskFieldEditor
