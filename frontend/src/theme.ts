import { useSyncExternalStore } from 'react'

export type Theme = 'light' | 'dark'
export type ThemePreference = Theme | 'system'

const storageKey = 'tasker-theme'
const darkQuery = '(prefers-color-scheme: dark)'
const listeners = new Set<() => void>()
let media: MediaQueryList | null = null

function storedPreference(): ThemePreference {
  try {
    const value = localStorage.getItem(storageKey)
    if (value === 'light' || value === 'dark') return value
  } catch {
    // Storage may be unavailable in private mode or an embedded WebView.
  }
  return 'system'
}

let preference: ThemePreference = storedPreference()

function systemTheme(): Theme {
  return typeof window !== 'undefined' && window.matchMedia(darkQuery).matches ? 'dark' : 'light'
}

function resolved(pref: ThemePreference): Theme {
  return pref === 'system' ? systemTheme() : pref
}

function applyTheme(): void {
  if (typeof document === 'undefined') return
  const theme = resolved(preference)
  document.documentElement.dataset.theme = theme
  document.documentElement.style.colorScheme = theme
}

function notify(): void {
  for (const listener of listeners) listener()
}

function onSystemThemeChange(): void {
  if (preference !== 'system') return
  applyTheme()
  notify()
}

/** Called before the first React render; data-theme is already set by the inline script in index.html. */
export function initTheme(): void {
  if (typeof window === 'undefined' || media !== null) return
  media = window.matchMedia(darkQuery)
  media.addEventListener('change', onSystemThemeChange)
  applyTheme()
}

export function getThemePreference(): ThemePreference {
  return preference
}

export function getResolvedTheme(): Theme {
  return resolved(preference)
}

export function setThemePreference(next: ThemePreference): void {
  preference = next
  try {
    if (next === 'system') localStorage.removeItem(storageKey)
    else localStorage.setItem(storageKey, next)
  } catch {
    // The theme still applies for the current session.
  }
  applyTheme()
  notify()
}

export function subscribeTheme(listener: () => void): () => void {
  listeners.add(listener)
  return () => listeners.delete(listener)
}

export function useThemePreference(): ThemePreference {
  return useSyncExternalStore(subscribeTheme, getThemePreference, () => 'system')
}

export function useResolvedTheme(): Theme {
  return useSyncExternalStore(subscribeTheme, getResolvedTheme, () => 'dark')
}
