/**
 * Where a full task page was opened from. Native keeps the task card inside
 * the section that opened it; the web route spells that origin out in the
 * query string so reloads and links keep it.
 */
export type TaskOrigin =
  | { section: 'boards'; boardId?: string }
  | { section: 'tasks' }

export function parseTaskOrigin(search: string): TaskOrigin | null {
  const params = new URLSearchParams(search)
  if (params.get('from') === 'boards') {
    const boardId = params.get('board')
    return boardId ? { section: 'boards', boardId } : { section: 'boards' }
  }
  if (params.get('from') === 'tasks') return { section: 'tasks' }
  return null
}

export function sameTaskOrigin(left: TaskOrigin | null, right: TaskOrigin | null): boolean {
  if (left === null || right === null) return left === right
  if (left.section !== right.section) return false
  return left.section === 'boards' && right.section === 'boards' ? left.boardId === right.boardId : true
}

export function originSearch(origin: TaskOrigin | null | undefined): string {
  if (!origin || origin.section !== 'boards') return ''
  const params = new URLSearchParams({ from: 'boards' })
  if (origin.boardId) params.set('board', origin.boardId)
  return `?${params.toString()}`
}

export function taskRoute(projectId: string, taskId: string, origin?: TaskOrigin | null): string {
  return `/projects/${projectId}/tasks/${taskId}${originSearch(origin)}`
}

export function originRoot(projectId: string, origin: TaskOrigin | null | undefined): string {
  if (origin?.section === 'boards') {
    return `/projects/${projectId}/boards${origin.boardId ? `?board=${encodeURIComponent(origin.boardId)}` : ''}`
  }
  return `/projects/${projectId}/tasks`
}

export function parseTaskPath(pathname: string): { projectId: string; taskId: string } | null {
  const match = /^\/projects\/([^/]+)\/tasks\/([^/]+)\/?$/.exec(pathname)
  return match ? { projectId: match[1], taskId: match[2] } : null
}
