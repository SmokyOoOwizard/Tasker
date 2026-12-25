import type { ProjectProvider } from './projectCatalog.ts'
import {
  defaultStateStorage,
  readScopedState,
  scopedStateKey,
  writeScopedState,
  type StateStorage,
} from './stateStorage.ts'

/** Which task-row columns are visible. Mirrors the native TaskListColumns. */
export type TaskListColumns = {
  key: boolean
  type: boolean
  fields: boolean
  updated: boolean
  /** `null` means the native default set: every enum field, in catalog order. */
  fieldIds: string[] | null
}

export function defaultTaskListColumns(): TaskListColumns {
  return { key: true, type: false, fields: true, updated: true, fieldIds: null }
}

function loadTaskListColumns(value: unknown): TaskListColumns {
  const defaults = defaultTaskListColumns()
  if (!value || typeof value !== 'object' || Array.isArray(value)) return defaults
  const stored = value as Partial<Record<keyof TaskListColumns, unknown>>
  return {
    key: typeof stored.key === 'boolean' ? stored.key : defaults.key,
    type: typeof stored.type === 'boolean' ? stored.type : defaults.type,
    fields: typeof stored.fields === 'boolean' ? stored.fields : defaults.fields,
    updated: typeof stored.updated === 'boolean' ? stored.updated : defaults.updated,
    fieldIds: Array.isArray(stored.fieldIds)
      ? stored.fieldIds.filter((id): id is string => typeof id === 'string')
      : null,
  }
}

export type SavedTaskView = {
  queryInput: string
  query: string
  sort: { key: string; descending: boolean }[]
  view: 'groups' | 'flat' | 'tree'
  collapsedGroups: string[]
  collapsedTree: string[]
  columns: TaskListColumns
}

// v1 keys were keyed by the URL scope (workspaceBase); v2 keys use the stable
// providerId + projectId pair so two providers' projects never collide.
const prefix = 'tasker.taskView.v2'
const legacyPrefix = 'tasker.taskView.v1'

/** Exposed for tests and diagnostics; the UI itself does not build storage keys. */
export function taskViewStorageKey(providerId: string, projectId: string): string {
  return scopedStateKey(prefix, providerId, projectId)
}

function stringList(value: unknown): string[] {
  return Array.isArray(value) ? value.filter((item): item is string => typeof item === 'string') : []
}

export function loadTaskView(
  provider: ProjectProvider,
  projectId: string,
  storage: StateStorage | null = defaultStateStorage(),
): SavedTaskView | null {
  if (!storage) return null
  try {
    const raw = readScopedState(storage, prefix, legacyPrefix, provider, projectId)
    if (!raw) return null
    const value = JSON.parse(raw) as Partial<SavedTaskView>
    const view = value.view === 'flat' || value.view === 'tree' ? value.view : 'groups'
    const sort = Array.isArray(value.sort)
      ? value.sort.filter((item): item is { key: string; descending: boolean } =>
          typeof item?.key === 'string' && typeof item?.descending === 'boolean')
      : []
    return {
      queryInput: typeof value.queryInput === 'string' ? value.queryInput : '',
      query: typeof value.query === 'string' ? value.query : '',
      sort,
      view,
      collapsedGroups: stringList(value.collapsedGroups),
      collapsedTree: stringList(value.collapsedTree),
      columns: loadTaskListColumns(value.columns),
    }
  } catch {
    return null
  }
}

/**
 * Writers that only change the query/sort/view (sidebar, topbar switch, palette)
 * may omit `columns`; the saved column selection is kept. This mirrors the
 * native settings object where sort/mode updates keep the columns field.
 */
export function saveTaskView(
  provider: ProjectProvider,
  projectId: string,
  view: Omit<SavedTaskView, 'columns'> & { columns?: TaskListColumns },
  storage: StateStorage | null = defaultStateStorage(),
): void {
  if (!storage) return
  try {
    const saved = loadTaskView(provider, projectId, storage)
    const value: SavedTaskView = {
      ...view,
      columns: view.columns ?? saved?.columns ?? defaultTaskListColumns(),
    }
    writeScopedState(storage, prefix, provider.id, projectId, JSON.stringify(value))
  } catch {
    // Storage may be unavailable in private mode; the in-memory view still works.
  }
}

const boardPrefix = 'tasker.boardQueries.v2'
const legacyBoardPrefix = 'tasker.boardQueries.v1'

export function loadBoardQueries(
  provider: ProjectProvider,
  projectId: string,
  storage: StateStorage | null = defaultStateStorage(),
): Record<string, string> {
  if (!storage) return {}
  try {
    const raw = readScopedState(storage, boardPrefix, legacyBoardPrefix, provider, projectId)
    if (!raw) return {}
    const value = JSON.parse(raw) as unknown
    if (!value || typeof value !== 'object' || Array.isArray(value)) return {}
    const result: Record<string, string> = {}
    for (const [boardId, query] of Object.entries(value)) {
      if (typeof query === 'string') result[boardId] = query
    }
    return result
  } catch {
    return {}
  }
}

export function saveBoardQueries(
  provider: ProjectProvider,
  projectId: string,
  queries: Record<string, string>,
  storage: StateStorage | null = defaultStateStorage(),
): void {
  if (!storage) return
  writeScopedState(storage, boardPrefix, provider.id, projectId, JSON.stringify(queries))
}

// Selection and scroll belong to the list context the native TaskNavigator
// keeps while a task card is open. They are stored separately from the view
// settings so topbar sort/view writes cannot drop them.
export type TaskListContext = { selectedTaskId: string | null; scrollY: number }

const contextPrefix = 'tasker.taskListContext.v2'
const legacyContextPrefix = 'tasker.taskListContext.v1'

export function loadTaskListContext(
  provider: ProjectProvider,
  projectId: string,
  storage: StateStorage | null = defaultStateStorage(),
): TaskListContext {
  if (!storage) return { selectedTaskId: null, scrollY: 0 }
  try {
    const raw = readScopedState(storage, contextPrefix, legacyContextPrefix, provider, projectId)
    if (!raw) return { selectedTaskId: null, scrollY: 0 }
    const value = JSON.parse(raw) as Partial<TaskListContext>
    return {
      selectedTaskId: typeof value.selectedTaskId === 'string' ? value.selectedTaskId : null,
      scrollY: typeof value.scrollY === 'number' && Number.isFinite(value.scrollY) ? Math.max(0, value.scrollY) : 0,
    }
  } catch {
    return { selectedTaskId: null, scrollY: 0 }
  }
}

export function saveTaskListContext(
  provider: ProjectProvider,
  projectId: string,
  context: TaskListContext,
  storage: StateStorage | null = defaultStateStorage(),
): void {
  if (!storage) return
  writeScopedState(storage, contextPrefix, provider.id, projectId, JSON.stringify(context))
}
