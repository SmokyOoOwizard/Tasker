/**
 * Last snapshots seen by the ordinary data loads and by the live resolver.
 * They play the role of the native app's GraphQL cache when a change is
 * classified as created / moved / renamed / changed / deleted.
 */

import type { LiveProjectSnapshot, LiveTaskSnapshot } from './liveMessages'

const tasks = new Map<string, LiveTaskSnapshot>()
const projects = new Map<string, LiveProjectSnapshot>()

export function liveTaskSnapshot(id: string): LiveTaskSnapshot | undefined {
  return tasks.get(id)
}

export function liveProjectSnapshot(id: string): LiveProjectSnapshot | undefined {
  return projects.get(id)
}

export function rememberLiveTaskSnapshot(snapshot: LiveTaskSnapshot): void {
  const current = tasks.get(snapshot.id)
  // A slow page reload must not replace a newer snapshot with an older one.
  if (current?.updatedAt && snapshot.updatedAt && snapshot.updatedAt < current.updatedAt) return
  tasks.set(snapshot.id, snapshot)
}

export function forgetLiveTaskSnapshot(id: string): void {
  tasks.delete(id)
}

export function rememberLiveProjectSnapshot(snapshot: LiveProjectSnapshot): void {
  projects.set(snapshot.id, snapshot)
}

export function forgetLiveProjectSnapshot(id: string): void {
  projects.delete(id)
}

export function clearLiveSnapshots(): void {
  tasks.clear()
  projects.clear()
}

function taskFrom(value: Record<string, unknown>): LiveTaskSnapshot | null {
  if (
    typeof value.id !== 'string' ||
    typeof value.projectId !== 'string' ||
    typeof value.title !== 'string' ||
    typeof value.statusId !== 'string' ||
    typeof value.version !== 'string' ||
    !Array.isArray(value.seriesNumbers)
  ) {
    return null
  }
  const seriesNumbers: { seriesId: string; number: number }[] = []
  for (const item of value.seriesNumbers) {
    if (!item || typeof item !== 'object') continue
    const number = item as Record<string, unknown>
    if (typeof number.seriesId === 'string' && typeof number.number === 'number') {
      seriesNumbers.push({ seriesId: number.seriesId, number: number.number })
    }
  }
  return {
    id: value.id,
    projectId: value.projectId,
    title: value.title,
    statusId: value.statusId,
    version: value.version,
    ...(typeof value.createdAt === 'string' ? { createdAt: value.createdAt } : {}),
    ...(typeof value.updatedAt === 'string' ? { updatedAt: value.updatedAt } : {}),
    seriesNumbers,
  }
}

function projectFrom(value: Record<string, unknown>): LiveProjectSnapshot | null {
  if (
    typeof value.id !== 'string' ||
    typeof value.name !== 'string' ||
    typeof value.createdAt !== 'string' ||
    typeof value.version !== 'string' ||
    'projectId' in value
  ) {
    return null
  }
  return { id: value.id, name: value.name }
}

/**
 * Any loaded page data can contain tasks or projects. Remember those shapes so
 * the next SSE change has a "before" snapshot, exactly like the native cache.
 */
export function rememberLiveSnapshots(value: unknown, depth = 0): void {
  if (depth > 6 || value === null || typeof value !== 'object') return
  if (Array.isArray(value)) {
    for (const item of value) rememberLiveSnapshots(item, depth + 1)
    return
  }
  const record = value as Record<string, unknown>
  const task = taskFrom(record)
  if (task) {
    rememberLiveTaskSnapshot(task)
    return
  }
  const project = projectFrom(record)
  if (project) {
    rememberLiveProjectSnapshot(project)
    return
  }
  for (const child of Object.values(record)) {
    if (child !== null && typeof child === 'object') rememberLiveSnapshots(child, depth + 1)
  }
}
