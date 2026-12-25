import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react'
import { useLocation, useNavigationType, useNavigate } from 'react-router'
import { TaskTrailContext, type TaskTrailEntry } from './taskTrailContext'
import {
  originRoot,
  originSearch,
  parseTaskOrigin,
  parseTaskPath,
  sameTaskOrigin,
  taskRoute,
  type TaskOrigin,
} from './taskOrigin'
import { clearTaskTrail, loadTaskTrail, saveTaskTrail } from './taskNavigationState'
import { useCurrentProvider } from './projects'

function sameTrail(left: TaskTrailEntry[], right: TaskTrailEntry[]): boolean {
  return left.length === right.length && left.every((entry, index) => entry.id === right[index].id && entry.label === right[index].label)
}

type TrailState = {
  projectId: string | null
  taskId: string | null
  trail: TaskTrailEntry[]
  origin: TaskOrigin | null
}

/**
 * Mirrors the native TaskNavigator card history for the task page breadcrumb
 * and Escape. A browser back (POP) walks back through the visited task trail;
 * entering a task from the list starts a fresh trail, and leaving it clears it.
 *
 * The origin ("opened from boards") travels with the trail, so Back, Escape,
 * the breadcrumb root and history jumps all return to the same board. The
 * trail is persisted per workspace/project to survive a reload.
 */
export function TaskTrailProvider({ children }: { children: ReactNode }) {
  const location = useLocation()
  const navigationType = useNavigationType()
  const navigate = useNavigate()
  const provider = useCurrentProvider()
  const current = parseTaskPath(location.pathname)
  const initialOrigin = parseTaskOrigin(location.search)
  const [restored] = useState(() => {
    if (!current || !provider) return null
    const saved = loadTaskTrail(provider, current.projectId)
    if (!saved || saved.taskId !== current.taskId) return null
    if (!sameTaskOrigin(saved.origin, initialOrigin)) return null
    return saved
  })
  const [trail, setTrail] = useState<TaskTrailEntry[]>(() => restored?.trail ?? [])
  const [origin, setOrigin] = useState<TaskOrigin | null>(() => initialOrigin ?? restored?.origin ?? null)
  const labelsRef = useRef<Record<string, string>>(
    Object.fromEntries((restored?.trail ?? []).map((entry) => [entry.id, entry.label])),
  )
  const stateRef = useRef<TrailState>({
    projectId: current?.projectId ?? null,
    taskId: current?.taskId ?? null,
    trail: restored?.trail ?? [],
    origin: initialOrigin ?? restored?.origin ?? null,
  })
  const pendingTrailRef = useRef<TaskTrailEntry[] | null>(null)

  useEffect(() => {
    const currentPath = parseTaskPath(location.pathname)
    const previous = stateRef.current
    const projectId = currentPath?.projectId ?? null
    const taskId = currentPath?.taskId ?? null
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

    // A task link can drop the origin query; staying inside the task page keeps
    // the origin it was opened with. Entering from anywhere else starts clean.
    const parsedOrigin = parseTaskOrigin(location.search)
    let nextOrigin: TaskOrigin | null
    if (!taskId) nextOrigin = null
    else if (parsedOrigin) nextOrigin = parsedOrigin
    else if (previous.projectId === projectId && previous.taskId !== null) nextOrigin = previous.origin
    else nextOrigin = null

    stateRef.current = { projectId, taskId, trail: next, origin: nextOrigin }
    if (!sameTrail(next, previous.trail)) setTrail(next)
    if (!sameTaskOrigin(nextOrigin, previous.origin)) setOrigin(nextOrigin)
    if (provider) {
      if (previous.projectId && previous.projectId !== projectId) {
        clearTaskTrail(provider, previous.projectId)
      }
      if (taskId && projectId) {
        saveTaskTrail(provider, projectId, { taskId, trail: next, origin: nextOrigin })
      } else if (previous.taskId && previous.projectId) {
        clearTaskTrail(provider, previous.projectId)
      }
    }
  }, [location.pathname, location.search, navigationType, provider])

  const registerLabel = useCallback((id: string, label: string) => {
    if (!label || labelsRef.current[id] === label) return
    labelsRef.current[id] = label
    const update = (entry: TaskTrailEntry) => (entry.id === id && entry.label !== label ? { ...entry, label } : entry)
    const state = stateRef.current
    const nextTrail = state.trail.map(update)
    stateRef.current = { ...state, trail: nextTrail }
    setTrail((previous) =>
      previous.some((entry) => entry.id === id && entry.label !== label) ? previous.map(update) : previous,
    )
    if (provider && state.projectId && state.taskId) {
      saveTaskTrail(provider, state.projectId, { taskId: state.taskId, trail: nextTrail, origin: state.origin })
    }
  }, [provider])

  const goBack = useCallback(() => {
    const state = stateRef.current
    if (!state.projectId || !state.taskId) return
    const previous = state.trail[state.trail.length - 1]
    if (previous) {
      pendingTrailRef.current = state.trail.slice(0, -1)
      navigate(taskRoute(state.projectId, previous.id, state.origin))
    } else {
      navigate(originRoot(state.projectId, state.origin))
    }
  }, [navigate])

  const jump = useCallback((index: number) => {
    const state = stateRef.current
    if (!state.projectId) return
    const target = state.trail[index]
    if (!target) return
    pendingTrailRef.current = state.trail.slice(0, index)
    navigate(taskRoute(state.projectId, target.id, state.origin))
  }, [navigate])

  return (
    <TaskTrailContext.Provider value={{ trail, registerLabel, goBack, jump, origin, taskSearch: originSearch(origin) }}>
      {children}
    </TaskTrailContext.Provider>
  )
}
