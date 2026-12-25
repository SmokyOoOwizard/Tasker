import { useEffect, useSyncExternalStore } from 'react'
import { useSession } from '../auth'
import { IconCheck } from '../components/Icons'
import { useLanguage } from '../i18n'
import { useIsLocalMode } from '../runtime'
import { startLiveNotifications } from './liveBridge'
import { ownAuthorKey } from './liveMessages'
import { liveToastQueue } from './liveToastQueue'
import { liveToastText } from './liveToastText'
import '../styles/live-toast.css'

const toastMs = 2600

function useOwnAuthorKey(): string {
  const localMode = useIsLocalMode()
  const session = useSession()
  // Local UI writes are signed "local"; server-mode users are "user:<id>".
  return ownAuthorKey(localMode, session?.user.id ?? null)
}

/** Listens to workspace changes once for the whole shell and draws native-like toasts. */
function LiveNotifications() {
  const language = useLanguage()
  const ownAuthorKey = useOwnAuthorKey()
  useEffect(() => startLiveNotifications(ownAuthorKey), [ownAuthorKey])

  const toasts = useSyncExternalStore(liveToastQueue.subscribe, liveToastQueue.getSnapshot)

  useEffect(() => {
    if (toasts.length === 0) return
    const timers = toasts.map((toast) => window.setTimeout(
      () => liveToastQueue.dismiss(toast.id),
      Math.max(0, toast.createdAt + toastMs - Date.now()),
    ))
    return () => {
      for (const timer of timers) window.clearTimeout(timer)
    }
  }, [toasts])

  if (toasts.length === 0) return null

  return (
    <div className="live-toast-region" aria-live="polite" aria-atomic="false">
      {toasts.map((toast) => (
        <button
          key={toast.id}
          type="button"
          className="live-toast"
          onClick={() => liveToastQueue.dismiss(toast.id)}
        >
          <span className="live-toast-icon" aria-hidden="true"><IconCheck /></span>
          <span className="live-toast-text">{liveToastText(language, toast.message)}</span>
        </button>
      ))}
    </div>
  )
}

export default LiveNotifications
