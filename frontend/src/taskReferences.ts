import type { FullProjectSettings } from './reads'
import type { TaskSeriesNumber } from './types'

export type TaskReferenceMatch = {
  /** The reference exactly as written, for example `TSK-42`. */
  text: string
  prefix: string
  number: number
  /** Offsets in the plain text chunk passed to {@link findTaskReferences}. */
  start: number
  end: number
}

/** Returns an internal route for a recognized reference, or null when it cannot be resolved. */
export type TaskReferenceLinkResolver = (match: TaskReferenceMatch) => string | null

// Keep in sync with the native TaskReference.pattern: an upper-case series prefix
// and a number, not glued to another identifier character.
const TASK_REFERENCE_PATTERN = /(?<![A-Za-z0-9_-])([A-Z][A-Z0-9]*)-([0-9]+)(?![A-Za-z0-9_-])/g

export function findTaskReferences(text: string, prefixes: ReadonlySet<string>): TaskReferenceMatch[] {
  if (!text || prefixes.size === 0) return []
  const matches: TaskReferenceMatch[] = []
  for (const match of text.matchAll(TASK_REFERENCE_PATTERN)) {
    const prefix = match[1]
    if (!prefixes.has(prefix)) continue
    matches.push({
      text: match[0],
      prefix,
      number: Number(match[2]),
      start: match.index ?? 0,
      end: (match.index ?? 0) + match[0].length,
    })
  }
  return matches
}

export function reference(numbers: TaskSeriesNumber[], settings: FullProjectSettings) {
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
