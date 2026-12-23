import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router'
import { useSession } from '../auth'
import { api } from '../api'
import PersonCombobox from '../components/PersonCombobox'
import Avatar from '../components/Avatar'
import { IconEdit, IconPlus, IconTrash } from '../components/Icons'
import { Dialog } from '../components/Feedback.tsx'
import { EmptyState, ErrorState, LoadingState, StatusChip } from '../components/ui'
import { useConfirm, useToast } from '../components/feedback'
import { useAction } from '../hooks/useAction'
import { useLoad } from '../hooks/useLoad'
import { useT } from '../i18n'
import { loadFullProjectSettings, loadPersonPeople, loadTaskDetail } from '../reads'
import type { TaskFieldView } from '../types'
import { isDesktop } from '../workspace'
import TaskCommentsSection from './TaskCommentsSection'
import TaskEditDialog, { type TaskEditChanges } from './TaskEditDialog'
import TaskFieldAddDialog, { type OwnFieldInput } from './TaskFieldAddDialog'
import TaskFieldEditor from './TaskFieldEditor'
import TaskLinksSection from './TaskLinksSection'
import TaskSeriesSection from './TaskSeriesSection'
import '../styles/forms.css'
import '../styles/settings.css'
import '../styles/task-fields.css'
import '../styles/task-page.css'

