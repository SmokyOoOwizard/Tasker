import { api, apiGet, apiGetRoot, graphql, graphqlAll } from './api'
import type { User } from './auth'
import type { AgentToken, Board, EditLock, FieldDefinition, FieldEnum, LinkType, Page, Project, ProjectSettings, ProjectStats, Series, SeriesConflictPlan, Status, StatusSet, TaskComment, TaskDetail, TaskListItem, TaskQueryAnalysis, TaskRef, TaskTreePage, TaskType } from './types'
import { loadProjectCatalogWithFallback, legacyProjectProvider, type CatalogProject, type ProjectCatalog } from './projectCatalog'
import { fetchProjectCatalog } from './projectCatalogClient'
import { isLocalMode } from './runtime'
import { legacyWorkspaceBasePath } from './transport'

const projectFields = 'id name createdAt version'
const userFields = 'id username kind ownerId email isAdmin isAgent createdAt version rights { editTasks deleteTasks configureProject manageSeries }'
const statusFields = 'id projectId name color description icon version'
const statusSetFields = 'id projectId name statusIds version'
const taskTypeFields = 'id projectId name description statusSetId fields { fieldId required } version'
const fieldDefinitionFields = 'id projectId name type multiple enumId version'
const fieldEnumFields = 'id projectId name version values { id name }'
const linkTypeFields = 'id projectId name outwardName inwardName version allowCycles hierarchical isSymmetric'
const taskFields = 'id projectId title description typeId statusId createdAt updatedAt version'
const taskListFields = `${taskFields} seriesNumbers { seriesId number } fields { fieldId values own { name type required multiple enumId } } parentIds childCount`
const boardFields =
  'id projectId name statusSetIds version columns { id name statusIds query dropStatuses { statusSetId statusId } }'
const lockFields = 'entity id holder mine acquiredAt expiresAt'
const tokenFields = 'id agentId name prefix createdAt expiresAt lastUsedAt revokedAt'

export type LocalWhoami = {
  name: string
  configuredName: string | null
  systemName: string
  maxLength: number
}

export function loadLocalWhoami(): Promise<LocalWhoami> {
  return apiGet<LocalWhoami>('/whoami')
}

export function saveLocalWhoami(name: string): Promise<LocalWhoami> {
  return api<LocalWhoami>('/whoami', { method: 'PATCH', body: { name } })
}

export type LocalDaemonWorkspace = {
  path: string
  kind: string
  unsupported: string | null
  state: 'open' | 'opening' | 'failed' | null
  error: string | null
}

export type LocalDaemonState = {
  port: number
  serveWeb: boolean
  autostart: boolean
  autostartLoaded: boolean
  autostartManager: string
  workspaces: LocalDaemonWorkspace[]
  runtime: { pid: number; port: number; version: string; build: string } | null
}

export function loadLocalDaemon(): Promise<LocalDaemonState> {
  return apiGet<LocalDaemonState>('/local-daemon')
}

export function saveLocalDaemon(changes: { port?: number; serveWeb?: boolean }): Promise<LocalDaemonState> {
  return api<LocalDaemonState>('/local-daemon', { method: 'PATCH', body: changes })
}

export function addLocalDaemonWorkspace(path: string): Promise<{ added: boolean; path: string }> {
  return api<{ added: boolean; path: string }>('/local-daemon/workspaces', { method: 'POST', body: { path } })
}

export function removeLocalDaemonWorkspace(path: string): Promise<{ added: boolean; path: string }> {
  return api<{ added: boolean; path: string }>(`/local-daemon/workspaces?path=${encodeURIComponent(path)}`, { method: 'DELETE' })
}

export function saveLocalDaemonAutostart(enabled: boolean): Promise<{ accepted: boolean }> {
  return api<{ accepted: boolean }>('/local-daemon/autostart', { method: 'POST', body: { enabled } })
}

export function stopLocalDaemon(): Promise<{ accepted: boolean }> {
  return api<{ accepted: boolean }>('/local-daemon/stop', { method: 'POST' })
}

export function restartLocalDaemon(): Promise<{ accepted: boolean }> {
  return api<{ accepted: boolean }>('/local-daemon/restart', { method: 'POST' })
}

