import assert from 'node:assert/strict'
import test from 'node:test'

import type { ProjectProvider } from '../src/projectCatalog.ts'
import type { StateStorage } from '../src/stateStorage.ts'
import { legacyStateScope, scopedStateKey } from '../src/stateStorage.ts'
import {
  loadBoardQueries,
  loadTaskListContext,
  loadTaskView,
  saveBoardQueries,
  saveTaskListContext,
  saveTaskView,
} from '../src/taskViewState.ts'
import {
  clearTaskTrail,
  loadBoardTaskContext,
  loadTaskTrail,
  saveTaskTrail,
} from '../src/taskNavigationState.ts'
import {
  activeProvider,
  activeProviderForRoute,
  lastProject,
  readActiveProviderId,
  rememberProject,
  routeProject,
} from '../src/projectState.ts'

function memoryStorage(initial: Record<string, string> = {}): StateStorage {
  const items = new Map(Object.entries(initial))
  return {
    get length() { return items.size },
    key: (index: number) => [...items.keys()][index] ?? null,
    getItem: (key: string) => (items.has(key) ? items.get(key)! : null),
    setItem: (key: string, value: string) => { items.set(key, value) },
    removeItem: (key: string) => { items.delete(key) },
  }
}

function provider(id: string, basePath: string, kind: 'local-folder' | 'server' = 'local-folder'): ProjectProvider {
  return {
    id,
    name: id,
    kind,
    path: basePath ? `/Users/ann/${id}` : null,
    pathSegments: basePath ? ['Users', 'ann', id] : [],
    basePath,
    key: basePath.split('/').pop() ?? null,
    state: 'ready',
    error: null,
  }
}

const work = provider('work-id', '/w/Work')
const home = provider('home-id', '/w/Home')
const server = provider('server', '', 'server')

test('the legacy state scope is the old workspaceBase (server or /w/<key>)', () => {
  assert.equal(legacyStateScope(work), '/w/Work')
  assert.equal(legacyStateScope(server), 'server')
  assert.equal(legacyStateScope(provider('opening', '')), null)
  assert.equal(scopedStateKey('tasker.taskView.v2', 'work id', 'p:1'), 'tasker.taskView.v2:work%20id:p:1')
})

test('a legacy task view is copied to the provider-scoped key and the old key is kept', () => {
  const legacyKey = 'tasker.taskView.v1:/w/Work:project-1'
  const legacy = JSON.stringify({
    queryInput: 'priority:high',
    query: 'priority:high | sort -updated',
    sort: [{ key: 'updated', descending: true }],
    view: 'flat',
    collapsedGroups: ['todo'],
    collapsedTree: ['parent'],
    columns: { key: true, type: true, fields: false, updated: true, fieldIds: ['f1'] },
  })
  const storage = memoryStorage({ [legacyKey]: legacy })

  const loaded = loadTaskView(work, 'project-1', storage)
  assert.equal(loaded?.view, 'flat')
  assert.equal(loaded?.queryInput, 'priority:high')
  assert.deepEqual(loaded?.columns.fieldIds, ['f1'])
  assert.equal(storage.getItem('tasker.taskView.v2:work-id:project-1'), legacy)
  assert.equal(storage.getItem(legacyKey), legacy)

  saveTaskView(work, 'project-1', {
    queryInput: 'new',
    query: 'new',
    sort: [],
    view: 'tree',
    collapsedGroups: [],
    collapsedTree: [],
  }, storage)
  assert.equal(loadTaskView(work, 'project-1', storage)?.view, 'tree')
  assert.equal(storage.getItem(legacyKey), legacy)
})

test('same project id in two providers migrates separate old views and never collides', () => {
  const storage = memoryStorage({
    'tasker.taskView.v1:/w/Work:same': JSON.stringify({ view: 'flat' }),
    'tasker.taskView.v1:/w/Home:same': JSON.stringify({ view: 'tree' }),
    'tasker.boardQueries.v1:/w/Work:same': JSON.stringify({ board: 'from-work' }),
    'tasker.boardQueries.v1:/w/Home:same': JSON.stringify({ board: 'from-home' }),
  })

  assert.equal(loadTaskView(work, 'same', storage)?.view, 'flat')
  assert.equal(loadTaskView(home, 'same', storage)?.view, 'tree')
  assert.ok(storage.getItem('tasker.taskView.v2:work-id:same'))
  assert.ok(storage.getItem('tasker.taskView.v2:home-id:same'))

  assert.deepEqual(loadBoardQueries(work, 'same', storage), { board: 'from-work' })
  assert.deepEqual(loadBoardQueries(home, 'same', storage), { board: 'from-home' })
  assert.notEqual(
    storage.getItem('tasker.taskView.v2:work-id:same'),
    storage.getItem('tasker.taskView.v2:home-id:same'),
  )
})

test('the server legacy scope is only read by the server provider', () => {
  const storage = memoryStorage({
    'tasker.taskView.v1:server:project-1': JSON.stringify({ view: 'tree' }),
  })
  assert.equal(loadTaskView(server, 'project-1', storage)?.view, 'tree')
  assert.equal(loadTaskView(provider('opening', ''), 'project-1', storage), null)
})

test('a differently-cased old workspace key is found and the new key is used afterwards', () => {
  const storage = memoryStorage({
    'tasker.taskView.v1:/w/work:project-1': JSON.stringify({ view: 'flat' }),
  })
  assert.equal(loadTaskView(work, 'project-1', storage)?.view, 'flat')
  const key = 'tasker.taskView.v2:work-id:project-1'
  storage.setItem(key, JSON.stringify({ view: 'tree' }))
  assert.equal(loadTaskView(work, 'project-1', storage)?.view, 'tree')
})

