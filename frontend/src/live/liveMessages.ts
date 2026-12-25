/**
 * Turns a workspace change plus the snapshots around it into the same kind of
 * in-window message the native app builds in `LiveToastMessage`.
 */

import type { WorkspaceChange } from './liveChanges'

export type LiveSeriesNumber = { seriesId: string; number: number }

export type LiveTaskSnapshot = {
  id: string
  projectId: string
  title: string
  statusId: string
  version: string
  createdAt?: string
  updatedAt?: string
  seriesNumbers?: readonly LiveSeriesNumber[]
}

export type LiveProjectSnapshot = { id: string; name: string }

export type LiveVocabulary = {
  statuses: Readonly<Record<string, string>>
  prefixes: Readonly<Record<string, string>>
}

export type TaskLabel = { reference: string | null; title: string }

export type NotificationKind = 'created' | 'status' | 'changed' | 'deleted'

export type LiveToastMessage =
  | { type: 'taskMoved'; author: string | null; task: TaskLabel; status: string }
  | { type: 'taskCreated'; author: string | null; task: TaskLabel }
  | { type: 'taskRenamed'; author: string | null; task: TaskLabel }
  | { type: 'taskDeleted'; author: string | null; task: TaskLabel }
  | { type: 'taskChanged'; author: string | null; task: TaskLabel }
  | { type: 'projectCreated'; author: string | null; name: string }
  | { type: 'projectRenamed'; author: string | null; name: string }
  | { type: 'projectDeleted'; author: string | null; name: string }
  | { type: 'reconnected' }

export const emptyVocabulary: LiveVocabulary = { statuses: {}, prefixes: {} }

/** Author key this tab's own writes carry: local UI or the signed-in server user. */
export function ownAuthorKey(localMode: boolean, userId: string | null): string {
  if (localMode) return 'local'
  return userId ? `user:${userId}` : ''
}

export function isOwnAuthor(change: Pick<WorkspaceChange, 'author'>, ownAuthorKey: string): boolean {
  return change.author?.key === ownAuthorKey
}

export function taskLabel(task: LiveTaskSnapshot, vocabulary: LiveVocabulary): TaskLabel {
  for (const number of task.seriesNumbers ?? []) {
    const prefix = vocabulary.prefixes[number.seriesId]
    if (prefix) return { reference: `${prefix}-${number.number}`, title: task.title }
  }
  return { reference: null, title: task.title }
}

/** The latest snapshot before/after the change is all the native toast classifier needs. */
export function taskToastMessage(
  change: WorkspaceChange,
  before: LiveTaskSnapshot | null | undefined,
  after: LiveTaskSnapshot | null,
  vocabulary: LiveVocabulary,
  ownAuthorKey: string,
): LiveToastMessage | null {
  if (isOwnAuthor(change, ownAuthorKey)) return null
  const author = change.author?.name ?? null

  if (after === null) {
    // The task file is gone. Without a cached snapshot there is nothing to name.
    if (!before) return null
    return { type: 'taskDeleted', author, task: taskLabel(before, vocabulary) }
  }

  if (before) {
    if (before.version === after.version) return null
    if (before.statusId !== after.statusId) {
      return {
        type: 'taskMoved',
        author,
        task: taskLabel(after, vocabulary),
        status: vocabulary.statuses[after.statusId] ?? after.statusId,
      }
    }
    if (before.title !== after.title) return { type: 'taskRenamed', author, task: taskLabel(after, vocabulary) }
    return { type: 'taskChanged', author, task: taskLabel(after, vocabulary) }
  }

  // No cached task: the native app treats a just-created record as created and
  // everything else as an unknown change.
  if (after.createdAt && after.createdAt === after.updatedAt) {
    return { type: 'taskCreated', author, task: taskLabel(after, vocabulary) }
  }
  return { type: 'taskChanged', author, task: taskLabel(after, vocabulary) }
}

export function projectToastMessage(
  change: WorkspaceChange,
  before: LiveProjectSnapshot | null | undefined,
  after: LiveProjectSnapshot | null,
  ownAuthorKey: string,
): LiveToastMessage | null {
  if (isOwnAuthor(change, ownAuthorKey)) return null
  const author = change.author?.name ?? null

  if (after === null) {
    if (!before) return null
    return { type: 'projectDeleted', author, name: before.name }
  }
  if (!before) return { type: 'projectCreated', author, name: after.name }
  if (before.name === after.name) return null
  return { type: 'projectRenamed', author, name: after.name }
}

/** Native ChangeNotice: browser notifications exist only for task changes. */
export function notificationKindFor(message: LiveToastMessage): NotificationKind | null {
  switch (message.type) {
    case 'taskCreated':
      return 'created'
    case 'taskMoved':
      return 'status'
    case 'taskRenamed':
    case 'taskChanged':
      return 'changed'
    case 'taskDeleted':
      return 'deleted'
    default:
      return null
  }
}
