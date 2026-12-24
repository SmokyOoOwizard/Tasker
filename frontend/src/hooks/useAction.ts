import { useState } from 'react'
import { errorText, errorUsages, isConflict, type Usage } from '../errors'
import { useLanguage } from '../i18n'

type Failure = { kind: 'error'; err: unknown } | { kind: 'text'; text: string }

export type ActionResult<T> = { ok: true; value: T } | { ok: false; error: unknown }

export function useAction(reload: () => void) {
  useLanguage()
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<Failure | null>(null)

  const runWithResult = async <T>(action: () => Promise<T>): Promise<ActionResult<T>> => {
    setBusy(true)
    setFailure(null)
    try {
      const value = await action()
      reload()
      return { ok: true, value }
    } catch (err) {
      setFailure({ kind: 'error', err })
      if (isConflict(err)) reload()
      return { ok: false, error: err }
    } finally {
      setBusy(false)
    }
  }

  const run = async (action: () => Promise<unknown>): Promise<boolean> => (await runWithResult(action)).ok

  const setError = (text: string | null) => setFailure(text === null ? null : { kind: 'text', text })

  const error = failure === null ? null : failure.kind === 'text' ? failure.text : errorText(failure.err)
  const usages: Usage[] = failure?.kind === 'error' ? errorUsages(failure.err) : []

  return { busy, error, usages, setError, run, runWithResult }
}
