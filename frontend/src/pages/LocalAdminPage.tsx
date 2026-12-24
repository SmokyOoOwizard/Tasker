import { useState } from 'react'
import { Navigate, NavLink } from 'react-router'
import { useT } from '../i18n'
import { useLoad } from '../hooks/useLoad'
import { useCurrentProjectId } from '../projects'
import {
  addLocalDaemonWorkspace,
  loadLocalDaemon,
  loadLocalWhoami,
  removeLocalDaemonWorkspace,
  restartLocalDaemon,
  saveLocalDaemon,
  saveLocalDaemonAutostart,
  saveLocalWhoami,
  stopLocalDaemon,
  type LocalDaemonState,
  type LocalWhoami,
} from '../reads'
import { ErrorState, LoadingState } from '../components/ui'
import AdminProblemsBadge from '../components/AdminProblemsBadge'
import { useConfirm, useToast } from '../components/feedback'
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
  const daemon = useLoad(() => loadLocalDaemon(), [])
  if (daemon.error && !daemon.data) return <ErrorState message={daemon.error} />
  if (!daemon.data) return <LoadingState />
  return (
    <div className="local-admin-frame">
      <h1 className="page-title">{t('admin.page.daemon')}</h1>
      <p className="admin-lead">{t('admin.daemon.lead')}</p>
      <LocalDaemonPanel
        key={`${daemon.data.port}:${daemon.data.serveWeb}:${daemon.data.autostart}:${daemon.data.workspaces.map((item) => item.path).join('|')}`}
        data={daemon.data}
        onChanged={daemon.reload}
      />
    </div>
  )
}

const pause = (ms: number) => new Promise((resolve) => window.setTimeout(resolve, ms))

async function waitForDaemon(port: number): Promise<boolean> {
  const url = `${window.location.protocol}//${window.location.hostname}:${port}/api/health`
  for (let attempt = 0; attempt < 60; attempt += 1) {
    await pause(500)
    try {
      if ((await fetch(url)).ok) return true
    } catch {
      // The daemon is between processes while restarting.
    }
  }
  return false
}