export type LocalMcp = {
  daemon: 'running' | 'starting' | 'stopped' | 'failed'
  port: number | null
  url: string | null
  workspace: string | null
  workspaceState: 'open' | 'opening' | 'failed' | null
  error: string | null
  agentHeader: string
  agentTokenHeader: string
}

type ProjectPage<K extends string, T> = { project: { [key in K]: Page<T> } | null }

function inProject<K extends string, T>(field: K, projectId: string, fields: string): Promise<T[]> {
  return graphqlAll<T, ProjectPage<K, T>>(
    `query($projectId: UUID!, $offset: Int, $limit: Int) { project(id: $projectId) { ${field}(offset: $offset, limit: $limit) { totalCount data { ${fields} } } } }`,
    { projectId },
    (data) => found(data.project, projectId)[field],
  )
}

function found<T>(value: T | null, projectId: string): T {
  if (!value) throw new Error(`Project ${projectId} not found`)
  return value
}

export async function loadMe(): Promise<User> {
  return (await graphql<{ me: User }>(`{ me { ${userFields} } }`)).me
}

export async function loadRegistrationOpen(): Promise<boolean> {
  return (await graphql<{ registration: { open: boolean } }>('{ registration { open } }', {}, { anonymous: true })).registration.open
}

/** The pre-provider workspace-scoped query, kept only as the rollout fallback. */
export function loadProjectsLegacy(): Promise<Project[]> {
  return graphqlAll<Project, { projects: Page<Project> }>(
    `query($offset: Int, $limit: Int) { projects(offset: $offset, limit: $limit) { totalCount data { ${projectFields} } } }`,
    {},
    (data) => data.projects,
  )
}

/**
 * Loads the global provider catalog from the server root. While the endpoint
 * is unavailable (an old server or a malformed response) falls back to the
 * old workspace-scoped projects query and wraps those projects in one
 * synthetic provider for the current URL scope.
 */
export function loadProjectCatalog(): Promise<ProjectCatalog> {
  return loadProjectCatalogWithFallback({
    fetchCatalog: () => fetchProjectCatalog(apiGetRoot),
    loadLegacy: loadProjectsLegacy,
    // An old `/w/<key>` bookmark still scopes the rollout fallback query.
    legacyProvider: () => legacyProjectProvider(legacyWorkspaceBasePath()),
  })
}

/** Every project of every provider. */
export async function loadProjects(): Promise<CatalogProject[]> {
  return (await loadProjectCatalog()).projects
}

export async function loadProjectStats(projectId: string): Promise<ProjectStats> {
  const data = await graphql<{ project: { stats: ProjectStats } | null }>(
    'query($projectId: UUID!) { project(id: $projectId) { stats { tasks boards statuses statusSets taskTypes series linkTypes } } }',
    { projectId },
  )
  return found(data.project, projectId).stats
}

export async function loadProjectSettings(projectId: string): Promise<ProjectSettings> {
  const [statuses, statusSets, taskTypes, fields, enums] = await Promise.all([
    inProject<'statuses', Status>('statuses', projectId, statusFields),
    loadStatusSets(projectId),
    inProject<'taskTypes', TaskType>('taskTypes', projectId, taskTypeFields),
    inProject<'fields', FieldDefinition>('fields', projectId, fieldDefinitionFields),
    loadFieldEnums(projectId),
  ])
  return { statuses, statusSets, taskTypes, fields, enums }
}

export function loadFieldEnums(projectId: string): Promise<FieldEnum[]> {
  return inProject<'enums', FieldEnum>('enums', projectId, fieldEnumFields)
}

export function loadLinkTypes(projectId: string): Promise<LinkType[]> {
  return inProject<'linkTypes', LinkType>('linkTypes', projectId, linkTypeFields)
}

export type FullProjectSettings = ProjectSettings & { linkTypes: LinkType[]; series: Series[] }

export async function loadFullProjectSettings(projectId: string): Promise<FullProjectSettings> {
  const [settings, linkTypes, series] = await Promise.all([
    loadProjectSettings(projectId),
    loadLinkTypes(projectId),
    loadSeries(projectId),
  ])
  return { ...settings, linkTypes, series }
}

export function loadStatusSets(projectId: string): Promise<StatusSet[]> {
  return inProject<'statusSets', StatusSet>('statusSets', projectId, statusSetFields)
}

