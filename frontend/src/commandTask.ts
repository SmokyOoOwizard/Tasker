import { useSyncExternalStore } from 'react'

/**
 * The task that task-level commands apply to. Mirrors native
 * `WorkspaceTabSession.commandTask`: the visible task card or peek wins,
 * otherwise the selected task-list row.
 */
export type CommandTaskTarget = {
  id: string
  reference: string
  title: string
  statusId: string
  typeId: string
}

let detail: CommandTaskTarget | null = null
let peekId: string | null = null
let selection: CommandTaskTarget | null = null
let current: CommandTaskTarget | null = null
const listeners = new Set<() => void>()

function sameTarget(left: CommandTaskTarget | null, right: CommandTaskTarget | null): boolean {
  return left === right || (
    left !== null
    && right !== null
    && left.id === right.id
    && left.reference === right.reference
    && left.title === right.title
    && left.statusId === right.statusId
    && left.typeId === right.typeId
  )
}

function refresh(): void {
  // An open peek always beats the list selection. `peekId` blocks the
  // selection while the peek detail is still loading; TaskPageView publishes
  // full detail for both the full task card and the embedded peek.
  const next = peekId !== null
    ? (detail?.id === peekId ? detail : null)
    : (detail ?? selection)
  if (sameTarget(current, next)) return
  current = next
  for (const listener of listeners) listener()
}

/** TaskPageView publishes the loaded full task card or the embedded peek. */
export function setDetailCommandTask(task: CommandTaskTarget | null): void {
  if (sameTarget(detail, task)) return
  detail = task
  refresh()
}

/** TaskPeekPanel publishes its id so the peek wins before its detail loads. */
export function setPeekCommandTaskId(taskId: string | null): void {
  if (peekId === taskId) return
  peekId = taskId
  refresh()
}

/** TasksPage publishes the selected list row (an open peek overrides it). */
export function setListCommandTask(task: CommandTaskTarget | null): void {
  if (sameTarget(selection, task)) return
  selection = task
  refresh()
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener)
  return () => {
    listeners.delete(listener)
  }
}

function snapshot(): CommandTaskTarget | null {
  return current
}

export function useCommandTask(): CommandTaskTarget | null {
  return useSyncExternalStore(subscribe, snapshot, snapshot)
}
