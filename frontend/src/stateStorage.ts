import type { ProjectProvider } from './projectCatalog.ts'

/**
 * Browser state that used to be keyed by the URL scope (`/w/<key>` or
 * "server") is now keyed by the stable provider id and the project id. Old
 * keys are read once and copied to the new location; they are never deleted.
 */

export type StateStorage = Pick<Storage, 'getItem' | 'setItem' | 'removeItem' | 'key' | 'length'>

const migrationLedgerKey = 'tasker.stateMigration.v1'

export function defaultStateStorage(): StateStorage | null {
  try {
    return typeof localStorage === 'undefined' ? null : localStorage
  } catch {
    return null
  }
}

/** Stable new key: provider identity instead of a URL path, so it never collides. */
export function scopedStateKey(prefix: string, providerId: string, projectId: string): string {
  return `${prefix}:${encodeURIComponent(providerId)}:${projectId}`
}

/** The old scope: the literal "server" or the provider's `/w/<key>` URL base. */
export function legacyStateScope(provider: Pick<ProjectProvider, 'kind' | 'basePath'>): string | null {
  if (provider.kind === 'server') return 'server'
  return provider.basePath || null
}

function readLedger(storage: StateStorage): Set<string> {
  try {
    const raw = storage.getItem(migrationLedgerKey)
    if (!raw) return new Set()
    const parsed: unknown = JSON.parse(raw)
    return new Set(Array.isArray(parsed) ? parsed.filter((item): item is string => typeof item === 'string') : [])
  } catch {
    return new Set()
  }
}

function writeLedger(storage: StateStorage, ledger: Set<string>): void {
  try {
    storage.setItem(migrationLedgerKey, JSON.stringify([...ledger]))
  } catch {
    // Storage may be unavailable; the in-memory state still works.
  }
}

/**
 * Remembers that a new key was already migrated (or cleared). Without this a
 * cleared value (the task trail is cleared when leaving a task) would be
 * copied from the untouched legacy key again on the next read.
 */
export function markStateMigrated(storage: StateStorage, key: string): void {
  const ledger = readLedger(storage)
  if (ledger.has(key)) return
  ledger.add(key)
  writeLedger(storage, ledger)
}

function findLegacyValue(
  storage: StateStorage,
  legacyPrefix: string,
  scope: string,
  projectId: string | null,
): string | null {
  const head = `${legacyPrefix}:`
  const tail = projectId === null ? '' : `:${projectId}`
  const exact = projectId === null ? `${legacyPrefix}:${scope}` : `${legacyPrefix}:${scope}:${projectId}`
  const direct = storage.getItem(exact)
  if (direct !== null) return direct

  // Registry workspace keys are matched case-insensitively, so a bookmark may
  // spell the URL scope differently from the catalog's basePath.
  const target = scope.toLowerCase()
  let found: string | null = null
  for (let index = 0; index < storage.length; index += 1) {
    const key = storage.key(index)
    if (!key || !key.startsWith(head) || !key.endsWith(tail)) continue
    const workspace = projectId === null
      ? key.slice(head.length)
      : key.slice(head.length, key.length - tail.length)
    if (workspace.toLowerCase() !== target) continue
    found = storage.getItem(key)
    if (found !== null) break
  }
  return found
}

/** Reads the old workspace-scoped value of a global (project-less) state key. */
export function readLegacyWorkspaceState(
  storage: StateStorage,
  legacyPrefix: string,
  provider: Pick<ProjectProvider, 'kind' | 'basePath'>,
): string | null {
  const scope = legacyStateScope(provider)
  if (scope === null) return null
  return findLegacyValue(storage, legacyPrefix, scope, null)
}

/** Reads the value of a project-scoped state key, migrating an old key on first read. */
export function readScopedState(
  storage: StateStorage,
  prefix: string,
  legacyPrefix: string,
  provider: ProjectProvider,
  projectId: string,
): string | null {
  const key = scopedStateKey(prefix, provider.id, projectId)
  try {
    const current = storage.getItem(key)
    if (current !== null) return current
    if (readLedger(storage).has(key)) return null
    const scope = legacyStateScope(provider)
    if (scope === null) return null
    const legacy = findLegacyValue(storage, legacyPrefix, scope, projectId)
    if (legacy === null) return null
    storage.setItem(key, legacy)
    markStateMigrated(storage, key)
    return legacy
  } catch {
    return null
  }
}

export function writeScopedState(
  storage: StateStorage,
  prefix: string,
  providerId: string,
  projectId: string,
  value: string,
): void {
  try {
    storage.setItem(scopedStateKey(prefix, providerId, projectId), value)
  } catch {
    // Private mode or an embedded WebView may refuse storage.
  }
}

/** Clears the new key while the migration ledger prevents the old value from coming back. */
export function removeScopedState(
  storage: StateStorage,
  prefix: string,
  providerId: string,
  projectId: string,
): void {
  try {
    const key = scopedStateKey(prefix, providerId, projectId)
    storage.removeItem(key)
    markStateMigrated(storage, key)
  } catch {
    // Ignore unavailable storage.
  }
}
