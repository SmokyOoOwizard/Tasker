import type { TaskOrigin } from './taskOrigin'
import type { TaskTrailEntry } from './taskTrailContext'

const trailPrefix = 'tasker.taskTrail.v1'
const boardContextPrefix = 'tasker.boardTaskContext.v1'

function storageKey(prefix: string, workspace: string, projectId: string): string {
  return `${prefix}:${workspace || 'server'}:${projectId}`
}

export type TaskTrailSnapshot = {
  taskId: string
  trail: TaskTrailEntry[]
  origin: TaskOrigin | null
}

function sanitizeOrigin(value: unknown): TaskOrigin | null {
  if (!value || typeof value !== 'object') return null
  const origin = value as { section?: unknown; boardId?: unknown }
  if (origin.section === 'boards') {
    return typeof origin.boardId === 'string' && origin.boardId
      ? { section: 'boards', boardId: origin.boardId }
      : { section: 'boards' }
  }
  if (origin.section === 'tasks') return { section: 'tasks' }
  return null
}

function sanitizeTrail(value: unknown): TaskTrailEntry[] {
  if (!Array.isArray(value)) return []
  return value.flatMap((entry): TaskTrailEntry[] => (
    entry && typeof entry === 'object'
      && typeof (entry as TaskTrailEntry).id === 'string'
      && typeof (entry as TaskTrailEntry).label === 'string'
      ? [{ id: (entry as TaskTrailEntry).id, label: (entry as TaskTrailEntry).label }]
      : []
  ))
}

export function loadTaskTrail(workspace: string, projectId: string): TaskTrailSnapshot | null {
  try {
    const raw = localStorage.getItem(storageKey(trailPrefix, workspace, projectId))
    if (!raw) return null
    const value = JSON.parse(raw) as Partial<TaskTrailSnapshot>
    if (typeof value.taskId !== 'string') return null
    return { taskId: value.taskId, trail: sanitizeTrail(value.trail), origin: sanitizeOrigin(value.origin) }
  } catch {
    return null
  }
}

export function saveTaskTrail(workspace: string, projectId: string, snapshot: TaskTrailSnapshot): void {
  try {
    localStorage.setItem(storageKey(trailPrefix, workspace, projectId), JSON.stringify(snapshot))
  } catch {
    // Private mode may refuse storage; the in-memory trail still works.
  }
}

export function clearTaskTrail(workspace: string, projectId: string): void {
  try {
    localStorage.removeItem(storageKey(trailPrefix, workspace, projectId))
  } catch {
    // Ignore unavailable storage.
  }
}

/** The board task peek survives a full task route and a browser reload. */
export type BoardTaskContext = { boardId: string | null; peekTaskId: string | null }

export function loadBoardTaskContext(workspace: string, projectId: string): BoardTaskContext {
  try {
    const raw = localStorage.getItem(storageKey(boardContextPrefix, workspace, projectId))
    if (!raw) return { boardId: null, peekTaskId: null }
    const value = JSON.parse(raw) as Partial<BoardTaskContext>
    return {
      boardId: typeof value.boardId === 'string' ? value.boardId : null,
      peekTaskId: typeof value.peekTaskId === 'string' ? value.peekTaskId : null,
    }
  } catch {
    return { boardId: null, peekTaskId: null }
  }
}

export function saveBoardTaskContext(workspace: string, projectId: string, context: BoardTaskContext): void {
  try {
    localStorage.setItem(storageKey(boardContextPrefix, workspace, projectId), JSON.stringify(context))
  } catch {
    // Private mode may refuse storage; the in-memory context still works.
  }
}
