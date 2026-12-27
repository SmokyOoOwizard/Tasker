import { useEffect, useState, type FormEvent } from 'react'
import { api } from '../../api'
import { useSession, type AgentRights, type User } from '../../auth'
import Avatar from '../../components/Avatar'
import { IconEdit, IconShield, IconTrash } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import RichText from '../../components/RichText'
import { EmptyState, ErrorState, IconButton, LoadingState, RenameForm } from '../../components/ui'
import { useAction } from '../../hooks/useAction'
import { errorText } from '../../errors'
import { useLocale, useT, type StringKey, type Translate } from '../../i18n'
import { useLoad } from '../../hooks/useLoad'
import { loadAgents, loadAgentTokens, loadUsers, loadWorkspaceMcp, type LocalMcp } from '../../reads'
import type { AgentToken } from '../../types'
import { useIsLocalMode } from '../../runtime'
import AgentActivity from './AgentActivity'
import '../../styles/agents-section.css'

function daemonState(mcp: LocalMcp, t: Translate): { text: string; error: boolean } {
  const reason = mcp.error ?? t('web.agents.reasonInLog')
  switch (mcp.daemon) {
    case 'starting':
      return { text: t('web.agents.daemonStarting'), error: false }
    case 'failed':
      return { text: t('web.agents.daemonFailed', reason), error: true }
    case 'stopped':
      return { text: t('web.agents.daemonStopped'), error: true }
  }
  if (mcp.workspaceState === 'open') return { text: t('web.agents.daemonServing', mcp.port ?? ''), error: false }
  if (mcp.workspaceState === 'opening') return { text: t('web.agents.workspaceOpening'), error: false }
  if (mcp.workspaceState === 'failed') return { text: t('web.agents.workspaceFailed', reason), error: true }
  return { text: t('web.agents.workspaceMissing'), error: true }
}

function nativeMcpStatus(mcp: LocalMcp, t: Translate): string {
  switch (mcp.daemon) {
    case 'stopped': return t('admin.mcp.stopped')
    case 'starting': return t('admin.mcp.starting')
    case 'failed': return t('admin.mcp.failed')
    case 'running':
      switch (mcp.workspaceState) {
        case 'open': return t('admin.mcp.ready')
        case 'opening': return t('admin.mcp.opening')
        case 'failed': return t('admin.mcp.folderFailed')
        default: return t('admin.mcp.folderMissing')
      }
  }
}

function CopyCommandButton({ command }: { command: string }) {
  const t = useT()
  const toast = useToast()
  return (
    <button
      type="button"
      className="button button-secondary button-small native-copy-command"
      onClick={() => void navigator.clipboard?.writeText(command).then(() => toast(t('admin.commandCopied')), () => {})}
    >
      {t('admin.agent.copy')}
    </button>
  )
}