export async function loadSeriesConflictPlan(projectId: string, seriesId: string): Promise<SeriesConflictPlan> {
  const data = await graphql<{ project: { seriesConflictPlan: SeriesConflictPlan | null } | null }>(
    `query($projectId: UUID!, $seriesId: UUID!) {
      project(id: $projectId) {
        seriesConflictPlan(seriesId: $seriesId) {
          seriesId token
          steps { taskId taskTitle oldNumber newNumber keeperId keeperTitle }
        }
      }
    }`,
    { projectId, seriesId },
  )
  const plan = found(data.project, projectId).seriesConflictPlan
  if (!plan) throw new Error('Series conflict plan is unavailable')
  return plan
}

export type TaskListRequest = {
  field?: string[]
  query?: string
  sort?: string
  statusIds?: string[]
  typeIds?: string[]
  seriesIds?: string[]
  search?: string
}

const taskListArgs = '$projectId: UUID!, $offset: Int, $limit: Int, $field: [String!], $query: String, $sort: String, $statusIds: [UUID!], $typeIds: [UUID!], $seriesIds: [UUID!], $search: String'
const taskListVariables = (projectId: string, offset: number, limit: number, request: TaskListRequest) => ({
  projectId,
  offset,
  limit,
  field: request.field?.length ? request.field : undefined,
  query: request.query || undefined,
  sort: request.sort || undefined,
  statusIds: request.statusIds?.length ? request.statusIds : undefined,
  typeIds: request.typeIds?.length ? request.typeIds : undefined,
  seriesIds: request.seriesIds?.length ? request.seriesIds : undefined,
  search: request.search || undefined,
})

export async function loadTasks(projectId: string, offset: number, limit: number, request: TaskListRequest = {}): Promise<Page<TaskListItem>> {
  const data = await graphql<{ project: { tasks: Page<TaskListItem> } | null }>(
    `query(${taskListArgs}) { project(id: $projectId) { tasks(field: $field, query: $query, sort: $sort, statusIds: $statusIds, typeIds: $typeIds, seriesIds: $seriesIds, search: $search, offset: $offset, limit: $limit) { totalCount offset limit data { ${taskListFields} } } } }`,
    taskListVariables(projectId, offset, limit, request),
  )
  return found(data.project, projectId).tasks
}

export async function loadTaskTree(projectId: string, offset: number, limit: number, request: TaskListRequest = {}): Promise<TaskTreePage> {
  const data = await graphql<{ project: { taskTree: TaskTreePage } | null }>(
    `query(${taskListArgs}) { project(id: $projectId) { taskTree(field: $field, query: $query, sort: $sort, statusIds: $statusIds, typeIds: $typeIds, seriesIds: $seriesIds, search: $search, offset: $offset, limit: $limit) { totalCount topLevelCount offset limit data { ${taskListFields} depth repeated treeChildCount } } } }`,
    taskListVariables(projectId, offset, limit, request),
  )
  return found(data.project, projectId).taskTree
}

export async function loadTaskQueryAnalysis(projectId: string, text: string, cursor?: number): Promise<TaskQueryAnalysis> {
  const data = await graphql<{ project: { taskQueryAnalysis: TaskQueryAnalysis } | null }>(
    `query($projectId: UUID!, $text: String!, $cursor: Int) { project(id: $projectId) { taskQueryAnalysis(text: $text, cursor: $cursor) { valid hasSort errors { code message params { name value } start end } suggestions { kind label insert start end caret detail } } } }`,
    { projectId, text, cursor },
  )
  return found(data.project, projectId).taskQueryAnalysis
}

export function loadSeries(projectId: string): Promise<Series[]> {
  return inProject<'seriesList', Series>('seriesList', projectId, 'id projectId name prefix version')
}

export async function loadColumnTasks(
  projectId: string,
  boardId: string,
  columnId: string,
  offset: number,
  limit: number,
  request: { query?: string; sort?: string } = {},
): Promise<Page<TaskListItem> | null> {
  const data = await graphql<{ project: { columnTasks: Page<TaskListItem> | null } | null }>(
    `query($projectId: UUID!, $boardId: UUID!, $columnId: UUID!, $offset: Int, $limit: Int, $query: String, $sort: String) { project(id: $projectId) { columnTasks(boardId: $boardId, columnId: $columnId, offset: $offset, limit: $limit, query: $query, sort: $sort) { totalCount offset limit data { ${taskListFields} } } } }`,
    { projectId, boardId, columnId, offset, limit, query: request.query || undefined, sort: request.sort || undefined },
  )
  return found(data.project, projectId).columnTasks
}

