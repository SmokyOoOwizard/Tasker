import { loadTasks } from '../../reads'
import type { FullProjectSettings } from '../../reads'
import type { FieldDefinition, FieldEnum, TaskListItem } from '../../types'

const PAGE_SIZE = 200
// Same cap as the native settings pages: enough to show affected tasks and build enum mappings.
const SCAN_CAP = 5_000

export type FieldTaskScan = { items: TaskListItem[]; total: number; complete: boolean }

/**
 * Tasks that have a value in the catalog field, read the same way as the native settings choice step.
 * The page total is the number of affected tasks; items are used for the sample and value mapping.
 */
export async function scanFieldTasks(projectId: string, fieldName: string): Promise<FieldTaskScan> {
  const items: TaskListItem[] = []
  let total = 0
  while (items.length < SCAN_CAP) {
    const page = await loadTasks(projectId, items.length, PAGE_SIZE, { field: [`${fieldName}:set`] })
    total = page.totalCount
    items.push(...page.data)
    if (page.data.length === 0 || items.length >= total) break
  }
  return { items, total, complete: items.length >= total }
}

export type EnumValueUsage = { counts: Record<string, number>; complete: boolean }

/**
 * Tasks that use each value, across all catalog fields that point to the enum.
 * Counts are keyed by lower-cased value id, so a draft can look them up by its server id.
 */
export async function scanEnumValueUsage(
  projectId: string,
  fields: FieldDefinition[],
  item: FieldEnum,
): Promise<EnumValueUsage> {
  const counts: Record<string, number> = {}
  let complete = true
  await Promise.all(
    fields
      .filter((field) => field.enumId === item.id)
      .map(async (field) => {
        try {
          const scan = await scanFieldTasks(projectId, field.name)
          if (!scan.complete) complete = false
          for (const task of scan.items) {
            const entry = task.fields.find((candidate) => candidate.fieldId === field.id)
            if (!entry) continue
            for (const value of new Set(entry.values.map((raw) => raw.toLowerCase()))) {
              counts[value] = (counts[value] ?? 0) + 1
            }
          }
        } catch {
          complete = false
        }
      }),
  )
  return { counts, complete }
}

/**
 * Number of distinct tasks using the removed enum values, across the catalog fields that point to this enum.
 * The backend conflict is authoritative; this count only fills the native-like prompt.
 */
export async function countRemovedEnumUsage(
  projectId: string,
  settings: FullProjectSettings,
  item: FieldEnum,
  removedIds: string[],
): Promise<number> {
  const removed = new Set(removedIds.map((id) => id.toLowerCase()))
  if (removed.size === 0) return 0
  const holders = new Set<string>()
  for (const field of settings.fields.filter((candidate) => candidate.enumId === item.id)) {
    const scan = await scanFieldTasks(projectId, field.name)
    for (const task of scan.items) {
      const entry = task.fields.find((candidate) => candidate.fieldId === field.id)
      if (entry?.values.some((value) => removed.has(value.toLowerCase()))) holders.add(task.id)
    }
  }
  return holders.size
}
