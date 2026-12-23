import type { FullProjectSettings } from './reads'

export function reference(numbers: { seriesId: string; number: number }[], settings: FullProjectSettings) {
  const prefixes = new Map(settings.series.map((series) => [series.id, series.prefix]))
  return numbers.map((entry) => `${prefixes.get(entry.seriesId) ?? '#'}-${entry.number}`).join(' ')
}