/** Titles, series and parent links of the board cards' parents, read in batches. */
export async function loadTaskAncestors(projectId: string, ids: string[]): Promise<TaskRef[]> {
  if (ids.length === 0) return []
  const ancestors: TaskRef[] = []
  for (let start = 0; start < ids.length; start += 1000) {
    const data = await graphql<{ project: { taskAncestors: TaskRef[] } | null }>(
      `query($projectId: UUID!, $ids: [UUID!]!) { project(id: $projectId) { taskAncestors(ids: $ids) {
        id title parentIds seriesNumbers { seriesId number }
      } } }`,
      { projectId, ids: ids.slice(start, start + 1000) },
    )
    ancestors.push(...found(data.project, projectId).taskAncestors)
  }
  return ancestors
}

export async function loadTaskDetail(projectId: string, taskId: string): Promise<TaskDetail | null> {
  const data = await graphql<{ project: { task: TaskDetail | null } | null }>(
    `query($projectId: UUID!, $taskId: UUID!) { project(id: $projectId) { task(id: $taskId) {
      id projectId title description typeId statusId createdBy createdAt updatedAt version
      fieldViews { fieldId name type multiple enumId required source values texts }
      seriesNumbers { seriesId number }
      linkCount
      linkViews { typeId typeName direction name task { id title statusId seriesNumbers { seriesId number } } }
    } } }`,
    { projectId, taskId },
  )
  return data.project?.task ?? null
}

export async function loadTaskComments(projectId: string, taskId: string): Promise<TaskComment[]> {
  const data = await graphql<{ project: { taskComments: TaskComment[] } | null }>(
    `query($projectId: UUID!, $taskId: UUID!) { project(id: $projectId) { taskComments(id: $taskId) {
      id taskId parentId depth body createdAt editedAt deleted mine version
      author { id name kind }
    } } }`,
    { projectId, taskId },
  )
  return found(data.project, projectId).taskComments
}

type BoardData = Omit<Board, 'columns'> & {
  columns: (Omit<Board['columns'][number], 'dropStatuses'> & { dropStatuses: { statusSetId: string; statusId: string }[] })[]
}

function fromBoardData(board: BoardData): Board {
  return {
    ...board,
    columns: board.columns.map((column) => ({
      ...column,
      dropStatuses: Object.fromEntries(column.dropStatuses.map((drop) => [drop.statusSetId, drop.statusId])),
    })),
  }
}

export async function loadBoards(projectId: string): Promise<Board[]> {
  const boards = await inProject<'boards', BoardData>('boards', projectId, boardFields)
  return boards.map(fromBoardData)
}

/** One board with its current version; used to re-read the latest version after a save conflict. */
export async function loadBoard(projectId: string, boardId: string): Promise<Board | null> {
  const data = await graphql<{ project: { board: BoardData | null } | null }>(
    `query($projectId: UUID!, $boardId: UUID!) { project(id: $projectId) { board(id: $boardId) { ${boardFields} } } }`,
    { projectId, boardId },
  )
  const board = found(data.project, projectId).board
  return board ? fromBoardData(board) : null
}

export function loadLocks(projectId: string): Promise<EditLock[]> {
  return inProject<'locks', EditLock>('locks', projectId, lockFields)
}

export function loadMembers(projectId: string): Promise<User[]> {
  return inProject<'members', User>('members', projectId, userFields)
}

/** People allowed in a Person field: project members on the server, all users locally. */
export async function loadPersonPeople(projectId: string): Promise<User[]> {
  return isLocalMode() ? loadUsers() : loadMembers(projectId)
}

export type WorkspaceProblem = { path: string; error: string }
export type SeriesHealth = {
  numberConflicts: { seriesId: string; number: number; taskIds: string[] }[]
  prefixConflicts: { prefix: string; seriesIds: string[] }[]
  tasksWithInvalidSeries: number
  unreadableSeriesFiles: number
  needsAttention: boolean
}
export type SeriesStat = { count: number; maxNumber: number }

