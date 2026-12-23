import { Navigate, NavLink } from 'react-router'
import { useT } from '../i18n'
import { useLoad } from '../hooks/useLoad'
import { useCurrentProjectId } from '../projects'
import { loadWorkspaceMcp } from '../reads'
import { ErrorState, LoadingState } from '../components/ui'
import { LocalProfile } from './ProfilePage'
import ProblemsPage from './ProblemsPage'
import AgentsSection from './profile/AgentsSection'
import '../styles/admin-local.css'

type LocalAdminTab = 'profile' | 'agents' | 'problems' | 'daemon'
const tabs: LocalAdminTab[] = ['profile', 'agents', 'problems', 'daemon']
const labels = {
  profile: 'admin.page.profile',
  agents: 'admin.page.agents',
  problems: 'admin.page.problems',
  daemon: 'admin.page.daemon',
} as const

function LocalAdminDaemon() {
  const t = useT()
  const mcp = useLoad(() => loadWorkspaceMcp(), [])
  if (mcp.error && !mcp.data) return <ErrorState message={mcp.error} />
  if (!mcp.data) return <LoadingState />
  const data = mcp.data
  const status = data.daemon === 'running' && data.workspaceState === 'open'
    ? t('daemon.running')
    : data.daemon === 'starting' || data.workspaceState === 'opening'
      ? t('daemon.starting')
      : t('daemon.stopped')
  return (
    <div className="local-admin-frame">
      <h1 className="page-title">{t('admin.page.daemon')}</h1>
      <p className="admin-lead">{t('admin.daemon.lead')}</p>
      <section className="local-admin-card">
        <div className="local-admin-daemon-status"><span className={data.daemon === 'running' ? 'is-ok' : ''} aria-hidden="true" />{status}</div>
        <dl className="local-admin-facts">
          <div><dt>{t('admin.daemon.portTitle')}</dt><dd>{data.port ?? '—'}</dd></div>
          <div><dt>MCP</dt><dd>{data.url ?? '—'}</dd></div>
          <div><dt>{t('admin.daemon.workspacesTitle')}</dt><dd>{data.workspace ?? '—'}</dd></div>
        </dl>
        <p className="admin-lead">{t('admin.daemon.manualStopNote')}</p>
      </section>
    </div>
  )
}

function LocalAdminPage({ tab }: { tab?: string }) {
  const t = useT()
  const projectId = useCurrentProjectId()
  const page = tab as LocalAdminTab | undefined
  if (!page) return <Navigate to="/admin/problems" replace />
  if (!tabs.includes(page)) return <Navigate to="/admin/problems" replace />

  return (
    <div className="admin-local">
      <nav className="admin-local-nav" aria-label={t('section.admin')}>
        {tabs.map((item) => (
          <NavLink key={item} to={`/admin/${item}`} className={({ isActive }) => isActive ? 'admin-local-nav-link active' : 'admin-local-nav-link'}>
            {t(labels[item])}
          </NavLink>
        ))}
      </nav>
      <div className="admin-local-content">
        {page === 'problems' ? (
          projectId ? <ProblemsPage projectId={projectId} /> : <LoadingState />
        ) : page === 'agents' ? (
          <AgentsSection />
        ) : page === 'profile' ? (
          <div className="local-admin-frame">
            <h1 className="page-title">{t('admin.page.profile')}</h1>
            <p className="admin-lead">{t('admin.profile.lead')}</p>
            <LocalProfile />
          </div>
        ) : (
          <LocalAdminDaemon />
        )}
      </div>
    </div>
  )
}

export default LocalAdminPage
