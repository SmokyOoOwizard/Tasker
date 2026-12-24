/**
 * Listens to `workspaceChanges`, resolves the changed entity the way the
 * native `LiveWorkspace` does and feeds the in-window toast queue.
 * Plain page reloads keep happening in `useLoad` listeners; this module only
 * adds the notification layer.
 */

import { graphql, onWorkspaceChange, onWorkspaceResync } from '../api'
import { workspaceBase } from '../workspace'
import { showLiveBrowserNotification } from './browserNotifications'
import type { WorkspaceChange } from './liveChanges'
import {
  emptyVocabulary,
  notificationKindFor,
  projectToastMessage,
  taskToastMessage,
  type LiveProjectSnapshot,
  type LiveTaskSnapshot,
  type LiveVocabulary,
} from './liveMessages'
import { liveToastQueue } from './liveToastQueue'
import {
  forgetLiveProjectSnapshot,
  forgetLiveTaskSnapshot,
  liveProjectSnapshot,
  liveTaskSnapshot,
  rememberLiveProjectSnapshot,
  rememberLiveTaskSnapshot,
} from './liveSnapshots'

const taskDebounceMs = 150

const liveTaskQuery = `query LiveTask($projectId: UUID!, $taskId: UUID!) {
  project(id: $projectId) {
    task(id: $taskId) {
      id projectId title statusId createdAt updatedAt version
      seriesNumbers { seriesId number }
    }
    statuses(limit: 200, descriptionLength: 0) { data { id name } }
    seriesList(limit: 200) { data { id prefix } }
  }
}`

const liveProjectQuery = `query LiveProject($id: UUID!) {
  project(id: $id) { id name }
}`

type LiveTaskData = {
  project: {
    task: LiveTaskSnapshot | null
    statuses: { data: { id: string; name: string }[] }
    seriesList: { data: { id: string; prefix: string }[] }
  } | null
}

type LiveProjectData = { project: LiveProjectSnapshot | null }

type FetchedTask = { projectExists: boolean; task: LiveTaskSnapshot | null; vocabulary: LiveVocabulary }

async function fetchLiveTask(projectId: string, taskId: string): Promise<FetchedTask> {
  const data = await graphql<LiveTaskData>(liveTaskQuery, { projectId, taskId })
  if (!data.project) return { projectExists: false, task: null, vocabulary: emptyVocabulary }
  return {
    projectExists: true,
    task: data.project.task,
    vocabulary: {
      statuses: Object.fromEntries(data.project.statuses.data.map((status) => [status.id, status.name])),
      prefixes: Object.fromEntries(data.project.seriesList.data.map((series) => [series.id, series.prefix])),
    },
  }
}

async function fetchLiveProject(id: string): Promise<LiveProjectSnapshot | null> {
  const data = await graphql<LiveProjectData>(liveProjectQuery, { id })
  return data.project
}

function taskHref(projectId: string, taskId: string | null): string {
  if (!taskId) return `${workspaceBase}/`
  return `${workspaceBase}/projects/${projectId}/tasks/${taskId}`
}

type TaskBurst = {
  change: WorkspaceChange | null
  before: LiveTaskSnapshot | undefined
  timer: number | null
  running: boolean
}

type ProjectBurst = {
  change: WorkspaceChange | null
  before: LiveProjectSnapshot | undefined
  timer: number | null
  running: boolean
}

/**
 * Starts listening for changes. Returns a cleanup that drops this listener's
 * timers. `ownAuthorKey` is what the current tab's own writes are signed with:
 * `local` in the local/desktop UI, `user:<id>` when signed in on a server.
 */
