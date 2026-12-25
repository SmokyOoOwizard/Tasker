/**
 * The browser URL is provider-agnostic (`/projects/:projectId/...`), but the
 * local daemon's REST/GraphQL routes still live under the provider's
 * `/w/<key>/api` base. The shell resolves the provider of the project in the
 * route (or the session's active provider on provider-less routes) and sets
 * the active transport before project-scoped calls are made.
 */

import { isLocalMode } from './runtime.ts'

export type ActiveProviderTransport = { id: string; basePath: string }

let active: ActiveProviderTransport | null = null
let scheduled = false
const listeners = new Set<() => void>()

/** While an old `/w/<key>` bookmark is still being redirected it may scope the legacy fallback. */
function initialLegacyBasePath(): string {
  if (typeof window === 'undefined') return ''
  return window.location.pathname.match(/^\/w\/[^/]+/)?.[0] ?? ''
}

const legacyBasePath = initialLegacyBasePath()

export function setActiveProviderTransport(provider: ActiveProviderTransport | null): void {
  const next = provider ? { id: provider.id, basePath: provider.basePath } : null
  if ((active?.id ?? null) === (next?.id ?? null) && (active?.basePath ?? null) === (next?.basePath ?? null)) return
  active = next
  if (scheduled) return
  scheduled = true
  // Listeners (the live change stream) must not react in the middle of a render.
  queueMicrotask(() => {
    scheduled = false
    for (const listener of [...listeners]) listener()
  })
}

export function getActiveProviderTransport(): ActiveProviderTransport | null {
  return active
}

export function subscribeActiveProviderTransport(listener: () => void): () => void {
  listeners.add(listener)
  return () => listeners.delete(listener)
}

export function getActiveProviderBasePath(): string {
  return active?.basePath ?? legacyBasePath
}

export function apiUrl(path: string): string {
  // Server routes live on the origin: `/api/...`, even if an old `/w/<key>`
  // bookmark briefly leaves a workspace base path around. Only the local
  // daemon scopes its API under the active workspace provider.
  return `${isLocalMode() ? getActiveProviderBasePath() : ''}/api${path}`
}

/** The URL scope of an old bookmark, used only by the catalog rollout fallback. */
export function legacyWorkspaceBasePath(): string {
  return legacyBasePath
}
