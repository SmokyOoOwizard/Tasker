import assert from 'node:assert/strict'
import test from 'node:test'

import './support/browser-storage.ts'
import { accessToken, dropSession, signIn, signOut, updateSessionUser } from '../src/auth.ts'
import { apiUrl, getWorkspaceConnection, onWorkspaceChange, onWorkspaceResync } from '../src/api.ts'
import { initRuntimeMode } from '../src/runtime.ts'
import { setActiveProviderTransport } from '../src/transport.ts'
import type { WorkspaceChange } from '../src/live/liveChanges.ts'

type SseStream = {
  push(change: WorkspaceChange): void
  close(): void
}

type SseRequest = {
  url: string
  init: RequestInit
  stream: SseStream
}

type FetchHandler = (url: string, init: RequestInit) => Response | Promise<Response>

let handler: FetchHandler = () => {
  throw new Error('unexpected fetch')
}
let sseRequests: SseRequest[] = []

const encoder = new TextEncoder()

function json(value: unknown, status = 200): Response {
  return new Response(JSON.stringify(value), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
}

function makeSse(): { response: Response; stream: SseStream } {
  let controller!: ReadableStreamDefaultController<Uint8Array>
  const body = new ReadableStream<Uint8Array>({
    start(control) { controller = control },
    cancel() {},
  })
  const stream: SseStream = {
    push(change) {
      controller.enqueue(encoder.encode(`event: next\ndata: ${JSON.stringify({ data: { workspaceChanges: change } })}\n\n`))
    },
    close() {
      try { controller.close() } catch { /* already cancelled */ }
    },
  }
  return {
    response: new Response(body, { status: 200, headers: { 'Content-Type': 'text/event-stream' } }),
    stream,
  }
}

function isEventStream(init: RequestInit): boolean {
  return new Headers(init.headers).get('accept') === 'text/event-stream'
}

globalThis.fetch = (async (input: string | URL | Request, init: RequestInit = {}) => {
  const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
  // initRuntimeMode reads health before the API module can authenticate.
  if (url === '/api/health') return json({ status: 'ok', mode: 'Server' })
  if (url === '/api/graphql' && isEventStream(init)) {
    const sse = makeSse()
    sseRequests.push({ url, init, stream: sse.stream })
    return sse.response
  }
  return handler(url, init)
}) as typeof fetch

function session(token: string, refreshToken: string, userId = 'u1') {
  const expiresAt = new Date(Date.now() + 60 * 60 * 1000).toISOString()
  return {
    accessToken: token,
    accessTokenExpiresAt: expiresAt,
    refreshToken,
    refreshTokenExpiresAt: expiresAt,
    user: {
      id: userId,
      username: 'me',
      kind: 'human',
      email: 'me@example.com',
      isAdmin: false,
      createdAt: expiresAt,
      version: '1',
    },
  }
}

async function waitFor<T>(check: () => T | undefined | null | false, what: string, timeout = 2_000): Promise<T> {
  const deadline = Date.now() + timeout
  for (;;) {
    const value = check()
    if (value) return value
    if (Date.now() >= deadline) throw new Error(`timed out waiting for ${what}`)
    await new Promise((resolve) => setTimeout(resolve, 5))
  }
}

const otherAuthor = { key: 'user:u2', name: 'Other' }
const change: WorkspaceChange = { entity: 'task', projectId: 'p1', id: 't1', author: otherAuthor }

test('server mode opens the live stream at the root with the bearer token and reads the author', async () => {
  await initRuntimeMode()
  sseRequests = []
  handler = (url) => {
    if (url === '/api/auth/login') return json(session('token-a', 'refresh-a'))
    throw new Error(`unexpected fetch: ${url}`)
  }

  const user = await signIn('me', 'password')
  assert.equal(user.id, 'u1')
  // A leftover local transport scope must not leak into server URLs.
  setActiveProviderTransport({ id: 'stale-local', basePath: '/w/Old' })
  // Let the transport microtask settle before the listener starts one stream.
  await Promise.resolve()
  assert.equal(apiUrl('/graphql'), '/api/graphql')
  assert.equal(apiUrl('/projects/p1/tasks'), '/api/projects/p1/tasks')

  const changes: WorkspaceChange[] = []
  const off = onWorkspaceChange((next) => changes.push(next))
  try {
    await waitFor(() => sseRequests.length === 1, 'the workspaceChanges SSE request')
    const request = sseRequests[0]
    const headers = new Headers(request.init.headers)
    assert.equal(request.url, '/api/graphql')
    assert.equal(request.init.method, 'POST')
    assert.equal(headers.get('authorization'), 'Bearer token-a')
    assert.equal(headers.get('accept'), 'text/event-stream')
    assert.match(String(request.init.body), /workspaceChanges\s*\{[^}]*author\s*\{\s*key\s+name\s*\}/)

    await waitFor(() => getWorkspaceConnection() === 'live', 'the live connection state')

    // loadMe refreshes the user object after login without rotating the token.
    // That must not reopen the stream.
    updateSessionUser({ ...user, username: 'me-renamed' })
    await new Promise((resolve) => setTimeout(resolve, 20))
    assert.equal(sseRequests.length, 1)

    request.stream.push(change)
    await waitFor(() => changes.length === 1, 'the parsed SSE change')
    assert.deepEqual(changes[0], change)
    assert.equal(changes[0].author?.key, 'user:u2')
  } finally {
    off()
    assert.equal(sseRequests[0].init.signal?.aborted, true)
    dropSession()
    setActiveProviderTransport(null)
  }
})

test('token refresh reopens the stream with the new token; logout closes it and login reopens it', async () => {
  await initRuntimeMode()
  sseRequests = []
  handler = (url) => {
    if (url === '/api/auth/login') return json(session('token-a', 'refresh-a'))
    if (url === '/api/auth/refresh') return json(session('token-b', 'refresh-b'))
    if (url === '/api/auth/logout') return new Response(null, { status: 204 })
    throw new Error(`unexpected fetch: ${url}`)
  }

  await signIn('me', 'password')
  const off = onWorkspaceChange(() => {})
  const reasons: string[] = []
  const offResync = onWorkspaceResync((reason) => reasons.push(reason))
  try {
    await waitFor(() => sseRequests.length === 1, 'the first SSE request')
    assert.equal(new Headers(sseRequests[0].init.headers).get('authorization'), 'Bearer token-a')

    // The same 401-refresh path the other API calls use rotates the session.
    const next = await accessToken('token-a')
    assert.equal(next, 'token-b')
    await waitFor(() => sseRequests.length === 2, 'the SSE request after the refresh')
    assert.equal(sseRequests[0].init.signal?.aborted, true)
    assert.equal(new Headers(sseRequests[1].init.headers).get('authorization'), 'Bearer token-b')
    await waitFor(() => reasons.includes('session'), 'the data resync after the token refresh')
    assert.deepEqual(reasons, ['session'])

    await signOut()
    assert.equal(sseRequests[1].init.signal?.aborted, true)
    await new Promise((resolve) => setTimeout(resolve, 30))
    assert.equal(sseRequests.length, 2, 'no reconnect without a session')

    await signIn('me', 'password')
    await waitFor(() => sseRequests.length === 3, 'the SSE request after signing in again')
    assert.equal(new Headers(sseRequests[2].init.headers).get('authorization'), 'Bearer token-a')
    await waitFor(() => getWorkspaceConnection() === 'live', 'the live connection after signing in again')
    await waitFor(() => reasons.length === 2, 'the resync after signing in again')
    assert.deepEqual(reasons, ['session', 'session'])
  } finally {
    off()
    offResync()
    dropSession()
  }
})
