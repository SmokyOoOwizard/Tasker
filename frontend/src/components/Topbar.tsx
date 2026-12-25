import { useEffect, useSyncExternalStore } from 'react'
import { Link, useLocation, useMatch } from 'react-router'
import { useT } from '../i18n'
import { useProjectCatalog, useProjectId } from '../projects'
import { projectAtBasePath } from '../projectCatalog'
import { getWorkspaceConnection, onWorkspaceChange, subscribeWorkspaceConnection } from '../api'
import { useLoad } from '../hooks/useLoad'
import { loadBoards, loadSeries } from '../reads'
import { isDesktop, workspaceBase } from '../workspace'
import { toggleSidebar, useSidebarHidden } from '../sidebarState'
import { parseTaskOrigin } from '../taskOrigin'
import { IconSidebar } from './Icons'

function Topbar() {
  const t = useT()
  const location = useLocation()
  const projectId = useProjectId()
  const { data: catalog } = useProjectCatalog()
  const sidebarHidden = useSidebarHidden()

  const path = location.pathname
  const seriesRoute = useMatch('/projects/:projectId/series/:seriesId')
  const taskRoute = useMatch('/projects/:projectId/tasks/:taskId')
  const boardTask = taskRoute ? parseTaskOrigin(location.search)?.section === 'boards' : false
  const project = projectId && catalog ? projectAtBasePath(catalog, projectId, workspaceBase) : undefined
  const query = new URLSearchParams(location.search)
  const section = path === '/new-project'
    ? t('web.projects.new')
    : path.startsWith('/admin')
      ? t('section.admin')
    : path.startsWith('/profile')
      ? t('web.nav.profile')
      : projectId
        ? path.includes('/settings')
          ? t('web.nav.settings')
          : path.includes('/boards')
            ? t('web.nav.boards')
            : path.includes('/problems')
              ? t('admin.page.problems')
            : boardTask
              ? t('web.nav.boards')
            : path.includes('/tasks') || seriesRoute
              ? t('taskList.title')
              : t('web.nav.tasks')
        : ''

  const rootName = project?.name ?? t('app.name')
  const onBoards = Boolean(projectId && (path.includes('/boards') || boardTask))
  const boards = useLoad(() => (onBoards && projectId ? loadBoards(projectId) : Promise.resolve([])), [projectId, onBoards])
  const board = boards.data?.find((item) => item.id === query.get('board')) ?? boards.data?.[0]
  const boardCrumb = onBoards && query.get('new') !== '1' && board ? board.name : null
  const seriesId = seriesRoute?.params.seriesId ?? (projectId && path.includes('/tasks') ? query.get('series') : null)
  const series = useLoad(
    () => (seriesId && projectId ? loadSeries(projectId) : Promise.resolve([])),
    [projectId, seriesId],
  )
  const seriesCrumb = seriesId ? series.data?.find((item) => item.id === seriesId) : undefined

  return (
    <header className="app-topbar">
      {sidebarHidden && (
        <button
          type="button"
          className="app-topbar-sidebar-toggle"
          onClick={toggleSidebar}
          title={t('sidebar.show')}
          aria-label={t('sidebar.show')}
        >
          <IconSidebar />
        </button>
      )}
      <div className="app-topbar-crumbs">
        {rootName && (
          <>
            <span className="app-topbar-project" title={rootName}>{rootName}</span>
            <span className="app-topbar-sep" aria-hidden="true">/</span>
          </>
        )}
        {seriesId ? (
          <>
            <Link className="app-topbar-crumb-link" to={`/projects/${projectId}/tasks`}>{section}</Link>
            <span className="app-topbar-sep" aria-hidden="true">/</span>
            <span className="app-topbar-section" title={seriesCrumb?.name}>{seriesCrumb?.prefix ?? '…'}</span>
          </>
        ) : boardCrumb ? (
          <>
            <span className="app-topbar-muted">{t('web.nav.boards')}</span>
            <span className="app-topbar-sep" aria-hidden="true">/</span>
            <span className="app-topbar-section">{boardCrumb}</span>
          </>
        ) : (
          <span className="app-topbar-section">{section}</span>
        )}
      </div>
      <div className="app-topbar-spacer" />
      <div id="app-topbar-actions" className="app-topbar-actions" />
      <LiveStatusLabel />
    </header>
  )
}

function LiveStatusLabel() {
  const t = useT()
  const state = useSyncExternalStore(subscribeWorkspaceConnection, getWorkspaceConnection, () => 'live')
  useEffect(() => {
    if (!isDesktop) return
    return onWorkspaceChange(() => {})
  }, [])
  if (!isDesktop || state === 'live') return null
  const text = state === 'connecting' ? t('live.connecting') : t('live.offline')
  return (
    <span className={`live-status-label${state === 'offline' ? ' is-offline' : ''}`} title={text}>
      <span aria-hidden="true" />
      {text}
    </span>
  )
}

export default Topbar
