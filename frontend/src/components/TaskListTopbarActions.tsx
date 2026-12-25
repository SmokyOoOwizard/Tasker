import { useEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { useNavigate } from 'react-router'
import { useLoad } from '../hooks/useLoad'
import { loadProjectSettings } from '../reads'
import { useT } from '../i18n'
import { useCurrentProvider } from '../projects'
import { loadTaskView, saveTaskView } from '../taskViewState'
import { IconArrowUp, IconPlus } from './Icons'

type SortKey = { key: string; descending: boolean }
type TaskListView = 'groups' | 'flat' | 'tree'
const builtInSortKeys = ['status', 'type', 'title', 'created', 'updated', 'series'] as const

function cycleSort(current: SortKey[], key: string): SortKey[] {
  const index = current.findIndex((item) => item.key === key)
  if (index < 0) return [...current, { key, descending: false }]
  if (!current[index].descending) return current.map((item, i) => (i === index ? { ...item, descending: true } : item))
  return current.filter((item) => item.key !== key)
}

function TaskListTopbarActions({ projectId, base }: { projectId: string; base: string }) {
  const t = useT()
  const navigate = useNavigate()
  const provider = useCurrentProvider()
  const [saved] = useState(() => (provider ? loadTaskView(provider, projectId) : null))
  const [sort, setSort] = useState<SortKey[]>(saved?.sort ?? [])
  const [view, setView] = useState<TaskListView>(saved?.view ?? 'groups')
  const [sortOpen, setSortOpen] = useState(false)
  const [sortSearch, setSortSearch] = useState('')
  const [actionsRoot, setActionsRoot] = useState<HTMLElement | null>(null)
  const sortBoxRef = useRef<HTMLDivElement>(null)
  const settings = useLoad(() => loadProjectSettings(projectId), [projectId])
  const sortLocked = /\|\s*sort\b/i.test(saved?.query ?? '')
  const sortSearchText = sortSearch.trim().toLowerCase()
  const sortLabel = (key: string) =>
    (builtInSortKeys as readonly string[]).includes(key) ? t(`taskList.sort.${key}` as 'taskList.sort.status') : key
  const allSortKeys = [...builtInSortKeys, ...(settings.data?.fields.map((field) => field.name).filter((name) => /^[\p{L}\p{N}]+$/u.test(name)) ?? [])]
  const visibleSortKeys = allSortKeys.filter((key) => !sortSearchText || sortLabel(key).toLowerCase().includes(sortSearchText) || key.toLowerCase().includes(sortSearchText))

  useEffect(() => {
    // The topbar slot is owned by Layout and exists after its first commit.
    // oxlint-disable-next-line react/set-state-in-effect
    setActionsRoot(document.getElementById('app-topbar-actions'))
  }, [])

  useEffect(() => {
    if (!provider) return
    saveTaskView(provider, projectId, {
      queryInput: saved?.queryInput ?? '',
      query: saved?.query ?? '',
      sort,
      view,
      collapsedGroups: saved?.collapsedGroups ?? [],
      collapsedTree: saved?.collapsedTree ?? [],
    })
  }, [projectId, provider, saved, sort, view])

  useEffect(() => {
    if (!sortOpen) return
    const onPointerDown = (event: MouseEvent) => {
      if (sortBoxRef.current && !sortBoxRef.current.contains(event.target as Node)) setSortOpen(false)
    }
    document.addEventListener('mousedown', onPointerDown)
    return () => document.removeEventListener('mousedown', onPointerDown)
  }, [sortOpen])

  if (!actionsRoot) return null
  return createPortal(
    <div className="tasks-top-actions">
      <button type="button" className="tasks-action-button" onClick={() => navigate(`${base}/tasks?new=1`)}>
        <IconPlus />
        {t('taskCreate.action')}
      </button>
      <div className="tasks-sort-control" ref={sortBoxRef}>
        <button
          type="button"
          className={`tasks-action-button${sortOpen ? ' is-open' : ''}`}
          onClick={() => { setSortOpen((open) => !open); setSortSearch('') }}
          disabled={sortLocked}
          title={sortLocked ? t('taskList.querySortLocked') : t('taskList.sort')}
        >
          <IconArrowUp />
          {t('taskList.sort')}
        </button>
        {sortOpen && (
          <div className="tasks-sort-popover" role="dialog" aria-label={t('taskList.sort')}>
            <p className="tasks-sort-hint">{t('taskList.sort.hint')}</p>
            <input
              className="tasks-sort-search"
              value={sortSearch}
              onChange={(event) => setSortSearch(event.target.value)}
              placeholder={t('taskList.sort.search')}
              aria-label={t('taskList.sort.search')}
              autoFocus
            />
            <div className="tasks-sort-divider" />
            <div className="tasks-sort-options">
              {visibleSortKeys.map((key) => {
                const index = sort.findIndex((item) => item.key === key)
                const active = index >= 0
                return (
                  <button
                    key={key}
                    type="button"
                    className={`tasks-sort-option${active ? ' is-active' : ''}`}
                    onClick={() => setSort((current) => cycleSort(current, key))}
                  >
                    <span className="tasks-sort-option-icon" aria-hidden="true">{active ? (sort[index].descending ? '↓' : '↑') : null}</span>
                    <span>{sortLabel(key)}</span>
                    {active && sort.length > 1 && <span className="tasks-sort-option-index">{index + 1}</span>}
                  </button>
                )
              })}
            </div>
            {sort.length > 0 && (
              <button type="button" className="tasks-sort-reset" onClick={() => setSort([])}>
                {t('taskList.sort.reset')}
              </button>
            )}
          </div>
        )}
      </div>
      <div className="tasks-view-switch" role="group" aria-label={t('taskList.view')}>
        {(['groups', 'flat', 'tree'] as const).map((mode) => (
          <button
            key={mode}
            type="button"
            className={view === mode ? 'is-active' : undefined}
            aria-pressed={view === mode}
            onClick={() => setView(mode)}
          >
            {t(`taskList.view.${mode}`)}
          </button>
        ))}
      </div>
    </div>,
    actionsRoot,
  )
}

export default TaskListTopbarActions
