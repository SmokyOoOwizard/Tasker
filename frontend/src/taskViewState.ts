export type SavedTaskView = {
  queryInput: string
  query: string
  sort: { key: string; descending: boolean }[]
  view: 'groups' | 'flat' | 'tree'
}

const prefix = 'tasker.taskView.v1'

function storageKey(workspace: string, projectId: string): string {
  return `${prefix}:${workspace || 'server'}:${projectId}`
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
    }
  } catch {
    return null
  }
}

export function saveTaskView(workspace: string, projectId: string, view: SavedTaskView): void {
  try {
    localStorage.setItem(storageKey(workspace, projectId), JSON.stringify(view))
  } catch {
    // Storage may be unavailable in private mode; the in-memory view still works.
  }
}
