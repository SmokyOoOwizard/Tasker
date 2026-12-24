import { useEffect, useRef, useState } from 'react'
import { errorText, isModifiedConflict } from '../errors'
import { loadTaskDetail } from '../reads'
import type { RunTaskEdit, TaskEditAction, TaskEditOptions, TaskEditOutcome } from '../taskEditConflict'
import type { TaskDetail } from '../types'
import type { Loaded } from './useLoad'

type PendingConflict = {
  retry: (version: string) => Promise<unknown>
  settle: (outcome: TaskEditOutcome<unknown>) => void
  options?: TaskEditOptions
  version: string
  retrying: boolean
  failed: boolean
  error: string | null
}

export type TaskConflictController = {
  run: RunTaskEdit
  pending: PendingConflict | null
  apply: () => Promise<void>
  keep: () => void
}

/**
 * Pending-edit controller for one TaskPageView.
 *
 * An `entity.modified` conflict reloads the detail before the two-choice dialog
 * is shown. "Apply my edit" retries the original action once with the fresh
 * version; a second conflict is shown in place and cannot retry again.
 * "Keep the other change" only discards the pending closure.
 */
export function useTaskConflictController(
  projectId: string,
  taskId: string,
  detail: Loaded<TaskDetail | null>,
): TaskConflictController {
  const [pending, setPending] = useState<PendingConflict | null>(null)
  const detailRef = useRef(detail)
  useEffect(() => {
    detailRef.current = detail
  })

  const refresh = async (): Promise<TaskDetail | null> => {
    try {
      const fresh = await loadTaskDetail(projectId, taskId)
      if (fresh) detailRef.current.mutate(() => fresh)
      return fresh
    } catch {
      return null
    }
  }

  const run: RunTaskEdit = async <T,>(action: TaskEditAction<T>, options?: TaskEditOptions): Promise<TaskEditOutcome<T>> => {
    const current = detailRef.current.data
    if (!current) throw new Error('Task detail is not loaded')
    try {
      const value = await action(current.version)
      return { applied: true, value }
    } catch (err) {
      if (!isModifiedConflict(err)) throw err
      const fresh = await refresh()
      if (!fresh) throw err
      return await new Promise<TaskEditOutcome<T>>((resolve) => {
        setPending({
          retry: action,
          settle: (outcome) => resolve(outcome as TaskEditOutcome<T>),
          options,
          version: fresh.version,
          retrying: false,
          failed: false,
          error: null,
        })
      })
    }
  }

  const apply = async () => {
    const current = pending
    if (!current || current.retrying || current.failed) return
    setPending({ ...current, retrying: true, error: null })
    try {
      const value = await current.retry(current.version)
      setPending(null)
      current.settle({ applied: true, value })
    } catch (err) {
      const fresh = isModifiedConflict(err) ? await refresh() : null
      setPending({
        ...current,
        version: fresh?.version ?? current.version,
        retrying: false,
        failed: true,
        error: errorText(err),
      })
    }
  }

  const keep = () => {
    const current = pending
    if (!current || current.retrying) return
    setPending(null)
    current.options?.onDiscard?.()
    current.settle({ applied: false })
  }

  return { run, pending, apply, keep }
}