export default function TaskPage() {
  const t = useT()
  const { projectId, taskId } = useParams()
  const base = `/projects/${projectId}`
  const me = useSession()?.user
  const toast = useToast()
  const ask = useConfirm()
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const [editing, setEditing] = useState(false)
  const [addFieldOpen, setAddFieldOpen] = useState(false)
  const [statusPickerOpen, setStatusPickerOpen] = useState(false)

  const detail = useLoad(() => loadTaskDetail(projectId!, taskId!), [projectId, taskId])
  const settings = useLoad(() => loadFullProjectSettings(projectId!), [projectId])
  const people = useLoad(() => loadPersonPeople(projectId!), [projectId])
  const reload = () => {
    detail.reload()
    settings.reload()
  }
  const { busy, error, run } = useAction(reload)
  const task = detail.data

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (!task || event.defaultPrevented) return
      const mod = event.metaKey || event.ctrlKey
      if (mod && event.altKey && event.key.toLowerCase() === 's' && !event.shiftKey) {
        event.preventDefault()
        setStatusPickerOpen(true)
        return
      }
      if (mod && !event.altKey && !event.shiftKey && event.key.toLowerCase() === 'l') {
        event.preventDefault()
        const input = document.querySelector<HTMLInputElement>('.task-link-fields input')
        if (input) {
          input.scrollIntoView({ block: 'nearest' })
          input.focus()
        }
        return
      }
      if (mod && event.altKey && event.key.toLowerCase() === 'p' && !event.shiftKey) {
        event.preventDefault()
        const linkSection = document.querySelector('.task-links')
        if (!linkSection) return
        const hierarchical = settings.data?.linkTypes.find((item) => item.hierarchical)
        const select = linkSection.querySelector<HTMLSelectElement>('.task-link-fields select')
        if (select && hierarchical) {
          const setter = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')?.set
          setter?.call(select, hierarchical.id)
          select.dispatchEvent(new Event('change', { bubbles: true }))
        }
        linkSection.scrollIntoView({ block: 'nearest' })
        linkSection.querySelector<HTMLInputElement>('.task-link-fields input')?.focus()
        return
      }
      if (mod && event.altKey && event.key.toLowerCase() === 'c' && !event.shiftKey) {
        event.preventDefault()
        const prefixById = new Map((settings.data?.series ?? []).map((series) => [series.id, series.prefix]))
        const reference = task.seriesNumbers
          .map((number) => `${prefixById.get(number.seriesId) ?? '#'}-${number.number}`)
          .join(' ') || task.id
        if (navigator.clipboard) void navigator.clipboard.writeText(reference).then(() => toast(t('web.agents.copied')), () => {})
        return
      }
      if (mod && event.shiftKey && !event.altKey && event.key.toLowerCase() === 'c') {
        event.preventDefault()
        if (navigator.clipboard) void navigator.clipboard.writeText(window.location.href).then(() => toast(t('web.agents.copied')), () => {})
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [task, settings.data, t, toast])

  const loadError = detail.error ?? settings.error
  if (!task) {
    return (
      <div className="page page-wide task-page">
        <nav className="task-breadcrumb"><Link to={`${base}/tasks`}>← {t('web.tasks.title')}</Link></nav>
        {loadError ? <ErrorState message={loadError} /> : <LoadingState />}
      </div>
    )
  }

  const status = settings.data?.statuses.find((item) => item.id === task.statusId)
  const type = settings.data?.taskTypes.find((item) => item.id === task.typeId)
  const statusOptions = settings.data
    ? (settings.data.statusSets.find((item) => item.id === type?.statusSetId)?.statusIds ?? [])
        .flatMap((id) => settings.data?.statuses.find((item) => item.id === id) ?? [])
    : []
  const options = people.data ?? []
  const author = task.createdBy ? options.find((item) => item.id === task.createdBy) : undefined
  const authorName = author?.username ?? (task.createdBy ? t('web.tasks.authorUnknown') : '—')
  const catalogLabel = isDesktop ? t('web.person.localUsers') : t('web.person.members')

  const clearFieldError = (fieldId: string) =>
    setFieldErrors((previous) => (fieldId in previous ? Object.fromEntries(Object.entries(previous).filter(([id]) => id !== fieldId)) : previous))

  const changeField = (field: TaskFieldView, next: string[]) => {
    clearFieldError(field.fieldId)
    if (field.required && next.length === 0) {
      detail.mutate((value) =>
        value
          ? { ...value, fieldViews: value.fieldViews.map((item) => (item.fieldId === field.fieldId ? { ...item, values: next } : item)) }
          : value,
      )
      setFieldErrors((previous) => ({ ...previous, [field.fieldId]: t('web.person.required', field.name) }))
      return
    }
    void run(() =>
      api(`${base}/tasks/${task.id}`, {
        method: 'PATCH',
        body: { version: task.version, fields: { values: [{ fieldId: field.fieldId, values: next }] } },
      }),
    )
  }

  const saveTask = async (changes: TaskEditChanges) => {
    const ok = await run(() => api(`${base}/tasks/${task.id}`, {
      method: 'PATCH',
      body: { ...changes, version: task.version },
    }))
    if (ok) setEditing(false)
    return ok
  }

  const chooseStatus = async (statusId: string) => {
    if (await run(() => api(`${base}/tasks/${task.id}`, { method: 'PATCH', body: { statusId, version: task.version } }))) {
      setStatusPickerOpen(false)
    }
  }

  const addCatalogField = (fieldId: string) => run(() => api(`${base}/tasks/${task.id}`, {
    method: 'PATCH',
    body: { version: task.version, fields: { addFields: [fieldId] } },
  }))

  const addOwnField = (field: OwnFieldInput) => run(() => api(`${base}/tasks/${task.id}`, {
    method: 'PATCH',
    body: { version: task.version, fields: { newOwnFields: [field] } },
  }))

  const removeField = async (field: TaskFieldView) => {
    const ok = await ask({
      title: t('taskDetail.fieldDeleteTitle'),
      description: t('taskDetail.fieldDeleteMessage', field.name),
      confirmLabel: t('taskDetail.delete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!ok) return
    await run(() => api(`${base}/tasks/${task.id}`, {
      method: 'PATCH',
      body: { version: task.version, fields: { removeFields: [field.fieldId] } },
    }))
  }

  return (
    <div className="page page-wide task-page">
      <nav className="task-breadcrumb"><Link to={`${base}/tasks`}>← {t('web.tasks.title')}</Link></nav>
      {error && !editing && !addFieldOpen && <div className="error-message" role="alert">{error}</div>}

      <div className="task-detail">
        <section className="task-main">
          <div className="task-title-row">
            <h1 className="page-title task-title">{task.title}</h1>
            <button type="button" className="task-edit-button" onClick={() => setEditing(true)}>
              <IconEdit />
              {t('web.common.edit')}
            </button>
          </div>
          {task.description ? <p className="task-description">{task.description}</p> : null}

          <div className="task-author">
            <span className="task-author-label">{t('web.tasks.author')}</span>
            <span className="task-author-value">
              <Avatar name={author?.username} className="task-author-avatar" />
              <span>{authorName}</span>
              <span className="task-readonly">{t('web.tasks.authorReadonly')}</span>
            </span>
          </div>

          <TaskCommentsSection base={base} projectId={projectId!} taskId={task.id} />
        </section>

        <aside className="task-properties" aria-labelledby="task-properties-title">
          <h2 className="task-section-title" id="task-properties-title">{t('web.tasks.propertiesTitle')}</h2>
          <div className="task-property">
            <span className="task-property-label">{t('web.tasks.colStatus')}</span>
            <span className="task-property-value"><StatusChip status={status} /></span>
          </div>
          <div className="task-property">
            <span className="task-property-label">{t('web.tasks.colType')}</span>
            <span className="task-property-value">{type?.name ?? '—'}</span>
          </div>

          {settings.data && <TaskSeriesSection base={base} task={task} settings={settings.data} onChanged={detail.reload} />}
          {settings.data && <TaskLinksSection base={base} task={task} settings={settings.data} onChanged={detail.reload} />}

          <div className="task-fields">
            <h2 className="task-section-title">{t('web.tasks.fieldsTitle')}</h2>
            {task.fieldViews.length === 0 ? (
              <EmptyState>{t('taskDetail.fieldsEmpty')}</EmptyState>
            ) : (
              task.fieldViews.map((field) => {
                const fieldError = fieldErrors[field.fieldId]
                const errorId = `task-field-${field.fieldId}-error`
                return (
                  <div className="task-field" key={field.fieldId}>
                    <div className="task-field-head">
                      <label className="task-field-label" htmlFor={`task-field-${field.fieldId}`}>
                        {field.name}
                        {field.required && <span className="task-field-required"> *</span>}
                      </label>
                      {field.source !== 'type' && (
                        <button
                          type="button"
                          className="task-field-remove"
                          title={t('taskDetail.fieldRemove')}
                          aria-label={`${t('taskDetail.fieldRemove')}: ${field.name}`}
                          disabled={busy}
                          onClick={() => void removeField(field)}
                        >
                          <IconTrash />
                        </button>
                      )}
                    </div>
                    {field.type === 'person' ? (
                      <PersonCombobox
                        fieldName={field.name}
                        controlId={`task-field-${field.fieldId}`}
                        values={field.values}
                        texts={field.texts}
                        options={options}
                        multiple={field.multiple}
                        required={field.required}
                        invalid={!!fieldError}
                        disabled={busy}
                        currentUserId={me?.id}
                        catalogLabel={catalogLabel}
                        describedBy={fieldError ? errorId : undefined}
                        onChange={(next) => changeField(field, next)}
                      />
                    ) : settings.data ? (
                      <TaskFieldEditor
                        key={`${field.fieldId}:${JSON.stringify(field.values)}`}
                        field={field}
                        enums={settings.data.enums}
                        busy={busy}
                        invalid={!!fieldError}
                        errorId={fieldError ? errorId : undefined}
                        onSave={(next) => changeField(field, next)}
                      />
                    ) : (
                      <div className="task-field-value">
                        {field.texts.length > 0 ? field.texts.join(', ') : field.values.length > 0 ? field.values.join(', ') : '—'}
                      </div>
                    )}
                    {fieldError && <div className="task-field-error" id={errorId} role="alert">{fieldError}</div>}
                  </div>
                )
              })
            )}
            <button type="button" className="task-field-add-button" onClick={() => setAddFieldOpen(true)}>
              <IconPlus />
              <span>{t('taskDetail.addField')}</span>
            </button>
          </div>
        </aside>
      </div>

      {editing && settings.data && (
        <TaskEditDialog
          task={task}
          settings={settings.data}
          busy={busy}
          error={error}
          onClose={() => setEditing(false)}
          onSave={saveTask}
        />
      )}
      {addFieldOpen && settings.data && (
        <TaskFieldAddDialog
          task={task}
          settings={settings.data}
          busy={busy}
          error={error}
          onClose={() => setAddFieldOpen(false)}
          onAddCatalog={addCatalogField}
          onAddOwn={addOwnField}
        />
      )}
      {statusPickerOpen && (
        <Dialog
          open
          title={t('taskDetail.status')}
          onClose={() => setStatusPickerOpen(false)}
          footer={<button type="button" className="button button-secondary" onClick={() => setStatusPickerOpen(false)}>{t('web.common.cancel')}</button>}
        >
          <div className="tasks-status-picker">
            {statusOptions.map((item) => (
              <button
                key={item.id}
                type="button"
                className={item.id === task.statusId ? 'tasks-status-pick is-current' : 'tasks-status-pick'}
                disabled={busy}
                onClick={() => void chooseStatus(item.id)}
              >
                <span className="tasks-status-mark" style={{ color: item.color, borderColor: item.color }} aria-hidden="true" />
                <span>{item.name}</span>
              </button>
            ))}
          </div>
        </Dialog>
      )}
    </div>
  )
}
