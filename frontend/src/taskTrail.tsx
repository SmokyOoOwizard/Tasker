import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react'
import { useLocation, useNavigationType, useNavigate } from 'react-router'
import { TaskTrailContext, type TaskTrailEntry } from './taskTrailContext'

function parseTaskPath(pathname: string): { projectId: string; taskId: string } | null {
  const match = /^\/projects\/([^/]+)\/tasks\/([^/]+)\/?$/.exec(pathname)
  return match ? { projectId: match[1], taskId: match[2] } : null
}

function sameTrail(left: TaskTrailEntry[], right: TaskTrailEntry[]): boolean {
  return left.length === right.length && left.every((entry, index) => entry.id === right[index].id && entry.label === right[index].label)
}

/**
 * Mirrors the native TaskNavigator card history for the task page breadcrumb
 * and Escape. A browser back (POP) walks back through the visited task trail;
 * entering a task from the list starts a fresh trail, and leaving it clears it.
 */
export function TaskTrailProvider({ children }: { children: ReactNode }) {
  const location = useLocation()
  const navigationType = useNavigationType()
  const navigate = useNavigate()
  const [trail, setTrail] = useState<TaskTrailEntry[]>([])
  const labelsRef = useRef<Record<string, string>>({})
  const stateRef = useRef<{ projectId: string | null; taskId: string | null; trail: TaskTrailEntry[] }>({
    projectId: null,
    taskId: null,
    trail: [],
  })
  const pendingTrailRef = useRef<TaskTrailEntry[] | null>(null)

  useEffect(() => {
    const current = parseTaskPath(location.pathname)
    const previous = stateRef.current
    const projectId = current?.projectId ?? null
    const taskId = current?.taskId ?? null
    let next: TaskTrailEntry[]
    if (pendingTrailRef.current) {
      next = pendingTrailRef.current
      pendingTrailRef.current = null
    } else if (!taskId || previous.projectId !== projectId) {
      next = []
    } else if (previous.taskId === taskId) {
      next = previous.trail
    } else if (!previous.taskId) {
      next = []
    } else {
      const previousEntry = { id: previous.taskId, label: labelsRef.current[previous.taskId] ?? '…' }
      if (navigationType === 'POP') {
        const index = previous.trail.findIndex((entry) => entry.id === taskId)
        next = index >= 0 ? previous.trail.slice(0, index) : [...previous.trail, previousEntry]
      } else {
        next = [...previous.trail, previousEntry]
      }
    }
    stateRef.current = { projectId, taskId, trail: next }
    if (!sameTrail(next, previous.trail)) setTrail(next)
  }, [location.pathname, navigationType])

  const registerLabel = useCallback((id: string, label: string) => {
    if (!label || labelsRef.current[id] === label) return
    labelsRef.current[id] = label
    const update = (entry: TaskTrailEntry) => (entry.id === id && entry.label !== label ? { ...entry, label } : entry)
    stateRef.current = { ...stateRef.current, trail: stateRef.current.trail.map(update) }
    setTrail((previous) =>
      previous.some((entry) => entry.id === id && entry.label !== label) ? previous.map(update) : previous,
    )
  }, [])

  const goBack = useCallback(() => {
    const state = stateRef.current
    if (!state.projectId || !state.taskId) return
    const previous = state.trail[state.trail.length - 1]
    if (previous) {
      pendingTrailRef.current = state.trail.slice(0, -1)
      navigate(`/projects/${state.projectId}/tasks/${previous.id}`)
    } else {
      navigate(`/projects/${state.projectId}/tasks`)
    }
  }, [navigate])

  const jump = useCallback((index: number) => {
    const state = stateRef.current
    if (!state.projectId) return
    const target = state.trail[index]
    if (!target) return
    pendingTrailRef.current = state.trail.slice(0, index)
    navigate(`/projects/${state.projectId}/tasks/${target.id}`)
  }, [navigate])

  return (
    <TaskTrailContext.Provider value={{ trail, registerLabel, goBack, jump }}>
      {children}
    </TaskTrailContext.Provider>
  )
}
