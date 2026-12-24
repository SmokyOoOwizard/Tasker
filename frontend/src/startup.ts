import { useSyncExternalStore } from 'react'

/**
 * Web counterpart of the native `StartupBehavior`. A browser cannot reopen OS
 * windows, so this only controls restoring workspace tabs and the last page.
 */
export type StartupBehavior = 'restore' | 'empty' | 'lastFolder'

export const startupBehaviors: readonly StartupBehavior[] = ['restore', 'empty', 'lastFolder']
export const startupStorageKey = 'tasker.startupBehavior'

function read(): StartupBehavior {
  try {
    const value = localStorage.getItem(startupStorageKey)
    if (value === 'restore' || value === 'lastFolder' || value === 'empty') return value
  } catch {
    // Private mode or an embedded WebView may refuse storage.
  }
  return 'restore'
}

let current = read()
const listeners = new Set<() => void>()

function publish(): void {
  for (const listener of listeners) listener()
}

export function getStartupBehavior(): StartupBehavior {
  return current
}

export function setStartupBehavior(next: StartupBehavior): void {
  current = next
  try {
    localStorage.setItem(startupStorageKey, next)
  } catch {
    // The choice still applies for this page.
  }
  publish()
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener)
  return () => {
    listeners.delete(listener)
  }
}

export function useStartupBehavior(): StartupBehavior {
  return useSyncExternalStore(subscribe, getStartupBehavior)
}

if (typeof window !== 'undefined') {
  window.addEventListener('storage', (event) => {
    if (event.key === null || event.key === startupStorageKey) {
      current = read()
      publish()
    }
  })
}
