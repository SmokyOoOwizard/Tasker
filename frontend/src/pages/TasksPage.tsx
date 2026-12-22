import { useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router'
import { useSession } from '../auth'
import type { User } from '../auth'
import { api } from '../api'
import { LockBadge } from '../components/LockBadge'
import PersonCombobox from '../components/PersonCombobox'
import { EmptyState, ErrorState, LoadingState, StatusChip } from '../components/ui'
import { useT, useLocale } from '../i18n'
import { useAction } from '../hooks/useAction'
import { useLoad } from '../hooks/useLoad'
import { useLocks } from '../hooks/useLocks'
import { loadPersonPeople, loadProjectSettings, loadTasks } from '../reads'
import type { FieldDefinition, Status, Task, TaskType } from '../types'
import { isDesktop } from '../workspace'
import '../styles/forms.css'
import '../styles/settings.css'
import '../styles/task-fields.css'
import '../styles/tasks.css'

const pageSize = 50

type PersonFieldDefinition = FieldDefinition & { required: boolean }
type NewTaskFieldValue = { fieldId: string; values: string[] }

function TasksPage() {
  const t = useT()
  const locale = useLocale()
  const { projectId } = useParams()
  const base = `/projects/${projectId}`
  const [shown, setShown] = useState(pageSize)
  const [filterText, setFilterText] = useState('')
  const [appliedFilter, setAppliedFilter] = useState('')
  const locks = useLocks(projectId!)
  const me = useSession()?.user

  const settings = useLoad(() => loadProjectSettings(projectId!), [projectId])
  const people = useLoad(() => loadPersonPeople(projectId!), [projectId])

  const tasks = useLoad(async () => {
    const items: Task[] = []
    let total = 0
    const field = appliedFilter ? [appliedFilter] : []
    do {
      const page = await loadTasks(projectId!, items.length, Math.min(200, shown - items.length), field)
      items.push(...page.data)
      total = page.totalCount
      if (page.data.length === 0) break
    } while (items.length < Math.min(shown, total))
    return { items, total }
  }, [projectId, shown, appliedFilter])

  const reload = () => {
    tasks.reload()
    settings.reload()
    people.reload()
  }
  const { busy, error, run } = useAction(reload)

  const data = settings.data
  const loadError = settings.error ?? tasks.error

  if (!data || !tasks.data) {
    return (
      <div className="page page-wide tasks-page">
        <div className="page-header">
          <h1 className="page-title tasks-title">{t('web.tasks.title')}</h1>
        </div>
        {loadError ? <ErrorState message={loadError} /> : <LoadingState />}
      </div>
    )
  }

  const typeById = new Map(data.taskTypes.map((t) => [t.id, t]))
  const setById = new Map(data.statusSets.map((s) => [s.id, s]))
  const statusById = new Map(data.statuses.map((s) => [s.id, s]))
  const statusesOf = (typeId: string) =>
    (setById.get(typeById.get(typeId)?.statusSetId ?? '')?.statusIds ?? []).flatMap((id) => statusById.get(id) ?? [])

  const create = (title: string, typeId: string, fieldValues: NewTaskFieldValue[]) =>
    run(() =>
      api(`${base}/tasks`, {
        method: 'POST',
        body: { title, typeId, ...(fieldValues.length > 0 ? { fields: { values: fieldValues } } : {}) },
      }),
    )

  const changeStatus = (task: Task, statusId: string) =>
    run(() => api(`${base}/tasks/${task.id}`, { method: 'PATCH', body: { statusId, version: task.version } }))

  const applyFilter = (event: FormEvent) => {
    event.preventDefault()
    setShown(pageSize)
    setAppliedFilter(filterText.trim())
  }

  const clearFilter = () => {
    setFilterText('')
    setAppliedFilter('')
    setShown(pageSize)
  }

  return (
    <div className="page page-wide tasks-page">
      <div className="page-header">
        <h1 className="page-title tasks-title">{t('web.tasks.title')}</h1>
        <span className="tasks-count">{tasks.data.total}</span>
      </div>

      {data.taskTypes.length === 0 ? (
        <div className="tasks-setup">
          <p>
            {t('web.tasks.setupBefore')}
            <Link to={`${base}/settings`}>{t('web.tasks.setupLink')}</Link>.
          </p>
        </div>
      ) : (
        <NewTaskForm
          key={tasks.data.total}
          types={data.taskTypes}
          fields={data.fields}
          people={people.data ?? []}
          currentUserId={me?.id}
          catalogLabel={isDesktop ? t('web.person.localUsers') : t('web.person.members')}
          busy={busy}
          onCreate={create}
        />
      )}

      {error && <div className="error-message" role="alert">{error}</div>}

      <form className="tasks-filter" onSubmit={applyFilter}>
        <div className="tasks-filter-row">
          <input
            className="input tasks-filter-input"
            value={filterText}
            placeholder={t('web.tasks.fieldFilterPlaceholder')}
            aria-label={t('web.tasks.fieldFilterPlaceholder')}
            onChange={(event) => setFilterText(event.target.value)}
          />
          <button className="button button-secondary" type="submit">{t('web.tasks.fieldFilterApply')}</button>
          {appliedFilter && (
            <button className="button button-secondary" type="button" onClick={clearFilter}>
              {t('web.tasks.fieldFilterClear')}
            </button>
          )}
        </div>
        <p className="tasks-filter-help">{t('web.tasks.fieldFilterHelp')}</p>
      </form>

      {tasks.data.items.length > 0 && (
        <div className="tasks-table-panel">
          <table className="table tasks-table">
            <thead>
              <tr>
                <th className="tasks-col-title" scope="col">{t('web.tasks.colTask')}</th>
                <th className="tasks-col-type" scope="col">{t('web.tasks.colType')}</th>
                <th className="tasks-col-status" scope="col">{t('web.tasks.colStatus')}</th>
                <th className="tasks-col-updated" scope="col">{t('web.tasks.colUpdated')}</th>
              </tr>
            </thead>
            <tbody>
              {tasks.data.items.map((task) => {
                const other = locks.byOther('task', task.id)
                const typeName = typeById.get(task.typeId)?.name ?? '—'
                return (
                <tr key={task.id}>
                  <td className="task-title-cell">
                    <span className="task-title-wrap">
                      <Link className="task-title-link" to={`${base}/tasks/${task.id}`}>{task.title}</Link>
                      {other && <LockBadge lock={other} />}
                    </span>
                  </td>
                  <td className="task-type-cell" title={typeName}>{typeName}</td>
                  <td className="task-status-cell">
                    <StatusSelect
                      value={task.statusId}
                      statuses={statusesOf(task.typeId)}
                      current={statusById.get(task.statusId)}
                      disabled={busy || !!other}
                      onChange={(statusId) => changeStatus(task, statusId)}
                    />
                  </td>
                  <td className="task-updated-cell">{new Date(task.updatedAt).toLocaleString(locale, { dateStyle: 'short', timeStyle: 'short' })}</td>
                </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}

      {tasks.data.total === 0 && appliedFilter && (
        <EmptyState>{t('web.tasks.fieldFilterEmpty')}</EmptyState>
      )}

      {tasks.data.items.length < tasks.data.total && (
        <button type="button" className="button button-secondary" onClick={() => setShown(shown + pageSize)}>
          {t('web.tasks.showMore')}
        </button>
      )}
    </div>
  )
}

function NewTaskForm({
  types,
  fields,
  people,
  currentUserId,
  catalogLabel,
  busy,
  onCreate,
}: {
  types: TaskType[]
  fields: FieldDefinition[]
  people: User[]
  currentUserId?: string
  catalogLabel: string
  busy: boolean
  onCreate: (title: string, typeId: string, fieldValues: NewTaskFieldValue[]) => void
}) {
  const t = useT()
  const [title, setTitle] = useState('')
  const [typeId, setTypeId] = useState(types[0].id)
  const [values, setValues] = useState<Record<string, string[]>>({})
  const [attempted, setAttempted] = useState(false)

  const selectedType = types.find((item) => item.id === typeId)
  const personFields: PersonFieldDefinition[] = (selectedType?.fields ?? [])
    .map((entry) => {
      const definition = fields.find((field) => field.id === entry.fieldId)
      return definition?.type === 'person' ? { ...definition, required: entry.required } : undefined
    })
    .filter((field): field is PersonFieldDefinition => field !== undefined)

  const submit = (e: FormEvent) => {
    e.preventDefault()
    setAttempted(true)
    if (!title.trim()) return
    if (personFields.some((field) => field.required && (values[field.id]?.length ?? 0) === 0)) return
    const fieldValues = personFields
      .map((field) => ({ fieldId: field.id, values: values[field.id] ?? [] }))
      .filter((field) => field.values.length > 0)
    onCreate(title.trim(), typeId, fieldValues)
  }

  return (
    <form className="tasks-toolbar task-create-form" onSubmit={submit}>
      <div className="task-create-row tasks-create-row">
        <input
          className="input tasks-create-title"
          placeholder={t('web.tasks.newPlaceholder')}
          aria-label={t('web.tasks.newPlaceholder')}
          value={title}
          onChange={(e) => setTitle(e.target.value)}
          disabled={busy}
        />
        <select
          className="input select tasks-create-type"
          value={typeId}
          aria-label={t('web.tasks.typeTitle')}
          onChange={(e) => {
            setTypeId(e.target.value)
            setValues({})
            setAttempted(false)
          }}
          disabled={busy}
          title={t('web.tasks.typeTitle')}
        >
          {types.map((t) => (
            <option key={t.id} value={t.id}>
              {t.name}
            </option>
          ))}
        </select>
        <button className="button tasks-create-submit" type="submit" disabled={busy || !title.trim()}>
          {t('web.common.create')}
        </button>
      </div>
      {personFields.length > 0 && (
        <div className="task-create-fields">
          {personFields.map((field) => {
            const error = attempted && field.required && (values[field.id]?.length ?? 0) === 0
              ? t('web.person.required', field.name)
              : undefined
            return (
              <div className="task-create-field" key={field.id}>
                <span className="task-field-label">
                  {field.name}
                  {field.required && <span className="task-field-required"> *</span>}
                </span>
                <PersonCombobox
                  fieldName={field.name}
                  values={values[field.id] ?? []}
                  options={people}
                  multiple={field.multiple}
                  required={field.required}
                  invalid={!!error}
                  disabled={busy}
                  currentUserId={currentUserId}
                  catalogLabel={catalogLabel}
                  onChange={(next) => setValues((previous) => ({ ...previous, [field.id]: next }))}
                />
                {error && <div className="task-field-error">{error}</div>}
              </div>
            )
          })}
        </div>
      )}
    </form>
  )
}

function StatusSelect({
  value,
  statuses,
  current,
  disabled,
  onChange,
}: {
  value: string
  statuses: Status[]
  current: Status | undefined
  disabled: boolean
  onChange: (statusId: string) => void
}) {
  const t = useT()
  return (
    <label className="status-select">
      <StatusChip status={current} />
      <select value={value} disabled={disabled} onChange={(e) => onChange(e.target.value)} aria-label={t('web.tasks.colStatus')}>
        {statuses.map((s) => (
          <option key={s.id} value={s.id}>
            {s.name}
          </option>
        ))}
      </select>
    </label>
  )
}

export default TasksPage
