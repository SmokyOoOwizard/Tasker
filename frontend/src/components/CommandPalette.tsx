import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { useLocation, useNavigate } from 'react-router'
import { useSession } from '../auth'
import { useLoad } from '../hooks/useLoad'
import {
  setLanguagePreference,
  useLanguagePreference,
  useT,
  type LanguagePreference,
  type StringKey,
} from '../i18n'
import { loadFullProjectSettings, loadProjectHealth, searchTasks, type FullProjectSettings, type TaskSearchHit, type TaskSearchSnippet, type WorkspaceHealth } from '../reads'
import { useCommandTask } from '../commandTask'
import { getResolvedTheme, getThemePreference, setThemePreference } from '../theme'
import type { Board } from '../types'
import { projectSwitchTarget, rememberProject, useCurrentProvider, useProjectCatalog } from '../projects'
import {
  projectDisplayLabelMap,
  projectDisplayLabels,
  projectHref,
  projectIdentityKey,
  projectRoutePath,
  sameBasePath,
  type ProjectLabel,
} from '../projectCatalog'
import { loadTaskView, saveTaskView } from '../taskViewState'
import { isDesktop, workspaceBase } from '../workspace'
import { loadWorkspaceTabs, openWorkspaceBase, saveWorkspaceTabs, workspaceTabDestination, workspaceTitle } from '../workspaceTabs'
import StatusGlyph from './StatusGlyph'
import {
  IconAgent,
  IconAlert,
  IconBoards,
  IconEdit,
  IconFolder,
  IconPlus,
  IconSearch,
  IconSettings,
  IconShield,
  IconTasks,
  IconUser,
} from './Icons'
import '../styles/palette.css'

type PaletteItem = {
  key: string
  label: string
  detail?: string
  icon: ReactNode
  reference?: string
  keywords?: string
  shortcut?: string
  snippet?: TaskSearchSnippet | null
  disabled?: boolean
  to?: string
  run?: () => void
}

type PaletteSection = { key: string; title: string; items: PaletteItem[] }

type TaskListView = 'groups' | 'flat' | 'tree'

const languageLabels: Record<LanguagePreference, StringKey> = {
  system: 'web.language.system',
  ru: 'web.language.ru',
  en: 'web.language.en',
}

const listModes: { view: TaskListView; label: StringKey; shortcut: string; keywords: string }[] = [
  { view: 'groups', label: 'taskList.view.groups', shortcut: '⌥⌘1', keywords: 'groups group by status grouped' },
  { view: 'flat', label: 'taskList.view.flat', shortcut: '⌥⌘2', keywords: 'flat plain' },
  { view: 'tree', label: 'taskList.view.tree', shortcut: '⌥⌘3', keywords: 'tree hierarchy' },
]

function settingsPages(): { key: string; label: StringKey }[] {
  const pages: { key: string; label: StringKey }[] = [
    { key: 'statuses', label: 'settings.page.statuses' },
    { key: 'status-sets', label: 'settings.page.statusSets' },
    { key: 'task-types', label: 'settings.page.types' },
    { key: 'series', label: 'settings.page.series' },
    { key: 'link-types', label: 'settings.page.linkTypes' },
    { key: 'fields', label: 'settings.page.fields' },
    { key: 'enums', label: 'settings.page.enums' },
  ]
  if (!isDesktop) pages.push({ key: 'members', label: 'settings.page.members' })
  pages.push({ key: 'project', label: 'settings.page.project' })
  return pages
}

function normalizePaletteText(value: string): string {
  return value.toLocaleLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '')
}

function tokenScore(token: string, haystack: string): number {
  const index = haystack.indexOf(token)
  if (index >= 0) {
    const before = index === 0 ? '' : haystack[index - 1]
    const wordStart = before === '' || !/[\p{L}\p{N}]/u.test(before)
    return 100 - Math.min(index, 60) + (wordStart ? 40 : 0)
  }
  let position = 0
  for (const character of token) {
    const found = haystack.indexOf(character, position)
    if (found < 0) return 0
    position = found + 1
  }
  return 10
}

