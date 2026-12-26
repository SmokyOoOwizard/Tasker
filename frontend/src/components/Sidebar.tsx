import { useEffect, useRef, useState } from 'react'
import { Link, NavLink, useLocation, useNavigate } from 'react-router'
import { signOut, useSession } from '../auth'
import { setLanguagePreference, useLanguage, useLanguagePreference, useT, type LanguagePreference, type StringKey } from '../i18n'
import { useCurrentProvider, useCurrentProjectId } from '../projects'
import type { ProjectProvider } from '../projectCatalog'
import { useLoad } from '../hooks/useLoad'
import { loadBoards, loadProjectStats, loadWorkspaceHealth, loadWorkspaceMcp, workspaceProblemCount } from '../reads'
import { useIsLocalMode } from '../runtime'
import { toggleSidebar } from '../sidebarState'
import { loadTaskView, saveTaskView } from '../taskViewState'
import { parseTaskOrigin, parseTaskPath } from '../taskOrigin'
import Avatar from './Avatar'
import CommandPalette from './CommandPalette'
import SelectMenu from './SelectMenu'
import ProjectSwitcher from './ProjectSwitcher'
import ShortcutsDialog from './ShortcutsDialog'
import { IconAgent, IconAlert, IconBoards, IconLogout, IconPlus, IconSearch, IconSettings, IconShield, IconTasks } from './Icons'
import '../styles/sidebar.css'

const closeDelayMs = 150
const listModes: Record<string, 'groups' | 'flat' | 'tree'> = { '1': 'groups', '2': 'flat', '3': 'tree' }

// The native list-mode commands only change the current task list view; they
// do not close the task card. Persist the choice so TasksPage picks it up when
// it is mounted (or on its next mount) and notify the mounted list.
function rememberListView(provider: ProjectProvider, projectId: string, mode: 'groups' | 'flat' | 'tree') {
  const current = loadTaskView(provider, projectId)
  saveTaskView(provider, projectId, {
    queryInput: current?.queryInput ?? '',
    query: current?.query ?? '',
    sort: current?.sort ?? [],
    view: mode,
    collapsedGroups: current?.collapsedGroups ?? [],
    collapsedTree: current?.collapsedTree ?? [],
  })
}
const languageLabels: Record<LanguagePreference, StringKey> = {
  system: 'web.language.system',
  ru: 'web.language.ru',
  en: 'web.language.en',
}

