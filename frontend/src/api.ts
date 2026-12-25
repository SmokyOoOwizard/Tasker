import { accessToken, ApiError, dropSession, toApiError, type ErrorParams, type Usage } from './auth'
import type { Page } from './types'
import { isLocalMode } from './runtime'
import { apiUrl, subscribeActiveProviderTransport } from './transport'
import { parseWorkspaceChange, workspaceChangesQuery, type WorkspaceChange } from './live/liveChanges'

export { apiUrl } from './transport'
export { ApiError } from './auth'

type Send = { method: string; body?: unknown; headers?: Record<string, string>; signal?: AbortSignal; anonymous?: boolean; root?: boolean }

async function send(path: string, init: Send): Promise<Response> {
  const request = (token: string | null) =>
    // The provider catalog (and any future host-level API) lives at the server
    // root even while the page itself is scoped below /w/<workspace>.
    fetch(init.root ? `/api${path}` : apiUrl(path), {
      method: init.method,
      headers: {
        ...(init.body !== undefined && { 'Content-Type': 'application/json' }),
        ...(token && { Authorization: `Bearer ${token}` }),
        ...init.headers,
      },
      body: init.body !== undefined ? JSON.stringify(init.body) : undefined,
      signal: init.signal,
    })

  if (isLocalMode() || init.anonymous) return request(null)

  let token = await accessToken()
  if (!token) throw new ApiError(401, 'Sign in again', 'auth.sessionExpired')
  let response = await request(token)
  if (response.status === 401) {
    token = await accessToken(token)
    if (!token) throw new ApiError(401, 'Sign in again', 'auth.sessionExpired')
    response = await request(token)
    if (response.status === 401) dropSession()
  }
  return response
}

export async function api<T>(path: string, init: { method: 'POST' | 'PATCH' | 'DELETE'; body?: unknown }): Promise<T> {
  const response = await send(path, init)
  if (!response.ok) throw await toApiError(response)
  return (response.status === 204 ? undefined : await response.json()) as T
}

export async function apiGet<T>(path: string, signal?: AbortSignal): Promise<T> {
  const response = await send(path, { method: 'GET', signal })
  if (!response.ok) throw await toApiError(response)
  return await response.json() as T
}

/** GET a host-level API route: /api<path> on the origin, not workspace-scoped. */
export async function apiGetRoot<T>(path: string, signal?: AbortSignal): Promise<T> {
  const response = await send(path, { method: 'GET', signal, root: true })
  if (!response.ok) throw await toApiError(response)
  return await response.json() as T
}

type GraphError = {
  message: string
  extensions?: { status?: number; code?: string; params?: ErrorParams | null; usages?: Usage[] | null }
}

export async function graphql<T>(query: string, variables: Record<string, unknown> = {}, options: { anonymous?: boolean } = {}): Promise<T> {
  const response = await send('/graphql', { method: 'POST', body: { query, variables }, anonymous: options.anonymous })
  const body = (await response.json().catch(() => null)) as { data?: T | null; errors?: GraphError[] } | null
  const error = body?.errors?.[0]
  if (error)
    throw new ApiError(
      error.extensions?.status ?? response.status,
      error.message,
      error.extensions?.code,
      error.extensions?.params,
      error.extensions?.usages,
    )
  if (!response.ok || !body?.data) throw new ApiError(response.status, `HTTP ${response.status}`)
  return body.data
}

export async function graphqlAll<T, R = unknown>(
  query: string,
  variables: Record<string, unknown>,
  pick: (data: R) => Page<T>,
): Promise<T[]> {
  const limit = 200
  const items: T[] = []
  for (;;) {
    const page = pick(await graphql<R>(query, { ...variables, offset: items.length, limit }))
    items.push(...page.data)
    if (page.data.length === 0 || items.length >= page.totalCount) return items
  }
}

export type { WorkspaceChange } from './live/liveChanges'

export type WorkspaceConnectionState = 'connecting' | 'live' | 'offline'

let workspaceConnectionState: WorkspaceConnectionState = 'connecting'
const workspaceConnectionListeners = new Set<() => void>()

export function subscribeWorkspaceConnection(listener: () => void): () => void {
  workspaceConnectionListeners.add(listener)
  return () => { workspaceConnectionListeners.delete(listener) }
}

export function getWorkspaceConnection(): WorkspaceConnectionState {
  return workspaceConnectionState
}

function setWorkspaceConnection(next: WorkspaceConnectionState) {
  if (workspaceConnectionState === next) return
  workspaceConnectionState = next
  workspaceConnectionListeners.forEach((listener) => listener())
}

const changeListeners = new Set<(change: WorkspaceChange) => void>()
const resyncListeners = new Set<() => void>()
let changeStream: AbortController | null = null

const reconnectDelayMs = 3_000
const changesQuery = workspaceChangesQuery

export function onWorkspaceChange(listener: (change: WorkspaceChange) => void): () => void {
  if (!isLocalMode()) return () => {}
  changeListeners.add(listener)
  if (!changeStream) {
    changeStream = new AbortController()
    void watchChanges(changeStream.signal)
  }
  return () => {
    changeListeners.delete(listener)
    if (changeListeners.size === 0) {
      changeStream?.abort()
      changeStream = null
    }
  }
}

// The browser URL is provider-agnostic, so the live change stream must follow
// the active provider transport: reopen the SSE request in the new scope.
subscribeActiveProviderTransport(() => {
  if (!changeStream || changeListeners.size === 0) return
  changeStream.abort()
  changeStream = new AbortController()
  void watchChanges(changeStream.signal)
})

export function onWorkspaceResync(listener: () => void): () => void {
  resyncListeners.add(listener)
  return () => { resyncListeners.delete(listener) }
}

async function watchChanges(signal: AbortSignal) {
  setWorkspaceConnection('connecting')
  let needsResync = false
  while (!signal.aborted) {
    const response = await send('/graphql', {
      method: 'POST',
      body: { query: changesQuery },
      headers: { Accept: 'text/event-stream' },
      signal,
    }).catch(() => null)
    if (signal.aborted) break
    if (response?.ok && response.body) {
      setWorkspaceConnection('live')
      if (needsResync) {
        needsResync = false
        resyncListeners.forEach((listener) => listener())
      }
      await readEvents(response.body, signal).catch(() => undefined)
    }
    if (!signal.aborted) {
      needsResync = true
      setWorkspaceConnection('offline')
      await new Promise((resolve) => setTimeout(resolve, reconnectDelayMs))
      if (!signal.aborted) setWorkspaceConnection('connecting')
    }
  }
}

async function readEvents(body: ReadableStream<BufferSource>, signal: AbortSignal) {
  const reader = body.pipeThrough(new TextDecoderStream()).getReader()
  signal.addEventListener('abort', () => void reader.cancel().catch(() => {}))
  let buffer = ''
  for (;;) {
    const { value, done } = await reader.read()
    if (done) return
    buffer += value
    let end: number
    while ((end = buffer.indexOf('\n\n')) >= 0) {
      const block = buffer.slice(0, end)
      buffer = buffer.slice(end + 2)
      const lines = block.split('\n')
      if (!lines.includes('event: next')) continue
      const data = lines.filter((l) => l.startsWith('data:')).map((l) => l.slice('data:'.length).trimStart()).join('\n')
      const change = parseWorkspaceChange(data)
      if (change) changeListeners.forEach((l) => l(change))
    }
  }
}