export function startLiveNotifications(ownAuthorKey: string): () => void {
  let active = true
  const taskBursts = new Map<string, TaskBurst>()
  const projectBursts = new Map<string, ProjectBurst>()

  const resolveTask = async (id: string, change: WorkspaceChange, before: LiveTaskSnapshot | undefined) => {
    const projectId = change.projectId
    if (!projectId) return
    let fetched: FetchedTask
    try {
      fetched = await fetchLiveTask(projectId, id)
    } catch {
      // A transient read failure must not invent a deleted task.
      return
    }
    if (!active) return
    if (!fetched.projectExists) {
      forgetLiveTaskSnapshot(id)
      return
    }
    const after = fetched.task
    const message = taskToastMessage(change, before, after, fetched.vocabulary, ownAuthorKey)
    if (message) {
      liveToastQueue.show(message, `task:${id}`)
      const kind = notificationKindFor(message)
      if (kind) showLiveBrowserNotification(message, kind, taskHref(projectId, after?.id ?? null), `task-${id}`)
    }
    if (after) rememberLiveTaskSnapshot(after)
    else forgetLiveTaskSnapshot(id)
  }

  const drainTask = async (id: string) => {
    const burst = taskBursts.get(id)
    if (!burst || burst.running) return
    burst.timer = null
    burst.running = true
    try {
      while (active) {
        const change = burst.change
        if (!change) break
        burst.change = null
        await resolveTask(id, change, burst.before)
        // A change that arrived during the fetch compares from the new state, not the burst start.
        burst.before = liveTaskSnapshot(id)
      }
    } finally {
      burst.running = false
      if (!active) taskBursts.delete(id)
      else if (burst.change) burst.timer = window.setTimeout(() => void drainTask(id), taskDebounceMs)
      else taskBursts.delete(id)
    }
  }

  const enqueueTask = (change: WorkspaceChange) => {
    const id = change.id
    if (!id) return
    let burst = taskBursts.get(id)
    if (!burst) {
      burst = { change, before: liveTaskSnapshot(id), timer: null, running: false }
      taskBursts.set(id, burst)
    } else {
      burst.change = change
    }
    if (burst.running) return
    if (burst.timer !== null) window.clearTimeout(burst.timer)
    burst.timer = window.setTimeout(() => void drainTask(id), taskDebounceMs)
  }

  const resolveProject = async (id: string, change: WorkspaceChange, before: LiveProjectSnapshot | undefined) => {
    let after: LiveProjectSnapshot | null
    try {
      after = await fetchLiveProject(id)
    } catch {
      return
    }
    if (!active) return
    const message = projectToastMessage(change, before, after, ownAuthorKey)
    if (message) liveToastQueue.show(message, `project:${id}`)
    if (after) rememberLiveProjectSnapshot(after)
    else forgetLiveProjectSnapshot(id)
  }

  const drainProject = async (id: string) => {
    const burst = projectBursts.get(id)
    if (!burst || burst.running) return
    burst.timer = null
    burst.running = true
    try {
      while (active) {
        const change = burst.change
        if (!change) break
        burst.change = null
        await resolveProject(id, change, burst.before)
        burst.before = liveProjectSnapshot(id)
      }
    } finally {
      burst.running = false
      if (!active) projectBursts.delete(id)
      else if (burst.change) burst.timer = window.setTimeout(() => void drainProject(id), taskDebounceMs)
      else projectBursts.delete(id)
    }
  }

  const enqueueProject = (change: WorkspaceChange) => {
    const id = change.id
    if (!id) return
    let burst = projectBursts.get(id)
    if (!burst) {
      burst = { change, before: liveProjectSnapshot(id), timer: null, running: false }
      projectBursts.set(id, burst)
    } else {
      burst.change = change
    }
    if (burst.running) return
    if (burst.timer !== null) window.clearTimeout(burst.timer)
    burst.timer = window.setTimeout(() => void drainProject(id), taskDebounceMs)
  }

  const offChange = onWorkspaceChange((change) => {
    if (change.entity === 'task' && change.id && change.projectId) enqueueTask(change)
    else if (change.entity === 'project' && change.id) enqueueProject(change)
  })
  const offResync = onWorkspaceResync(() => {
    liveToastQueue.show({ type: 'reconnected' }, 'reconnected')
  })

  return () => {
    active = false
    offChange()
    offResync()
    for (const burst of taskBursts.values()) if (burst.timer !== null) window.clearTimeout(burst.timer)
    for (const burst of projectBursts.values()) if (burst.timer !== null) window.clearTimeout(burst.timer)
    taskBursts.clear()
    projectBursts.clear()
  }
}