function Sidebar() {
  const t = useT()
  const language = useLanguage()
  const languagePreference = useLanguagePreference()
  const user = useSession()?.user
  const navigate = useNavigate()
  const location = useLocation()
  const projectId = useCurrentProjectId()
  const provider = useCurrentProvider()
  const localMode = useIsLocalMode()
  const base = projectId ? `/projects/${projectId}` : ''
  const taskOrigin = parseTaskPath(location.pathname) ? parseTaskOrigin(location.search) : null
  const boardTask = taskOrigin?.section === 'boards'
  const onBoards = Boolean(projectId && (location.pathname.startsWith(`${base}/boards`) || boardTask))
  const onSeries = Boolean(projectId && location.pathname.startsWith(`${base}/series/`))
  const onTaskList = Boolean(projectId && ((location.pathname.startsWith(`${base}/tasks`) && !boardTask) || onSeries))
  const currentBoardId = new URLSearchParams(location.search).get('board')

  const stats = useLoad(() => projectId ? loadProjectStats(projectId) : Promise.resolve(null), [projectId])
  const boards = useLoad(() => projectId ? loadBoards(projectId) : Promise.resolve([]), [projectId])
  const health = useLoad(() => projectId ? loadWorkspaceHealth(projectId) : Promise.resolve(null), [projectId])
  const mcp = useLoad(() => localMode ? loadWorkspaceMcp() : Promise.resolve(null), [localMode])
  const boardList = boards.data ?? []
  const activeBoardId = currentBoardId ?? boardList[0]?.id
  const problemCount = health.data ? workspaceProblemCount(health.data) : 0

  const [paletteOpen, setPaletteOpen] = useState(false)
  const [shortcutsOpen, setShortcutsOpen] = useState(false)
  const [logoutOpen, setLogoutOpen] = useState(false)
  const closeTimer = useRef<number | null>(null)

  const cancelClose = () => {
    if (closeTimer.current !== null) {
      window.clearTimeout(closeTimer.current)
      closeTimer.current = null
    }
  }

  const openNow = () => {
    cancelClose()
    setLogoutOpen(true)
  }

  const scheduleClose = () => {
    cancelClose()
    closeTimer.current = window.setTimeout(() => {
      setLogoutOpen(false)
      closeTimer.current = null
    }, closeDelayMs)
  }

  useEffect(() => cancelClose, [])

  useEffect(() => {
    const openShortcuts = () => setShortcutsOpen(true)
    const onKeyDown = (event: KeyboardEvent) => {
      const mod = event.metaKey || event.ctrlKey
      if (mod && !event.altKey && !event.shiftKey && event.key.toLowerCase() === 'k') {
        event.preventDefault()
        setPaletteOpen(true)
        return
      }
      if (projectId && mod && !event.altKey && !event.shiftKey && ['1', '2', '3'].includes(event.key)) {
        event.preventDefault()
        navigate(event.key === '1' ? `${base}/tasks` : event.key === '2' ? `${base}/boards` : `${base}/settings/statuses`)
        return
      }
      // Native AppSection gives Admin shortcut 4 and keeps .go global: on a
      // local desktop the admin panel is always available (also without the
      // sidebar); on a server it exists only for administrators.
      if (mod && !event.altKey && !event.shiftKey && event.key === '4' && (localMode || user?.isAdmin)) {
        event.preventDefault()
        navigate('/admin')
        return
      }
      if (mod && !event.altKey && !event.shiftKey && (event.key === '0' || event.key === '\\' || event.code === 'Backslash')) {
        event.preventDefault()
        toggleSidebar()
        return
      }
      if (projectId && mod && event.altKey && !event.shiftKey && ['1', '2', '3'].includes(event.key)) {
        event.preventDefault()
        const mode = listModes[event.key]
        if (provider) rememberListView(provider, projectId, mode)
        window.dispatchEvent(new CustomEvent('tasker:list-mode', { detail: mode }))
        if (!location.pathname.startsWith(`${base}/tasks`) && !location.pathname.startsWith(`${base}/series/`)) navigate(`${base}/tasks`)
        return
      }
      if (projectId && mod && !event.altKey && !event.shiftKey && event.key.toLowerCase() === 'n') {
        event.preventDefault()
        navigate(location.pathname.startsWith(`${base}/series/`) ? `${location.pathname}?new=1` : `${base}/tasks?new=1`)
        return
      }
      if (projectId && mod && event.altKey && !event.shiftKey && event.key.toLowerCase() === 'n') {
        event.preventDefault()
        navigate(`${base}/boards?new=1`)
        return
      }
      if (mod && event.altKey && event.code === 'Slash') {
        event.preventDefault()
        setShortcutsOpen(true)
        return
      }
      if (!event.altKey && event.key === '?') {
        const target = event.target as HTMLElement | null
        if (!mod && target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT' || target.isContentEditable)) return
        event.preventDefault()
        setShortcutsOpen(true)
      }
    }
    window.addEventListener('tasker:show-shortcuts', openShortcuts)
    window.addEventListener('keydown', onKeyDown)
    return () => {
      window.removeEventListener('tasker:show-shortcuts', openShortcuts)
      window.removeEventListener('keydown', onKeyDown)
    }
  }, [projectId, base, provider, navigate, user?.isAdmin, location.pathname, localMode])

  const handleLogout = async () => {
    navigate('/', { replace: true })
    await signOut()
  }

  const canLogout = !localMode && !!user
  const daemon = mcp.data
  const daemonText = daemon
    ? daemon.daemon === 'running' && daemon.workspaceState === 'open'
      ? t('daemon.running')
      : daemon.daemon === 'starting' || daemon.workspaceState === 'opening'
        ? t('daemon.starting')
        : t('daemon.stopped')
    : ''
  const daemonOk = daemon?.daemon === 'running' && daemon.workspaceState === 'open'
  const daemonPending = daemon?.daemon === 'starting' || daemon?.workspaceState === 'opening'

  return (
    <aside className="sidebar">
      <ProjectSwitcher />
      <button type="button" className="sidebar-search" onClick={() => setPaletteOpen(true)}>
        <IconSearch />
        <span className="sidebar-search-label">{t('sidebar.search')}</span>
        <kbd className="sidebar-search-key">{t('sidebar.searchShortcut')}</kbd>
      </button>
      <nav className="sidebar-nav" aria-label={projectId ? t('web.nav.tasks') : undefined}>
        {projectId && (
          <>
            <Link
              aria-label={t('section.tasks')}
              title={t('section.tasks')}
              to={`${base}/tasks`}
              className={onTaskList ? 'sidebar-item active' : 'sidebar-item'}
              aria-current={onTaskList ? 'page' : undefined}
            >
              <span className="sidebar-icon"><IconTasks /></span>
              <span className="sidebar-label">{t('section.tasks')}</span>
              {stats.data && <span className="sidebar-count">{stats.data.tasks}</span>}
            </Link>
            <NavLink aria-label={t('web.nav.boards')} title={t('web.nav.boards')} to={`${base}/boards`} aria-current={boardTask ? 'page' : undefined} className={({ isActive }) => (isActive || boardTask ? 'sidebar-item active' : 'sidebar-item')}>
              <span className="sidebar-icon"><IconBoards /></span>
              <span className="sidebar-label">{t('web.nav.boards')}</span>
            </NavLink>
            <div className="sidebar-boards">
              {boardList.map((board) => (
                <Link
                  key={board.id}
                  to={`${base}/boards?board=${board.id}`}
                  className={`sidebar-board-link${onBoards && board.id === activeBoardId ? ' active' : ''}`}
                  aria-current={onBoards && board.id === activeBoardId ? 'page' : undefined}
                  title={board.name}
                >
                  {board.name}
                </Link>
              ))}
              <Link className="sidebar-board-link is-new" to={`${base}/boards?new=1`} title={t('palette.newBoard')}>
                <IconPlus />
                <span>{t('palette.newBoard')}</span>
              </Link>
            </div>
            <div className="sidebar-spacer" />
            {!localMode && (
              <>
                <NavLink aria-label={t('admin.page.problems')} title={t('admin.page.problems')} to={`${base}/problems`} className={({ isActive }) => (isActive ? 'sidebar-item active' : 'sidebar-item')}>
                  <span className="sidebar-icon"><IconAlert /></span>
                  <span className="sidebar-label">{t('admin.page.problems')}</span>
                  {problemCount > 0 && <span className="sidebar-count is-problem">{problemCount}</span>}
                </NavLink>
                <NavLink aria-label={t('web.profile.tabAgents')} title={t('web.profile.tabAgents')} to="/profile/agents" className={({ isActive }) => (isActive ? 'sidebar-item active' : 'sidebar-item')}>
                  <span className="sidebar-icon"><IconAgent /></span>
                  <span className="sidebar-label">{t('web.profile.tabAgents')}</span>
                </NavLink>
              </>
            )}
            <NavLink aria-label={t('web.nav.settings')} title={t('web.nav.settings')} to={`${base}/settings`} className={({ isActive }) => (isActive ? 'sidebar-item active' : 'sidebar-item')}>
              <span className="sidebar-icon"><IconSettings /></span>
              <span className="sidebar-label">{t('web.nav.settings')}</span>
            </NavLink>
          </>
        )}
        {(localMode || user?.isAdmin) && (
          <NavLink aria-label={t('section.admin')} title={t('section.admin')} to="/admin" className={({ isActive }) => `sidebar-item sidebar-item-admin${isActive ? ' active' : ''}`}>
            <span className="sidebar-icon"><IconShield /></span>
            <span className="sidebar-label">{t('section.admin')}</span>
          </NavLink>
        )}
      </nav>

      <div className="sidebar-footer">
        {localMode && daemon && (
          <Link to="/profile/agents" className={`sidebar-daemon${daemonOk ? ' is-ok' : daemonPending ? ' is-pending' : ' is-error'}`} title={daemonText}>
            <span className="sidebar-daemon-dot" aria-hidden="true" />
            <span className="sidebar-daemon-title">{t('daemon.title')}</span>
            <span className="sidebar-daemon-state">{daemonText}</span>
          </Link>
        )}

        <div
          className="sidebar-user"
          onMouseEnter={canLogout ? openNow : undefined}
          onMouseLeave={canLogout ? scheduleClose : undefined}
        >
          <NavLink
            to="/profile"
            end
            aria-label={user?.username ?? t('sidebar.profile')}
            title={user?.username ?? t('sidebar.profile')}
            className={({ isActive }) => (isActive ? 'sidebar-user-link active' : 'sidebar-user-link')}
            onFocus={canLogout ? openNow : undefined}
            onBlur={canLogout ? scheduleClose : undefined}
          >
            <Avatar name={user?.username} className="sidebar-user-avatar" />
            <div className="sidebar-user-name" title={user?.username}>
              {user?.username ?? t('sidebar.profile')}
            </div>
          </NavLink>

          {canLogout && (
            <div className={logoutOpen ? 'sidebar-logout-flyout open' : 'sidebar-logout-flyout'}>
              <button type="button" className="sidebar-logout-btn" onClick={handleLogout} onFocus={openNow} onBlur={scheduleClose}>
                <IconLogout />
                <span>{t('web.nav.logout')}</span>
              </button>
            </div>
          )}
        </div>

        <div className="sidebar-language" title={t('sidebar.language')}>
          <SelectMenu
            id="sidebar-language"
            labelledBy="sidebar-language-label"
            value={languagePreference}
            options={(['system', 'ru', 'en'] as LanguagePreference[]).map((option) => ({ value: option, label: t(languageLabels[option]) }))}
            onChange={(next) => setLanguagePreference(next as LanguagePreference)}
            displayValue={language.toUpperCase()}
          />
        </div>
      </div>

      {paletteOpen && (
        <CommandPalette projectId={projectId ?? null} boards={boardList} onClose={() => setPaletteOpen(false)} />
      )}
      {shortcutsOpen && <ShortcutsDialog onClose={() => setShortcutsOpen(false)} />}
    </aside>
  )
}

export default Sidebar
