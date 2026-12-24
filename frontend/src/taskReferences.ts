import type { FullProjectSettings } from './reads'

export function reference(numbers: { seriesId: string; number: number }[], settings: FullProjectSettings) {
  const prefixes = new Map(settings.series.map((series) => [series.id, series.prefix]))
  return numbers.map((entry) => `${prefixes.get(entry.seriesId) ?? '#'}-${entry.number}`).join(' ')
}

/** First known series reference, or null when the loaded series have no matching prefix. */
export function prefixedReference(
  numbers: { seriesId: string; number: number }[],
  series: { id: string; prefix: string }[],
): string | null {
  const prefixes = new Map(series.map((item) => [item.id, item.prefix]))
  for (const entry of numbers) {
    const prefix = prefixes.get(entry.seriesId)
    if (prefix) return `${prefix}-${entry.number}`
  }
  return null
}

/** Reference of a task detail, with the native `#id` fallback. */
export function taskReference(
  id: string,
  numbers: { seriesId: string; number: number }[],
  series: { id: string; prefix: string }[],
): string {
  return prefixedReference(numbers, series) ?? `#${id.slice(0, 8).toLowerCase()}`
}
