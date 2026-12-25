import { useCallback, useEffect, useRef, useState } from 'react'
import type { MouseEvent } from 'react'
import { createPortal } from 'react-dom'
import { Link } from 'react-router'
import { useT } from '../i18n'
import { setPeekCommandTaskId } from '../commandTask'
import { taskRoute, type TaskOrigin } from '../taskOrigin'
import { TaskPageView } from './TaskPage'

const NARROW_PEEK_QUERY = '(max-width: 980px)'
const FOCUSABLE_SELECTOR = 'a[href], button:not([disabled]), textarea:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), summary, audio[controls], video[controls], [contenteditable="true"], [tabindex]:not([tabindex="-1"])'

function isTextEntry(target: EventTarget | null): boolean {
  return target instanceof HTMLElement
    && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT' || target.isContentEditable)
}

function focusableIn(panel: HTMLElement): HTMLElement[] {
  return Array.from(panel.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR)).filter((element) => (
    element.tabIndex >= 0
    && !element.matches(':disabled')
    && element.getClientRects().length > 0
    && window.getComputedStyle(element).visibility !== 'hidden'
    && element.closest('details:not([open])') === null
    && (typeof element.checkVisibility !== 'function' || element.checkVisibility({ checkVisibilityCSS: true }))
  ))
}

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
  origin,
}: {
  projectId: string
  taskId: string
  reference?: string
  onOpenTask: (taskId: string) => void
  onDeleted?: () => void
  onClose: () => void
  /** The full route should return to the section the peek belongs to. */
  origin?: TaskOrigin
}) {
  const t = useT()
  const panelRef = useRef<HTMLElement>(null)
  const bodyRef = useRef<HTMLDivElement>(null)
  const closeRef = useRef(onClose)
  const [isNarrow, setIsNarrow] = useState(() => typeof window !== 'undefined' && window.matchMedia(NARROW_PEEK_QUERY).matches)
  const [loadedReference, setLoadedReference] = useState<{ taskId: string; value: string } | null>(null)

  useEffect(() => {
    closeRef.current = onClose
  }, [onClose])

  useEffect(() => {
    if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') return
    const media = window.matchMedia(NARROW_PEEK_QUERY)
    const update = () => setIsNarrow(media.matches)
    update()
    media.addEventListener('change', update)
    return () => media.removeEventListener('change', update)
  }, [])

  useEffect(() => {
    bodyRef.current?.scrollTo({ top: 0 })
  }, [taskId])

  useEffect(() => {
    setPeekCommandTaskId(taskId)
  }, [taskId])
  useEffect(() => () => setPeekCommandTaskId(null), [])

  // At <=980px the shared peek becomes a modal drawer. The rest of the app is
  // inert, the page scroll container is locked, and Tab stays inside the
  // drawer. On desktop the panel remains the in-flow 520px side pane.
  useEffect(() => {
    if (!isNarrow) return
    const appRoot = document.getElementById('root')
    const previousOverflow = document.body.style.overflow
    const rootWasInert = appRoot?.inert ?? false
    const previousFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null

    document.documentElement.classList.add('task-peek-overlay-open')
    document.body.style.overflow = 'hidden'
    if (appRoot) appRoot.inert = true
    const frame = window.requestAnimationFrame(() => panelRef.current?.focus({ preventScroll: true }))

    const onKeyDown = (event: KeyboardEvent) => {
      if (event.defaultPrevented) return
      // A dialog or the command palette above the drawer owns Escape and Tab.
      if (document.querySelector('.dialog-backdrop, .palette-backdrop')) return

      if (event.key === 'Escape') {
        if (event.metaKey || event.ctrlKey || event.altKey || event.shiftKey) return
        // Keep the existing peek rule: Escape while editing a field cancels
        // that edit instead of closing the drawer.
        if (isTextEntry(event.target)) return
        event.preventDefault()
        event.stopPropagation()
        closeRef.current()
        return
      }

      if (event.key !== 'Tab' || event.metaKey || event.ctrlKey || event.altKey) return
      const panel = panelRef.current
      if (!panel) return
      const focusable = focusableIn(panel)
      if (focusable.length === 0) {
        event.preventDefault()
        panel.focus()
        return
      }
      const active = document.activeElement
      if (!(active instanceof HTMLElement) || !focusable.includes(active)) {
        event.preventDefault()
        ;(event.shiftKey ? focusable[focusable.length - 1] : focusable[0]).focus()
        return
      }
      const first = focusable[0]
      const last = focusable[focusable.length - 1]
      if (event.shiftKey && active === first) {
        event.preventDefault()
        last.focus()
      } else if (!event.shiftKey && active === last) {
        event.preventDefault()
        first.focus()
      }
    }
    document.addEventListener('keydown', onKeyDown)

    return () => {
      window.cancelAnimationFrame(frame)
      document.removeEventListener('keydown', onKeyDown)
      document.documentElement.classList.remove('task-peek-overlay-open')
      document.body.style.overflow = previousOverflow
      if (appRoot) appRoot.inert = rootWasInert
      if (previousFocus?.isConnected) previousFocus.focus({ preventScroll: true })
    }
  }, [isNarrow])

  // A task link swaps the embedded TaskPageView without remounting the drawer.
  // If the clicked link disappeared with the old page, put focus back on the
  // dialog so keyboard navigation stays inside it.
  useEffect(() => {
    if (!isNarrow) return
    const frame = window.requestAnimationFrame(() => {
      const panel = panelRef.current
      if (panel && !panel.contains(document.activeElement)) panel.focus({ preventScroll: true })
    })
    return () => window.cancelAnimationFrame(frame)
  }, [taskId, isNarrow])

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

  const panel = (
    <aside
      ref={panelRef}
      className="task-peek-panel board-task-peek"
      aria-label={t('shortcuts.listPeek')}
      role={isNarrow ? 'dialog' : undefined}
      aria-modal={isNarrow ? true : undefined}
      tabIndex={isNarrow ? -1 : undefined}
    >
      <header className="board-task-peek-head">
        <span className="board-task-peek-ref">{shownReference}</span>
        <div className="board-task-peek-actions">
          <Link className="board-task-peek-open" to={taskRoute(projectId, taskId, origin)}>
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

  if (!isNarrow) return panel

  return createPortal(
    <div className="task-peek-overlay">
      <div className="task-peek-backdrop" aria-hidden="true" onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose()
      }} />
      {panel}
    </div>,
    document.body,
  )
}

export default TaskPeekPanel
