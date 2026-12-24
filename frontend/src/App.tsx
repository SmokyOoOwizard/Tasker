import { useEffect } from 'react'
import { createBrowserRouter, Navigate, Outlet, RouterProvider, useParams, useSearchParams } from 'react-router'
import { updateSessionUser, useSession } from './auth'
import ProjectsProvider from './components/ProjectsProvider'
import Sidebar from './components/Sidebar'
import ThemeBadge from './components/ThemeBadge'
import Topbar from './components/Topbar'
import LiveNotifications from './live/LiveNotifications'
import WorkspaceTabBar from './components/WorkspaceTabBar'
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
import { lastProject, rememberProject, useProjects } from './projects'
import { loadMe } from './reads'
import { isDesktop, workspaceBase } from './workspace'
import { savedWorkspaceSnapshot } from './workspaceTabs'
import { TaskTrailProvider } from './taskTrail'
import './styles/pages.css'
import './styles/shell.css'

function Layout() {
  return (
    <ProjectsProvider>
      <div className={isDesktop ? 'app-layout has-workspace-tabs' : 'app-layout'}>
        {isDesktop && <WorkspaceTabBar />}
        <Sidebar />
        <div className="app-main">
          <Topbar />
          <main className="app-content">
            <TaskTrailProvider>
              <Outlet />
            </TaskTrailProvider>
          </main>
        </div>
        {!isDesktop && <ThemeBadge />}
        <LiveNotifications />
      </div>
    </ProjectsProvider>
  )
}

function Loading({ error }: { error?: string | null }) {
  return <div className="page">{error ? <ErrorState message={error} /> : <LoadingState />}</div>
}

function DefaultRoute() {
  const { data: projects, error } = useProjects()
  if (!projects) return <Loading error={error} />
  const saved = isDesktop ? savedWorkspaceSnapshot(workspaceBase) : null
  if (saved) {
    const path = saved.split('?')[0]
    const projectId = path.startsWith('/projects/') ? path.split('/')[2] : null
    if (!projectId || projects.some((project) => project.id === projectId)) return <Navigate to={saved} replace />
  }
  const project = lastProject(projects)
  return <Navigate to={project ? `/projects/${project.id}/tasks` : '/new-project'} replace />
}

function ProjectRoute() {
  const { projectId } = useParams()
  const { data: projects, error } = useProjects()
  const valid = !!projects?.some((p) => p.id === projectId)

  useEffect(() => {
    if (valid) rememberProject(projectId!)
  }, [valid, projectId])

  if (!projects) return <Loading error={error} />
  if (!valid) return <Navigate to="/" replace />
  return <Outlet />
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
  const signedIn = useSession() !== null

  useEffect(() => {
    if (!isDesktop && signedIn) loadMe().then(updateSessionUser, () => {})
  }, [signedIn])

  if (!isDesktop && !signedIn) return <LoginPage />

  return <RouterProvider router={router} />
}

// A data router is required for useBlocker, which the board editor uses to guard
// in-app navigation while its draft is dirty.
const router = createBrowserRouter(
  [
    {
      element: <Layout />,
      children: [
        { index: true, element: <DefaultRoute /> },
        { path: 'profile', element: <ProfilePage /> },
        { path: 'profile/:tab', element: <ProfilePage /> },
        { path: 'admin', element: <AdminPage /> },
        { path: 'admin/:tab', element: <AdminPage /> },
        { path: 'new-project', element: <NewProjectPage /> },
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
  ],
  { basename: workspaceBase || '/' },
)

export default App
