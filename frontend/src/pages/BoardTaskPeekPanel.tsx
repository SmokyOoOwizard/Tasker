import { useEffect, useRef } from 'react'
import type { MouseEvent } from 'react'
import { Link } from 'react-router'
import { useLoad } from '../hooks/useLoad'
import { useT } from '../i18n'
import { loadTaskDetail } from '../reads'
import { taskReference } from '../taskReferences'
import type { Series } from '../types'
import { TaskPageView } from './TaskPage'

function linkedTaskId(anchor: HTMLAnchorElement, projectId: string): string | null {
  let url: URL
  try {
    url = new URL(anchor.href, window.location.origin)
  } catch {
    return null
  }
  if (url.origin !== window.location.origin) return null
  const parts = url.pathname.split('/').filter(Boolean)
  for (let index = parts.length - 4; index >= 0; index -= 1) {
    if (parts[index] === 'projects' && parts[index + 1] === projectId && parts[index + 2] === 'tasks' && parts[index + 3]) {
      return decodeURIComponent(parts[index + 3])
    }
  }
  return null
}

/**
 * Right-side task panel shown when a board card is clicked.
 * Mirrors native BoardWorkArea → TaskPeekPanel: the same editable task detail
 * as the full task page, in a 520px compact pane next to the board.
 */
function BoardTaskPeekPanel({
  projectId,
  taskId,
  series,
  reference,
  onOpenTask,
  onClose,
}: {
  projectId: string
  taskId: string
  series: Series[]
  reference?: string
  onOpenTask: (taskId: string) => void
  onClose: () => void
}) {
  const t = useT()
  const bodyRef = useRef<HTMLDivElement>(null)
  const detail = useLoad(() => loadTaskDetail(projectId, taskId), [projectId, taskId])
  const task = detail.data
  const shownReference = task ? taskReference(task.id, task.seriesNumbers, series) : reference ?? `#${taskId.slice(0, 8).toLowerCase()}`

  useEffect(() => {
    bodyRef.current?.scrollTo({ top: 0 })
  }, [taskId])

  const openLinkedTask = (event: MouseEvent<HTMLDivElement>) => {
    if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return
    const anchor = (event.target as HTMLElement | null)?.closest('a[href]') as HTMLAnchorElement | null
    if (!anchor || anchor.target === '_blank' || anchor.hasAttribute('download')) return
    const linked = linkedTaskId(anchor, projectId)
    if (!linked) return
    event.preventDefault()
    if (linked !== taskId) onOpenTask(linked)
  }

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
      <div className="board-task-peek-body" ref={bodyRef} onClickCapture={openLinkedTask}>
        <TaskPageView key={taskId} projectId={projectId} taskId={taskId} embedded />
      </div>
    </aside>
  )
}

export default BoardTaskPeekPanel