/** Per-series task counts and highest number, read from the series numbers of every task. */
export async function loadSeriesStats(projectId: string, seriesIds: string[]): Promise<Record<string, SeriesStat>> {
  const stats: Record<string, SeriesStat> = Object.fromEntries(seriesIds.map((id) => [id, { count: 0, maxNumber: 0 }]))
  if (seriesIds.length === 0) return stats

  const limit = 200
  const cap = 20_000
  let offset = 0
  while (offset < cap) {
    const data = await graphql<{
      project: { tasks: Page<{ id: string; seriesNumbers: { seriesId: string; number: number }[] }> } | null
    }>(
      `query($projectId: UUID!, $seriesIds: [UUID!], $offset: Int, $limit: Int) {
        project(id: $projectId) {
          tasks(seriesIds: $seriesIds, offset: $offset, limit: $limit, descriptionLength: 0) {
            totalCount
            data { id seriesNumbers { seriesId number } }
          }
        }
      }`,
      { projectId, seriesIds, offset, limit },
    )
    const page = found(data.project, projectId).tasks
    for (const task of page.data) {
      for (const number of task.seriesNumbers) {
        const stat = stats[number.seriesId]
        if (!stat) continue
        stat.count += 1
        stat.maxNumber = Math.max(stat.maxNumber, number.number)
      }
    }
    offset += page.data.length
    if (page.data.length === 0 || offset >= page.totalCount) break
  }
  return stats
}
export type LinkHealth = {
  tasksWithInvalidLinks: number
  unreadableFiles: number
  cycles: { typeId: string; typeName: string; path: { id: string; title: string; seriesNumbers: { seriesId: string; number: number }[] }[] }[]
  needsAttention: boolean
}
export type WorkspaceHealth = {
  projectName: string
  seriesPrefixes: Record<string, string>
  workspaceProblems: WorkspaceProblem[]
  seriesHealth: SeriesHealth
  linkHealth: LinkHealth
}

export async function loadWorkspaceHealth(projectId: string): Promise<WorkspaceHealth> {
  const data = await graphql<{
    workspaceProblems: Page<WorkspaceProblem>
    project: {
      name: string
      seriesList: Page<Series>
      seriesHealth: SeriesHealth
      linkHealth: LinkHealth
    } | null
  }>(
    `query($projectId: UUID!) {
      workspaceProblems(offset: 0, limit: 200) { totalCount data { path error } }
      project(id: $projectId) {
        name
        seriesList(offset: 0, limit: 200) { totalCount data { id prefix } }
        seriesHealth {
          numberConflicts { seriesId number taskIds }
          prefixConflicts { prefix seriesIds }
          tasksWithInvalidSeries unreadableSeriesFiles needsAttention
        }
        linkHealth {
          tasksWithInvalidLinks unreadableFiles needsAttention
          cycles { typeId typeName path { id title seriesNumbers { seriesId number } } }
        }
      }
    }`,
    { projectId },
  )
  const project = found(data.project, projectId)
  return {
    projectName: project.name,
    seriesPrefixes: Object.fromEntries(project.seriesList.data.map((series) => [series.id, series.prefix])),
    workspaceProblems: data.workspaceProblems.data,
    seriesHealth: project.seriesHealth,
    linkHealth: project.linkHealth,
  }
}

export async function loadProjectHealth(projectId: string): Promise<WorkspaceHealth> {
  const data = await graphql<{
    project: {
      name: string
      seriesList: Page<Series>
      seriesHealth: SeriesHealth
      linkHealth: LinkHealth
    } | null
  }>(
    `query($projectId: UUID!) {
      project(id: $projectId) {
        name
        seriesList(offset: 0, limit: 200) { totalCount data { id prefix } }
        seriesHealth {
          numberConflicts { seriesId number taskIds }
          prefixConflicts { prefix seriesIds }
          tasksWithInvalidSeries unreadableSeriesFiles needsAttention
        }
        linkHealth {
          tasksWithInvalidLinks unreadableFiles needsAttention
          cycles { typeId typeName path { id title seriesNumbers { seriesId number } } }
        }
      }
    }`,
    { projectId },
  )
  const project = found(data.project, projectId)
  return {
    projectName: project.name,
    seriesPrefixes: Object.fromEntries(project.seriesList.data.map((series) => [series.id, series.prefix])),
    workspaceProblems: [],
    seriesHealth: project.seriesHealth,
    linkHealth: project.linkHealth,
  }
}

