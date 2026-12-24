import { createContext, useContext } from 'react'

/** A task-detail edit that needs the fresh task version to run. */
export type TaskEditAction<T> = (version: string) => Promise<T>

/**
 * `applied` carries the server result. `discarded` means the user chose to
 * keep the other edit (or closed the conflict dialog) and nothing was retried.
 */
export type TaskEditOutcome<T> = { applied: true; value: T } | { applied: false }

export type TaskEditOptions = {
  /** Called when "Keep the other change" discards the pending edit. */
  onDiscard?: () => void
}

export type RunTaskEdit = <T>(action: TaskEditAction<T>, options?: TaskEditOptions) => Promise<TaskEditOutcome<T>>

export const TaskEditConflictContext = createContext<RunTaskEdit | null>(null)

export function useTaskEditConflict(): RunTaskEdit {
  const value = useContext(TaskEditConflictContext)
  if (!value) throw new Error('useTaskEditConflict outside TaskEditConflictContext')
  return value
}
