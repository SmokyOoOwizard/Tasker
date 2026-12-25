/**
 * Browser URLs are provider-agnostic: a live notification opens the same
 * unprefixed project route in local and server mode.
 */
export function liveTaskHref(projectId: string, taskId: string | null): string {
  if (!taskId) return '/'
  return `/projects/${encodeURIComponent(projectId)}/tasks/${encodeURIComponent(taskId)}`
}
