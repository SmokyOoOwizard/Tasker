import { currentLanguage } from '../i18n'
import type { LiveToastMessage, NotificationKind } from './liveMessages'
import { getNotificationPreferences } from './preferences'
import { liveToastText } from './liveToastText'

export type BrowserNotificationPermission = NotificationPermission | 'unsupported'

export function browserNotificationPermission(): BrowserNotificationPermission {
  if (typeof window === 'undefined' || !('Notification' in window)) return 'unsupported'
  return Notification.permission
}

/** Call from a click handler: never ask for permission just because the page loaded. */
export async function requestBrowserNotificationPermission(): Promise<BrowserNotificationPermission> {
  if (browserNotificationPermission() !== 'default') return browserNotificationPermission()
  try {
    return await Notification.requestPermission()
  } catch {
    return browserNotificationPermission()
  }
}

export function showLiveBrowserNotification(
  message: LiveToastMessage,
  kind: NotificationKind,
  href: string,
  tag: string,
): void {
  if (browserNotificationPermission() !== 'granted') return
  if (typeof document !== 'undefined' && !document.hidden && document.hasFocus()) return
  const preferences = getNotificationPreferences()
  if (!preferences.enabled || !preferences.kinds[kind]) return

  try {
    const notification = new Notification('Tasker', {
      body: liveToastText(currentLanguage(), message),
      tag,
    })
    notification.onclick = () => {
      window.focus()
      window.location.assign(href)
      notification.close()
    }
  } catch {
    // Notification construction can fail in embedded WebViews; the in-window toast still shows.
  }
}