test('board queries and list context migrate by provider id', () => {
  const storage = memoryStorage({
    'tasker.boardQueries.v1:/w/Work:same': JSON.stringify({ 'board-1': 'query A' }),
    'tasker.boardQueries.v1:/w/Home:same': JSON.stringify({ 'board-1': 'query B' }),
    'tasker.taskListContext.v1:/w/Work:same': JSON.stringify({ selectedTaskId: 'task-1', scrollY: 120 }),
  })
  assert.equal(loadTaskListContext(work, 'same', storage).scrollY, 120)
  assert.equal(loadTaskListContext(work, 'same', storage).selectedTaskId, 'task-1')
  saveTaskListContext(home, 'same', { selectedTaskId: 'home-task', scrollY: 0 }, storage)
  assert.equal(loadTaskListContext(work, 'same', storage).selectedTaskId, 'task-1')
  assert.equal(loadTaskListContext(home, 'same', storage).selectedTaskId, 'home-task')
  saveBoardQueries(work, 'same', { 'board-1': 'query A2' }, storage)
  assert.deepEqual(loadBoardQueries(work, 'same', storage), { 'board-1': 'query A2' })
  assert.deepEqual(loadBoardQueries(home, 'same', storage), { 'board-1': 'query B' })
  // The new writer used the provider-scoped key; the old one was not overwritten.
  assert.equal(storage.getItem('tasker.taskListContext.v1:/w/Work:same'), JSON.stringify({ selectedTaskId: 'task-1', scrollY: 120 }))
})

test('the task trail migrates, and clearing it does not resurrect the old value', () => {
  const legacyKey = 'tasker.taskTrail.v1:/w/Work:project-1'
  const legacy = JSON.stringify({
    taskId: 'task-2',
    trail: [{ id: 'task-1', label: 'First' }],
    origin: { section: 'boards', boardId: 'board-1' },
  })
  const storage = memoryStorage({ [legacyKey]: legacy })

  const loaded = loadTaskTrail(work, 'project-1', storage)
  assert.equal(loaded?.taskId, 'task-2')
  assert.deepEqual(loaded?.trail, [{ id: 'task-1', label: 'First' }])
  assert.deepEqual(loaded?.origin, { section: 'boards', boardId: 'board-1' })
  assert.ok(storage.getItem('tasker.taskTrail.v2:work-id:project-1'))

  clearTaskTrail(work, 'project-1', storage)
  assert.equal(storage.getItem('tasker.taskTrail.v2:work-id:project-1'), null)
  assert.equal(loadTaskTrail(work, 'project-1', storage), null)
  assert.equal(storage.getItem(legacyKey), legacy)

  saveTaskTrail(work, 'project-1', { taskId: 'task-3', trail: [], origin: null }, storage)
  assert.equal(loadTaskTrail(work, 'project-1', storage)?.taskId, 'task-3')
})

test('board task context also migrates per provider', () => {
  const storage = memoryStorage({
    'tasker.boardTaskContext.v1:/w/Work:project-1': JSON.stringify({ boardId: 'board-1', peekTaskId: 'task-9' }),
  })
  assert.deepEqual(loadBoardTaskContext(work, 'project-1', storage), { boardId: 'board-1', peekTaskId: 'task-9' })
  assert.deepEqual(loadBoardTaskContext(home, 'project-1', storage), { boardId: null, peekTaskId: null })
})

test('lastProject migrates the old per-workspace record and keeps the old key', () => {
  const storage = memoryStorage({ 'tasker.lastProject:/w/Work': 'project-1' })
  const catalog = {
    providers: [work, home],
    projects: [
      { id: 'project-1', name: 'Work', createdAt: '', version: '1', providerId: 'work-id' },
      { id: 'project-2', name: 'Home', createdAt: '', version: '1', providerId: 'home-id' },
    ],
  }
  assert.equal(lastProject(catalog, storage)?.id, 'project-1')
  assert.deepEqual(JSON.parse(storage.getItem('tasker.lastProject.v2')!), {
    projectId: 'project-1',
    providerId: 'work-id',
  })
  assert.equal(storage.getItem('tasker.lastProject:/w/Work'), 'project-1')
  assert.equal(activeProvider(catalog, storage)?.id, 'work-id')
  assert.equal(activeProviderForRoute(catalog, 'project-2', storage)?.id, 'home-id')
})

test('remembering a project records its provider choice for a colliding id', () => {
  const storage = memoryStorage()
  const catalog = {
    providers: [work, home],
    projects: [
      { id: 'same', name: 'Work', createdAt: '', version: '1', providerId: 'work-id' },
      { id: 'same', name: 'Home', createdAt: '', version: '1', providerId: 'home-id' },
    ],
  }
  assert.equal(routeProject(catalog, 'same', storage)?.providerId, 'work-id')
  rememberProject('same', 'home-id', storage)
  assert.equal(readActiveProviderId(storage), 'home-id')
  assert.equal(routeProject(catalog, 'same', storage)?.providerId, 'home-id')
  assert.equal(activeProviderForRoute(catalog, 'same', storage)?.id, 'home-id')
})

test('an unfilled lastProject record falls back to the active provider project', () => {
  const storage = memoryStorage({ 'tasker.activeProvider.v1': 'home-id' })
  const catalog = {
    providers: [work, home],
    projects: [
      { id: 'w-1', name: 'Work', createdAt: '', version: '1', providerId: 'work-id' },
      { id: 'h-1', name: 'Home', createdAt: '', version: '1', providerId: 'home-id' },
    ],
  }
  assert.equal(lastProject(catalog, storage)?.id, 'h-1')
  assert.equal(activeProvider(catalog, storage)?.id, 'home-id')
})
