import { useEffect, useMemo, useState } from 'react'
import type { CSSProperties } from 'react'
import { Link, useLocation, useNavigate, useParams } from 'react-router'
import { useSession } from '../auth'
import { api } from '../api'
import PersonCombobox from '../components/PersonCombobox'
import Avatar from '../components/Avatar'
import MarkdownView from '../components/MarkdownView'
import StatusGlyph from '../components/StatusGlyph'
import TaskStatusPickerDialog from '../components/TaskStatusPickerDialog'
import { IconPlus, IconTrash } from '../components/Icons'
import { ErrorState, LoadingState } from '../components/ui'
import { useConfirm, useToast } from '../components/feedback'
import { Dialog } from '../components/Feedback.tsx'
import { useTaskEditAction } from '../hooks/useTaskEditAction'
import { useTaskConflictController } from '../hooks/useTaskConflictController'
import { useLoad } from '../hooks/useLoad'
import { useTaskReferenceResolver } from '../hooks/useTaskReferenceResolver'
import { useLocale, useT } from '../i18n'
import { loadFullProjectSettings, loadPersonPeople, loadTaskDetail } from '../reads'
import { taskReference } from '../taskReferences'
import { originRoot, originSearch } from '../taskOrigin'
import { TaskEditConflictContext } from '../taskEditConflict'
import { setDetailCommandTask, type CommandTaskTarget } from '../commandTask'
import type { TaskFieldView } from '../types'
import { useIsLocalMode } from '../runtime'
import { useTaskTrail } from '../taskTrailContext'
import TaskCommentsSection from './TaskCommentsSection'
import TaskEditDialog, { type TaskEditChanges } from './TaskEditDialog'
import TaskFieldAddDialog, { type OwnFieldInput } from './TaskFieldAddDialog'
import TaskFieldEditor from './TaskFieldEditor'
import TaskListTopbarActions from '../components/TaskListTopbarActions'
import TaskHierarchySection from './TaskHierarchySection'
import TaskLinksSection from './TaskLinksSection'
import TaskSeriesSection from './TaskSeriesSection'
import '../styles/forms.css'
import '../styles/settings.css'
import '../styles/task-fields.css'
import '../styles/task-page.css'

const TASK_TAG_COLORS = ['#8993a4', '#2684ff', '#f5a623', '#de350b', '#9b59b6', '#36b37e', '#e0568a', '#17a2b8']

export default function TaskPage() {
  const { projectId, taskId } = useParams()
  if (!projectId || !taskId) return null
  return <TaskPageView projectId={projectId} taskId={taskId} />
}

