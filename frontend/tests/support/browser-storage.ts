// Node has no Web Storage. The auth store mirrors its session in localStorage,
// so the stream tests need a tiny in-memory implementation before auth loads.
const store = new Map<string, string>()

const storage = {
  getItem(key: string): string | null {
    return store.has(key) ? store.get(key)! : null
  },
  setItem(key: string, value: string): void {
    store.set(key, String(value))
  },
  removeItem(key: string): void {
    store.delete(key)
  },
  clear(): void {
    store.clear()
  },
  key(index: number): string | null {
    return [...store.keys()][index] ?? null
  },
  get length(): number {
    return store.size
  },
}

Object.defineProperty(globalThis, 'localStorage', { value: storage, configurable: true })

export {}