/** Native PaletteMatcher: word-start substrings score highest, subsequences lowest. */
function paletteScore(query: string, text: string): number {
  const tokens = normalizePaletteText(query).split(/\s+/).filter(Boolean)
  if (tokens.length === 0) return 1
  const haystack = normalizePaletteText(text)
  let total = 0
  for (const token of tokens) {
    const value = tokenScore(token, haystack)
    if (value === 0) return 0
    total += value
  }
  return total / tokens.length
}

function paletteText(item: PaletteItem): string {
  return [item.label, item.reference ?? '', item.keywords ?? '', item.detail ?? ''].join(' ')
}

function snippetParts(snippet: TaskSearchSnippet): { text: string; marked: boolean }[] {
  const marked = new Array<boolean>(snippet.text.length).fill(false)
  for (const range of snippet.ranges) {
    const from = Math.max(0, range.start)
    const to = Math.min(snippet.text.length, range.start + range.length)
    for (let index = from; index < to; index += 1) marked[index] = true
  }
  const parts: { text: string; marked: boolean }[] = []
  let start = 0
  for (let index = 1; index <= snippet.text.length; index += 1) {
    if (index === snippet.text.length || marked[index] !== marked[start]) {
      parts.push({ text: snippet.text.slice(start, index), marked: marked[start] })
      start = index
    }
  }
  return parts
}

function Snippet({ snippet }: { snippet: TaskSearchSnippet }) {
  return (
    <span className="palette-item-snippet">
      {snippetParts(snippet).map((part, index) =>
        part.marked ? <span className="palette-snippet-hit" key={index}>{part.text}</span> : <span key={index}>{part.text}</span>,
      )}
    </span>
  )
}