function AgentsSection() {
  const t = useT()
  const toast = useToast()
  const localMode = useIsLocalMode()
  const me = useSession()?.user
  const { data, error: loadError, reload } = useLoad(async () => {
    const [agents, users, mcp] = await Promise.all([
      loadAgents(),
      me?.isAdmin ? loadUsers() : [],
      localMode ? loadWorkspaceMcp() : null,
    ])
    return { agents, users, mcp }
  }, [me?.isAdmin, localMode])
  const { busy, error, run } = useAction(reload)
  const [username, setUsername] = useState('')
  const [createdId, setCreatedId] = useState<string | null>(null)
  const [activityAgent, setActivityAgent] = useState<User | null>(null)

  if (!data) return (
    <div className="agents-section">
      {loadError ? <ErrorState message={loadError} /> : <LoadingState />}
    </div>
  )

  if (activityAgent) return (
    <div className="agents-section">
      <AgentActivity agent={activityAgent.id} agentName={activityAgent.username} full onFull={() => {}} onBack={() => setActivityAgent(null)} />
    </div>
  )

  const userById = new Map(data.users.map((u) => [u.id, u]))

  const create = async (e: FormEvent) => {
    e.preventDefault()
    let created: User | undefined
    if (await run(async () => (created = await api<User>('/agents', { method: 'POST', body: { username } })))) {
      toast(t('admin.agent.created', created?.username ?? username))
      setUsername('')
      setCreatedId(created?.id ?? null)
    }
  }

  return (
    <div className="agents-section">
      <header className="agents-heading">
        <div className="agents-heading-copy">
          <h2 className="agents-title">{t('admin.page.agents')}</h2>
          <p className="agents-lead">{localMode ? t('admin.agents.lead') : t('web.agents.introServer')}</p>
        </div>
        <details className="agents-create">
          <summary className="button button-secondary button-small">＋ {t('web.agents.create')}</summary>
          <form className="agents-create-form" onSubmit={create} aria-busy={busy || undefined}>
            <input
              className="input"
              placeholder={t('web.agents.newPlaceholder')}
              aria-label={t('web.agents.newPlaceholder')}
              value={username}
              onChange={(e) => setUsername(e.target.value)}
              disabled={busy}
            />
            <button className="button button-small" type="submit" disabled={busy || !username.trim()}>{t('web.agents.create')}</button>
            {error && <div className="error-message form-row-error" role="alert">{error}</div>}
          </form>
        </details>
      </header>
      {data.mcp && (localMode ? (
        <section className="agents-mcp native-mcp-card" aria-label="MCP">
          <div className={data.mcp.daemon === 'running' && data.mcp.workspaceState === 'open' ? 'agents-mcp-status' : 'agents-mcp-status is-pending'}><span aria-hidden="true" />{nativeMcpStatus(data.mcp, t)}</div>
          {data.mcp.url && <code className="agents-mcp-url">{data.mcp.url}</code>}
          {data.mcp.workspace && <div className="agents-mcp-workspace">{t('admin.mcp.folder', data.mcp.workspace)}</div>}
          {data.mcp.error && <div className="error-message" role="alert">{data.mcp.error}</div>}
          {data.mcp.url && (
            <>
              <p className="agents-mcp-lead">{t('admin.mcp.command')}</p>
              <code className="agents-mcp-command">{`claude mcp add --transport http tasker ${data.mcp.url}`}</code>
              <CopyCommandButton command={`claude mcp add --transport http tasker ${data.mcp.url}`} />
            </>
          )}
        </section>
      ) : (
        <section className="agents-mcp" aria-label="MCP">
          <div className={daemonState(data.mcp, t).error ? 'agents-mcp-status is-error' : data.mcp.daemon === 'starting' || data.mcp.workspaceState === 'opening' ? 'agents-mcp-status is-pending' : 'agents-mcp-status'}><span aria-hidden="true" />{daemonState(data.mcp, t).text}</div>
          {data.mcp.url && <><code className="agents-mcp-url">{data.mcp.url}</code>{data.mcp.workspace && <div className="agents-mcp-workspace">{t('web.profile.folder', data.mcp.workspace)}</div>}<p className="agents-mcp-lead">{t('web.agents.connectInClaude')}</p><CopyField value={`claude mcp add --transport http tasker ${data.mcp.url}`} /></>}
        </section>
      ))}

      {data.agents.length === 0 && (
        <div className="agents-empty">
          <EmptyState>{t('admin.agents.empty')}</EmptyState>
        </div>
      )}

      {data.agents.length > 0 && (
        <div className="agents-list">
          {data.agents.map((agent) => (
            <AgentCard
              key={agent.id}
              agent={agent}
              owner={agent.ownerId && agent.ownerId !== me?.id ? userById.get(agent.ownerId) : undefined}
              mcp={data.mcp}
              connectOpen={agent.id === createdId}
              reload={reload}
              showActivity={() => setActivityAgent(agent)}
            />
          ))}
        </div>
      )}
    </div>
  )
}

