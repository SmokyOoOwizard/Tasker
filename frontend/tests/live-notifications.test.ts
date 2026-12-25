import assert from 'node:assert/strict'
import test from 'node:test'

import { parseWorkspaceChange, workspaceChangesQuery, type WorkspaceChange } from '../src/live/liveChanges.ts'
import { liveTaskHref } from '../src/live/liveLinks.ts'
import {
  notificationKindFor,
  ownAuthorKey,
  projectToastMessage,
  taskToastMessage,
  type LiveTaskSnapshot,
  type LiveToastMessage,
  type LiveVocabulary,
} from '../src/live/liveMessages.ts'
import { LiveToastQueue } from '../src/live/liveToastQueue.ts'
import {
  clearLiveSnapshots,
  liveProjectSnapshot,
  liveTaskSnapshot,
  rememberLiveSnapshots,
} from '../src/live/liveSnapshots.ts'

const vocabulary: LiveVocabulary = { statuses: { todo: 'Todo', done: 'Done' }, prefixes: { series: 'TSK' } }

const task: LiveTaskSnapshot = {
  id: 'task-1',
  projectId: 'project-1',
  title: 'Fix the login',
  statusId: 'todo',
  version: '1',
  createdAt: '2026-01-01T10:00:00Z',
  updatedAt: '2026-01-01T10:00:00Z',
  seriesNumbers: [{ seriesId: 'series', number: 7 }],
}

const claude = { key: 'user:agent-1', name: 'Claude' }
const local = { key: 'local', name: 'Local user' }

function change(author: { key: string; name: string } | null): WorkspaceChange {
  return { entity: 'task', projectId: 'project-1', id: 'task-1', author }
}

test('the workspaceChanges subscription asks for the author', () => {
  assert.match(workspaceChangesQuery, /workspaceChanges\s*\{[^}]*author\s*\{\s*key\s+name\s*\}/)
})

test('an SSE change carries its author or stays anonymous', () => {
  const withAuthor = parseWorkspaceChange(JSON.stringify({
    data: { workspaceChanges: { entity: 'task', projectId: 'p', id: 't', author: claude } },
  }))
  assert.deepEqual(withAuthor, { entity: 'task', projectId: 'p', id: 't', author: claude })

  const anonymous = parseWorkspaceChange(JSON.stringify({
    data: { workspaceChanges: { entity: 'task', projectId: 'p', id: 't', author: null } },
  }))
  assert.equal(anonymous?.author, null)
  assert.equal(parseWorkspaceChange('not json'), null)
  assert.equal(parseWorkspaceChange('{"data":{}}'), null)
})

test('another author moving a task produces the native move message', () => {
  const moved = taskToastMessage(change(claude), task, { ...task, statusId: 'done', version: '2' }, vocabulary, 'local')
  assert.deepEqual(moved, {
    type: 'taskMoved',
    author: 'Claude',
    task: { reference: 'TSK-7', title: 'Fix the login' },
    status: 'Done',
  })
})

test('rename and generic update are told apart', () => {
  const renamed = taskToastMessage(
    change(claude), task, { ...task, title: 'Fix the sign-in', version: '2' }, vocabulary, 'local',
  )
  assert.equal(renamed?.type, 'taskRenamed')

  const changed = taskToastMessage(
    change(claude), task, { ...task, description: 'x', version: '2' }, vocabulary, 'local',
  )
  assert.equal(changed?.type, 'taskChanged')
})

test('a new task is created only while created and updated timestamps match', () => {
  const created = taskToastMessage(change(claude), undefined, task, vocabulary, 'local')
  assert.equal(created?.type, 'taskCreated')

  const unknown = taskToastMessage(
    change(claude), undefined, { ...task, updatedAt: '2026-01-02T10:00:00Z' }, vocabulary, 'local',
  )
  assert.equal(unknown?.type, 'taskChanged')
})

test('a deleted task is named from the cached snapshot', () => {
  const deleted = taskToastMessage(change(claude), task, null, vocabulary, 'local')
  assert.deepEqual(deleted, { type: 'taskDeleted', author: 'Claude', task: { reference: 'TSK-7', title: 'Fix the login' } })
  assert.equal(taskToastMessage(change(claude), undefined, null, vocabulary, 'local'), null)
})

test('own changes never produce a toast, anonymous ones do', () => {
  const next = { ...task, statusId: 'done', version: '2' }
  assert.equal(taskToastMessage(change(local), task, next, vocabulary, 'local'), null)
  const anonymous = taskToastMessage(change(null), task, next, vocabulary, 'local')
  assert.equal(anonymous?.type, 'taskMoved')
  assert.equal(anonymous?.author, null)
})

test('on a server the own author is user:<id>: own edits stay quiet and an agent is shown', () => {
  const next = { ...task, statusId: 'done', version: '2' }
  assert.equal(ownAuthorKey(true, 'u1'), 'local')
  assert.equal(ownAuthorKey(false, 'u1'), 'user:u1')
  assert.equal(ownAuthorKey(false, null), '')
  assert.equal(taskToastMessage(change({ key: 'user:u1', name: 'Me' }), task, next, vocabulary, ownAuthorKey(false, 'u1')), null)
  const shown = taskToastMessage(change(claude), task, next, vocabulary, ownAuthorKey(false, 'u1'))
  assert.equal(shown?.type, 'taskMoved')
  assert.equal(shown?.author, 'Claude')
})

