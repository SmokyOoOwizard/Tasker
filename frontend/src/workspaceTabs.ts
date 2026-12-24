import { getStartupBehavior } from './startup'

export type WorkspaceTab = {
  /** Stable identity: one workspace may be open in several tabs. */
  id: string
  base: string
}

export type WorkspaceTabsState = {
  tabs: WorkspaceTab[]
  /** Id of the selected tab (not its workspace base). */
  active: string | null
  /** Workspace bases that are not open in a tab. */
  recents: string[]
  /** Routes saved for the open tabs, keyed by tab id. */
  snapshots: Record<string, string>
  /** Route to reopen from "Recent", keyed by workspace base. */
  recentSnapshots: Record<string, string>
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

let fallbackSequence = 0

export function newWorkspaceTabId(): string {
  const random = globalThis.crypto?.randomUUID?.()
  if (random) return random
  fallbackSequence += 1
  return `tab-${Date.now().toString(36)}-${fallbackSequence.toString(36)}-${Math.random().toString(36).slice(2, 8)}`
}

export function workspaceTitle(base: string): string {
  const raw = base.replace(/^\/w\//, '')
  try {
    return decodeURIComponent(raw)
  } catch {
    return raw
  }
}

function readStored(): Record<string, unknown> | null {
  try {
    const raw = localStorage.getItem(storageKey)
    if (!raw) return null
    const value = JSON.parse(raw) as unknown
    return value && typeof value === 'object' ? value as Record<string, unknown> : null
  } catch {
    return null
  }
}

/**
 * Reads both shapes written to the same key over the life of the feature:
 * the first version kept a base string per tab and snapshots by base; the
 * current version keeps a tab id per tab (so one workspace can be duplicated)
 * and snapshots by tab id. Old state is upgraded on read.
 */
function parseState(stored: Record<string, unknown> | null): WorkspaceTabsState {
  const rawTabs = Array.isArray(stored?.tabs) ? stored.tabs : []
  const rawSnapshots = stored?.snapshots && typeof stored.snapshots === 'object'
    ? stored.snapshots as Record<string, unknown>
    : {}
  const tabs: WorkspaceTab[] = []
  const snapshots: Record<string, string> = {}

  for (const entry of rawTabs) {
    if (validBase(entry)) {
      if (tabs.some((tab) => tab.base === entry)) continue
      const id = newWorkspaceTabId()
      tabs.push({ id, base: entry })
      snapshots[id] = normalizeSnapshot(rawSnapshots[entry])
      continue
    }
    if (!entry || typeof entry !== 'object') continue
    const candidate = entry as { id?: unknown; base?: unknown }
    if (typeof candidate.id !== 'string' || candidate.id === '' || !validBase(candidate.base)) continue
    if (tabs.some((tab) => tab.id === candidate.id)) continue
    tabs.push({ id: candidate.id, base: candidate.base })
    snapshots[candidate.id] = normalizeSnapshot(rawSnapshots[candidate.id])
  }

  let active: string | null = null
  if (typeof stored?.active === 'string') {
    // The old active value was a base; the current one is a tab id.
    active = tabs.find((tab) => tab.id === stored.active)?.id
      ?? tabs.find((tab) => tab.base === stored.active)?.id
      ?? null
  }
  if (!active) active = tabs[0]?.id ?? null

  const recents: string[] = []
  for (const entry of Array.isArray(stored?.recents) ? stored.recents : []) {
    if (validBase(entry) && !recents.includes(entry)) recents.push(entry)
  }

  const recentSnapshots: Record<string, string> = {}
  const rawRecentSnapshots = stored?.recentSnapshots && typeof stored.recentSnapshots === 'object'
    ? stored.recentSnapshots as Record<string, unknown>
    : null
  for (const base of recents) {
    const value = rawRecentSnapshots ? rawRecentSnapshots[base] : rawSnapshots[base]
    if (value !== undefined) recentSnapshots[base] = normalizeSnapshot(value)
  }

  return {
    tabs,
    active,
    recents: recents.slice(-maxRecents),
    snapshots,
    recentSnapshots,
  }
}

export function loadWorkspaceTabs(currentBase: string, currentSnapshot: string): WorkspaceTabsState {
  const stored = parseState(readStored())
  const behavior = getStartupBehavior()
  const savedTabs = stored.tabs
  let tabs = behavior === 'restore' ? savedTabs : savedTabs.filter((tab) => tab.base === currentBase)
  const snapshots = behavior === 'empty' ? {} : { ...stored.snapshots }
  let activeTab = tabs.find((tab) => tab.id === stored.active && tab.base === currentBase)
    ?? tabs.find((tab) => tab.base === currentBase)
  if (!activeTab) {
    activeTab = { id: newWorkspaceTabId(), base: currentBase }
    tabs = [...tabs, activeTab]
    // The local server redirects "/" back to the only workspace. Keep the
    // snapshot of a just-closed last tab when that happens, as before tab ids.
    if (behavior !== 'empty' && stored.recentSnapshots[currentBase] !== undefined) {
      snapshots[activeTab.id] = stored.recentSnapshots[currentBase]
    }
  }
  if (currentSnapshot !== '/' || !snapshots[activeTab.id]) {
    snapshots[activeTab.id] = normalizeSnapshot(currentSnapshot)
  }

  const openIds = new Set(tabs.map((tab) => tab.id))
  for (const key of Object.keys(snapshots)) {
    if (!openIds.has(key)) delete snapshots[key]
  }

  const openBases = new Set(tabs.map((tab) => tab.base))
  const droppedBases = [...new Set(savedTabs.map((tab) => tab.base))]
    .filter((base) => !openBases.has(base) && base !== currentBase)
  const recents = [...stored.recents, ...droppedBases]
    .filter((base, index, all) => !openBases.has(base) && base !== currentBase && all.indexOf(base) === index)
    .slice(-maxRecents)
  const recentSnapshots: Record<string, string> = {}
  const savedByBase = new Map(savedTabs.map((tab) => [tab.base, tab]))
  for (const base of recents) {
    if (stored.recentSnapshots[base] !== undefined) {
      recentSnapshots[base] = stored.recentSnapshots[base]
      continue
    }
    if (behavior === 'empty') continue
    const oldTab = savedByBase.get(base)
    if (oldTab && stored.snapshots[oldTab.id] !== undefined) {
      recentSnapshots[base] = stored.snapshots[oldTab.id]
    }
  }

  return { tabs, active: activeTab.id, recents, snapshots, recentSnapshots }
}

export function savedWorkspaceSnapshot(base: string): string | null {
  if (getStartupBehavior() === 'empty') return null
  try {
    const state = parseState(readStored())
    const tab = state.tabs.find((item) => item.id === state.active && item.base === base)
      ?? state.tabs.find((item) => item.base === base)
    // A just-closed last tab and a tab reopened by "/" redirect have no tab
    // entry yet: the closed snapshot is kept in recentSnapshots for this case.
    const value = tab ? state.snapshots[tab.id] : state.recentSnapshots[base]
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
      recentSnapshots: state.recentSnapshots,
    }))
  } catch {
    // Private mode or embedded WebView may refuse storage; tabs still work for this page.
  }
}

