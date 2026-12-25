import { useEffect } from 'react'
import { createBrowserRouter, Navigate, Outlet, RouterProvider, useLocation, useParams, useSearchParams } from 'react-router'
import { updateSessionUser, useSession } from './auth'
import ProjectsProvider from './components/ProjectsProvider'
import Sidebar from './components/Sidebar'
import ThemeBadge from './components/ThemeBadge'
import Topbar from './components/Topbar'
import LiveNotifications from './live/LiveNotifications'
import { ErrorState, LoadingState } from './components/ui'
import AdminPage from './pages/AdminPage'
import BoardsPage from './pages/BoardsPage'
import LoginPage from './pages/LoginPage'
import NewProjectPage from './pages/NewProjectPage'
import ProblemsPage from './pages/ProblemsPage'
import ProfilePage from './pages/ProfilePage'
import SettingsPage from './pages/SettingsPage'
import TasksPage from './pages/TasksPage'
import TaskPage from './pages/TaskPage'
import {
  activeProviderForRoute,
  lastProject,
  rememberActiveProvider,
  rememberProject,
  routeProject,
  useProjectCatalog,
  useProjectId,
} from './projects'
import { legacyWorkspaceRedirect, projectRoutePath } from './projectCatalog'
import { loadMe } from './reads'
import { useIsLocalMode, useRuntimeMode } from './runtime'
import { setActiveProviderTransport } from './transport'
import { TaskTrailProvider } from './taskTrail'
import './styles/pages.css'
import './styles/shell.css'

function Layout() {
  return (
    <ProjectsProvider>
      <Shell />
    </ProjectsProvider>
  )
}

/**
 * Everything inside the shell needs the provider catalog: it resolves the
 * active provider transport before any project-scoped API call can start.
 * Old `/w/<key>` URLs are provider-less routes until the redirect runs.
 */
function Shell() {
  const { data: catalog, error } = useProjectCatalog()
  const projectId = useProjectId()
  const local = useIsLocalMode()

  if (!catalog) {
    return <div className="page">{error ? <ErrorState message={error} /> : <LoadingState />}</div>
  }

  const active = activeProviderForRoute(catalog, projectId)
  setActiveProviderTransport(active ? { id: active.id, basePath: active.basePath } : null)

  return (
    <div className="app-layout" key={active?.id ?? 'no-provider'}>
      <Sidebar />
      <div className="app-main">
        <Topbar />
        <main className="app-content">
          <TaskTrailProvider>
            <Outlet />
          </TaskTrailProvider>
        </main>
      </div>
      {!local && <ThemeBadge />}
      <LiveNotifications />
    </div>
  )
}

function Loading({ error }: { error?: string | null }) {
  return <div className="page">{error ? <ErrorState message={error} /> : <LoadingState />}</div>
}

function DefaultRoute() {
  const { data: catalog, error } = useProjectCatalog()
  if (!catalog) return <Loading error={error} />
  const project = lastProject(catalog)
  if (!project) return <Navigate to="/new-project" replace />
  return <Navigate to={projectRoutePath(project.id, 'tasks')} replace />
}

/**
 * Old `/w/<provider key>/...` bookmarks land on the unprefixed route. The
 * provider has to be chosen from the catalog by the URL key (a project id is
 * no longer enough to identify a provider when ids collide), then the rest of
 * the path, query and hash are preserved.
 */
function LegacyWorkspaceRedirect() {
  const { data: catalog, error } = useProjectCatalog()
  const location = useLocation()

  useEffect(() => {
    if (!catalog) return
    const redirect = legacyWorkspaceRedirect(catalog, location.pathname, location.search, location.hash)
    if (!redirect) {
      window.location.replace('/')
      return
    }
    if (redirect.projectId) rememberProject(redirect.projectId, redirect.provider.id)
    else rememberActiveProvider(redirect.provider.id)
    // A full navigation re-mounts the task page/trail from its migrated
    // state, just like loading the unprefixed URL directly.
    window.location.replace(redirect.to)
  }, [catalog, location.pathname, location.search, location.hash])

  return <Loading error={catalog ? null : error} />
}

function ProjectRoute() {
  const { projectId } = useParams()
  const { data: catalog, error } = useProjectCatalog()
  const project = catalog && projectId ? routeProject(catalog, projectId) : undefined
  const valid = !!project
  const currentId = project?.id
  const currentProviderId = project?.providerId

  useEffect(() => {
    if (currentId && currentProviderId) rememberProject(currentId, currentProviderId)
  }, [currentId, currentProviderId])

  if (!catalog) return <Loading error={error} />
  if (!valid) return <Navigate to="/" replace />
  return <Outlet key={project.providerId} />
}

/** `/tasks?series=<id>` from older links is the series page now. */
function TasksRoute() {
  const { projectId } = useParams()
  const [searchParams] = useSearchParams()
  const seriesId = searchParams.get('series')
  if (!seriesId) return <TasksPage />
  const rest = new URLSearchParams(searchParams)
  rest.delete('series')
  const query = rest.toString()
  return (
    <Navigate
      to={`/projects/${projectId}/series/${encodeURIComponent(seriesId)}${query ? `?${query}` : ''}`}
      replace
    />
  )
}

function App() {
  const mode = useRuntimeMode()
  const signedIn = useSession() !== null

  useEffect(() => {
    if (mode === 'server' && signedIn) loadMe().then(updateSessionUser, () => {})
  }, [mode, signedIn])

  if (mode === null) return <Loading />
  if (mode !== 'local' && !signedIn) return <LoginPage />

  return <RouterProvider router={router} />
}

// A data router is required for useBlocker, which the board editor uses to guard
// in-app navigation while its draft is dirty. The browser URL is provider-agnostic
// in both modes: the provider is resolved from the catalog, not from the pathname.
const router = createBrowserRouter([
  {
    element: <Layout />,
    children: [
      { index: true, element: <DefaultRoute /> },
      { path: 'profile', element: <ProfilePage /> },
      { path: 'profile/:tab', element: <ProfilePage /> },
      { path: 'admin', element: <AdminPage /> },
      { path: 'admin/:tab', element: <AdminPage /> },
      { path: 'new-project', element: <NewProjectPage /> },
      { path: 'w/:providerKey', element: <LegacyWorkspaceRedirect /> },
      { path: 'w/:providerKey/*', element: <LegacyWorkspaceRedirect /> },
      {
        path: 'projects/:projectId',
        element: <ProjectRoute />,
        children: [
          { index: true, element: <Navigate to="tasks" replace /> },
          { path: 'tasks', element: <TasksRoute /> },
          { path: 'tasks/:taskId', element: <TaskPage /> },
          { path: 'series/:seriesId', element: <TasksPage /> },
          { path: 'boards', element: <BoardsPage /> },
          { path: 'problems', element: <ProblemsPage /> },
          { path: 'settings', element: <Navigate to="statuses" replace /> },
          { path: 'settings/:tab', element: <SettingsPage /> },
        ],
      },
      { path: '*', element: <Navigate to="/" replace /> },
    ],
  },
])

export default App
