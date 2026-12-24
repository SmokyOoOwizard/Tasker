import { useSyncExternalStore } from 'react'

// Native keeps the sidebar visibility per window (SidebarState.storageKey).
// The web shell mirrors that with a document class, localStorage and this store
// so the topbar can render the native "show sidebar" button when it is hidden.
const storageKey = 'tasker.sidebarHidden'
const listeners = new Set<() => void>()

function read(): boolean {
  try {
    return localStorage.getItem(storageKey) === '1'
  } catch {
    return false
  }
}

let hidden = typeof window === 'undefined' ? false : read()
let initialized = false

function apply(): void {
  if (typeof document === 'undefined') return
  document.documentElement.classList.toggle('web-sidebar-hidden', hidden)
}

function emit(): void {
  for (const listener of listeners) listener()
}

/** Called once before the first render so the stored state is applied without a flash. */
export function initSidebarState(): void {
  if (initialized || typeof window === 'undefined') return
  initialized = true
  hidden = read()
  apply()
  window.addEventListener('storage', (event) => {
    if (event.key !== storageKey) return
    hidden = event.newValue === '1'
    apply()
    emit()
  })
}

export function sidebarIsHidden(): boolean {
  return hidden
}

export function setSidebarHidden(next: boolean): void {
  if (hidden === next) return
  hidden = next
  try {
    localStorage.setItem(storageKey, next ? '1' : '0')
  } catch {
    // The toggled class still applies for this page view.
  }
  apply()
  emit()
}

export function toggleSidebar(): void {
  setSidebarHidden(!hidden)
}

export function useSidebarHidden(): boolean {
  return useSyncExternalStore(
    (listener) => {
      listeners.add(listener)
      return () => listeners.delete(listener)
    },
    sidebarIsHidden,
    sidebarIsHidden,
  )
}
