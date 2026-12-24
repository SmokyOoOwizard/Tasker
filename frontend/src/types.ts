export type Page<T> = { totalCount: number; offset: number; limit: number; data: T[] }

export type Project = { id: string; name: string; createdAt: string; version: string }
export type ProjectStats = {
  tasks: number
  boards: number
  statuses: number
  statusSets: number
  taskTypes: number
  series: number
  linkTypes: number
}

export type Status = { id: string; projectId: string; name: string; color: string; description: string; icon: string; version: string }

export type StatusSet = { id: string; projectId: string; name: string; statusIds: string[]; version: string }

export type TaskTypeField = { fieldId: string; required: boolean }

export type TaskType = { id: string; projectId: string; name: string; description: string; statusSetId: string; fields: TaskTypeField[]; version: string }

export type FieldType = 'string' | 'int' | 'float' | 'bool' | 'date' | 'enum' | 'person'

export type FieldDefinition = { id: string; projectId: string; name: string; type: FieldType; multiple: boolean; enumId: string | null; version: string }

export type FieldEnumValue = { id: string; name: string }

export type FieldEnum = { id: string; projectId: string; name: string; values: FieldEnumValue[]; version: string }

export type LinkType = {
  id: string
  projectId: string
  name: string
  outwardName: string
  inwardName: string
  version: string
  allowCycles: boolean
  hierarchical: boolean
  isSymmetric: boolean
}

export type TaskFieldView = {
  fieldId: string
  name: string
  type: FieldType
  multiple: boolean
  enumId: string | null
  required: boolean
  source: 'type' | 'extra' | 'own'
  values: string[]
  texts: string[]
}

export type Task = {
  id: string
  projectId: string
  title: string
  description: string | null
  typeId: string
  statusId: string
  createdAt: string
  updatedAt: string
  version: string
}

export type TaskLinkView = {
  typeId: string
  typeName: string
  direction: 'outward' | 'inward'
  name: string
  task: { id: string; title: string; statusId: string; seriesNumbers: { seriesId: string; number: number }[] }
}

export type TaskComment = {
  id: string
  taskId: string
  parentId: string | null
  depth: number
  author: { id: string; name: string; kind: 'human' | 'agent' } | null
  body: string
  createdAt: string
  editedAt: string | null
  deleted: boolean
  mine: boolean
  version: string
}

export type TaskDetail = Task & {
  createdBy: string | null
  fieldViews: TaskFieldView[]
  seriesNumbers: TaskSeriesNumber[]
  linkViews: TaskLinkView[]
  linkCount: number
}

export type TaskSeriesNumber = { seriesId: string; number: number }

export type TaskFieldValue = {
  fieldId: string
  values: string[]
  own: { name: string; type: FieldType; required: boolean; multiple: boolean; enumId: string | null } | null
}

export type TaskListItem = Task & {
  seriesNumbers: TaskSeriesNumber[]
  fields: TaskFieldValue[]
  parentIds: string[]
  childCount: number
  descriptionLength?: number
  linksCount?: number
  depth?: number
  repeated?: boolean
  treeChildCount?: number
}

export type TaskRef = {
  id: string
  title: string
  seriesNumbers: TaskSeriesNumber[]
  parentIds: string[]
}

export type TaskTreePage = {
  totalCount: number
  topLevelCount: number
  offset: number
  limit: number
  data: TaskListItem[]
}

export type TaskQueryParam = { name: string; value: string }

export type TaskQueryIssue = {
  code: string
  message: string
  params: TaskQueryParam[]
  start: number
  end: number
}

export type TaskQuerySuggestion = {
  kind: 'property' | 'field' | 'link' | 'function' | 'operator' | 'value' | 'keyword'
  label: string
  insert: string
  start: number
  end: number
  caret: number
  detail: string | null
}

export type TaskQueryAnalysis = {
  valid: boolean
  hasSort: boolean
  errors: TaskQueryIssue[]
  suggestions: TaskQuerySuggestion[]
}

export type Series = { id: string; projectId: string; name: string; prefix: string; version: string }

export type BoardColumn = {
  id: string
  name: string
  statusIds: string[]
  dropStatuses: Record<string, string>
  query: string | null
}

export type Board = {
  id: string
  projectId: string
  name: string
  statusSetIds: string[]
  columns: BoardColumn[]
  version: string
}

export type LockKind = 'project' | 'task' | 'taskType' | 'status' | 'statusSet' | 'board' | 'series' | 'linkType' | 'field' | 'enum'

export type EditLock = { entity: LockKind; id: string; holder: string; mine: boolean; acquiredAt: string; expiresAt: string }

export type LockIndex = {
  byOther: (entity: LockKind, id: string) => EditLock | undefined
}

export type ProjectSettings = { statuses: Status[]; statusSets: StatusSet[]; taskTypes: TaskType[]; fields: FieldDefinition[]; enums: FieldEnum[] }

export type SettingsSectionProps = { base: string; settings: ProjectSettings; reload: () => void; locks: LockIndex }

export type AgentToken = {
  id: string
  agentId: string
  name: string
  prefix: string
  createdAt: string
  expiresAt: string | null
  lastUsedAt: string | null
  revokedAt: string | null
}

export type SeriesConflictPlanStep = {
  taskId: string
  taskTitle: string
  oldNumber: number
  newNumber: number
  keeperId: string
  keeperTitle: string
}

export type SeriesConflictPlan = { seriesId: string; token: string; steps: SeriesConflictPlanStep[] }
