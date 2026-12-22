import { useEffect } from 'react'
import { BrowserRouter, Navigate, Outlet, Route, Routes, useLocation, useParams } from 'react-router'
import { updateSessionUser, useSession } from './auth'
import { useT } from './i18n'
import ProjectsProvider from './components/ProjectsProvider'
import Sidebar from './components/Sidebar'
import ThemeBadge from './components/ThemeBadge'
import Topbar from './components/Topbar'
import BoardsPage from './pages/BoardsPage'
import LoginPage from './pages/LoginPage'
import NewProjectPage from './pages/NewProjectPage'
import ProfilePage from './pages/ProfilePage'
import SettingsPage from './pages/SettingsPage'
import TasksPage from './pages/TasksPage'
import TaskPage from './pages/TaskPage'
import { lastProject, rememberProject, useProjects } from './projects'
import { loadMe } from './reads'
import { isDesktop, workspaceBase } from './workspace'
import './styles/pages.css'
import './styles/shell.css'

function Layout() {
  const agentsRoute = useLocation().pathname === '/profile/agents'
  return (
    <ProjectsProvider>
      <div className="app-layout">
        <Sidebar />
        <div className={agentsRoute ? 'app-main agents-main' : 'app-main'}>
          {!agentsRoute && <Topbar />}
          <main className="app-content">
            <Outlet />
          </main>
        </div>
        <ThemeBadge />
      </div>
    </ProjectsProvider>
  )
}

function Loading({ error }: { error?: string | null }) {
  const t = useT()
  return <div className="page">{error ? <div className="error-message">{error}</div> : <p className="muted">{t('web.common.loading')}</p>}</div>
}

function DefaultRoute() {
  const { data: projects, error } = useProjects()
  if (!projects) return <Loading error={error} />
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

function App() {
  const signedIn = useSession() !== null

  useEffect(() => {
    if (!isDesktop && signedIn) loadMe().then(updateSessionUser, () => {})
  }, [signedIn])

  if (!isDesktop && !signedIn) return <LoginPage />

  return (
    <BrowserRouter basename={workspaceBase || undefined}>
      <Routes>
        <Route element={<Layout />}>
          <Route index element={<DefaultRoute />} />
          <Route path="profile" element={<ProfilePage />} />
          <Route path="profile/:tab" element={<ProfilePage />} />
          <Route path="new-project" element={<NewProjectPage />} />
          <Route path="projects/:projectId" element={<ProjectRoute />}>
            <Route index element={<Navigate to="tasks" replace />} />
            <Route path="tasks" element={<TasksPage />} />
            <Route path="tasks/:taskId" element={<TaskPage />} />
            <Route path="boards" element={<BoardsPage />} />
            <Route path="settings" element={<Navigate to="statuses" replace />} />
            <Route path="settings/:tab" element={<SettingsPage />} />
          </Route>
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      </Routes>
    </BrowserRouter>
  )
}

export default App
