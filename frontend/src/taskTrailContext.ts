import { createContext, useContext } from 'react'
import type { TaskOrigin } from './taskOrigin'

export type TaskTrailEntry = { id: string; label: string }

export type TaskTrailValue = {
  trail: TaskTrailEntry[]
  registerLabel: (id: string, label: string) => void
  goBack: () => void
  jump: (index: number) => void
  origin: TaskOrigin | null
  /** Query string for task links that must keep the current origin. */
  taskSearch: string
}

export const TaskTrailContext = createContext<TaskTrailValue | null>(null)

export function useTaskTrail(): TaskTrailValue {
  const value = useContext(TaskTrailContext)
  if (!value) throw new Error('useTaskTrail outside TaskTrailProvider')
  return value
}
