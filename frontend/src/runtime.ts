import { useSyncExternalStore } from 'react'

/**
 * The server/local distinction no longer comes from the URL prefix. The root
 * `/api/health` tells it (`Server` vs `Local`/`McpDaemon`); the root provider
 * catalog is a fallback when health is unavailable.
 */
export type RuntimeMode = 'local' | 'server'

let mode: RuntimeMode | null = null
let initializing: Promise<RuntimeMode> | null = null
const listeners = new Set<() => void>()

function subscribe(listener: () => void): () => void {
  listeners.add(listener)
  return () => listeners.delete(listener)
}

function publish(): void {
  for (const listener of [...listeners]) listener()
}

export function getRuntimeMode(): RuntimeMode | null {
  return mode
}

export function isLocalMode(): boolean {
  return mode === 'local'
}

function modeSnapshot(): RuntimeMode | null {
  return mode
}

function localSnapshot(): boolean {
  return mode === 'local'
}

export function useRuntimeMode(): RuntimeMode | null {
  return useSyncExternalStore(subscribe, modeSnapshot, modeSnapshot)
}

export function useIsLocalMode(): boolean {
  return useSyncExternalStore(subscribe, localSnapshot, localSnapshot)
}

export function runtimeModeFromHealth(value: unknown): RuntimeMode | null {
  if (!value || typeof value !== 'object') return null
  const raw = (value as { mode?: unknown }).mode
  if (typeof raw !== 'string') return null
  const normalized = raw.trim().toLowerCase()
  if (normalized === 'server') return 'server'
  if (normalized === 'local' || normalized === 'mcpdaemon') return 'local'
  return null
}

export function runtimeModeFromCatalog(value: unknown): RuntimeMode | null {
  if (!value || typeof value !== 'object') return null
  const providers = (value as { providers?: unknown }).providers
  if (!Array.isArray(providers)) return null
  const kinds = providers.map((provider) =>
    provider && typeof provider === 'object' ? (provider as { kind?: unknown }).kind : null)
  if (kinds.includes('local-folder')) return 'local'
  if (kinds.includes('server')) return 'server'
  return null
}

function setRuntimeMode(next: RuntimeMode): void {
  if (mode === next) return
  mode = next
  publish()
}

async function readJson(response: Response): Promise<unknown> {
  try {
    return await response.json()
  } catch {
    return null
  }
}

/** Runs once before the app renders; resolves the local/server mode. */
export function initRuntimeMode(): Promise<RuntimeMode> {
  if (initializing) return initializing
  initializing = (async () => {
    let resolved: RuntimeMode | null = null
    try {
      const response = await fetch('/api/health', { headers: { Accept: 'application/json' } })
      if (response.ok) resolved = runtimeModeFromHealth(await readJson(response))
    } catch {
      // Fall through to the catalog.
    }
    if (resolved === null) {
      try {
        const response = await fetch('/api/project-catalog', { headers: { Accept: 'application/json' } })
        if (response.ok) resolved = runtimeModeFromCatalog(await readJson(response))
      } catch {
        // Fall through to the login-gated server UI.
      }
    }
    setRuntimeMode(resolved ?? 'server')
    return mode as RuntimeMode
  })()
  return initializing
}
