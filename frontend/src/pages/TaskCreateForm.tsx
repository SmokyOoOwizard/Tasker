import { useEffect, useState, type FormEvent } from 'react'
import type { User } from '../auth'
import PersonCombobox from '../components/PersonCombobox'
import { useT } from '../i18n'
import type { FieldDefinition, ProjectSettings, TaskType } from '../types'
import { TaskFieldInputs } from './TaskFieldEditor'

type NewTaskFieldValue = { fieldId: string; values: string[] }
export type NewTaskInput = {
  title: string
  description: string
  typeId: string
  statusId: string
  fieldValues: NewTaskFieldValue[]
}

function statusOptionsFor(settings: ProjectSettings, typeId: string) {
  const type = settings.taskTypes.find((item) => item.id === typeId)
  const statusSet = settings.statusSets.find((item) => item.id === type?.statusSetId)
  return (statusSet?.statusIds ?? []).flatMap((id) => settings.statuses.find((status) => status.id === id) ?? [])
}

function normalizedFieldValues(values: string[] | undefined): string[] {
  return (values ?? []).map((value) => value.trim()).filter(Boolean)
}

function fieldValuesInvalid(field: FieldDefinition, values: string[]): boolean {
  if (values.length === 0) return false
  if (field.type === 'int') return values.some((value) => !/^[+-]?\d+$/.test(value))
  if (field.type === 'float') return values.some((value) => !/^[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?$/.test(value))
  return false
}

/**
 * The task creation form shared by the Tasks page dialog and the hierarchy
 * picker's "Create a new subtask…" action. `idPrefix` keeps labels associated
 * with the right inputs when the dialog is open above an already edited task.
 */
export default function NewTaskForm({
  types,
  fields,
  settings,
  people,
  currentUserId,
  catalogLabel,
  busy,
  error,
  onCreate,
  onCancel,
  onDirtyChange,
  idPrefix = 'task-field',
}: {
  types: TaskType[]
  fields: FieldDefinition[]
  settings: ProjectSettings
  people: User[]
  currentUserId?: string
  catalogLabel: string
  busy: boolean
  error: string | null
  onCreate: (input: NewTaskInput) => Promise<boolean>
  onCancel: () => void
  onDirtyChange: (dirty: boolean) => void
  idPrefix?: string
}) {
  const t = useT()
  const [initial] = useState(() => {
    const firstTypeId = types[0].id
    return { typeId: firstTypeId, statusId: statusOptionsFor(settings, firstTypeId)[0]?.id ?? '' }
  })
  const [title, setTitle] = useState('')
  const [description, setDescription] = useState('')
  const [typeId, setTypeId] = useState(initial.typeId)
  const [statusId, setStatusId] = useState(initial.statusId)
  const [values, setValues] = useState<Record<string, string[]>>({})
  const [attempted, setAttempted] = useState(false)

  const selectedType = types.find((item) => item.id === typeId) ?? types[0]
  const statusOptions = statusOptionsFor(settings, typeId)
  const typeFields = (selectedType?.fields ?? []).flatMap((entry) => {
    const definition = fields.find((field) => field.id === entry.fieldId)
    return definition ? [{ definition, required: entry.required }] : []
  })
  const dirty = title !== '' || description !== '' || typeId !== initial.typeId || statusId !== initial.statusId
    || Object.values(values).some((entries) => entries.some((entry) => entry.trim() !== ''))

  useEffect(() => {
    onDirtyChange(dirty)
  }, [dirty, onDirtyChange])

  useEffect(() => () => onDirtyChange(false), [onDirtyChange])

  const setFieldValue = (fieldId: string, next: string[]) =>
    setValues((previous) => ({ ...previous, [fieldId]: next }))

  const submit = async (event?: FormEvent) => {
    event?.preventDefault()
    if (busy) return
    setAttempted(true)
    if (!title.trim()) return
    const incomplete = typeFields.some(({ definition, required }) =>
      required && normalizedFieldValues(values[definition.id]).length === 0)
    const invalid = typeFields.some(({ definition }) =>
      fieldValuesInvalid(definition, normalizedFieldValues(values[definition.id])))
    if (incomplete || invalid) return
    const fieldValues = typeFields
      .map(({ definition }) => ({ fieldId: definition.id, values: normalizedFieldValues(values[definition.id]) }))
      .filter((field) => field.values.length > 0)
    await onCreate({
      title: title.trim(),
      description: description.trim() ? description : '',
      typeId,
      statusId,
      fieldValues,
    })
  }

  const titleError = attempted && !title.trim() ? t('taskCreate.titleRequired') : undefined
  const titleErrorId = `${idPrefix}-title-error`

  return (
    <form
      className="task-create-form tasks-create-dialog"
      onSubmit={submit}
      onKeyDown={(event) => {
        if (event.key === 'Enter' && (event.metaKey || event.ctrlKey)) {
          event.preventDefault()
          void submit()
        }
      }}
    >
      <label className="tasks-dialog-field">
        <span>{t('taskDetail.titlePlaceholder')}</span>
        <input
          className="input tasks-create-title"
          placeholder={t('taskDetail.titlePlaceholder')}
          value={title}
          onChange={(event) => setTitle(event.target.value)}
          disabled={busy}
          autoFocus
          aria-invalid={titleError ? true : undefined}
          aria-describedby={titleError ? titleErrorId : undefined}
        />
        {titleError && <span className="task-field-error" id={titleErrorId} role="alert">{titleError}</span>}
      </label>
      <label className="tasks-dialog-field">
        <span>{t('web.common.description')}</span>
        <textarea
          className="input textarea tasks-create-description"
          rows={4}
          placeholder={t('taskDetail.descriptionPlaceholder')}
          value={description}
          onChange={(event) => setDescription(event.target.value)}
          disabled={busy}
        />
      </label>
      <div className="tasks-create-properties">
        <label className="tasks-dialog-field">
          <span>{t('web.tasks.typeTitle')}</span>
          <select
            className="input select tasks-create-type"
            value={typeId}
            onChange={(event) => {
              const nextTypeId = event.target.value
              setTypeId(nextTypeId)
              setValues({})
              setAttempted(false)
              const nextStatuses = statusOptionsFor(settings, nextTypeId)
              if (!nextStatuses.some((status) => status.id === statusId)) setStatusId(nextStatuses[0]?.id ?? '')
            }}
            disabled={busy}
          >
            {types.map((item) => (
              <option key={item.id} value={item.id}>{item.name}</option>
            ))}
          </select>
        </label>
        <label className="tasks-dialog-field">
          <span>{t('taskDetail.status')}</span>
          <select
            className="input select tasks-create-status"
            value={statusOptions.some((status) => status.id === statusId) ? statusId : (statusOptions[0]?.id ?? '')}
            onChange={(event) => setStatusId(event.target.value)}
            disabled={busy || statusOptions.length === 0}
          >
            {statusOptions.map((status) => (
              <option key={status.id} value={status.id}>{status.name}</option>
            ))}
          </select>
        </label>
      </div>
      {typeFields.length > 0 && (
        <div className="task-create-fields">
          {typeFields.map(({ definition, required }) => {
            const fieldValues = values[definition.id] ?? []
            const normalized = normalizedFieldValues(fieldValues)
            const fieldError = attempted && required && normalized.length === 0
              ? t('web.person.required', definition.name)
              : attempted && fieldValuesInvalid(definition, normalized)
                ? t('taskDetail.invalid')
                : undefined
            const errorId = `${idPrefix}-${definition.id}-error`
            const controlId = `${idPrefix}-${definition.id}`
            return (
              <div className="task-create-field" key={definition.id}>
                <label className="task-field-label" htmlFor={controlId}>
                  {definition.name}
                  {required && <span className="task-field-required"> *</span>}
                </label>
                {definition.type === 'person' ? (
                  <PersonCombobox
                    fieldName={definition.name}
                    controlId={controlId}
                    values={fieldValues}
                    options={people}
                    multiple={definition.multiple}
                    required={required}
                    invalid={!!fieldError}
                    disabled={busy}
                    currentUserId={currentUserId}
                    catalogLabel={catalogLabel}
                    describedBy={fieldError ? errorId : undefined}
                    onChange={(next) => setFieldValue(definition.id, next)}
                  />
                ) : (
                  <TaskFieldInputs
                    field={{
                      fieldId: definition.id,
                      name: definition.name,
                      type: definition.type,
                      multiple: definition.multiple,
                      enumId: definition.enumId,
                      required,
                      source: 'type',
                      values: fieldValues,
                      texts: [],
                    }}
                    enums={settings.enums}
                    busy={busy}
                    invalid={!!fieldError}
                    errorId={fieldError ? errorId : undefined}
                    controlId={controlId}
                    value={fieldValues}
                    onChange={(next) => setFieldValue(definition.id, next)}
                  />
                )}
                {fieldError && <div className="task-field-error" id={errorId} role="alert">{fieldError}</div>}
              </div>
            )
          })}
        </div>
      )}
      {error && <div className="error-message" role="alert">{error}</div>}
      <div className="dialog-footer">
        <button type="button" className="button button-secondary" onClick={onCancel} disabled={busy}>
          {t('web.common.cancel')}
        </button>
        <button className="button button-primary" type="submit" disabled={busy}>
          {t('web.common.create')}
        </button>
      </div>
    </form>
  )
}
