import type { LiveToastMessage } from './liveMessages'

export type LiveToast = {
  id: number
  message: LiveToastMessage
  /** A burst for one entity reuses its toast instead of adding another. */
  key: string
  createdAt: number
}

/** In-window stack: like the native `ToastQueue` it shows at most three messages. */
export class LiveToastQueue {
  private items: LiveToast[] = []
  private snapshot: readonly LiveToast[] = []
  private nextId = 1
  private readonly listeners = new Set<() => void>()
  private readonly maxToasts: number
  private readonly now: () => number

  constructor(maxToasts = 3, now: () => number = Date.now) {
    this.maxToasts = maxToasts
    this.now = now
  }

  show(message: LiveToastMessage, key: string): void {
    const createdAt = this.now()
    const existing = this.items.find((item) => item.key === key)
    if (existing) {
      this.items = this.items.map((item) => (item === existing ? { ...item, message, createdAt } : item))
    } else {
      this.items = [...this.items, { id: this.nextId++, message, key, createdAt }]
      if (this.items.length > this.maxToasts) this.items = this.items.slice(this.items.length - this.maxToasts)
    }
    this.publish()
  }

  dismiss(id: number): void {
    const next = this.items.filter((item) => item.id !== id)
    if (next.length === this.items.length) return
    this.items = next
    this.publish()
  }

  clear(): void {
    if (this.items.length === 0) return
    this.items = []
    this.publish()
  }

  subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener)
    return () => {
      this.listeners.delete(listener)
    }
  }

  getSnapshot = (): readonly LiveToast[] => this.snapshot

  private publish(): void {
    this.snapshot = this.items
    for (const listener of this.listeners) listener()
  }
}

/** One stack for the whole web shell. */
export const liveToastQueue = new LiveToastQueue()
