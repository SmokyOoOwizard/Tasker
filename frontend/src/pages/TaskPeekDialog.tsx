import { Link } from 'react-router'
import { Dialog } from '../components/Feedback.tsx'
import { ErrorState, LoadingState } from '../components/ui'
import StatusGlyph from '../components/StatusGlyph'
import { useLoad } from '../hooks/useLoad'
import { useLocale, useT } from '../i18n'
import { loadTaskDetail } from '../reads'
import type { ProjectSettings } from '../types'

function TaskPeekDialog({ projectId, taskId, title, settings, onClose }: {
  projectId: string
  taskId: string
  title: string
  settings: ProjectSettings
  onClose: () => void
}) {
  const t = useT()
  const locale = useLocale()
  const detail = useLoad(() => loadTaskDetail(projectId, taskId), [projectId, taskId])
  const task = detail.data
  const status = task ? settings.statuses.find((item) => item.id === task.statusId) : undefined
  const type = task ? settings.taskTypes.find((item) => item.id === task.typeId) : undefined

  return (
    <Dialog
      open
      wide
      title={task?.title ?? title}
      onClose={onClose}
      footer={(
        <>
          <button type="button" className="button button-secondary" onClick={onClose}>{t('web.common.cancel')}</button>
          {task && (
            <Link className="button button-primary" to={`/projects/${projectId}/tasks/${task.id}`} onClick={onClose}>
              {t('shortcuts.listOpen')}
            </Link>
          )}
        </>
      )}
    >
      {detail.error && !task && <ErrorState message={detail.error} />}
      {detail.data === null && <ErrorState message={t('taskDetail.missing')} />}
      {!task && !detail.error && detail.data !== null && <LoadingState />}
      {task && (
        <div className="task-peek">
          <div className="task-peek-meta">
            <span className="task-peek-status"><StatusGlyph status={status} settings={settings} typeId={task.typeId} />{status?.name ?? '—'}</span>
            <span>{type?.name ?? '—'}</span>
            <time dateTime={task.updatedAt}>{new Date(task.updatedAt).toLocaleString(locale, { dateStyle: 'short', timeStyle: 'short' })}</time>
          </div>
          {task.description ? <p className="task-peek-description">{task.description}</p> : null}
          {task.fieldViews.length > 0 && (
            <dl className="task-peek-fields">
              {task.fieldViews.map((field) => (
                <div key={field.fieldId} className="task-peek-field">
                  <dt>{field.name}</dt>
                  <dd>{field.texts.length > 0 ? field.texts.join(', ') : field.values.length > 0 ? field.values.join(', ') : '—'}</dd>
                </div>
              ))}
            </dl>
          )}
          {task.linkViews.length > 0 && (
            <div className="task-peek-links">
              <h3>{t('taskDetail.links')}</h3>
              {task.linkViews.map((link) => (
                <Link key={`${link.typeId}:${link.task.id}:${link.direction}`} to={`/projects/${projectId}/tasks/${link.task.id}`} onClick={onClose}>
                  <span>{link.name}</span> {link.task.title}
                </Link>
              ))}
            </div>
          )}
        </div>
      )}
    </Dialog>
  )
}

export default TaskPeekDialog