export function TaskPageView({
  projectId,
  taskId,
  embedded = false,
  onReferenceChange,
  onDeleted,
}: {
  projectId: string
  taskId: string
  embedded?: boolean
  onReferenceChange?: (reference: string) => void
  onDeleted?: () => void
}) {
  const t = useT()
  const navigate = useNavigate()
  const location = useLocation()
  const locale = useLocale()
  const localMode = useIsLocalMode()
  const base = `/projects/${projectId}`
  const me = useSession()?.user
  const toast = useToast()
  const ask = useConfirm()
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const [fieldDraftEpochs, setFieldDraftEpochs] = useState<Record<string, number>>({})
  const [editing, setEditing] = useState(false)
  const [addFieldOpen, setAddFieldOpen] = useState(false)
  const [statusPickerOpen, setStatusPickerOpen] = useState(false)
  const { trail, registerLabel, goBack, jump, origin } = useTaskTrail()
  const requestedTaskAction = (location.state as { taskAction?: string } | null)?.taskAction ?? null

  const detail = useLoad(() => loadTaskDetail(projectId, taskId), [projectId, taskId])
  const settings = useLoad(() => loadFullProjectSettings(projectId), [projectId])
  const people = useLoad(() => loadPersonPeople(projectId), [projectId])
  const referencePrefixes = useMemo(() => settings.data?.series.map((series) => series.prefix) ?? [], [settings.data])
  const description = detail.data?.description ?? ''
  const descriptionTexts = useMemo(() => [description], [description])
  const resolveDescriptionReference = useTaskReferenceResolver(
    projectId, base, descriptionTexts, referencePrefixes, originSearch(origin),
  )
  const reload = () => {
    detail.reload()
    settings.reload()
  }
  const conflict = useTaskConflictController(projectId, taskId, detail)
  const { busy, error, run } = useTaskEditAction(reload, conflict.run)
  const task = detail.data
  const taskRef = task
    ? task.seriesNumbers
        .map((number) => `${settings.data?.series.find((series) => series.id === number.seriesId)?.prefix ?? '#'}-${number.number}`)
        .join(' ') || `#${task.id.slice(0, 8)}`
    : ''

  useEffect(() => {
    if (task && taskRef && !embedded) registerLabel(task.id, taskRef)
  }, [task, taskRef, registerLabel, embedded])

  // The compact peek header mirrors native TaskDetailModel.reference (the
  // first known series prefix, else #id) without fetching the task a second
  // time just to render it.
  const shortReference = task && settings.data ? taskReference(task.id, task.seriesNumbers, settings.data.series) : ''
  const commandTask = useMemo<CommandTaskTarget | null>(() => (
    task
      ? { id: task.id, reference: taskRef, title: task.title, statusId: task.statusId, typeId: task.typeId }
      : null
  ), [task, taskRef])
  useEffect(() => {
    setDetailCommandTask(commandTask)
  }, [commandTask])
  useEffect(() => () => setDetailCommandTask(null), [])
  const taskLink = `${window.location.origin}${base}/tasks/${taskId}`
  // The peek keeps the list URL in window.location; a copied link must still
  // point at the task, like native TaskerLink.target(.task).
  const linkToCopy = embedded ? taskLink : window.location.href
  useEffect(() => {
    if (shortReference) onReferenceChange?.(shortReference)
  }, [shortReference, onReferenceChange])

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (!task || event.defaultPrevented) return
      const mod = event.metaKey || event.ctrlKey
      // Option changes KeyboardEvent.key on macOS (Option+S is «ß»); the
      // physical code keeps the native shortcuts working.
      const letter = event.code?.startsWith('Key') ? event.code.slice(3).toLowerCase() : event.key.toLowerCase()
      if (mod && event.altKey && letter === 's' && !event.shiftKey) {
        event.preventDefault()
        setStatusPickerOpen(true)
        return
      }
      if (mod && !event.altKey && !event.shiftKey && letter === 'l') {
        event.preventDefault()
        window.dispatchEvent(new Event('tasker:task-link-form'))
        return
      }
      if (mod && event.altKey && letter === 'p' && !event.shiftKey) {
        event.preventDefault()
        if (!settings.data?.linkTypes.some((item) => item.hierarchical)) return
        window.dispatchEvent(new CustomEvent('tasker:task-hierarchy-form', { detail: { mode: 'parent' } }))
        return
      }
      if (mod && event.altKey && letter === 'c' && !event.shiftKey) {
        event.preventDefault()
        const prefixById = new Map((settings.data?.series ?? []).map((series) => [series.id, series.prefix]))
        const reference = task.seriesNumbers
          .map((number) => `${prefixById.get(number.seriesId) ?? '#'}-${number.number}`)
          .join(' ') || `#${task.id.slice(0, 8)}`
        if (navigator.clipboard) void navigator.clipboard.writeText(reference).then(() => toast(t('web.agents.copied')), () => {})
        return
      }
      if (mod && event.shiftKey && !event.altKey && letter === 'c') {
        event.preventDefault()
        if (navigator.clipboard) void navigator.clipboard.writeText(linkToCopy).then(() => toast(t('web.agents.copied')), () => {})
        return
      }
      if (!embedded && event.key === 'Escape' && !mod && !event.altKey && !event.shiftKey) {
        const target = event.target instanceof HTMLElement ? event.target : null
        if (target?.closest('input, textarea, select, [contenteditable="true"]')) return
        // Dialog and palette handlers run at the document level and mark the
        // event default-prevented (or stop it); here only the task itself is
        // left, so Escape walks back through the task history like native.
        if (document.querySelector('.dialog-backdrop, .palette-backdrop')) return
        event.preventDefault()
        goBack()
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [task, settings.data, t, toast, goBack, embedded, linkToCopy])

  useEffect(() => {
    if (!task) return
    const onTaskAction = (event: Event) => {
      const action = (event as CustomEvent<string>).detail
      if (action === 'status') {
        setStatusPickerOpen(true)
      } else if (action === 'link') {
        window.dispatchEvent(new Event('tasker:task-link-form'))
      } else if (action === 'parent') {
        if (settings.data?.linkTypes.some((item) => item.hierarchical)) {
          window.dispatchEvent(new CustomEvent('tasker:task-hierarchy-form', { detail: { mode: 'parent' } }))
        }
      } else if (action === 'copyKey' || action === 'copyLink') {
        if (!navigator.clipboard) return
        if (action === 'copyLink') {
          void navigator.clipboard.writeText(linkToCopy).then(() => toast(t('web.agents.copied')), () => {})
          return
        }
        const prefixById = new Map((settings.data?.series ?? []).map((series) => [series.id, series.prefix]))
        const reference = task.seriesNumbers
          .map((number) => `${prefixById.get(number.seriesId) ?? '#'}-${number.number}`)
          .join(' ') || `#${task.id.slice(0, 8)}`
        void navigator.clipboard.writeText(reference).then(() => toast(t('web.agents.copied')), () => {})
      }
    }
    window.addEventListener('tasker:task-action', onTaskAction)
    return () => window.removeEventListener('tasker:task-action', onTaskAction)
  }, [task, settings.data, t, toast, linkToCopy])

  // The list commands "Link to…" and "Set parent…" open the task card first
  // (native TaskNavigator.open) and then the matching form. The route carries
  // the request in history state; it is consumed once the card and its
  // sections have mounted.
  useEffect(() => {
    if (!task || !settings.data || !requestedTaskAction) return
    const timer = window.setTimeout(() => {
      if (requestedTaskAction === 'link') {
        window.dispatchEvent(new Event('tasker:task-link-form'))
      } else if (requestedTaskAction === 'parent' && settings.data?.linkTypes.some((item) => item.hierarchical)) {
        window.dispatchEvent(new CustomEvent('tasker:task-hierarchy-form', { detail: { mode: 'parent' } }))
      }
      navigate(`${location.pathname}${location.search}`, { replace: true, state: null })
    }, 0)
    return () => window.clearTimeout(timer)
  }, [task, settings.data, requestedTaskAction, location.pathname, location.search, navigate])

  const loadError = detail.error ?? settings.error
  const rootPath = originRoot(projectId, origin)
  const rootLabel = origin?.section === 'boards' ? t('web.nav.boards') : t('web.tasks.title')
  if (!task) {
    return (
      <div className={embedded ? 'task-page task-peek-embedded' : 'page page-wide task-page'}>
        {!embedded && <nav className="task-breadcrumb"><Link to={rootPath}>← {rootLabel}</Link></nav>}
        {loadError ? <ErrorState message={loadError} /> : detail.data === null ? <ErrorState message={t('taskDetail.missing')} /> : <LoadingState />}
      </div>
    )
  }

  const status = settings.data?.statuses.find((item) => item.id === task.statusId)
  const type = settings.data?.taskTypes.find((item) => item.id === task.typeId)
  const typeIndex = settings.data?.taskTypes.findIndex((item) => item.id === task.typeId) ?? 0
  const typeTagColor = TASK_TAG_COLORS[(Math.max(typeIndex, 0) + 1) % TASK_TAG_COLORS.length]
  const statusOptions = settings.data
    ? (settings.data.statusSets.find((item) => item.id === type?.statusSetId)?.statusIds ?? [])
        .flatMap((id) => settings.data?.statuses.find((item) => item.id === id) ?? [])
    : []
  const options = people.data ?? []
  const author = task.createdBy ? options.find((item) => item.id === task.createdBy) : undefined
  const authorName = author?.username ?? (task.createdBy ? t('web.tasks.authorUnknown') : '—')
  const catalogLabel = localMode ? t('web.person.localUsers') : t('web.person.members')

  const clearFieldError = (fieldId: string) =>
    setFieldErrors((previous) => (fieldId in previous ? Object.fromEntries(Object.entries(previous).filter(([id]) => id !== fieldId)) : previous))
  const resetFieldDraft = (fieldId: string) =>
    setFieldDraftEpochs((previous) => ({ ...previous, [fieldId]: (previous[fieldId] ?? 0) + 1 }))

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
    void run(
      (version) => api(`${base}/tasks/${task.id}`, {
        method: 'PATCH',
        body: { version, fields: { values: [{ fieldId: field.fieldId, values: next }] } },
      }),
      { onDiscard: () => resetFieldDraft(field.fieldId) },
    )
  }

  const saveTask = async (changes: TaskEditChanges) => {
    const ok = await run(
      (version) => api(`${base}/tasks/${task.id}`, {
        method: 'PATCH',
        body: { ...changes, version },
      }),
      { onDiscard: () => setEditing(false) },
    )
    if (ok) setEditing(false)
    return ok
  }

  const chooseStatus = async (statusId: string) => {
    if (await run(
      (version) => api(`${base}/tasks/${task.id}`, { method: 'PATCH', body: { statusId, version } }),
      { onDiscard: () => setStatusPickerOpen(false) },
    )) {
      setStatusPickerOpen(false)
    }
  }

  const addCatalogField = (fieldId: string) => run(
    (version) => api(`${base}/tasks/${task.id}`, {
      method: 'PATCH',
      body: { version, fields: { addFields: [fieldId] } },
    }),
    { onDiscard: () => setAddFieldOpen(false) },
  )

  const addOwnField = (field: OwnFieldInput) => run(
    (version) => api(`${base}/tasks/${task.id}`, {
      method: 'PATCH',
      body: { version, fields: { newOwnFields: [field] } },
    }),
    { onDiscard: () => setAddFieldOpen(false) },
  )

  const removeField = async (field: TaskFieldView) => {
    const ok = await ask({
      title: t('taskDetail.fieldDeleteTitle'),
      description: t('taskDetail.fieldDeleteMessage', field.name),
      confirmLabel: t('taskDetail.delete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!ok) return
    await run((version) => api(`${base}/tasks/${task.id}`, {
      method: 'PATCH',
      body: { version, fields: { removeFields: [field.fieldId] } },
    }))
  }

  const removeTask = async () => {
    const ok = await ask({
      title: t('taskDetail.deleteTitle', taskRef),
      description: t('taskDetail.deleteMessage', task.title),
      confirmLabel: t('taskDetail.delete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!ok) return
    if (await run((version) => api(`${base}/tasks/${task.id}?version=${encodeURIComponent(version)}`, { method: 'DELETE' }))) {
      toast(t('taskDetail.deleted', taskRef))
      // In an embedded peek native closes the panel and stays on the list or
      // board; a full task page returns to its origin (the task list or board).
      if (embedded && onDeleted) onDeleted()
      else navigate(originRoot(projectId, origin))
    }
  }

  return (
    <TaskEditConflictContext.Provider value={conflict.run}>
    <div className={embedded ? 'task-page task-peek-embedded' : 'page page-wide task-page'}>
      {!embedded && (
        <nav className="task-breadcrumb">
          <button type="button" className="task-breadcrumb-back" onClick={goBack}>← {t('taskDetail.back')}</button>
          <span className="task-breadcrumb-trail">
            <Link to={rootPath}>{rootLabel}</Link>
            {trail.map((entry, index) => (
              <span key={entry.id} className="task-breadcrumb-history">
                <span aria-hidden="true">/</span>
                <button type="button" className="task-breadcrumb-link" onClick={() => jump(index)} title={entry.label}>{entry.label}</button>
              </span>
            ))}
            <span aria-hidden="true">/</span>
            <span>{taskRef}</span>
          </span>
        </nav>
      )}
      {error && !editing && !addFieldOpen && <div className="error-message" role="alert">{error}</div>}
      {!embedded && <TaskListTopbarActions projectId={projectId} base={base} />}

      <div className="task-detail">
        <section className="task-main">
          <h1 className="page-title task-title task-editable" onClick={() => setEditing(true)} title={t('web.common.edit')}>{task.title}</h1>
          {task.description ? (
            <div
              className="task-description task-editable"
              onClick={(event) => {
                if ((event.target as HTMLElement).closest('a')) return
                if (window.getSelection()?.toString()) return
                setEditing(true)
              }}
              title={t('web.common.edit')}
            >
              <MarkdownView
                text={task.description}
                referencePrefixes={referencePrefixes}
                resolveTaskReference={resolveDescriptionReference}
              />
            </div>
          ) : (
            <div className="task-description task-description-empty task-editable" onClick={() => setEditing(true)}>
              {t('taskDetail.descriptionPlaceholder')}
            </div>
          )}

          {settings.data && (
            <TaskHierarchySection
              base={base}
              task={task}
              settings={settings.data}
              onChanged={detail.reload}
              people={people.data ?? []}
              currentUserId={me?.id}
              catalogLabel={catalogLabel}
            />
          )}
          {settings.data && <TaskLinksSection base={base} task={task} settings={settings.data} onChanged={detail.reload} />}
          <TaskCommentsSection base={base} projectId={projectId!} taskId={task.id} referencePrefixes={referencePrefixes} />
        </section>

        <aside className="task-properties" aria-label={t('web.tasks.propertiesTitle')}>
          <div className="task-property">
            <span className="task-property-label">{t('taskDetail.status')}</span>
            <button type="button" className="task-property-button task-status-button" onClick={() => setStatusPickerOpen(true)}>
              <StatusGlyph status={status} settings={settings.data} typeId={task.typeId} />
              <span>{status?.name ?? '—'}</span>
            </button>
          </div>
          <div className="task-property">
            <span className="task-property-label">{t('taskDetail.type')}</span>
            <button type="button" className="task-type-tag" style={{ '--task-type-color': typeTagColor } as CSSProperties} onClick={() => setEditing(true)}>{type?.name ?? '—'}</button>
          </div>

          <div className="task-property-gap" />

          <div className="task-property task-property-static">
            <span className="task-property-label">{t('web.tasks.author')}</span>
            <span className="task-property-value">
              {task.createdBy ? (
                <span className="task-author-inline">
                  <Avatar name={author?.username} className="task-author-avatar" />
                  <span>{authorName}</span>
                  <span className="task-readonly">{t('web.tasks.authorReadonly')}</span>
                </span>
              ) : (
                <span className="task-property-muted">{t('taskDetail.notSet')}</span>
              )}
            </span>
          </div>

          <div className="task-property-gap" />

          <div className="task-fields">
            {task.fieldViews.map((field) => {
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
                      key={`${field.fieldId}:${JSON.stringify(field.values)}:${fieldDraftEpochs[field.fieldId] ?? 0}`}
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
            })}
            <button type="button" className="task-field-add-button" onClick={() => setAddFieldOpen(true)}>
              <IconPlus />
              <span>{t('taskDetail.addField')}</span>
            </button>
          </div>

          {settings.data && <TaskSeriesSection base={base} task={task} settings={settings.data} onChanged={detail.reload} />}

          <div className="task-property-gap" />
          <div className="task-property task-property-static">
            <span className="task-property-label">{t('taskDetail.created')}</span>
            <span className="task-property-value task-property-date">{formatTaskDate(task.createdAt, locale)}</span>
          </div>
          <div className="task-property task-property-static">
            <span className="task-property-label">{t('taskDetail.updated')}</span>
            <span className="task-property-value task-property-date">{formatTaskDate(task.updatedAt, locale)}</span>
          </div>

          <div className="task-property-gap" />
          <details className="task-actions-menu">
            <summary><span aria-hidden="true">⋯</span> {t('taskDetail.actions')}</summary>
            <button type="button" onClick={() => void removeTask()}>{t('taskDetail.deleteAction')}</button>
          </details>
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
        <TaskStatusPickerDialog
          title={t('taskDetail.status')}
          statuses={statusOptions}
          currentStatusId={task.statusId}
          typeId={task.typeId}
          settings={settings.data!}
          busy={busy}
          onChoose={(statusId) => void chooseStatus(statusId)}
          onClose={() => setStatusPickerOpen(false)}
        />
      )}
      {conflict.pending && (
        <Dialog
          open
          title={t('taskDetail.conflictTitle')}
          description={t('taskDetail.conflictMessage')}
          onClose={conflict.keep}
          footer={(
            <>
              <button type="button" className="button button-secondary" onClick={conflict.keep} disabled={conflict.pending.retrying}>
                {t('taskDetail.conflictKeep')}
              </button>
              <button
                type="button"
                className="button button-primary"
                onClick={() => void conflict.apply()}
                disabled={conflict.pending.retrying || conflict.pending.failed}
              >
                {t('taskDetail.conflictApply')}
              </button>
            </>
          )}
        >
          {conflict.pending.error && <div className="error-message" role="alert">{conflict.pending.error}</div>}
        </Dialog>
      )}
    </div>
    </TaskEditConflictContext.Provider>
  )
}

function formatTaskDate(value: string, locale: string): string {
  return new Date(value).toLocaleString(locale, { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' })
}
