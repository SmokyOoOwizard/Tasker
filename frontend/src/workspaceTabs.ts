export type WorkspaceTabsState = {
  tabs: string[]
  active: string | null
  recents: string[]
  snapshots: Record<string, string>
}

const storageKey = 'tasker.workspaceTabs.v1'
const maxRecents = 8

function validBase(value: unknown): value is string {
  return typeof value === 'string' && value.startsWith('/w/') && value.length > 3
}

function normalizeSnapshot(value: unknown): string {
  if (typeof value !== 'string' || !value.startsWith('/')) return '/'
  return value
}

export function workspaceTitle(base: string): string {
  const raw = base.replace(/^\/w\//, '')
  try {
    return decodeURIComponent(raw)
  } catch {
    return raw
  }
}

export function loadWorkspaceTabs(currentBase: string, currentSnapshot: string): WorkspaceTabsState {
  let stored: Partial<WorkspaceTabsState> | null = null
  try {
    const raw = localStorage.getItem(storageKey)
    if (raw) stored = JSON.parse(raw) as Partial<WorkspaceTabsState>
  } catch {
    stored = null
  }
  const tabs = Array.isArray(stored?.tabs) ? stored.tabs.filter(validBase) : []
  if (!tabs.includes(currentBase)) tabs.push(currentBase)
  const snapshots: Record<string, string> = {}
  if (stored?.snapshots && typeof stored.snapshots === 'object') {
    for (const [key, value] of Object.entries(stored.snapshots)) {
      if (validBase(key)) snapshots[key] = normalizeSnapshot(value)
    }
  }
  if (currentSnapshot !== '/' || !snapshots[currentBase]) snapshots[currentBase] = normalizeSnapshot(currentSnapshot)
  const recents = (Array.isArray(stored?.recents) ? stored.recents.filter(validBase) : [])
    .filter((base) => !tabs.includes(base) && base !== currentBase)
    .slice(-maxRecents)
  return { tabs, active: currentBase, recents, snapshots }
}

export function savedWorkspaceSnapshot(base: string): string | null {
  try {
    const raw = localStorage.getItem(storageKey)
    if (!raw) return null
    const stored = JSON.parse(raw) as Partial<WorkspaceTabsState>
    const value = stored.snapshots?.[base]
    return value && value.startsWith('/') && value !== '/' ? value : null
  } catch {
    return null
  }
}

export function saveWorkspaceTabs(state: WorkspaceTabsState): void {
  try {
    localStorage.setItem(storageKey, JSON.stringify({
      tabs: state.tabs,
      active: state.active,
      recents: state.recents.slice(-maxRecents),
      snapshots: state.snapshots,
    }))
  } catch {
    // Private mode or embedded WebView may refuse storage; tabs still work for this page.
  }
}

export function snapshotFor(base: string | null, snapshots: Record<string, string>): string {
  if (!base) return '/'
  const value = snapshots[base]
  return value && value.startsWith('/') ? value : '/'
}
