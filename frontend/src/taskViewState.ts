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

const prefix = 'tasker.taskView.v1'

function storageKey(workspace: string, projectId: string): string {
  return `${prefix}:${workspace || 'server'}:${projectId}`
}

function stringList(value: unknown): string[] {
  return Array.isArray(value) ? value.filter((item): item is string => typeof item === 'string') : []
}

export function loadTaskView(workspace: string, projectId: string): SavedTaskView | null {
  try {
    const raw = localStorage.getItem(storageKey(workspace, projectId))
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
export function saveTaskView(workspace: string, projectId: string, view: Omit<SavedTaskView, 'columns'> & { columns?: TaskListColumns }): void {
  try {
    const saved = loadTaskView(workspace, projectId)
    const value: SavedTaskView = {
      ...view,
      columns: view.columns ?? saved?.columns ?? defaultTaskListColumns(),
    }
    localStorage.setItem(storageKey(workspace, projectId), JSON.stringify(value))
  } catch {
    // Storage may be unavailable in private mode; the in-memory view still works.
  }
}

const boardPrefix = 'tasker.boardQueries.v1'

function boardStorageKey(workspace: string, projectId: string): string {
  return `${boardPrefix}:${workspace || 'server'}:${projectId}`
}

export function loadBoardQueries(workspace: string, projectId: string): Record<string, string> {
  try {
    const raw = localStorage.getItem(boardStorageKey(workspace, projectId))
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

export function saveBoardQueries(workspace: string, projectId: string, queries: Record<string, string>): void {
  try {
    localStorage.setItem(boardStorageKey(workspace, projectId), JSON.stringify(queries))
  } catch {
    // Storage may be unavailable in private mode; the in-memory filter still works.
  }
}

// Selection and scroll belong to the list context the native TaskNavigator
// keeps while a task card is open. They are stored separately from the view
// settings so topbar sort/view writes cannot drop them.
export type TaskListContext = { selectedTaskId: string | null; scrollY: number }

const contextPrefix = 'tasker.taskListContext.v1'

function contextStorageKey(workspace: string, projectId: string): string {
  return `${contextPrefix}:${workspace || 'server'}:${projectId}`
}

export function loadTaskListContext(workspace: string, projectId: string): TaskListContext {
  try {
    const raw = localStorage.getItem(contextStorageKey(workspace, projectId))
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

export function saveTaskListContext(workspace: string, projectId: string, context: TaskListContext): void {
  try {
    localStorage.setItem(contextStorageKey(workspace, projectId), JSON.stringify(context))
  } catch {
    // Private mode or embedded WebView may refuse storage; the in-memory context still works.
  }
}
