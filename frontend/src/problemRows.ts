import type { Translate } from './i18n'
import type { WorkspaceHealth } from './reads'

export type ProblemRow = { key: string; title: string; detail?: string }

export function buildRows(health: WorkspaceHealth, t: Translate): ProblemRow[] {
  const rows: ProblemRow[] = []
  for (const problem of health.workspaceProblems) {
    if (problem.error.startsWith('Second folder of the project')) {
      rows.push({
        key: `workspace:${problem.path}`,
        title: t('admin.problem.secondFolder'),
        detail: t('admin.problem.secondFolderHint', problem.path),
      })
    } else {
      rows.push({
        key: `workspace:${problem.path}`,
        title: t('admin.problem.unreadable'),
        detail: `${problem.path}: ${problem.error}`,
      })
    }
  }
  for (const conflict of health.seriesHealth.numberConflicts) {
    const prefix = health.seriesPrefixes[conflict.seriesId] ?? conflict.seriesId
    rows.push({
      key: `number:${conflict.seriesId}:${conflict.number}`,
      title: t('admin.problem.number', `${prefix}-${conflict.number}`, health.projectName),
      detail: t('count.tasks', conflict.taskIds.length),
    })
  }
  for (const conflict of health.seriesHealth.prefixConflicts) {
    rows.push({
      key: `prefix:${conflict.prefix}`,
      title: t('admin.problem.prefix', conflict.prefix, health.projectName),
    })
  }
  if (health.seriesHealth.tasksWithInvalidSeries > 0) {
    rows.push({
      key: 'invalid-series',
      title: t('admin.problem.invalidSeries', health.seriesHealth.tasksWithInvalidSeries, health.projectName),
    })
  }
  if (health.seriesHealth.unreadableSeriesFiles > 0) {
    rows.push({
      key: 'unreadable-series',
      title: t('admin.problem.unreadableSeries', String(health.seriesHealth.unreadableSeriesFiles), health.projectName),
    })
  }
  if (health.linkHealth.tasksWithInvalidLinks > 0) {
    rows.push({
      key: 'invalid-links',
      title: t('admin.problem.invalidLinks', health.linkHealth.tasksWithInvalidLinks, health.projectName),
    })
  }
  if (health.linkHealth.unreadableFiles > 0) {
    rows.push({
      key: 'unreadable-links',
      title: t('admin.problem.unreadableLinks', String(health.linkHealth.unreadableFiles), health.projectName),
    })
  }
  for (const cycle of health.linkHealth.cycles) {
    const path = cycle.path
      .map((task) => {
        const number = task.seriesNumbers[0]
        if (!number) return task.title
        const prefix = health.seriesPrefixes[number.seriesId]
        return prefix ? `${prefix}-${number.number}` : task.title
      })
      .join(' → ')
    rows.push({
      key: `cycle:${cycle.typeId}:${path}`,
      title: t('admin.problem.cycle', cycle.typeName, health.projectName),
      detail: path,
    })
  }
  return rows
}
