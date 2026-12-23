import { useState, type FormEvent } from 'react'
import { Dialog } from '../components/Feedback.tsx'
import { useT } from '../i18n'
import type { FullProjectSettings } from '../reads'
import type { TaskDetail } from '../types'

export type TaskEditChanges = { title: string; description: string; typeId: string; statusId: string }

function TaskEditDialog({ task, settings, busy, error, onClose, onSave }: {
  task: TaskDetail
  settings: FullProjectSettings
  busy: boolean
  error: string | null
  onClose: () => void
  onSave: (changes: TaskEditChanges) => Promise<boolean>
}) {
  const t = useT()
  const [title, setTitle] = useState(task.title)
  const [description, setDescription] = useState(task.description ?? '')
  const [typeId, setTypeId] = useState(task.typeId)
  const [statusId, setStatusId] = useState(task.statusId)

  const setById = new Map(settings.statusSets.map((set) => [set.id, set]))
  const typeById = new Map(settings.taskTypes.map((type) => [type.id, type]))
  const statusById = new Map(settings.statuses.map((status) => [status.id, status]))
  const statusesFor = (nextTypeId: string) =>
    (setById.get(typeById.get(nextTypeId)?.statusSetId ?? '')?.statusIds ?? []).flatMap((id) => statusById.get(id) ?? [])
  const statuses = statusesFor(typeId)

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (!title.trim()) return
    await onSave({ title: title.trim(), description: description.trim() ? description : '', typeId, statusId })
  }

  return (
    <Dialog open title={t('web.common.edit')} onClose={onClose}>
      <form className="task-edit-form" onSubmit={submit}>
        {error && <div className="error-message" role="alert">{error}</div>}
        <label className="task-edit-field">
          <span>{t('taskDetail.titlePlaceholder')}</span>
          <input className="input" value={title} onChange={(event) => setTitle(event.target.value)} placeholder={t('taskDetail.titlePlaceholder')} disabled={busy} autoFocus />
        </label>
        <label className="task-edit-field">
          <span>{t('web.common.description')}</span>
          <textarea className="input textarea" rows={6} value={description} onChange={(event) => setDescription(event.target.value)} placeholder={t('taskDetail.descriptionPlaceholder')} disabled={busy} />
        </label>
        <div className="task-edit-row">
          <label className="task-edit-field">
            <span>{t('taskDetail.type')}</span>
            <select
              className="select"
              value={typeId}
              onChange={(event) => {
                const nextType = event.target.value
                setTypeId(nextType)
                const nextStatuses = statusesFor(nextType)
                if (!nextStatuses.some((status) => status.id === statusId)) setStatusId(nextStatuses[0]?.id ?? '')
              }}
              disabled={busy}
            >
              {settings.taskTypes.map((type) => <option key={type.id} value={type.id}>{type.name}</option>)}
            </select>
          </label>
          <label className="task-edit-field">
            <span>{t('taskDetail.status')}</span>
            <select className="select" value={statusId} onChange={(event) => setStatusId(event.target.value)} disabled={busy}>
              {statuses.map((status) => <option key={status.id} value={status.id}>{status.name}</option>)}
            </select>
          </label>
        </div>
        <div className="dialog-footer">
          <button type="button" className="button button-secondary" onClick={onClose} disabled={busy}>{t('web.common.cancel')}</button>
          <button className="button button-primary" type="submit" disabled={busy || !title.trim()}>{t('web.common.save')}</button>
        </div>
      </form>
    </Dialog>
  )
}

export default TaskEditDialog