function CommandPalette({
  projectId,
  boards,
  onClose,
}: {
  projectId: string | null
  boards: Board[]
  onClose: () => void
}) {
  const t = useT()
  const navigate = useNavigate()
  const location = useLocation()
  const user = useSession()?.user
  const { data: catalog } = useProjectCatalog()
  const currentProvider = useCurrentProvider()
  const projectLabels = useMemo(
    () => (catalog ? projectDisplayLabelMap(projectDisplayLabels(catalog)) : new Map<string, ProjectLabel>()),
    [catalog],
  )
  const commandTask = useCommandTask()
  const languagePreference = useLanguagePreference()
  const [text, setText] = useState('')
  const [active, setActive] = useState(0)
  const [hits, setHits] = useState<TaskSearchHit[]>([])
  const [searching, setSearching] = useState(false)
  const [failed, setFailed] = useState(false)
  const inputRef = useRef<HTMLInputElement>(null)
  const resultsRef = useRef<HTMLDivElement>(null)

  const settings = useLoad<FullProjectSettings | null>(
    () => (projectId ? loadFullProjectSettings(projectId) : Promise.resolve(null)),
    [projectId],
  )
  const health = useLoad<WorkspaceHealth | null>(
    () => (projectId ? loadProjectHealth(projectId) : Promise.resolve(null)),
    [projectId],
  )

  useEffect(() => {
    inputRef.current?.focus()
  }, [])

  useEffect(() => {
    const needle = text.trim()
    if (!needle || !projectId) return
    let cancelled = false
    const timer = window.setTimeout(() => {
      if (cancelled) return
      setSearching(true)
      searchTasks(projectId, needle, 30)
        .then((rows) => {
          if (cancelled) return
          setHits(rows)
          setFailed(false)
        })
        .catch(() => {
          if (cancelled) return
          setFailed(true)
          setHits([])
        })
        .finally(() => {
          if (!cancelled) setSearching(false)
        })
    }, 180)
    return () => {
      cancelled = true
      window.clearTimeout(timer)
    }
  }, [text, projectId])

  const base = projectId ? `/projects/${projectId}` : ''
  const currentView: TaskListView | null = projectId ? (loadTaskView(workspaceBase, projectId)?.view ?? 'groups') : null
  const currentSeriesId = /^\/projects\/[^/]+\/series\/([^/]+)\/?$/.exec(location.pathname)?.[1] ?? null
  const commandTaskStatus = commandTask
    ? settings.data?.statuses.find((status) => status.id === commandTask.statusId)
    : undefined
  const commandTaskConflicted = Boolean(
    commandTask && health.data?.seriesHealth.numberConflicts.some((conflict) => conflict.taskIds.includes(commandTask.id)),
  )

  const commands: PaletteItem[] = []
  if (projectId) {
    commands.push(
      {
        key: 'create-task',
        label: t('taskCreate.action'),
        detail: t('palette.kindAction'),
        icon: <IconPlus />,
        keywords: 'create new task',
        shortcut: '⌘N',
        to: currentSeriesId ? `${base}/series/${currentSeriesId}?new=1` : `${base}/tasks?new=1`,
      },
      {
        key: 'create-board',
        label: t('palette.newBoard'),
        detail: t('palette.kindAction'),
        icon: <IconPlus />,
        keywords: 'create new board',
        shortcut: '⌥⌘N',
        to: `${base}/boards?new=1`,
      },
    )
    commands.push(
      {
        key: 'go:tasks',
        label: t('palette.goTo', t('section.tasks')),
        detail: t('palette.kindGo'),
        icon: <IconTasks />,
        keywords: 'tasks list',
        shortcut: '⌘1',
        to: `${base}/tasks`,
      },
      {
        key: 'go:boards',
        label: t('palette.goTo', t('section.boards')),
        detail: t('palette.kindGo'),
        icon: <IconBoards />,
        keywords: 'boards kanban',
        shortcut: '⌘2',
        to: `${base}/boards`,
      },
      {
        key: 'go:settings',
        label: t('palette.goTo', t('section.settings')),
        detail: t('palette.kindSettings'),
        icon: <IconSettings />,
        keywords: 'settings',
        shortcut: '⌘3',
        to: `${base}/settings/statuses`,
      },
      {
        key: 'go:problems',
        label: t('palette.goTo', t('admin.page.problems')),
        detail: t('palette.kindGo'),
        icon: <IconAlert />,
        keywords: 'problems health',
        to: `${base}/problems`,
      },
      {
        key: 'go:agents',
        label: t('palette.goTo', t('web.profile.tabAgents')),
        detail: t('palette.kindGo'),
        icon: <IconAgent />,
        keywords: 'agents',
        to: '/profile/agents',
      },
    )
    if (currentView) {
      for (const mode of listModes) {
        commands.push({
          key: `listMode:${mode.view}`,
          label: t('palette.listMode', t(mode.label)),
          detail: t('palette.kindView'),
          icon: <IconTasks />,
          keywords: `list view layout mode ${mode.keywords}`,
          shortcut: mode.shortcut,
          disabled: currentView === mode.view,
          run: () => {
            const current = loadTaskView(workspaceBase, projectId)
            saveTaskView(workspaceBase, projectId, {
              queryInput: current?.queryInput ?? '',
              query: current?.query ?? '',
              sort: current?.sort ?? [],
              view: mode.view,
              collapsedGroups: current?.collapsedGroups ?? [],
              collapsedTree: current?.collapsedTree ?? [],
            })
            window.dispatchEvent(new CustomEvent('tasker:list-mode', { detail: mode.view }))
            if (!location.pathname.startsWith(`${base}/tasks`) && !location.pathname.startsWith(`${base}/series/`)) navigate(`${base}/tasks`)
          },
        })
      }
    }
    for (const page of settingsPages()) {
      commands.push({
        key: `settings:${page.key}`,
        label: t('palette.settingsPage', t(page.label)),
        detail: t('palette.kindSettings'),
        icon: <IconSettings />,
        keywords: `settings ${page.key}`,
        to: `${base}/settings/${page.key}`,
      })
    }
    for (const board of boards) {
      commands.push(
        {
          key: `board:${board.id}`,
          label: t('palette.boardOpen', board.name),
          detail: t('palette.kindBoard'),
          icon: <IconBoards />,
          keywords: `board open kanban ${board.name}`,
          to: `${base}/boards?board=${board.id}`,
        },
        {
          key: `boardEdit:${board.id}`,
          label: t('palette.boardEdit', board.name),
          detail: t('palette.kindBoard'),
          icon: <IconEdit />,
          keywords: `board edit settings configure ${board.name}`,
          to: `${base}/boards?board=${board.id}&edit=${board.id}`,
        },
      )
    }
    for (const series of settings.data?.series ?? []) {
      commands.push({
        key: `series:${series.id}`,
        label: t('palette.series', series.prefix, series.name),
        detail: t('palette.kindSeries'),
        icon: <IconTasks />,
        keywords: `series ${series.prefix} ${series.name}`,
        to: `${base}/series/${series.id}`,
      })
    }
  }
  for (const project of catalog?.projects ?? []) {
    if (project.id === projectId && project.providerId === currentProvider?.id) continue
    const provider = catalog?.providers.find((item) => item.id === project.providerId)
    if (!provider) continue
    const label = projectLabels.get(projectIdentityKey(project.providerId, project.id))
    commands.push({
      key: `project:${project.providerId}:${project.id}`,
      label: t('palette.project', label?.label ?? project.name),
      detail: t('palette.kindProject'),
      icon: <IconFolder />,
      keywords: `project switch ${label?.fullPath ?? ''} ${label?.providerLabel ?? ''}`,
      run: () => {
        const target = projectSwitchTarget(location.pathname)
        rememberProject(project.id, project.providerId)
        if (sameBasePath(provider.basePath, workspaceBase)) {
          navigate(projectRoutePath(project.id, target))
        } else {
          window.location.assign(projectHref(provider, project.id, target))
        }
      },
    })
  }
  if (isDesktop) {
    const snapshot = `${location.pathname}${location.search}`
    const tabs = loadWorkspaceTabs(workspaceBase, snapshot)
    const bases = [...new Set([...tabs.tabs.map((tab) => tab.base), ...tabs.recents])]
      .filter((item) => item !== workspaceBase)
    for (const basePath of bases) {
      commands.push({
        key: `workspace:${basePath}`,
        label: t('palette.workspace', workspaceTitle(basePath)),
        detail: t('palette.kindWorkspace'),
        icon: <IconFolder />,
        keywords: `workspace ${basePath}`,
        run: () => {
          const current = loadWorkspaceTabs(workspaceBase, snapshot)
          const next = openWorkspaceBase(current, basePath, snapshot)
          if (!next) return
          saveWorkspaceTabs(next)
          window.location.assign(workspaceTabDestination(next, next.active))
        },
      })
    }
  }
  if (isDesktop || user?.isAdmin) {
    commands.push({
      key: 'go:admin',
      label: t('palette.goTo', t('section.admin')),
      detail: t('palette.kindSettings'),
      icon: <IconShield />,
      keywords: 'admin',
      shortcut: '⌘4',
      to: '/admin',
    })
  }
  commands.push({
    key: 'profile',
    label: t('palette.goTo', t('sidebar.profile')),
    detail: t('palette.kindGo'),
    icon: <IconUser />,
    keywords: 'profile user',
    to: '/profile',
  })

  if (commandTask) {
    commands.push(
      {
        key: 'task:taskStatus',
        label: t('task.changeStatus'),
        detail: t('palette.kindAction'),
        icon: <IconTasks />,
        keywords: 'task status change',
        shortcut: '⌥⌘S',
        run: () => window.dispatchEvent(new CustomEvent('tasker:task-action', { detail: 'status' })),
      },
      {
        key: 'task:taskLink',
        label: t('task.link'),
        detail: t('palette.kindAction'),
        icon: <IconTasks />,
        keywords: 'task link',
        shortcut: '⌘L',
        run: () => window.dispatchEvent(new CustomEvent('tasker:task-action', { detail: 'link' })),
      },
      {
        key: 'task:taskParent',
        label: t('task.setParent'),
        detail: t('palette.kindAction'),
        icon: <IconTasks />,
        keywords: 'task parent hierarchy',
        shortcut: '⌥⌘P',
        run: () => window.dispatchEvent(new CustomEvent('tasker:task-action', { detail: 'parent' })),
      },
      {
        key: 'task:taskCopyKey',
        label: t('task.copyKey'),
        detail: t('palette.kindAction'),
        icon: <IconTasks />,
        keywords: 'task copy key',
        shortcut: '⌥⌘C',
        run: () => window.dispatchEvent(new CustomEvent('tasker:task-action', { detail: 'copyKey' })),
      },
      {
        key: 'task:copyLink',
        label: t('web.task.copyLink'),
        detail: t('palette.kindAction'),
        icon: <IconTasks />,
        keywords: 'task copy link url',
        shortcut: '⇧⌘C',
        run: () => window.dispatchEvent(new CustomEvent('tasker:task-action', { detail: 'copyLink' })),
      },
    )
  }

  commands.push(
    {
      key: 'shortcuts',
      label: t('palette.shortcuts'),
      detail: t('palette.kindView'),
      icon: <span aria-hidden="true">?</span>,
      keywords: 'keyboard shortcuts hotkeys help',
      shortcut: '⌥⌘/',
      run: () => window.dispatchEvent(new Event('tasker:show-shortcuts')),
    },
    {
      key: 'theme-switch',
      label: t('palette.themeSwitch', t(getResolvedTheme() === 'dark' ? 'palette.themeLight' : 'palette.themeDark')),
      detail: t('palette.kindView'),
      icon: <span aria-hidden="true">◐</span>,
      keywords: 'theme dark light',
      run: () => setThemePreference(getResolvedTheme() === 'dark' ? 'light' : 'dark'),
    },
  )
  if (getThemePreference() !== 'system') {
    commands.push({
      key: 'theme-system',
      label: t('palette.themeSystem'),
      detail: t('palette.kindView'),
      icon: <span aria-hidden="true">◑</span>,
      keywords: 'theme system',
      run: () => setThemePreference('system'),
    })
  }
  if (projectId) {
    for (const option of ['system', 'ru', 'en'] as LanguagePreference[]) {
      if (option === languagePreference) continue
      commands.push({
        key: `language:${option}`,
        label: t('palette.language', t(languageLabels[option])),
        detail: t('palette.kindView'),
        icon: <span aria-hidden="true">文</span>,
        keywords: 'language',
        run: () => setLanguagePreference(option),
      })
    }
  }

  const normalized = text.trim().toLowerCase()
  const taskItems: PaletteItem[] = normalized
    ? hits.map((hit) => {
        const series = hit.task.seriesNumbers[0]
        const prefix = series ? settings.data?.series.find((item) => item.id === series.seriesId)?.prefix : undefined
        const reference = series && prefix ? `${prefix}-${series.number}` : `#${hit.task.id.slice(0, 8)}`
        const status = settings.data?.statuses.find((item) => item.id === hit.task.statusId)
        return {
          key: `task:${hit.task.id}`,
          label: hit.task.title,
          reference,
          detail: status?.name,
          icon: settings.data
            ? <StatusGlyph status={status} settings={settings.data} typeId={hit.task.typeId} size={14} />
            : <IconTasks />,
          snippet: hit.snippet ?? null,
          keywords: '',
          to: `${base}/tasks/${hit.task.id}`,
        }
      })
    : []

  const buildSections = (): PaletteSection[] => {
    if (!normalized) {
      if (commands.length === 0) return []
      return [{ key: 'commands', title: t('palette.commands'), items: commands }]
    }
    const matched = commands
      .map((item) => ({ item, score: paletteScore(normalized, paletteText(item)) / 140 }))
      .filter((entry) => entry.score > 0)
      .sort((left, right) => right.score - left.score)
    if (matched.length === 0 && taskItems.length === 0) return []
    const merged = [
      ...matched.map((entry) => ({ item: entry.item, score: entry.score })),
      ...taskItems.map((item, index) => ({ item, score: hits[index]?.score ?? 0 })),
    ].sort((left, right) => right.score - left.score)
    const title = taskItems.length === 0
      ? t('palette.commands')
      : matched.length === 0
        ? t('palette.tasks')
        : t('palette.commandsAndTasks')
    return [{ key: 'results', title, items: merged.map((entry) => entry.item) }]
  }
  const sections = buildSections()

  const flatItems = sections.flatMap((section) => section.items)
  const selected = flatItems[Math.min(active, Math.max(0, flatItems.length - 1))]

  useEffect(() => {
    const node = resultsRef.current?.querySelector('.palette-item.is-active')
    node?.scrollIntoView({ block: 'nearest' })
  }, [selected?.key])

  const pick = (item: PaletteItem | undefined) => {
    if (!item || item.disabled) return
    onClose()
    if (item.run) item.run()
    else if (item.to) navigate(item.to)
  }

  let itemIndex = 0
  return createPortal(
    <div className="palette-backdrop" onMouseDown={(event) => { if (event.target === event.currentTarget) onClose() }}>
      <div
        className="palette-panel"
        role="dialog"
        aria-modal="true"
        aria-label={t('palette.title')}
        onKeyDown={(event) => {
          if (event.key === 'Escape') {
            event.preventDefault()
            onClose()
          } else if (event.key === 'ArrowDown') {
            event.preventDefault()
            setActive((index) => Math.min(index + 1, Math.max(0, flatItems.length - 1)))
          } else if (event.key === 'ArrowUp') {
            event.preventDefault()
            setActive((index) => Math.max(0, index - 1))
          } else if (event.key === 'Enter') {
            event.preventDefault()
            pick(selected)
          }
        }}
      >
        <label className="palette-search">
          <IconSearch />
          <input
            ref={inputRef}
            value={text}
            onChange={(event) => {
              setText(event.target.value)
              setActive(0)
              setHits([])
              setFailed(false)
              if (!event.target.value.trim()) setSearching(false)
            }}
            placeholder={t('palette.placeholder')}
            aria-label={t('palette.title')}
            spellCheck={false}
          />
        </label>
        {commandTask && (
          <div className="palette-target">
            <StatusGlyph status={commandTaskStatus} settings={settings.data ?? undefined} typeId={commandTask.typeId} size={13} />
            <span className="palette-target-ref">{commandTask.reference}</span>
            <span className="palette-target-title" title={commandTask.title}>{commandTask.title}</span>
            {commandTaskStatus && <span className="palette-target-status">{commandTaskStatus.name}</span>}
            {commandTaskConflicted && (
              <span className="palette-target-conflict" title={t('palette.conflictBadge')}>
                <IconAlert />
                {t('palette.conflictBadge')}
              </span>
            )}
          </div>
        )}
        <div ref={resultsRef} className="palette-results" role="listbox" aria-label={t('palette.title')}>
          {sections.map((section) => (
            <div key={section.key} className="palette-section" role="group" aria-label={section.title}>
              <div className="palette-section-title">{section.title}</div>
              {section.items.map((item) => {
                const index = itemIndex++
                const isActive = item.key === selected?.key
                return (
                  <button
                    key={item.key}
                    type="button"
                    role="option"
                    aria-selected={isActive}
                    aria-disabled={item.disabled || undefined}
                    className={`palette-item${isActive ? ' is-active' : ''}${item.snippet ? ' has-snippet' : ''}${item.disabled ? ' is-disabled' : ''}`}
                    onMouseEnter={() => setActive(index)}
                    onClick={() => pick(item)}
                  >
                    <span className="palette-item-icon" aria-hidden="true">{item.icon}</span>
                    <span className="palette-item-main">
                      <span className="palette-item-line">
                        {item.reference && <span className="palette-item-ref">{item.reference}</span>}
                        <span className="palette-item-label">{item.label}</span>
                      </span>
                      {item.snippet && <Snippet snippet={item.snippet} />}
                    </span>
                    {item.detail && <span className="palette-item-detail">{item.detail}</span>}
                    {item.shortcut && <kbd className="palette-item-shortcut">{item.shortcut}</kbd>}
                  </button>
                )
              })}
            </div>
          ))}
          {searching && <div className="palette-message" role="status">{t('palette.searching')}</div>}
          {failed && <div className="palette-message is-error" role="alert">{t('palette.searchFailed')}</div>}
          {!searching && !failed && flatItems.length === 0 && <div className="palette-message">{t('palette.empty')}</div>}
        </div>
        <div className="palette-hint">{t('palette.hint')}</div>
      </div>
    </div>,
    document.body,
  )
}

export default CommandPalette
