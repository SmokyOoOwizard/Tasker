/** Shape of the `workspaceChanges` GraphQL subscription and its parser. */

export type ChangeAuthor = { key: string; name: string }

export type WorkspaceChange = {
  entity: string
  projectId: string | null
  id: string | null
  author: ChangeAuthor | null
}

/** The backend exposes the editor of a change since the subscription was added. Request it. */
export const workspaceChangesQuery =
  'subscription { workspaceChanges { entity projectId id author { key name } } }'

function text(value: unknown): string | null {
  return typeof value === 'string' ? value : null
}

export function parseWorkspaceChange(data: string): WorkspaceChange | null {
  let payload: unknown
  try {
    payload = JSON.parse(data)
  } catch {
    return null
  }
  const change = (payload as { data?: { workspaceChanges?: unknown } } | null)?.data?.workspaceChanges
  if (!change || typeof change !== 'object') return null
  const record = change as Record<string, unknown>
  const entity = text(record.entity)
  if (entity === null) return null
  const rawAuthor = record.author && typeof record.author === 'object' ? (record.author as Record<string, unknown>) : null
  const key = rawAuthor ? text(rawAuthor.key) : null
  const name = rawAuthor ? text(rawAuthor.name) : null
  const author = key !== null && name !== null ? { key, name } : null
  return {
    entity,
    projectId: text(record.projectId),
    id: text(record.id),
    author,
  }
}
