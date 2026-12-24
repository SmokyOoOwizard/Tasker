import { Link } from 'react-router'
import { useLoad } from '../hooks/useLoad'
import { useT } from '../i18n'
import { loadTaskDetail } from '../reads'
import { TaskPageView } from './TaskPage'

/**
 * Right-side task panel shown when a board card is clicked.
 * Mirrors native BoardWorkArea → TaskPeekPanel: the same editable task detail
 * as the full task page, in a 520px compact pane next to the board.
 */
function BoardTaskPeekPanel({
  projectId,
  taskId,
  reference,
  onClose,
}: {
  projectId: string
  taskId: string
  reference: string
  onClose: () => void
}) {
  const t = useT()
  const detail = useLoad(() => loadTaskDetail(projectId, taskId), [projectId, taskId])
  const task = detail.data
  const shownReference = task && task.seriesNumbers.length > 0 ? reference : reference
  return (
    <aside className="board-task-peek" aria-label={t('shortcuts.listPeek')}>
      <header className="board-task-peek-head">
        <span className="board-task-peek-ref">{shownReference}</span>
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
        <TaskPageView projectId={projectId} taskId={taskId} embedded />
      </div>
    </aside>
  )
}

export default BoardTaskPeekPanel
