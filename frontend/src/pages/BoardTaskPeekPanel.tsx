import { Link } from 'react-router'
import { ErrorState, LoadingState } from '../components/ui'
import MarkdownView from '../components/MarkdownView'
import StatusGlyph from '../components/StatusGlyph'
import { useLoad } from '../hooks/useLoad'
import { useLocale, useT } from '../i18n'
import { loadTaskDetail } from '../reads'
import type { ProjectSettings } from '../types'

/**
 * Right-side task panel shown when a board card is clicked.
 * Mirrors native BoardWorkArea → TaskPeekPanel: the board stays visible,
 * the card is marked selected, and the shared task reference / Open action
 * live in a compact 44px header.
 */
function BoardTaskPeekPanel({
  projectId,
  taskId,
  reference,
  settings,
  onClose,
}: {
  projectId: string
  taskId: string
  reference: string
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
    <aside className="board-task-peek task-page" aria-label={t('shortcuts.listPeek')}>
      <header className="board-task-peek-head">
        <span className="board-task-peek-ref">{reference}</span>
        <div className="board-task-peek-actions">
          <Link className="board-task-peek-open" to={`/projects/${projectId}/tasks/${taskId}`}>
            {t('taskDetail.open')} ↵
          </Link>
          <button type="button" className="board-task-peek-close" aria-label={t('taskDetail.close')} title={t('taskDetail.close')} onClick={onClose}>
            ×
          </button>
        </div>
      </header>
      <div className="board-task-peek-body">
        {detail.error && !task && <ErrorState message={detail.error} />}
        {!task && !detail.error && <LoadingState />}
        {task && (
          <>
            <h1 className="board-task-peek-title">{task.title}</h1>
            <div className="task-peek-meta">
              <span className="task-peek-status">
                <StatusGlyph status={status} settings={settings} typeId={task.typeId} />
                {status?.name ?? '—'}
              </span>
              <span>{type?.name ?? '—'}</span>
              <time dateTime={task.updatedAt}>{new Date(task.updatedAt).toLocaleString(locale, { dateStyle: 'short', timeStyle: 'short' })}</time>
            </div>
            {task.description ? (
              <div className="board-task-peek-description"><MarkdownView text={task.description} /></div>
            ) : (
              <p className="board-task-peek-placeholder">{t('taskDetail.descriptionPlaceholder')}</p>
            )}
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
                  <Link key={`${link.typeId}:${link.task.id}:${link.direction}`} to={`/projects/${projectId}/tasks/${link.task.id}`}>
                    <span>{link.name}</span> {link.task.title}
                  </Link>
                ))}
              </div>
            )}
          </>
        )}
      </div>
    </aside>
  )
}

export default BoardTaskPeekPanel
