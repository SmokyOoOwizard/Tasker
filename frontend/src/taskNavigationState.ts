import type { ProjectProvider } from './projectCatalog.ts'
import type { TaskOrigin } from './taskOrigin'
import type { TaskTrailEntry } from './taskTrailContext'
import {
  defaultStateStorage,
  readScopedState,
  removeScopedState,
  scopedStateKey,
  writeScopedState,
  type StateStorage,
} from './stateStorage.ts'

const trailPrefix = 'tasker.taskTrail.v2'
const legacyTrailPrefix = 'tasker.taskTrail.v1'
const boardContextPrefix = 'tasker.boardTaskContext.v2'
const legacyBoardContextPrefix = 'tasker.boardTaskContext.v1'

/** Exposed for tests and diagnostics; the UI itself does not build storage keys. */
export function taskTrailStorageKey(providerId: string, projectId: string): string {
  return scopedStateKey(trailPrefix, providerId, projectId)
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

export function loadTaskTrail(
  provider: ProjectProvider,
  projectId: string,
  storage: StateStorage | null = defaultStateStorage(),
): TaskTrailSnapshot | null {
  if (!storage) return null
  try {
    const raw = readScopedState(storage, trailPrefix, legacyTrailPrefix, provider, projectId)
    if (!raw) return null
    const value = JSON.parse(raw) as Partial<TaskTrailSnapshot>
    if (typeof value.taskId !== 'string') return null
    return { taskId: value.taskId, trail: sanitizeTrail(value.trail), origin: sanitizeOrigin(value.origin) }
  } catch {
    return null
  }
}

export function saveTaskTrail(
  provider: ProjectProvider,
  projectId: string,
  snapshot: TaskTrailSnapshot,
  storage: StateStorage | null = defaultStateStorage(),
): void {
  if (!storage) return
  writeScopedState(storage, trailPrefix, provider.id, projectId, JSON.stringify(snapshot))
}

export function clearTaskTrail(
  provider: ProjectProvider,
  projectId: string,
  storage: StateStorage | null = defaultStateStorage(),
): void {
  if (!storage) return
  removeScopedState(storage, trailPrefix, provider.id, projectId)
}

/** The board task peek survives a full task route and a browser reload. */
export type BoardTaskContext = { boardId: string | null; peekTaskId: string | null }

export function loadBoardTaskContext(
  provider: ProjectProvider,
  projectId: string,
  storage: StateStorage | null = defaultStateStorage(),
): BoardTaskContext {
  if (!storage) return { boardId: null, peekTaskId: null }
  try {
    const raw = readScopedState(storage, boardContextPrefix, legacyBoardContextPrefix, provider, projectId)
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

export function saveBoardTaskContext(
  provider: ProjectProvider,
  projectId: string,
  context: BoardTaskContext,
  storage: StateStorage | null = defaultStateStorage(),
): void {
  if (!storage) return
  writeScopedState(storage, boardContextPrefix, provider.id, projectId, JSON.stringify(context))
}