export function workspaceProblemCount(health: WorkspaceHealth): number {
  return (
    health.workspaceProblems.length +
    health.seriesHealth.numberConflicts.length +
    health.seriesHealth.prefixConflicts.length +
    (health.seriesHealth.tasksWithInvalidSeries > 0 ? 1 : 0) +
    (health.seriesHealth.unreadableSeriesFiles > 0 ? 1 : 0) +
    (health.linkHealth.tasksWithInvalidLinks > 0 ? 1 : 0) +
    (health.linkHealth.unreadableFiles > 0 ? 1 : 0) +
    health.linkHealth.cycles.length
  )
}

export function loadUsers(): Promise<User[]> {
  return graphqlAll<User, { users: Page<User> }>(
    `query($offset: Int, $limit: Int) { users(offset: $offset, limit: $limit) { totalCount data { ${userFields} } } }`,
    {},
    (data) => data.users,
  )
}

export function loadAgents(): Promise<User[]> {
  return graphqlAll<User, { agents: Page<User> }>(
    `query($offset: Int, $limit: Int) { agents(offset: $offset, limit: $limit) { totalCount data { ${userFields} } } }`,
    {},
    (data) => data.agents,
  )
}

export function loadAgentTokens(agentId: string): Promise<AgentToken[]> {
  return graphqlAll<AgentToken, { agentTokens: Page<AgentToken> | null }>(
    `query($agentId: UUID!, $offset: Int, $limit: Int) { agentTokens(agentId: $agentId, offset: $offset, limit: $limit) { totalCount data { ${tokenFields} } } }`,
    { agentId },
    (data) => {
      if (!data.agentTokens) throw new Error(`Agent ${agentId} not found`)
      return data.agentTokens
    },
  )
}

export async function loadWorkspaceMcp(): Promise<LocalMcp> {
  return (
    await graphql<{ workspaceMcp: LocalMcp }>('{ workspaceMcp { daemon port url workspace workspaceState error agentHeader agentTokenHeader } }')
  ).workspaceMcp
}

export type TaskReferenceTarget = {
  id: string
  title: string
  statusId: string
  typeId: string
  seriesNumbers: { seriesId: string; number: number }[]
}

export type TaskSearchSnippet = { text: string; ranges: { start: number; length: number }[] }

export type TaskSearchHit = {
  task: TaskReferenceTarget
  score: number
  snippet?: TaskSearchSnippet | null
}

/**
 * Resolves task references (for example `TSK-42`) through the project's native
 * `resolveTasks` query. References are batched into aliased fields; several
 * tasks per reference are possible after a series number conflict.
 */
export async function resolveTaskReferences(projectId: string, references: readonly string[]): Promise<Map<string, TaskReferenceTarget[]>> {
  const unique = Array.from(new Set(references))
  const results = new Map<string, TaskReferenceTarget[]>()
  const batchSize = 50
  for (let start = 0; start < unique.length; start += batchSize) {
    const batch = unique.slice(start, start + batchSize)
    const definitions = ['$projectId: UUID!', ...batch.map((_, index) => `$ref${index}: String!`)].join(', ')
    const fields = batch.map((_, index) => `ref${index}: resolveTasks(ref: $ref${index}) { id title statusId typeId seriesNumbers { seriesId number } }`).join(' ')
    const variables: Record<string, string> = { projectId }
    batch.forEach((reference, index) => { variables[`ref${index}`] = reference })
    const data = await graphql<{ project: Record<string, TaskReferenceTarget[]> | null }>(
      `query(${definitions}) { project(id: $projectId) { ${fields} } }`,
      variables,
    )
    const project = found(data.project, projectId)
    batch.forEach((reference, index) => results.set(reference, project[`ref${index}`] ?? []))
  }
  return results
}

export async function searchTasks(projectId: string, query: string, limit = 20): Promise<TaskSearchHit[]> {
  const data = await graphql<{ project: { taskSearch: TaskSearchHit[] } | null }>(
    `query($projectId: UUID!, $query: String!, $limit: Int) {
      project(id: $projectId) {
        taskSearch(query: $query, limit: $limit) {
          score
          snippet { text ranges { start length } }
          task { id title statusId typeId seriesNumbers { seriesId number } }
        }
      }
    }`,
    { projectId, query, limit },
  )
  return found(data.project, projectId).taskSearch
}