function LocalDaemonPanel({ data, onChanged }: { data: LocalDaemonState; onChanged: () => void }) {
  const t = useT()
  const toast = useToast()
  const ask = useConfirm()
  const [busy, setBusy] = useState(false)
  const [port, setPort] = useState(String(data.port))
  const [workspace, setWorkspace] = useState('')
  const running = data.runtime !== null
  const status = running ? t('daemon.running') : t('daemon.stopped')
  const portNumber = Number(port)
  const portValid = Number.isInteger(portNumber) && portNumber >= 1 && portNumber <= 65535

  const complain = (err: unknown) => toast(t('admin.daemon.commandFailed', errorText(err)), 'error')

  const runAutostart = async (enabled: boolean) => {
    setBusy(true)
    try {
      await saveLocalDaemonAutostart(enabled)
      toast(t(enabled ? 'admin.daemon.autostartOn' : 'admin.daemon.autostartOff'))
      window.setTimeout(onChanged, 1200)
    } catch (err) {
      complain(err)
      setBusy(false)
    }
  }

  const runWeb = async (enabled: boolean) => {
    setBusy(true)
    try {
      await saveLocalDaemon({ serveWeb: enabled })
      toast(t(enabled ? 'admin.daemon.webOn' : 'admin.daemon.webOff'))
      onChanged()
      setBusy(false)
    } catch (err) {
      complain(err)
      setBusy(false)
    }
  }

  const refreshAfterRestart = async (nextPort: number) => {
    if (!(await waitForDaemon(nextPort))) {
      toast(t('admin.daemon.commandFailed', t('admin.daemon.doneRestart')), 'error')
      setBusy(false)
      return
    }
    if (nextPort !== Number(window.location.port)) {
      const next = new URL(window.location.href)
      next.port = String(nextPort)
      window.location.assign(next.toString())
      return
    }
    window.location.reload()
  }

  const runRestart = async () => {
    setBusy(true)
    try {
      await restartLocalDaemon()
      toast(t('admin.daemon.doneRestart'))
      void refreshAfterRestart(data.runtime?.port ?? data.port)
    } catch (err) {
      complain(err)
      setBusy(false)
    }
  }

  const runStop = async () => {
    if (!await ask({ title: t('admin.daemon.stopConfirmTitle'), description: t('admin.daemon.stopConfirmBody'), confirmLabel: t('admin.daemon.stop'), danger: true })) return
    setBusy(true)
    try {
      await stopLocalDaemon()
      toast(t('admin.daemon.doneStop'))
    } catch (err) {
      complain(err)
      setBusy(false)
    }
  }

  const applyPort = async (event: React.FormEvent) => {
    event.preventDefault()
    if (!portValid || busy) return
    setBusy(true)
    try {
      const next = await saveLocalDaemon({ port: portNumber })
      await restartLocalDaemon()
      toast(t('admin.daemon.doneRestart'))
      void refreshAfterRestart(next.port)
    } catch (err) {
      complain(err)
      setBusy(false)
    }
  }

  const addWorkspace = async (event: React.FormEvent) => {
    event.preventDefault()
    const path = workspace.trim()
    if (!path || busy) return
    setBusy(true)
    try {
      const result = await addLocalDaemonWorkspace(path)
      toast(t('admin.daemon.doneWorkspaceAdd', result.path))
      setWorkspace('')
      onChanged()
      setBusy(false)
    } catch (err) {
      complain(err)
      setBusy(false)
    }
  }

  const removeWorkspace = async (path: string) => {
    if (!await ask({ title: t('admin.daemon.workspaceRemoveTitle'), description: t('admin.daemon.workspaceRemoveBody', path), confirmLabel: t('admin.daemon.workspaceRemove'), danger: true })) return
    setBusy(true)
    try {
      const result = await removeLocalDaemonWorkspace(path)
      toast(t('admin.daemon.doneWorkspaceRemove', result.path))
      onChanged()
      setBusy(false)
    } catch (err) {
      complain(err)
      setBusy(false)
    }
  }

  return (
    <>
      <section className="local-admin-card">
        <div className="local-admin-daemon-status"><span className={running ? 'is-ok' : ''} aria-hidden="true" />{status}</div>
        <dl className="local-admin-facts">
          {data.runtime && (
            <>
              <div><dt>{t('admin.daemon.version')}</dt><dd>{`${data.runtime.version} (${t('admin.daemon.build', data.runtime.build)})`}</dd></div>
              <div><dt>{t('admin.daemon.process')}</dt><dd>{t('admin.daemon.pidValue', String(data.runtime.pid))}</dd></div>
            </>
          )}
          <div><dt>{t('admin.daemon.portTitle')}</dt><dd>{data.port}</dd></div>
          <div><dt>MCP</dt><dd>{`http://127.0.0.1:${data.runtime?.port ?? data.port}/mcp`}</dd></div>
          <div><dt>{t('admin.daemon.workspacesTitle')}</dt><dd>{data.workspaces.map((item) => item.path).join(', ') || '—'}</dd></div>
        </dl>
        <div className="local-admin-daemon-actions">
          <button type="button" className="button button-danger" disabled={busy || !running} onClick={() => void runStop()}>{t('admin.daemon.stop')}</button>
          <button type="button" className="button" disabled={busy || !running} onClick={() => void runRestart()}>{t('admin.daemon.restart')}</button>
          <label className="local-admin-daemon-toggle">
            <input type="checkbox" checked={data.autostart} disabled={busy} onChange={(event) => void runAutostart(event.target.checked)} />
            <span>{t('admin.daemon.autostart')}</span>
          </label>
        </div>
        <p className="admin-lead">{t('admin.daemon.manualStopNote')}</p>
      </section>

      <section className="local-admin-card">
        <h2 className="local-admin-daemon-card-title">{t('admin.daemon.portTitle')}</h2>
        <form className="local-admin-daemon-inline" onSubmit={applyPort}>
          <input className="input local-admin-demon-port" aria-label={t('admin.daemon.portTitle')} value={port} inputMode="numeric" onChange={(event) => setPort(event.target.value)} disabled={busy} />
          <button type="submit" className="button" disabled={busy || !portValid || portNumber === data.port}>{t('admin.daemon.applyPort')}</button>
        </form>
        <p className="admin-lead">{t('admin.daemon.portNote', `http://127.0.0.1:${data.runtime?.port ?? data.port}/mcp`)}</p>
      </section>

      <section className="local-admin-card">
        <label className="local-admin-daemon-toggle">
          <input type="checkbox" checked={data.serveWeb} disabled={busy} onChange={(event) => void runWeb(event.target.checked)} />
          <span>{t('admin.daemon.web')}</span>
        </label>
        <p className="admin-lead">{t('admin.daemon.webHint', `http://127.0.0.1:${data.port}/w/<workspace>/`)}</p>
      </section>

      <section className="local-admin-card">
        <h2 className="local-admin-daemon-card-title">{t('admin.daemon.workspacesTitle')}</h2>
        <ul className="local-admin-daemon-workspaces">
          {data.workspaces.map((item) => (
            <li key={item.path}>
              <span className="local-admin-daemon-path">{item.path}</span>
              {item.state && <span className={`local-admin-daemon-chip ${item.state === 'open' ? 'is-ok' : item.state === 'opening' ? 'is-pending' : 'is-failed'}`}>{t(item.state === 'open' ? 'admin.daemon.workspaceOpen' : item.state === 'opening' ? 'admin.daemon.workspaceOpening' : 'admin.daemon.workspaceFailed')}</span>}
              <button type="button" className="button button-secondary button-small" disabled={busy} onClick={() => void removeWorkspace(item.path)}>{t('admin.daemon.workspaceRemove')}</button>
            </li>
          ))}
          {data.workspaces.length === 0 && <li className="local-admin-daemon-empty">{t('admin.daemon.workspacesEmpty')}</li>}
        </ul>
        {data.runtime && <p className="admin-lead">{t('admin.daemon.version')}: {data.runtime.version}</p>}
        <form className="local-admin-daemon-inline" onSubmit={addWorkspace}>
          <input className="input" placeholder={t('admin.daemon.workspaceAddPlaceholder')} aria-label={t('admin.daemon.workspaceAddPlaceholder')} value={workspace} onChange={(event) => setWorkspace(event.target.value)} disabled={busy} />
          <button type="submit" className="button" disabled={busy || !workspace.trim()}>{t('admin.daemon.workspaceAdd')}</button>
        </form>
      </section>
    </>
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
            {item === 'problems' && <AdminProblemsBadge projectId={projectId} />}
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
