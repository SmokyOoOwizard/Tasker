import { useState } from 'react'
import { Navigate, NavLink } from 'react-router'
import { useT } from '../i18n'
import { useLoad } from '../hooks/useLoad'
import { useCurrentProjectId } from '../projects'
import { loadLocalWhoami, loadWorkspaceMcp, saveLocalWhoami, type LocalWhoami } from '../reads'
import { ErrorState, LoadingState } from '../components/ui'
import { useToast } from '../components/feedback'
import { errorText } from '../errors'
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

function LocalProfileForm({ data, onSaved }: { data: LocalWhoami; onSaved: () => void }) {
  const t = useT()
  const toast = useToast()
  const [name, setName] = useState(data.name)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const changed = name.trim() !== data.name

  const save = async (nextName: string) => {
    if (busy) return
    const value = nextName.trim()
    if (value.length > data.maxLength) {
      setError(t('admin.profile.tooLong', String(data.maxLength)))
      return
    }
    setBusy(true)
    setError(null)
    try {
      const next = await saveLocalWhoami(value)
      setName(next.name)
      toast(t('admin.profile.saved', next.name))
      onSaved()
    } catch (err) {
      setError(t('admin.profile.saveFailed', errorText(err)))
    } finally {
      setBusy(false)
    }
  }

  return (
    <form
      className="profile-card profile-form local-admin-profile-card"
      onSubmit={(event) => { event.preventDefault(); if (changed) void save(name) }}
    >
      <div className="form-group">
        <label htmlFor="local-admin-profile-name">{t('admin.profile.name')}</label>
        <input
          id="local-admin-profile-name"
          value={name}
          onChange={(event) => setName(event.target.value)}
          disabled={busy}
        />
      </div>
      <p className="admin-local-hint">{t('admin.profile.hint', data.systemName)}</p>
      {error && <div className="error-message" role="alert">{error}</div>}
      <div className="local-admin-profile-actions">
        <button type="button" className="button button-secondary" disabled={busy || data.configuredName == null} onClick={() => void save('')}>
          {t('admin.profile.reset')}
        </button>
        <button type="submit" className="button button-primary" disabled={busy || !changed}>
          {t('web.common.save')}
        </button>
      </div>
    </form>
  )
}

function LocalAdminProfile() {
  const t = useT()
  const whoami = useLoad(loadLocalWhoami, [])
  if (!whoami.data) return whoami.error ? <ErrorState message={whoami.error} /> : <LoadingState />
  return (
    <div className="local-admin-frame">
      <h1 className="page-title">{t('admin.page.profile')}</h1>
      <p className="admin-lead">{t('admin.profile.lead')}</p>
      <LocalProfileForm
        key={`${whoami.data.configuredName ?? ''}:${whoami.data.name}`}
        data={whoami.data}
        onSaved={whoami.reload}
      />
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
      <div className="admin-local-content profile-page">
        {page === 'problems' ? (
          projectId ? <ProblemsPage projectId={projectId} /> : <LoadingState />
        ) : page === 'agents' ? (
          <AgentsSection />
        ) : page === 'profile' ? (
          <LocalAdminProfile />
        ) : (
          <LocalAdminDaemon />
        )}
      </div>
    </div>
  )
}

export default LocalAdminPage
