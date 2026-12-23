import { useCallback, useEffect, useRef } from 'react'
import { api } from '../api'
import { errorText } from '../errors'

const heartbeat = 40_000

export type EditLockResult =
  | { ok: true }
  | { ok: false; problem: string }
  | { ok: false; cancelled: true }

type HeldLock = { path: string; token: number; timer: number; renewal: Promise<void> | null }
type PendingLock = { path: string; token: number; promise: Promise<EditLockResult> }

export function useEditLock(onLost?: (problem: string) => void) {
  const held = useRef<HeldLock | null>(null)
  const pending = useRef<PendingLock | null>(null)
  const token = useRef(0)
  const alive = useRef(true)
  const lostRef = useRef(onLost)
  const releaseQueue = useRef(Promise.resolve())

  useEffect(() => {
    lostRef.current = onLost
  })

  const clearHeld = useCallback(() => {
    const current = held.current
    if (!current) return
    held.current = null
    window.clearInterval(current.timer)
    const wait = current.renewal ?? Promise.resolve()
    releaseQueue.current = releaseQueue.current
      .catch(() => undefined)
      .then(() => wait)
      .then(() => api(`${current.path}/lock`, { method: 'DELETE' }))
      .then(() => undefined)
      .catch(() => undefined)
  }, [])

  const unlock = useCallback(() => {
    token.current += 1
    pending.current = null
    clearHeld()
  }, [clearHeld])

  const renew = useCallback((path: string, myToken: number) => {
    const current = held.current
    if (!current || current.token !== myToken || current.renewal) return
    current.renewal = (async () => {
      try {
        await api(`${path}/lock`, { method: 'POST' })
      } catch (error) {
        if (held.current !== current) return
        held.current = null
        window.clearInterval(current.timer)
        if (alive.current) lostRef.current?.(errorText(error))
        return
      }
      if (held.current === current) current.renewal = null
    })()
  }, [])

  const lock = useCallback(
    (path: string): Promise<EditLockResult> => {
      if (!alive.current) return Promise.resolve({ ok: false, cancelled: true })
      if (held.current?.path === path) return Promise.resolve({ ok: true })
      if (pending.current?.path === path) return pending.current.promise

      clearHeld()
      token.current += 1
      pending.current = null
      const myToken = token.current
      const promise = (async (): Promise<EditLockResult> => {
        await releaseQueue.current.catch(() => undefined)
        if (!alive.current || token.current !== myToken) return { ok: false, cancelled: true }
        try {
          await api(`${path}/lock`, { method: 'POST' })
        } catch (error) {
          if (pending.current?.token === myToken) pending.current = null
          if (!alive.current || token.current !== myToken) return { ok: false, cancelled: true }
          return { ok: false, problem: errorText(error) }
        }
        if (!alive.current || token.current !== myToken) {
          // A superseded acquire: release it unless a newer operation uses the same path.
          const activePath = held.current?.path ?? pending.current?.path
          if (activePath !== path) {
            releaseQueue.current = releaseQueue.current
              .catch(() => undefined)
              .then(() => api(`${path}/lock`, { method: 'DELETE' }))
              .then(() => undefined)
              .catch(() => undefined)
          }
          return { ok: false, cancelled: true }
        }
        pending.current = null
        const timer = window.setInterval(() => {
          void renew(path, myToken)
        }, heartbeat)
        held.current = { path, token: myToken, timer, renewal: null }
        return { ok: true }
      })()
      pending.current = { path, token: myToken, promise }
      return promise
    },
    [clearHeld, renew],
  )

  useEffect(() => {
    alive.current = true
    return () => {
      alive.current = false
      unlock()
    }
  }, [unlock])

  return { lock, unlock }
}