export function snapshotFor(tabId: string | null, snapshots: Record<string, string>): string {
  if (!tabId) return '/'
  const value = snapshots[tabId]
  return value && value.startsWith('/') ? value : '/'
}

export function workspaceTabDestination(state: WorkspaceTabsState, tabId: string | null): string {
  const tab = tabId ? state.tabs.find((item) => item.id === tabId) : undefined
  return tab ? tab.base + snapshotFor(tab.id, state.snapshots) : '/'
}

/** Selects an existing tab and remembers the current route on the tab being left. */
export function switchWorkspaceTab(
  state: WorkspaceTabsState,
  tabId: string,
  currentSnapshot: string,
): WorkspaceTabsState | null {
  const target = state.tabs.find((tab) => tab.id === tabId)
  if (!target || state.active === tabId) return null
  const snapshots = { ...state.snapshots }
  if (state.active && state.tabs.some((tab) => tab.id === state.active)) {
    snapshots[state.active] = normalizeSnapshot(currentSnapshot)
  }
  return {
    ...state,
    active: tabId,
    recents: state.recents.filter((base) => base !== target.base),
    snapshots,
  }
}

/**
 * Closes a tab. When it was selected, the returned destination is the next
 * tab (by position, like native) or "/" after the last one.
 */
export function closeWorkspaceTab(
  state: WorkspaceTabsState,
  tabId: string,
): { state: WorkspaceTabsState; destination: string | null } | null {
  const index = state.tabs.findIndex((tab) => tab.id === tabId)
  if (index < 0) return null
  const closing = state.tabs[index]
  const tabs = state.tabs.filter((tab) => tab.id !== tabId)
  const stillOpen = tabs.some((tab) => tab.base === closing.base)
  let recents = state.recents.filter((base) => base !== closing.base)
  const recentSnapshots = { ...state.recentSnapshots }
  if (!stillOpen) {
    recents = [...recents, closing.base].slice(-maxRecents)
    recentSnapshots[closing.base] = snapshotFor(tabId, state.snapshots)
  } else {
    delete recentSnapshots[closing.base]
  }

  let active = state.active
  let destination: string | null = null
  if (state.active === tabId) {
    const next = tabs[Math.min(index, tabs.length - 1)] ?? null
    active = next?.id ?? null
    destination = next ? next.base + snapshotFor(next.id, state.snapshots) : '/'
  }
  const snapshots = { ...state.snapshots }
  delete snapshots[tabId]

  return {
    state: { ...state, tabs, active, recents, snapshots, recentSnapshots },
    destination,
  }
}