function AgentCard({
  agent,
  owner,
  mcp,
  connectOpen,
  reload,
  showActivity,
}: {
  agent: User
  owner: User | undefined
  mcp: LocalMcp | null
  connectOpen: boolean
  reload: () => void
  showActivity: () => void
}) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const localMode = useIsLocalMode()
  const { busy, error, run } = useAction(reload)
  const [renaming, setRenaming] = useState(false)
  const [connecting, setConnecting] = useState(connectOpen)
  const [rightsOpen, setRightsOpen] = useState(false)
  const command = mcp?.url ? `claude mcp add --transport http tasker ${mcp.url} --header "${mcp.agentHeader}: ${agent.id}"` : null

  const rename = async (username: string) => {
    if (await run(() => api(`/agents/${agent.id}`, { method: 'PATCH', body: { username, version: agent.version } }))) {
      setRenaming(false)
      toast(t('admin.agent.renamed', username))
    }
  }

  const remove = async () => {
    const ok = await ask({
      title: localMode ? t('admin.agent.deleteTitle') : t('web.agents.confirmDelete', agent.username),
      description: localMode ? t('admin.agent.deleteBody', agent.username) : undefined,
      confirmLabel: localMode ? t('admin.agent.delete') : t('web.common.delete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!ok) return
    if (await run(() => api(`/agents/${agent.id}?version=${encodeURIComponent(agent.version)}`, { method: 'DELETE' })))
      toast(t('admin.agent.deleted', agent.username))
  }

  if (localMode) {
    return (
      <section className="agent-card native-agent-card" aria-labelledby={`agent-title-${agent.id}`}>
        <div className="agent-header native-agent-header">
          {renaming ? (
            <RenameForm initial={agent.username} busy={busy} onSave={rename} onCancel={() => setRenaming(false)} />
          ) : (
            <>
              <div className="agent-identity">
                <div className="native-agent-name-row">
                  <h3 className="agent-name" id={`agent-title-${agent.id}`}>{agent.username}</h3>
                  {agent.username === 'agent' && <span className="native-chip">{t('admin.agent.default')}</span>}
                  {agent.rights && <span className={rightsSummary(agent.rights, t) === t('admin.rights.full') ? 'native-chip' : 'native-chip is-accent'}>{rightsSummary(agent.rights, t)}</span>}
                </div>
                <code className="agent-id">{agent.id.toLowerCase()}</code>
              </div>
              <span className="agent-actions">
                {command && <CopyCommandButton command={command} />}
                {agent.rights && (
                  <IconButton title={t('admin.rights.edit')} onClick={() => setRightsOpen((open) => !open)}>
                    <IconShield />
                  </IconButton>
                )}
                <IconButton title={t('admin.agent.rename')} onClick={() => setRenaming(true)}>
                  <IconEdit />
                </IconButton>
                <IconButton title={t('admin.agent.delete')} danger disabled={busy} onClick={remove}>
                  <IconTrash />
                </IconButton>
              </span>
            </>
          )}
        </div>
        {error && <div className="error-message agent-error" role="alert">{error}</div>}
        {agent.rights && rightsOpen && <AgentRightsEditor agent={agent} onChanged={reload} initialEditing />}
        <details className="activity-disclosure"><summary>{t('web.activity.title')}</summary><AgentActivity agent={agent.id} full={false} onFull={showActivity} onBack={() => {}} /></details>
      </section>
    )
  }

  return (
    <section className="agent-card" aria-labelledby={`agent-title-${agent.id}`}>
      <div className="agent-header">
        {renaming ? (
          <RenameForm initial={agent.username} busy={busy} onSave={rename} onCancel={() => setRenaming(false)} />
        ) : (
          <>
            <Avatar name={agent.username} className="agent-avatar" />
            <div className="agent-identity">
              <h3 className="agent-name" id={`agent-title-${agent.id}`}>{agent.username}</h3>
              <div className="agent-meta">
                {owner && <span className="agent-owner">{t('web.agents.ownerPrefix', owner.username)}</span>}
                <code className="agent-id">{agent.id}</code>
              </div>
            </div>
            <span className="agent-actions">
              {mcp?.url && (
                <button type="button" className="button button-secondary button-small" onClick={() => setConnecting(!connecting)}>
                  {t('web.agents.connect')}
                </button>
              )}
              <IconButton title={t('web.agents.rename')} onClick={() => setRenaming(true)}>
                <IconEdit />
              </IconButton>
              <IconButton title={t('web.agents.deleteAgent')} danger disabled={busy} onClick={remove}>
                <IconTrash />
              </IconButton>
            </span>
          </>
        )}
      </div>
      {error && <div className="error-message agent-error" role="alert">{error}</div>}
      {localMode && agent.rights && <AgentRightsEditor agent={agent} onChanged={reload} />}
      {mcp?.url && connecting && <LocalConnect agent={agent} mcp={mcp as LocalMcp & { url: string }} onClose={() => setConnecting(false)} />}
      {!localMode && <Tokens agent={agent} />}
      <details className="activity-disclosure"><summary>{t('web.activity.title')}</summary><AgentActivity agent={agent.id} full={false} onFull={showActivity} onBack={() => {}} /></details>
    </section>
  )
}

const rightDefinitions: { key: keyof AgentRights; label: StringKey; hint: StringKey }[] = [
  { key: 'editTasks', label: 'admin.rights.editTasks', hint: 'admin.rights.editTasksHint' },
  { key: 'deleteTasks', label: 'admin.rights.deleteTasks', hint: 'admin.rights.deleteTasksHint' },
  { key: 'configureProject', label: 'admin.rights.configureProject', hint: 'admin.rights.configureProjectHint' },
  { key: 'manageSeries', label: 'admin.rights.manageSeries', hint: 'admin.rights.manageSeriesHint' },
]

function rightsSummary(rights: AgentRights, t: Translate): string {
  const count = rightDefinitions.filter((item) => rights[item.key]).length
  if (count === rightDefinitions.length) return t('admin.rights.full')
  if (count === 0) return t('admin.rights.readOnly')
  return t('admin.rights.limited', count)
}

function AgentRightsEditor({ agent, onChanged, initialEditing = false }: { agent: User; onChanged: () => void; initialEditing?: boolean }) {
  const t = useT()
  const toast = useToast()
  const { busy, error, run } = useAction(onChanged)
  const [editing, setEditing] = useState(initialEditing)
  const [rights, setRights] = useState<AgentRights>(agent.rights ?? { editTasks: false, deleteTasks: false, configureProject: false, manageSeries: false })
  if (!agent.rights) return null

  const save = async (event: FormEvent) => {
    event.preventDefault()
    if (await run(() => api(`/agents/${agent.id}`, { method: 'PATCH', body: { version: agent.version, rights } }))) {
      setEditing(false)
      toast(t('admin.rights.saved', rightsSummary(rights, t)))
    }
  }

  return (
    <section className="agent-rights" aria-label={t('admin.rights.title', agent.username)}>
      <div className="agent-rights-head">
        <span className="agent-rights-summary">{t('admin.rights.edit')}: {rightsSummary(agent.rights, t)}</span>
        <button type="button" className="button button-secondary button-small" onClick={() => setEditing(!editing)} disabled={busy}>
          {t('admin.rights.edit')}
        </button>
      </div>
      {editing && (
        <form className="agent-rights-form" onSubmit={save}>
          <p className="agent-rights-lead">{t('admin.rights.lead')}</p>
          <div className="agent-rights-list">
            {rightDefinitions.map((item) => (
              <label key={item.key} className="agent-rights-option" title={t(item.hint)}>
                <input
                  type="checkbox"
                  checked={rights[item.key]}
                  onChange={(event) => setRights({ ...rights, [item.key]: event.target.checked })}
                  disabled={busy}
                />
                <span>{t(item.label)}</span>
              </label>
            ))}
          </div>
          {error && <div className="error-message" role="alert">{error}</div>}
          <div className="agent-rights-actions">
            <button type="button" className="button button-secondary button-small" onClick={() => setEditing(false)} disabled={busy}>{t('web.common.cancel')}</button>
            <button className="button button-primary button-small" type="submit" disabled={busy}>{t('web.common.save')}</button>
          </div>
        </form>
      )}
    </section>
  )
}

const lifetimes: { label: StringKey; days: number | null }[] = [
  { label: 'web.agents.lifetimeNone', days: null },
  { label: 'web.agents.lifetime30', days: 30 },
  { label: 'web.agents.lifetime90', days: 90 },
  { label: 'web.agents.lifetimeYear', days: 365 },
]

function Tokens({ agent }: { agent: User }) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const locale = useLocale()
  const { data, error: loadError, reload } = useLoad(
    async () => ({ tokens: await loadAgentTokens(agent.id), loadedAt: Date.now() }),
    [agent.id],
  )
  const tokens = data?.tokens
  const { busy, error, run } = useAction(reload)
  const [name, setName] = useState('')
  const [lifetime, setLifetime] = useState(0)
  const [issued, setIssued] = useState<{ name: string; value: string } | null>(null)

  const create = async (e: FormEvent) => {
    e.preventDefault()
    const days = lifetimes[lifetime].days
    const expiresAt = days ? new Date(Date.now() + days * 86_400_000).toISOString() : null
    let value = ''
    const ok = await run(async () => {
      const result = await api<{ token: string }>(`/agents/${agent.id}/tokens`, { method: 'POST', body: { name, expiresAt } })
      value = result.token
    })
    if (ok) {
      setIssued({ name, value })
      setName('')
    }
  }

  const revoke = async (token: AgentToken) => {
    const ok = await ask({
      title: t('web.agents.confirmRevoke', token.name),
      confirmLabel: t('web.agents.revokeToken'),
      danger: true,
    })
    if (!ok) return
    if (await run(() => api(`/agents/${agent.id}/tokens/${token.id}`, { method: 'DELETE' })))
      toast(t('admin.token.revokedMessage', token.name))
  }

  const state = (token: AgentToken) =>
    token.revokedAt
      ? t('web.agents.tokenRevoked')
      : token.expiresAt && data && Date.parse(token.expiresAt) <= data.loadedAt
        ? t('web.agents.tokenExpired')
        : null

  return (
    <div className="tokens">
      <h3 className="tokens-title">{t('web.agents.tokens')}</h3>

      {issued && <IssuedToken name={issued.name} value={issued.value} onClose={() => setIssued(null)} />}

      {loadError && <div className="error-message" role="alert">{loadError}</div>}
      {tokens?.length === 0 && (
        <div className="tokens-empty">
          <EmptyState>{t('web.agents.tokensEmpty')}</EmptyState>
        </div>
      )}
      {tokens && tokens.length > 0 && (
        <ul className="item-list">
          {tokens.map((token) => (
            <li key={token.id} className={state(token) ? 'item-row token-inactive' : 'item-row'}>
              <span className="member-info">
                <span className="item-name">
                  {token.name}
                  {state(token) && <span className="badge badge-muted">{state(token)}</span>}
                </span>
                <span className="item-meta">
                  <code>{token.prefix}…</code> · {t('web.agents.tokenIssued', formatDate(locale, token.createdAt))}
                  {token.expiresAt && ` · ${t('web.agents.tokenValidUntil', formatDate(locale, token.expiresAt))}`}
                  {' · '}
                  {token.lastUsedAt ? t('web.agents.tokenUsed', formatDateTime(locale, token.lastUsedAt)) : t('web.agents.tokenNeverUsed')}
                </span>
              </span>
              {!state(token) && (
                <span className="item-actions">
                  <IconButton title={t('web.agents.revokeToken')} danger disabled={busy} onClick={() => revoke(token)}>
                    <IconTrash />
                  </IconButton>
                </span>
              )}
            </li>
          ))}
        </ul>
      )}

      {error && <div className="error-message" role="alert">{error}</div>}

      <form className="inline-form agents-token-form" onSubmit={create} aria-busy={busy || undefined}>
        <input
          className="input agents-token-name"
          placeholder={t('web.agents.tokenNamePlaceholder')}
          aria-label={t('web.agents.tokenNamePlaceholder')}
          value={name}
          onChange={(e) => setName(e.target.value)}
          disabled={busy}
        />
        <select
          className="input select agents-token-lifetime"
          value={lifetime}
          onChange={(e) => setLifetime(Number(e.target.value))}
          aria-label={t('web.agents.lifetimeLabel')}
          disabled={busy}
        >
          {lifetimes.map((l, i) => (
            <option key={l.label} value={i}>
              {t(l.label)}
            </option>
          ))}
        </select>
        <button className="button button-small agents-token-submit" type="submit" disabled={busy || !name.trim()}>
          {t('web.agents.issueToken')}
        </button>
      </form>
    </div>
  )
}

function IssuedToken({ name, value, onClose }: { name: string; value: string; onClose: () => void }) {
  const t = useT()
  const command = `claude mcp add --transport http tasker ${window.location.origin}/mcp --header "Authorization: Bearer ${value}"`

  return (
    <div className="issued-token">
      <p>
        <strong>{t('web.agents.tokenIssuedTitle', name)}</strong> {t('web.agents.tokenCopyNow')}
      </p>
      <CopyField value={value} />
      <p className="muted">{t('web.agents.connectInClaude')}</p>
      <CopyField value={command} />
      <button type="button" className="button button-secondary button-small" onClick={onClose}>
        {t('web.agents.doneCopied')}
      </button>
    </div>
  )
}

function LocalConnect({ agent, mcp, onClose }: { agent: User; mcp: { url: string; workspace: string | null; agentHeader: string; agentTokenHeader: string }; onClose: () => void }) {
  const t = useT()
  // The agent id alone no longer selects the agent: the daemon checks a local token bound to this agent and folder.
  // The token is issued on opening the panel and shown only once (the daemon keeps its hash).
  const [token, setToken] = useState<string | null>(null)
  const [failure, setFailure] = useState<string | null>(null)
  useEffect(() => {
    let alive = true
    api<{ token: string }>(`/agents/${agent.id}/mcp-tokens`, { method: 'POST', body: { name: 'Claude Code' } })
      .then((issued) => { if (alive) setToken(issued.token) })
      .catch((err) => { if (alive) setFailure(errorText(err)) })
    return () => { alive = false }
  }, [agent.id])

  const command = token === null
    ? null
    : `claude mcp add --transport http tasker ${mcp.url} --header "${mcp.agentHeader}: ${agent.id}" --header "${mcp.agentTokenHeader}: ${token}"`
  const commonCommand = `claude mcp add --transport http tasker ${mcp.url}`

  return (
    <div className="issued-token">
      <p>
        <strong>{t('web.agents.connectTitle', agent.username)}</strong> {t('web.agents.connectRun')}
      </p>
      {failure && <div className="error-message" role="alert">{failure}</div>}
      {command ? (
        <>
          <CopyField value={command} />
          <p className="muted">{t('web.agents.connectTokenOnce')}</p>
        </>
      ) : !failure && <LoadingState />}
      <p className="muted">
        <RichText
          text={t('web.agents.connectDetails', mcp.url, mcp.workspace ? t('web.agents.connectWorkspace', mcp.workspace) : '', mcp.agentHeader, mcp.agentTokenHeader)}
        />
      </p>
      <CopyField value={commonCommand} />
      <p className="muted">{t('web.agents.daemonKeepsRunning')}</p>
      <button type="button" className="button button-secondary button-small" onClick={onClose}>
        {t('web.agents.done')}
      </button>
    </div>
  )
}

function CopyField({ value }: { value: string }) {
  const t = useT()
  const [copied, setCopied] = useState(false)

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(value)
      setCopied(true)
    } catch {
      setCopied(false)
    }
  }

  return (
    <div className="issued-token-row">
      <code className="issued-token-value">{value}</code>
      <button type="button" className="button button-secondary button-small issued-token-copy" onClick={copy}>
        {copied ? t('web.agents.copied') : t('web.agents.copy')}
      </button>
    </div>
  )
}

function formatDate(locale: string, value: string) {
  return new Date(value).toLocaleDateString(locale, { dateStyle: 'medium' })
}

function formatDateTime(locale: string, value: string) {
  return new Date(value).toLocaleString(locale, { dateStyle: 'short', timeStyle: 'short' })
}

export default AgentsSection
