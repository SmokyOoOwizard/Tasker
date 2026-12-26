import assert from 'node:assert/strict'
import test from 'node:test'

import { getWorkspaceConnection, onWorkspaceChange } from '../src/api.ts'
import { initRuntimeMode } from '../src/runtime.ts'
import { setActiveProviderTransport } from '../src/transport.ts'

let sseUrls: string[] = []

globalThis.fetch = (async (input: string | URL | Request, init: RequestInit = {}) => {
  const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
  if (url === '/api/health') {
    return new Response(JSON.stringify({ status: 'ok', mode: 'Local' }), {
      status: 200,
      headers: { 'Content-Type': 'application/json' },
    })
  }
  if (new Headers(init.headers).get('accept') === 'text/event-stream') {
    sseUrls.push(url)
    return new Response(new ReadableStream<Uint8Array>({ start() {} }), {
      status: 200,
      headers: { 'Content-Type': 'text/event-stream' },
    })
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

test('local mode waits for the provider transport before opening workspaceChanges', async () => {
  assert.equal(await initRuntimeMode(), 'local')
  setActiveProviderTransport(null)
  await Promise.resolve()
  sseUrls = []

  const off = onWorkspaceChange(() => {})
  try {
    // The catalog (and its change listener) mounts before the shell knows
    // which provider owns the project. A root `/api/graphql` SSE would 404.
    await new Promise((resolve) => setTimeout(resolve, 25))
    assert.deepEqual(sseUrls, [])

    setActiveProviderTransport({ id: 'work', basePath: '/w/Work' })
    await waitFor(() => sseUrls.length === 1, 'the provider-scoped SSE request')
    assert.equal(sseUrls[0], '/w/Work/api/graphql')
    await waitFor(() => getWorkspaceConnection() === 'live', 'the live connection state')
  } finally {
    off()
    setActiveProviderTransport(null)
  }
})
