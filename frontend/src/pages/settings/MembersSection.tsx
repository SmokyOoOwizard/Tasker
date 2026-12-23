import { useId, useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router'
import { api } from '../../api'
import { useSession, type User } from '../../auth'
import Avatar from '../../components/Avatar'
import { IconPlus, IconTrash } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import { EmptyState, ErrorState, IconButton, LoadingState } from '../../components/ui'
import { useT } from '../../i18n'
import { useAction } from '../../hooks/useAction'
import { useLoad } from '../../hooks/useLoad'
import { useProjects } from '../../projects'
import { loadMembers, loadUsers } from '../../reads'
import '../../styles/settings.css'
import '../../styles/settings-members.css'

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

  const add = async (e: FormEvent) => {
    e.preventDefault()
    if (await run(() => api(`${base}/members`, { method: 'POST', body: { userId: selected } })))
      toast(t('settings.memberAdded'))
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

  const problem = error ?? loadError

  return (
    <section className="settings-section members-section" aria-labelledby={titleId}>
      <h2 className="settings-section-title" id={titleId}>
        {t('web.settings.members')}
      </h2>
      <p className="members-hint">{t('web.members.hint')}</p>

      <ul className="members-list" aria-label={t('web.settings.members')}>
        {data.members.map((member) => (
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
            </span>
            <span className="members-actions">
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
        ))}
      </ul>

      {problem && (
        <div className="error-message members-error" role="alert">
          {problem}
        </div>
      )}

      {candidates.length === 0 ? (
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
