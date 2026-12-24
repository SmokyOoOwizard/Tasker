import { createContext, useContext } from 'react'

export type TaskTrailEntry = { id: string; label: string }

export type TaskTrailValue = {
  trail: TaskTrailEntry[]
  registerLabel: (id: string, label: string) => void
  goBack: () => void
  jump: (index: number) => void
}

export const TaskTrailContext = createContext<TaskTrailValue | null>(null)

export function useTaskTrail(): TaskTrailValue {
  const value = useContext(TaskTrailContext)
  if (!value) throw new Error('useTaskTrail outside TaskTrailProvider')
  return value
}
