import assert from 'node:assert/strict'
import test from 'node:test'

import { apiUrl, getWorkspaceConnection, onWorkspaceChange } from '../src/api.ts'
import { initRuntimeMode } from '../src/runtime.ts'
import { setActiveProviderTransport } from '../src/transport.ts'
import type { WorkspaceChange } from '../src/live/liveChanges.ts'

type SseRequest = { url: string; init: RequestInit }

const encoder = new TextEncoder()
let sseRequests: SseRequest[] = []
let nextStream: () => { response: Response; push: (change: WorkspaceChange) => void } = () => {
  throw new Error('unexpected SSE request')
}

globalThis.fetch = (async (input: string | URL | Request, init: RequestInit = {}) => {
  const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
  if (url === '/api/health') {
    return new Response(JSON.stringify({ status: 'ok', mode: 'Local' }), {
      status: 200,
      headers: { 'Content-Type': 'application/json' },
    })
  }
  if (new Headers(init.headers).get('accept') === 'text/event-stream') {
    sseRequests.push({ url, init })
    return nextStream().response
  }
  throw new Error(`unexpected fetch: ${url}`)
}) as typeof fetch

async function waitFor<T>(check: () => T | undefined | null | false, what: string, timeout = 2_000): Promise<T> {
  const deadline = Date.now() + timeout
  for (;;) {
    const value = check()
    if (value) return value
    if (Date.now() >= deadline) throw new Error(`timed out waiting for ${what}`)
    await new Promise((resolve) => setTimeout(resolve, 5))
  }
}

test('local mode keeps its workspace-scoped, token-free stream and follows the provider switch', async () => {
  assert.equal(await initRuntimeMode(), 'local')
  setActiveProviderTransport({ id: 'work', basePath: '/w/Work' })
  await Promise.resolve()

  assert.equal(apiUrl('/graphql'), '/w/Work/api/graphql')
  assert.equal(apiUrl('/projects/p1/tasks'), '/w/Work/api/projects/p1/tasks')

  const streams: { push: (change: WorkspaceChange) => void }[] = []
  nextStream = () => {
    let controller!: ReadableStreamDefaultController<Uint8Array>
    const body = new ReadableStream<Uint8Array>({
      start(control) { controller = control },
      cancel() {},
    })
    const stream = {
      push(change: WorkspaceChange) {
        controller.enqueue(encoder.encode(`event: next\ndata: ${JSON.stringify({ data: { workspaceChanges: change } })}\n\n`))
      },
    }
    streams.push(stream)
    return {
      response: new Response(body, { status: 200, headers: { 'Content-Type': 'text/event-stream' } }),
      push: stream.push,
    }
  }

  const changes: WorkspaceChange[] = []
  const off = onWorkspaceChange((change) => changes.push(change))
  try {
    await waitFor(() => sseRequests.length === 1, 'the local workspaceChanges SSE request')
    assert.equal(sseRequests[0].url, '/w/Work/api/graphql')
    assert.equal(new Headers(sseRequests[0].init.headers).get('authorization'), null)
    await waitFor(() => getWorkspaceConnection() === 'live', 'the local live state')

    const change: WorkspaceChange = {
      entity: 'task', projectId: 'p1', id: 't1', author: { key: 'local', name: 'Local' },
    }
    streams[0].push(change)
    await waitFor(() => changes.length === 1, 'the local SSE change')
    assert.deepEqual(changes[0], change)

    // A workspace switch still reopens the stream in the new provider scope.
    setActiveProviderTransport({ id: 'home', basePath: '/w/Home' })
    await waitFor(() => sseRequests.length === 2, 'the SSE request after the provider switch')
    assert.equal(sseRequests[1].url, '/w/Home/api/graphql')
    assert.equal(sseRequests[0].init.signal?.aborted, true)
  } finally {
    off()
    assert.equal(sseRequests.at(-1)?.init.signal?.aborted, true)
    setActiveProviderTransport(null)
  }
})
