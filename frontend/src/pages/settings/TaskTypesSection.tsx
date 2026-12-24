import { useState, type FormEvent } from 'react'
import { api } from '../../api'
import { IconEdit, IconPlus, IconTrash } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { LockBadge } from '../../components/LockBadge'
import { DescriptionInput, EmptyState, IconButton, ItemDescription } from '../../components/ui'
import { useAction } from '../../hooks/useAction'
import { useT } from '../../i18n'
import { useEditLock } from '../../hooks/useEditLock'
import type { SettingsSectionProps, StatusSet, TaskType } from '../../types'
import '../../styles/settings-task-types.css'

type TaskTypeFieldView = { fieldId: string; name: string; required: boolean }

function TaskTypesSection({ base, settings, reload, locks }: SettingsSectionProps) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const { busy, error, usages, setError, run } = useAction(reload)
  const editLock = useEditLock(setError)
  const [editing, setEditing] = useState<string | null>(null)
  const setById = new Map(settings.statusSets.map((s) => [s.id, s]))
  const fieldById = new Map(settings.fields.map((f) => [f.id, f]))
  const sets = settings.statusSets

  const fieldViews = (type: TaskType): TaskTypeFieldView[] =>
    type.fields.map((field) => ({
      fieldId: field.fieldId,
      name: fieldById.get(field.fieldId)?.name ?? field.fieldId,
      required: field.required,
    }))

  const create = async (name: string, statusSetId: string, description: string) => {
    if (await run(() => api(`${base}/task-types`, { method: 'POST', body: { name, statusSetId, description } }))) {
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
  }

  const update = async (type: TaskType, name: string, statusSetId: string, description: string) => {
    const ok = await run(() =>
      api(`${base}/task-types/${type.id}`, { method: 'PATCH', body: { name, statusSetId, description, version: type.version } }),
    )
    if (ok) {
      stopEdit()
      toast(t('settings.typeSaved'))
    }
  }

  const remove = async (type: TaskType) => {
    const ok = await ask({
      title: t('web.taskTypes.confirmDelete', type.name),
      confirmLabel: t('web.common.delete'),
      danger: true,
    })
    if (!ok) return
    if (await run(() => api(`${base}/task-types/${type.id}?version=${encodeURIComponent(type.version)}`, { method: 'DELETE' })))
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
                        fields={fields}
                        initialName={type.name}
                        initialSetId={type.statusSetId}
                        initialDescription={type.description}
                        busy={busy}
                        submitLabel={t('web.common.save')}
                        onSubmit={(name, setId, description) => update(type, name, setId, description)}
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

          {error && (
            <div className="error-message task-types-error" role="alert">
              {error}
            </div>
          )}
          <UsagesList usages={usages} />

          {editing === 'new' ? (
            <div className="task-types-editor">
              <TaskTypeForm
                sets={sets}
                fields={[]}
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
  fields,
  initialName,
  initialSetId,
  initialDescription,
  busy,
  submitLabel,
  onSubmit,
  onCancel,
}: {
  sets: StatusSet[]
  fields: TaskTypeFieldView[]
  initialName: string
  initialSetId: string
  initialDescription: string
  busy: boolean
  submitLabel: string
  onSubmit: (name: string, statusSetId: string, description: string) => void
  onCancel: () => void
}) {
  const t = useT()
  const [name, setName] = useState(initialName)
  const [setId, setSetId] = useState(initialSetId)
  const [description, setDescription] = useState(initialDescription)

  const submit = (e: FormEvent) => {
    e.preventDefault()
    onSubmit(name, setId, description)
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
      {fields.length > 0 && (
        <div className="task-types-edit-field-list">
          <span className="task-types-meta-label">{t('web.tasks.fieldsTitle')}</span>
          <TaskTypeFieldList fields={fields} />
        </div>
      )}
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
