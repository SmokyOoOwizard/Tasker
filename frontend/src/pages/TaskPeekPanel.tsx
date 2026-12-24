import { useCallback, useEffect, useRef, useState } from 'react'
import type { MouseEvent } from 'react'
import { Link } from 'react-router'
import { useT } from '../i18n'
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
 * Right-side 520px task panel shared by the board and the task list.
 * Mirrors native TaskPeekPanel: the same editable TaskPageView as the full
 * task page stays next to the list/board. Task links inside the page switch
 * the peeked task in place; the header "Open" link pushes the full task route.
 */
function TaskPeekPanel({
  projectId,
  taskId,
  reference,
  onOpenTask,
  onDeleted,
  onClose,
}: {
  projectId: string
  taskId: string
  reference?: string
  onOpenTask: (taskId: string) => void
  onDeleted?: () => void
  onClose: () => void
}) {
  const t = useT()
  const bodyRef = useRef<HTMLDivElement>(null)
  const [loadedReference, setLoadedReference] = useState<{ taskId: string; value: string } | null>(null)

  useEffect(() => {
    bodyRef.current?.scrollTo({ top: 0 })
  }, [taskId])

  const recordReference = useCallback((value: string) => {
    setLoadedReference((current) => (current?.taskId === taskId && current.value === value ? current : { taskId, value }))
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

  const shownReference = loadedReference?.taskId === taskId
    ? loadedReference.value
    : reference ?? `#${taskId.slice(0, 8).toLowerCase()}`

  return (
    <aside className="task-peek-panel board-task-peek" aria-label={t('shortcuts.listPeek')}>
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
        <TaskPageView
          key={taskId}
          projectId={projectId}
          taskId={taskId}
          embedded
          onReferenceChange={recordReference}
          onDeleted={onDeleted ?? onClose}
        />
      </div>
    </aside>
  )
}

export default TaskPeekPanel
