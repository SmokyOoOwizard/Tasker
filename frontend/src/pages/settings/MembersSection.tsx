import { useId, useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router'
import { api } from '../../api'
import { useSession, type AgentRights, type User } from '../../auth'
import Avatar from '../../components/Avatar'
import { IconPlus, IconTrash } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import { EmptyState, ErrorState, IconButton, LoadingState } from '../../components/ui'
import { useT, type Translate } from '../../i18n'
import { useAction } from '../../hooks/useAction'
import { useLoad } from '../../hooks/useLoad'
import { useProjects } from '../../projects'
import { loadMembers, loadUsers } from '../../reads'
import '../../styles/settings.css'
import '../../styles/settings-members.css'

const rightsFields = [
  { key: 'editTasks', label: 'admin.rights.editTasks', hint: 'admin.rights.editTasksHint' },
  { key: 'deleteTasks', label: 'admin.rights.deleteTasks', hint: 'admin.rights.deleteTasksHint' },
  { key: 'configureProject', label: 'admin.rights.configureProject', hint: 'admin.rights.configureProjectHint' },
  { key: 'manageSeries', label: 'admin.rights.manageSeries', hint: 'admin.rights.manageSeriesHint' },
] as const

function rightsSummary(rights: AgentRights, t: Translate): string {
  const count = rightsFields.filter((field) => rights[field.key]).length
  if (count === rightsFields.length) return t('admin.rights.full')
  if (count === 0) return t('admin.rights.readOnly')
  return t('admin.rights.limited', count)
}

const fullRights: AgentRights = { editTasks: true, deleteTasks: true, configureProject: true, manageSeries: true }

function MemberRightsEditor({ member, initialRights, submitLabel, busy, onCancel, onSave }: {
  member: User
  initialRights?: AgentRights
  submitLabel?: string
  busy: boolean
  onCancel: () => void
  onSave: (rights: AgentRights) => void
}) {
  const t = useT()
  const [rights, setRights] = useState<AgentRights>(initialRights ?? member.rights ?? {
    editTasks: false,
    deleteTasks: false,
    configureProject: false,
    manageSeries: false,
  })

  return (
    <form
      className="members-rights-panel"
      aria-label={t('admin.rights.title', member.username)}
      onSubmit={(event) => {
        event.preventDefault()
        onSave(rights)
      }}
    >
      <h3 className="members-rights-title">{t('admin.rights.title', member.username)}</h3>
      <p className="members-rights-lead">{t('admin.rights.scopeProject')}</p>
      <div className="members-rights-grid">
        {rightsFields.map((field) => (
          <label key={field.key} className="members-rights-option" title={t(field.hint)}>
            <input
              type="checkbox"
              checked={rights[field.key]}
              onChange={(event) => setRights({ ...rights, [field.key]: event.target.checked })}
              disabled={busy}
            />
            <span>{t(field.label)}</span>
          </label>
        ))}
      </div>
      <div className="members-rights-actions">
        <button type="button" className="button button-secondary button-small" onClick={onCancel} disabled={busy}>
          {t('web.common.cancel')}
        </button>
        <button type="submit" className="button button-primary button-small" disabled={busy}>
          {submitLabel ?? t('web.common.save')}
        </button>
      </div>
    </form>
  )
}

function MembersSection({ projectId }: { projectId: string }) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const base = `/projects/${projectId}`
  const me = useSession()?.user
  const projects = useProjects()
  const navigate = useNavigate()
  const titleId = useId()
  const { data, error: loadError, reload } = useLoad(async () => {
    const [members, users] = await Promise.all([loadMembers(projectId), loadUsers()])
    return { members, users }
  }, [projectId])
  const { busy, error, setError, run } = useAction(reload)
  const [userId, setUserId] = useState('')
  const [rightsMemberId, setRightsMemberId] = useState<string | null>(null)
  const [addAgent, setAddAgent] = useState<User | null>(null)

  if (!data || !me)
    return (
      <section className="settings-section members-section" aria-labelledby={titleId}>
        <h2 className="settings-section-title" id={titleId}>
          {t('web.settings.members')}
        </h2>
        {loadError ? <ErrorState message={loadError} /> : <LoadingState />}
      </section>
    )

  const memberIds = new Set(data.members.map((m) => m.id))
  const candidates = data.users.filter(
    (u) => !memberIds.has(u.id) && (u.kind === 'human' || me.isAdmin || u.ownerId === me.id),
  )
  const selected = candidates.some((u) => u.id === userId) ? userId : (candidates[0]?.id ?? '')
  const humans = data.members.filter((member) => member.kind === 'human').length
  const rightsMember = data.members.find((member) => member.id === rightsMemberId && member.kind === 'agent')

  const addMember = async (id: string, rights?: AgentRights) => {
    const ok = await run(() => api(`${base}/members`, {
      method: 'POST',
      body: rights ? { userId: id, rights } : { userId: id },
    }))
    if (ok) {
      toast(t('settings.memberAdded'))
      setAddAgent(null)
    }
  }

  const add = async (e: FormEvent) => {
    e.preventDefault()
    const user = candidates.find((candidate) => candidate.id === selected)
    if (!user) return
    if (user.kind === 'agent') {
      setRightsMemberId(null)
      setAddAgent(user)
      return
    }
    await addMember(user.id)
  }

  const remove = async (member: User) => {
    if (member.kind === 'human' && humans <= 1) {
      const message = t('error.project.lastPerson')
      setError(message)
      toast(message, 'error')
      return
    }
    const self = member.id === me.id
    const question = self
      ? t('web.members.confirmLeave')
      : t('web.members.confirmRemove', member.username)
    const confirmed = await ask({
      title: question,
      confirmLabel: self ? t('web.members.leave') : t('web.members.remove'),
      danger: true,
    })
    if (!confirmed) return
    const ok = await run(() => api(`${base}/members/${member.id}`, { method: 'DELETE' }))
    if (ok) toast(t('settings.memberRemoved'))
    if (ok && self && !me.isAdmin) {
      projects.reload()
      navigate('/', { replace: true })
    }
  }

  const saveRights = async (member: User, rights: AgentRights) => {
    if (await run(() => api(`${base}/members/${member.id}`, { method: 'PATCH', body: { rights } }))) {
      toast(t('settings.memberRightsSaved'))
      setRightsMemberId(null)
    }
  }

  const problem = error ?? loadError
  const ownerOf = (member: User): User | undefined => {
    if (!member.ownerId) return undefined
    return data.users.find((user) => user.id === member.ownerId)
      ?? data.members.find((candidate) => candidate.id === member.ownerId)
  }

  return (
    <section className="settings-section members-section" aria-labelledby={titleId}>
      <h2 className="settings-section-title" id={titleId}>
        {t('web.settings.members')}
      </h2>
      <p className="settings-lead">{t('settings.membersLead')}</p>
      <p className="members-hint">{t('web.members.hint')}</p>

      <ul className="members-list" aria-label={t('web.settings.members')}>
        {data.members.map((member) => {
          const owner = member.kind === 'agent' ? ownerOf(member) : undefined
          return (
            <li key={member.id} className="members-row">
              <Avatar
                name={member.username}
                className={member.kind === 'agent' ? 'members-avatar members-avatar-agent' : 'members-avatar'}
              />
              <span className="members-main">
                <span className="members-name">
                  <span className="members-username">{member.username}</span>
                  {member.id === me.id && (
                    <span className="badge members-badge members-badge-you">{t('web.members.you')}</span>
                  )}
                  {member.kind === 'agent' && (
                    <span className="badge members-badge members-badge-agent">{t('web.members.agent')}</span>
                  )}
                  {member.isAdmin && (
                    <span className="badge members-badge members-badge-admin">{t('web.members.admin')}</span>
                  )}
                </span>
                {member.email && <span className="members-email">{member.email}</span>}
                {owner && (
                  <span className="members-email members-owner">{t('settings.memberAgentOf', owner.username)}</span>
                )}
                {member.kind === 'agent' && member.rights && (
                  <span className="members-email members-rights-summary">{rightsSummary(member.rights, t)}</span>
                )}
              </span>
              <span className="members-actions">
                {member.kind === 'agent' && member.rights && (
                  <button
                    type="button"
                    className="button button-secondary button-small members-rights-open"
                    aria-expanded={rightsMemberId === member.id}
                    onClick={() => {
                      setAddAgent(null)
                      setRightsMemberId(rightsMemberId === member.id ? null : member.id)
                    }}
                    disabled={busy}
                  >
                    {t('admin.rights.edit')}
                  </button>
                )}
                <IconButton
                  title={member.id === me.id ? t('web.members.leave') : t('web.members.remove')}
                  danger
                  disabled={busy}
                  onClick={() => remove(member)}
                >
                  <IconTrash />
                </IconButton>
              </span>
            </li>
          )
        })}
      </ul>

      {rightsMember && (
        <MemberRightsEditor
          key={rightsMember.id}
          member={rightsMember}
          busy={busy}
          onCancel={() => setRightsMemberId(null)}
          onSave={(rights) => void saveRights(rightsMember, rights)}
        />
      )}

      {addAgent && (
        <MemberRightsEditor
          key={`add:${addAgent.id}`}
          member={addAgent}
          initialRights={fullRights}
          submitLabel={t('settings.memberAdd')}
          busy={busy}
          onCancel={() => setAddAgent(null)}
          onSave={(rights) => void addMember(addAgent.id, rights)}
        />
      )}

      {problem && (
        <div className="error-message members-error" role="alert">
          {problem}
        </div>
      )}

      {addAgent ? null : candidates.length === 0 ? (
        <div className="members-empty">
          <EmptyState>{t('web.members.nobody')}</EmptyState>
        </div>
      ) : (
        <form className="members-add" onSubmit={add}>
          <select
            className="select members-add-select"
            value={selected}
            onChange={(e) => setUserId(e.target.value)}
            aria-label={t('web.members.user')}
          >
            {candidates.map((u) => (
              <option key={u.id} value={u.id}>
                {u.username}
                {u.kind === 'agent' ? ` ${t('web.members.agentSuffix')}` : u.email ? ` — ${u.email}` : ''}
              </option>
            ))}
          </select>
          <button className="button members-add-submit" type="submit" disabled={busy || !selected}>
            <IconPlus />
            {t('web.common.add')}
          </button>
        </form>
      )}
    </section>
  )
}

export default MembersSection