/** Clones a tab's workspace snapshot directly after it and selects the copy. */
export function duplicateWorkspaceTab(
  state: WorkspaceTabsState,
  tabId: string,
  currentSnapshot: string,
): WorkspaceTabsState | null {
  const index = state.tabs.findIndex((tab) => tab.id === tabId)
  if (index < 0) return null
  const source = state.tabs[index]
  const sourceSnapshot = tabId === state.active
    ? normalizeSnapshot(currentSnapshot)
    : snapshotFor(tabId, state.snapshots)
  const id = newWorkspaceTabId()
  const tabs = [...state.tabs]
  tabs.splice(index + 1, 0, { id, base: source.base })

  const snapshots = { ...state.snapshots }
  if (state.active && state.tabs.some((tab) => tab.id === state.active)) {
    snapshots[state.active] = normalizeSnapshot(currentSnapshot)
  }
  snapshots[id] = sourceSnapshot

  return {
    ...state,
    tabs,
    active: id,
    recents: state.recents.filter((base) => base !== source.base),
    snapshots,
  }
}

/**
 * Opens a workspace as another tab (or selects its existing tab). Recents keep
 * the last route of a closed workspace in the current shape; old shape falls
 * back to its retained snapshot inside parseState above.
 */
export function openWorkspaceBase(
  state: WorkspaceTabsState,
  base: string,
  currentSnapshot?: string,
): WorkspaceTabsState | null {
  const existing = state.tabs.find((tab) => tab.base === base)
  if (existing) {
    if (state.active === existing.id) return state
    const snapshots = { ...state.snapshots }
    if (currentSnapshot !== undefined && state.active) snapshots[state.active] = normalizeSnapshot(currentSnapshot)
    return {
      ...state,
      active: existing.id,
      recents: state.recents.filter((item) => item !== base),
      snapshots,
    }
  }

  const id = newWorkspaceTabId()
  const snapshot = normalizeSnapshot(state.recentSnapshots[base])
  const snapshots = { ...state.snapshots, [id]: snapshot }
  if (currentSnapshot !== undefined && state.active) snapshots[state.active] = normalizeSnapshot(currentSnapshot)
  const recentSnapshots = { ...state.recentSnapshots }
  delete recentSnapshots[base]
  return {
    ...state,
    tabs: [...state.tabs, { id, base }],
    active: id,
    recents: state.recents.filter((item) => item !== base),
    snapshots,
    recentSnapshots,
  }
}
