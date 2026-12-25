import assert from 'node:assert/strict'
import test from 'node:test'

import { runtimeModeFromCatalog, runtimeModeFromHealth } from '../src/runtime.ts'

test('the root health mode decides local vs server (local includes the daemon host)', () => {
  assert.equal(runtimeModeFromHealth({ status: 'ok', mode: 'Server' }), 'server')
  assert.equal(runtimeModeFromHealth({ status: 'ok', mode: 'Local' }), 'local')
  assert.equal(runtimeModeFromHealth({ status: 'ok', mode: 'McpDaemon' }), 'local')
  assert.equal(runtimeModeFromHealth({}), null)
  assert.equal(runtimeModeFromHealth(null), null)
  assert.equal(runtimeModeFromHealth({ mode: 'unknown' }), null)
})

test('the provider catalog kind is the fallback mode source', () => {
  assert.equal(runtimeModeFromCatalog({ providers: [{ kind: 'server' }] }), 'server')
  assert.equal(runtimeModeFromCatalog({ providers: [{ kind: 'local-folder' }] }), 'local')
  assert.equal(runtimeModeFromCatalog({ providers: [{ kind: 'server' }, { kind: 'local-folder' }] }), 'local')
  assert.equal(runtimeModeFromCatalog({ providers: [] }), null)
  assert.equal(runtimeModeFromCatalog({}), null)
})