test('browser notification links use the unprefixed project route in server mode too', () => {
  const href = liveTaskHref('project-1', 'task-1')
  assert.equal(href, '/projects/project-1/tasks/task-1')
  assert.doesNotMatch(href, /^\/w\//)
  assert.equal(liveTaskHref('project-1', null), '/')
  assert.equal(liveTaskHref('a b', 't/x'), '/projects/a%20b/tasks/t%2Fx')
})

test('an unchanged version is not announced again', () => {
  assert.equal(taskToastMessage(change(claude), task, { ...task }, vocabulary, 'local'), null)
})

test('project create, rename and delete messages use the cached name', () => {
  const base: WorkspaceChange = { entity: 'project', projectId: 'project-1', id: 'project-1', author: claude }
  assert.deepEqual(projectToastMessage(base, undefined, { id: 'project-1', name: 'Alpha' }, 'local'),
    { type: 'projectCreated', author: 'Claude', name: 'Alpha' })
  assert.deepEqual(projectToastMessage(base, { id: 'project-1', name: 'Alpha' }, { id: 'project-1', name: 'Beta' }, 'local'),
    { type: 'projectRenamed', author: 'Claude', name: 'Beta' })
  assert.deepEqual(projectToastMessage(base, { id: 'project-1', name: 'Alpha' }, null, 'local'),
    { type: 'projectDeleted', author: 'Claude', name: 'Alpha' })
  assert.equal(projectToastMessage(base, { id: 'project-1', name: 'Alpha' }, { id: 'project-1', name: 'Alpha' }, 'local'), null)
  assert.equal(projectToastMessage({ ...base, author: local }, undefined, { id: 'project-1', name: 'Alpha' }, 'local'), null)
})

test('only task messages have a browser notification kind', () => {
  assert.equal(notificationKindFor({ type: 'taskCreated', author: 'A', task: task }), 'created')
  assert.equal(notificationKindFor({ type: 'taskMoved', author: 'A', task: task, status: 'Done' }), 'status')
  assert.equal(notificationKindFor({ type: 'taskRenamed', author: 'A', task: task }), 'changed')
  assert.equal(notificationKindFor({ type: 'taskChanged', author: 'A', task: task }), 'changed')
  assert.equal(notificationKindFor({ type: 'taskDeleted', author: 'A', task: task }), 'deleted')
  assert.equal(notificationKindFor({ type: 'projectRenamed', author: 'A', name: 'B' }), null)
  assert.equal(notificationKindFor({ type: 'reconnected' }), null)
})

test('toast queue coalesces a burst for the same task', () => {
  let now = 100
  const queue = new LiveToastQueue(3, () => now)
  const first: LiveToastMessage = { type: 'taskCreated', author: 'Claude', task: { reference: 'TSK-7', title: 'Fix the login' } }
  const second: LiveToastMessage = { type: 'taskMoved', author: 'Claude', task: { reference: 'TSK-7', title: 'Fix the login' }, status: 'Done' }
  queue.show(first, 'task:task-1')
  const id = queue.getSnapshot()[0].id
  now = 200
  queue.show(second, 'task:task-1')
  assert.equal(queue.getSnapshot().length, 1)
  assert.equal(queue.getSnapshot()[0].id, id)
  assert.equal(queue.getSnapshot()[0].message, second)
  assert.equal(queue.getSnapshot()[0].createdAt, 200)
})

test('toast queue keeps at most three messages and drops the oldest', () => {
  const queue = new LiveToastQueue(3)
  for (const id of ['a', 'b', 'c', 'd']) {
    queue.show({ type: 'taskDeleted', author: 'Claude', task: { reference: id, title: id } }, `task:${id}`)
  }
  assert.deepEqual(queue.getSnapshot().map((toast) => toast.key), ['task:b', 'task:c', 'task:d'])
})

test('toast queue dismisses and notifies subscribers', () => {
  const queue = new LiveToastQueue(3)
  let calls = 0
  const unsubscribe = queue.subscribe(() => { calls += 1 })
  queue.show({ type: 'reconnected' }, 'reconnected')
  assert.equal(calls, 1)
  queue.dismiss(queue.getSnapshot()[0].id)
  assert.equal(queue.getSnapshot().length, 0)
  assert.equal(calls, 2)
  unsubscribe()
  queue.show({ type: 'reconnected' }, 'reconnected')
  assert.equal(calls, 2)
})

test('the same event replayed after the snapshot update does not add a toast', () => {
  const queue = new LiveToastQueue(3)
  const after = { ...task, statusId: 'done', version: '2' }
  const first = taskToastMessage(change(claude), task, after, vocabulary, 'local')
  assert.ok(first)
  queue.show(first, 'task:task-1')
  // Same file event again: the cache now holds the post-change snapshot.
  assert.equal(taskToastMessage(change(claude), after, after, vocabulary, 'local'), null)
  assert.equal(queue.getSnapshot().length, 1)
})

test('loaded page data seeds task and project snapshots for the next diff', () => {
  clearLiveSnapshots()
  rememberLiveSnapshots({
    projects: [{ id: 'p1', name: 'Alpha', createdAt: '2026-01-01T10:00:00Z', version: '1' }],
    tasks: { data: [{ ...task, description: 'ignored' }] },
  })
  assert.equal(liveTaskSnapshot('task-1')?.title, 'Fix the login')
  assert.equal(liveProjectSnapshot('p1')?.name, 'Alpha')

  // A delayed stale page load must not overwrite the newer snapshot.
  rememberLiveSnapshots([{ ...task, title: 'Old', updatedAt: '2025-12-31T10:00:00Z' }])
  assert.equal(liveTaskSnapshot('task-1')?.title, 'Fix the login')
  rememberLiveSnapshots([{ ...task, title: 'New', updatedAt: '2026-01-02T10:00:00Z' }])
  assert.equal(liveTaskSnapshot('task-1')?.title, 'New')
})
