/** Browser-local notification preferences, mirroring the defaults of the native app. */

import { useSyncExternalStore } from 'react'
import type { NotificationKind } from './liveMessages'

export type NotificationPreferences = {
  enabled: boolean
  kinds: Record<NotificationKind, boolean>
}

export const notificationKinds: readonly NotificationKind[] = ['created', 'status', 'changed', 'deleted']

export const defaultNotificationKinds: Readonly<Record<NotificationKind, boolean>> = {
  created: true,
  status: true,
  changed: false,
  deleted: false,
}

const enabledKey = 'tasker.notifications.enabled'
const kindPrefix = 'tasker.notifications.kind.'
const kindKey = (kind: NotificationKind) => `${kindPrefix}${kind}`

function readBool(key: string, fallback: boolean): boolean {
  try {
    const value = localStorage.getItem(key)
    if (value === 'true') return true
    if (value === 'false') return false
  } catch {
    // Private mode or an embedded WebView may refuse storage.
  }
  return fallback
}

function writeBool(key: string, value: boolean): void {
  try {
    localStorage.setItem(key, value ? 'true' : 'false')
  } catch {
    // The preference still applies for this page.
  }
}

export function readNotificationPreferences(): NotificationPreferences {
  const kinds = {} as Record<NotificationKind, boolean>
  for (const kind of notificationKinds) kinds[kind] = readBool(kindKey(kind), defaultNotificationKinds[kind])
  return { enabled: readBool(enabledKey, true), kinds }
}

let current = readNotificationPreferences()
const listeners = new Set<() => void>()

function publish(): void {
  for (const listener of listeners) listener()
}

export function getNotificationPreferences(): NotificationPreferences {
  return current
}

export function setNotificationsEnabled(enabled: boolean): void {
  writeBool(enabledKey, enabled)
  current = { ...current, enabled }
  publish()
}

export function setNotificationKind(kind: NotificationKind, enabled: boolean): void {
  writeBool(kindKey(kind), enabled)
  current = { ...current, kinds: { ...current.kinds, [kind]: enabled } }
  publish()
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener)
  return () => {
    listeners.delete(listener)
  }
}

export function useNotificationPreferences(): NotificationPreferences {
  return useSyncExternalStore(subscribe, getNotificationPreferences)
}

if (typeof window !== 'undefined') {
  window.addEventListener('storage', (event) => {
    if (event.key === null || event.key === enabledKey || event.key.startsWith(kindPrefix)) {
      current = readNotificationPreferences()
      publish()
    }
  })
}
