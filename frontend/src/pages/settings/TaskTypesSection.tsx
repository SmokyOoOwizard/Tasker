import { useState, type FormEvent } from 'react'
import { api, ApiError } from '../../api'
import { Dialog } from '../../components/Feedback.tsx'
import { IconEdit, IconPlus, IconTrash, IconX } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { LockBadge } from '../../components/LockBadge'
import { DescriptionInput, EmptyState, IconButton, ItemDescription } from '../../components/ui'
import { useAction } from '../../hooks/useAction'
import { useT } from '../../i18n'
import { useEditLock } from '../../hooks/useEditLock'
import type { FieldDefinition, FieldEnum, SettingsSectionProps, StatusSet, TaskType, TaskTypeField } from '../../types'
import '../../styles/settings-task-types.css'

type TaskTypeFieldView = { fieldId: string; name: string; required: boolean }
type TaskTypeUpdateResult = TaskType & { affectedTasks: number }
type PendingTypeRemoval = {
  type: TaskType
  name: string
  statusSetId: string
  description: string
  fields: TaskTypeField[]
  names: string[]
  count: number
}

function TaskTypesSection({ base, settings, reload, locks }: SettingsSectionProps) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const { busy, error, usages, setError, runWithResult } = useAction(reload)
  const editLock = useEditLock(setError)
  const [editing, setEditing] = useState<string | null>(null)
  const [pendingRemoval, setPendingRemoval] = useState<PendingTypeRemoval | null>(null)
  const [removalKeep, setRemovalKeep] = useState(true)
  const setById = new Map(settings.statusSets.map((s) => [s.id, s]))
  const fieldById = new Map(settings.fields.map((f) => [f.id, f]))
  const sets = settings.statusSets

  const fieldViews = (type: TaskType): TaskTypeFieldView[] =>
    type.fields.map((field) => ({
      fieldId: field.fieldId,
      name: fieldById.get(field.fieldId)?.name ?? field.fieldId,
      required: field.required,
    }))

  const create = async (name: string, statusSetId: string, description: string, fields: TaskTypeField[]) => {
    const result = await runWithResult(() => api(`${base}/task-types`, { method: 'POST', body: { name, statusSetId, description, fields } }))
    if (result.ok) {
      stopEdit()
      toast(t('settings.typeSaved'))
    }
  }

  const startEdit = async (type: TaskType) => {
    const result = await editLock.lock(`${base}/task-types/${type.id}`)
    if ('cancelled' in result) return
    if (!result.ok) {
      setEditing(null)
      setError(result.problem)
    } else setEditing(type.id)
  }

  const stopEdit = () => {
    editLock.unlock()
    setEditing(null)
    setPendingRemoval(null)
  }

  const closePending = () => {
    setPendingRemoval(null)
    setError(null)
  }

  const update = async (
    type: TaskType,
    name: string,
    statusSetId: string,
    description: string,
    fields: TaskTypeField[],
    removedFields?: 'keep' | 'clear',
  ) => {
    const result = await runWithResult(() => api<TaskTypeUpdateResult>(`${base}/task-types/${type.id}`, {
      method: 'PATCH',
      body: {
        name,
        statusSetId,
        description,
        fields,
        version: type.version,
        ...(removedFields ? { removedFields } : {}),
      },
    }))
    if (result.ok) {
      const affected = result.value.affectedTasks
      toast(affected > 0 ? t('settings.typeChanged', affected) : t('settings.typeSaved'))
      setPendingRemoval(null)
      stopEdit()
      return true
    }
    if (result.error instanceof ApiError && result.error.code === 'taskType.fieldsHaveValues') {
      setError(null)
      const params = result.error.params
      const rawNames = Array.isArray(params.fields) ? params.fields.map(String) : []
      const names = rawNames.length > 0
        ? rawNames
        : type.fields.filter((old) => !fields.some((next) => next.fieldId === old.fieldId))
          .map((old) => fieldById.get(old.fieldId)?.name ?? old.fieldId)
      setRemovalKeep(true)
      setPendingRemoval({ type, name, statusSetId, description, fields, names, count: Number(params.count) || 0 })
      return false
    }
    return false
  }

  const confirmRemoval = async () => {
    if (!pendingRemoval) return
    const ok = await update(
      pendingRemoval.type,
      pendingRemoval.name,
      pendingRemoval.statusSetId,
      pendingRemoval.description,
      pendingRemoval.fields,
      removalKeep ? 'keep' : 'clear',
    )
    if (ok) setPendingRemoval(null)
  }

  const remove = async (type: TaskType) => {
    const ok = await ask({
      title: t('web.taskTypes.confirmDelete', type.name),
      confirmLabel: t('web.common.delete'),
      danger: true,
    })
    if (!ok) return
    if ((await runWithResult(() => api(`${base}/task-types/${type.id}?version=${encodeURIComponent(type.version)}`, { method: 'DELETE' }))).ok)
      toast(t('settings.typeDeleted'))
  }

  return (
    <section className="settings-section task-types-section" aria-labelledby="task-types-section-title">
      <h2 className="settings-section-title" id="task-types-section-title">
        {t('web.settings.taskTypes')}
      </h2>
      <p className="settings-lead">{t('settings.typesLead')}</p>

      {sets.length === 0 ? (
        <div className="task-types-empty">
          <EmptyState>{t('web.taskTypes.needSet')}</EmptyState>
        </div>
      ) : (
        <>
          {settings.taskTypes.length === 0 && editing !== 'new' && (
            <div className="task-types-empty">
              <EmptyState>{t('web.taskTypes.empty')}</EmptyState>
            </div>
          )}

          {settings.taskTypes.length > 0 && (
            <ul className="task-types-list">
              {settings.taskTypes.map((type) => {
                const other = locks.byOther('taskType', type.id)
                const fields = fieldViews(type)
                return (
                  <li key={type.id} className={editing === type.id ? 'task-types-row task-types-row-editing' : 'task-types-row'}>
                    {editing === type.id ? (
                      <TaskTypeForm
                        sets={sets}
                        initialFields={type.fields}
                        catalogFields={settings.fields}
                        enums={settings.enums}
                        initialName={type.name}
                        initialSetId={type.statusSetId}
                        initialDescription={type.description}
                        busy={busy}
                        submitLabel={t('web.common.save')}
                        onSubmit={(name, setId, description, nextFields) => update(type, name, setId, description, nextFields)}
                        onCancel={stopEdit}
                      />
                    ) : (
                      <>
                        <div className="task-types-main">
                          <span className="task-types-name">{type.name}</span>
                          <span className="task-types-meta">
                            <ItemDescription text={type.description} />
                            <span className="task-types-meta-item">
                              <span className="task-types-meta-label">{t('web.taskTypes.setTitle')}</span>
                              <span className="task-types-set-name">{setById.get(type.statusSetId)?.name ?? '—'}</span>
                            </span>
                            {fields.length > 0 && (
                              <span className="task-types-meta-item">
                                <span className="task-types-meta-label">{t('web.tasks.fieldsTitle')}</span>
                                <TaskTypeFieldList fields={fields} />
                              </span>
                            )}
                          </span>
                        </div>
                        {other && <LockBadge lock={other} />}
                        <span className="task-types-actions">
                          <IconButton title={t('web.common.edit')} disabled={!!other} onClick={() => startEdit(type)}>
                            <IconEdit />
                          </IconButton>
                          <IconButton title={t('web.common.delete')} danger disabled={busy || !!other} onClick={() => remove(type)}>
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

          {error && !pendingRemoval && (
            <div className="error-message task-types-error" role="alert">
              {error}
            </div>
          )}
          <UsagesList usages={usages} />

          {editing === 'new' ? (
            <div className="task-types-editor">
              <TaskTypeForm
                sets={sets}
                initialFields={[]}
                catalogFields={settings.fields}
                enums={settings.enums}
                initialName=""
                initialSetId={sets[0].id}
                initialDescription=""
                busy={busy}
                submitLabel={t('web.common.add')}
                onSubmit={create}
                onCancel={stopEdit}
              />
            </div>
          ) : (
            <button type="button" className="button button-secondary button-small task-types-add" onClick={() => setEditing('new')}>
              <IconPlus />
              {t('web.taskTypes.newPlaceholder')}
            </button>
          )}
        </>
      )}

      {pendingRemoval && (
        <Dialog
          open
          title={t('settings.typeRemovalTitle')}
          onClose={busy ? () => undefined : closePending}
          footer={(
            <>
              <button type="button" className="button button-secondary" onClick={closePending} disabled={busy}>{t('web.common.cancel')}</button>
              <button type="button" className="button button-primary" onClick={() => void confirmRemoval()} disabled={busy}>{t('settings.changeApply')}</button>
            </>
          )}
        >
          {error && <div className="error-message" role="alert">{error}</div>}
          <p>{t('settings.typeRemovalBody', pendingRemoval.type.name, pendingRemoval.names.join(', '))}</p>
          <div className="settings-change-options" role="radiogroup" aria-label={t('settings.typeRemovalTitle')}>
            <label className="settings-change-option">
              <input type="radio" name="type-removal-mode" checked={removalKeep} onChange={() => setRemovalKeep(true)} disabled={busy} />
              <span>{t('settings.typeRemovalKeep')}</span>
            </label>
            <label className="settings-change-option">
              <input type="radio" name="type-removal-mode" checked={!removalKeep} onChange={() => setRemovalKeep(false)} disabled={busy} />
              <span>{t('settings.typeRemovalClear')}</span>
            </label>
          </div>
        </Dialog>
      )}
    </section>
  )
}

function TaskTypeFieldList({ fields }: { fields: TaskTypeFieldView[] }) {
  const t = useT()
  return (
    <span className="task-types-fields">
      {fields.map((field) => (
        <span key={field.fieldId} className="task-types-field" title={field.required ? t('web.person.required', field.name) : undefined}>
          {field.name}
          {field.required && <span className="task-types-field-required"> *</span>}
        </span>
      ))}
    </span>
  )
}

function TaskTypeForm({
  sets,
  initialFields,
  catalogFields,
  enums,
  initialName,
  initialSetId,
  initialDescription,
  busy,
  submitLabel,
  onSubmit,
  onCancel,
}: {
  sets: StatusSet[]
  initialFields: TaskTypeField[]
  catalogFields: FieldDefinition[]
  enums: FieldEnum[]
  initialName: string
  initialSetId: string
  initialDescription: string
  busy: boolean
  submitLabel: string
  onSubmit: (name: string, statusSetId: string, description: string, fields: TaskTypeField[]) => void
  onCancel: () => void
}) {
  const t = useT()
  const [name, setName] = useState(initialName)
  const [setId, setSetId] = useState(initialSetId)
  const [description, setDescription] = useState(initialDescription)
  const [fields, setFields] = useState<TaskTypeField[]>(() => initialFields.map((field) => ({ ...field })))
  const [fieldToAdd, setFieldToAdd] = useState('')
  const fieldById = new Map(catalogFields.map((field) => [field.id, field]))
  const available = catalogFields.filter((field) => !fields.some((current) => current.fieldId === field.id))
  const addId = fieldToAdd && available.some((field) => field.id === fieldToAdd) ? fieldToAdd : (available[0]?.id ?? '')

  const typeText = (field: FieldDefinition) =>
    field.type === 'enum'
      ? t('settings.fieldEnumOf', enums.find((item) => item.id === field.enumId)?.name ?? '—')
      : `${field.type}${field.multiple ? ` · ${t('settings.typeMultiple')}` : ''}`

  const addField = () => {
    if (!addId) return
    setFields((current) => [...current, { fieldId: addId, required: false }])
    setFieldToAdd('')
  }

  const submit = (e: FormEvent) => {
    e.preventDefault()
    onSubmit(name, setId, description, fields)
  }

  return (
    <form className="task-types-edit" onSubmit={submit} onKeyDown={(e) => e.key === 'Escape' && onCancel()}>
      <div className="task-types-edit-row">
        <input
          className="input task-types-edit-name"
          placeholder={t('web.taskTypes.newPlaceholder')}
          aria-label={t('web.taskTypes.newPlaceholder')}
          value={name}
          onChange={(e) => setName(e.target.value)}
          autoFocus
        />
        <select
          className="input select task-types-edit-set"
          value={setId}
          onChange={(e) => setSetId(e.target.value)}
          title={t('web.taskTypes.setTitle')}
          aria-label={t('web.taskTypes.setTitle')}
        >
          {sets.map((s) => (
            <option key={s.id} value={s.id}>
              {s.name}
            </option>
          ))}
        </select>
      </div>
      <DescriptionInput value={description} onChange={setDescription} placeholder={t('web.taskTypes.descriptionPlaceholder')} />
      <div className="task-types-edit-fields">
        <span className="task-types-meta-label">{t('settings.typeFields')}</span>
        {fields.length === 0 ? (
          <p className="task-types-edit-nofields">{t('settings.typeNoFields')}</p>
        ) : (
          <ul className="task-types-edit-field-list">
            {fields.map((current) => {
              const field = fieldById.get(current.fieldId)
              return (
                <li key={current.fieldId} className="task-types-edit-field">
                  <span className="task-types-edit-field-name">{field?.name ?? current.fieldId}</span>
                  {field && <span className="task-types-edit-field-type">{typeText(field)}</span>}
                  <label className="settings-checkbox task-types-edit-required">
                    <input
                      type="checkbox"
                      checked={current.required}
                      disabled={busy}
                      onChange={(e) => setFields((list) => list.map((entry) => (
                        entry.fieldId === current.fieldId ? { ...entry, required: e.target.checked } : entry
                      )))}
                    />
                    {t('settings.typeRequired')}
                  </label>
                  <IconButton
                    title={t('settings.typeRemoveField')}
                    disabled={busy}
                    onClick={() => setFields((list) => list.filter((entry) => entry.fieldId !== current.fieldId))}
                  >
                    <IconX />
                  </IconButton>
                </li>
              )
            })}
          </ul>
        )}
        {available.length === 0 ? (
          <p className="task-types-edit-nofields">{t('settings.typeAllFieldsAdded')}</p>
        ) : (
          <div className="task-types-edit-add-field">
            <select
              className="input select"
              value={addId}
              onChange={(e) => setFieldToAdd(e.target.value)}
              aria-label={t('settings.typeAddField')}
              disabled={busy}
            >
              {available.map((field) => (
                <option key={field.id} value={field.id}>
                  {field.name} · {typeText(field)}
                </option>
              ))}
            </select>
            <button type="button" className="button button-secondary button-small" onClick={addField} disabled={busy || !addId}>
              <IconPlus />
              {t('settings.typeAddField')}
            </button>
          </div>
        )}
      </div>
      <div className="task-types-edit-actions">
        <button className="button button-small" type="submit" disabled={busy || !name.trim()}>
          {submitLabel}
        </button>
        <button className="button button-secondary button-small" type="button" onClick={onCancel}>
          {t('web.common.cancel')}
        </button>
      </div>
    </form>
  )
}

export default TaskTypesSection
