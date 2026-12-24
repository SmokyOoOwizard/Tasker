import { useContext, useState } from 'react'
import { errorText, errorUsages, isConflict } from '../errors'
import { useLanguage } from '../i18n'
import { TaskEditConflictContext, type RunTaskEdit, type TaskEditAction, type TaskEditOptions } from '../taskEditConflict'

/**
 * Runs a task-detail mutation with the task page's conflict recovery.
 *
 * The action receives the task version it must send: after a 409 the task page
 * reloads the detail and shows the two-choice dialog, then calls the same action
 * once more with the fresh version. A non-conflict failure keeps the generic
 * error text and reload behaviour of useAction.
 */
export function useTaskEditAction(reload: () => void, runnerOverride?: RunTaskEdit) {
  useLanguage()
  const contextRunner = useContext(TaskEditConflictContext)
  const runTaskEdit = runnerOverride ?? contextRunner
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<unknown>(null)

  const run = async <T,>(action: TaskEditAction<T>, options?: TaskEditOptions): Promise<boolean> => {
    if (!runTaskEdit) throw new Error('useTaskEditAction outside TaskEditConflictContext')
    setBusy(true)
    setFailure(null)
    try {
      const outcome = await runTaskEdit(action, options)
      if (!outcome.applied) return false
      reload()
      return true
    } catch (err) {
      setFailure(err)
      if (isConflict(err)) reload()
      return false
    } finally {
      setBusy(false)
    }
  }

  const error = failure === null ? null : errorText(failure)
  const usages = failure === null ? [] : errorUsages(failure)
  return { busy, error, usages, run }
}
