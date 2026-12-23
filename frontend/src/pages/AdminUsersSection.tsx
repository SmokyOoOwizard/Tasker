import { useState, type FormEvent } from 'react'
import { api } from '../api'
import { useSession } from '../auth'
import Avatar from '../components/Avatar'
import { IconPlus, IconTrash } from '../components/Icons'
import { useConfirm, useToast } from '../components/feedback'
import { EmptyState, ErrorState, IconButton, LoadingState } from '../components/ui'
import { useAction } from '../hooks/useAction'
import { useLoad } from '../hooks/useLoad'
import { useT } from '../i18n'
import { loadUsers } from '../reads'
import '../styles/admin.css'

function AdminUsersSection() {
  const t = useT()
  const me = useSession()?.user
  const toast = useToast()
  const ask = useConfirm()
  const { data, error: loadError, reload } = useLoad(loadUsers, [])
  const { busy, error, run } = useAction(reload)
  const [createOpen, setCreateOpen] = useState(false)
  const [username, setUsername] = useState('')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [isAdmin, setIsAdmin] = useState(false)

  if (loadError && !data) return <ErrorState message={loadError} />
  if (!data) return <LoadingState />

  const users = data.filter((user) => user.kind === 'human')

  const create = async (event: FormEvent) => {
    event.preventDefault()
    if (!username.trim() || !email.trim() || !password) return
    if (await run(() => api('/users', {
      method: 'POST',
      body: {
        username: username.trim(),
        email: email.trim(),
        password,
        isAdmin,
      },
    }))) {
      toast(t('web.admin.userCreated', username.trim()))
      setUsername('')
      setEmail('')
      setPassword('')
      setIsAdmin(false)
      setCreateOpen(false)
    }
  }

  const toggleAdmin = async (userId: string, next: boolean, version: string) => {
    if (await run(() => api(`/users/${userId}`, { method: 'PATCH', body: { isAdmin: next, version } }))) {
      toast(t('web.admin.userSaved'))
    }
  }

  const remove = async (userId: string, userName: string, version: string) => {
    const ok = await ask({
      title: t('web.admin.confirmDelete', userName),
      confirmLabel: t('web.common.delete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!ok) return
    if (await run(() => api(`/users/${userId}?version=${encodeURIComponent(version)}`, { method: 'DELETE' }))) {
      toast(t('web.admin.userDeleted', userName))
    }
  }

  return (
    <section className="admin-users" aria-label={t('admin.users.title')}>
      <div className="admin-users-toolbar">
        <button type="button" className="button button-primary button-small" onClick={() => setCreateOpen(!createOpen)}>
          <IconPlus />
          {t('web.admin.createUser')}
        </button>
      </div>
      {error && <div className="error-message" role="alert">{error}</div>}
      {createOpen && (
        <form className="admin-create-form" onSubmit={create}>
          <div className="admin-create-row">
            <label className="admin-field">
              <span>{t('web.common.username')}</span>
              <input className="input" value={username} onChange={(event) => setUsername(event.target.value)} disabled={busy} autoFocus required />
            </label>
            <label className="admin-field">
              <span>{t('web.common.email')}</span>
              <input className="input" type="email" value={email} onChange={(event) => setEmail(event.target.value)} disabled={busy} required />
            </label>
          </div>
          <label className="admin-field">
            <span>{t('web.common.password')}</span>
            <input className="input" type="password" value={password} onChange={(event) => setPassword(event.target.value)} disabled={busy} autoComplete="new-password" required />
          </label>
          <label className="admin-checkbox">
            <input type="checkbox" checked={isAdmin} onChange={(event) => setIsAdmin(event.target.checked)} disabled={busy} />
            <span>{t('admin.roles.admin')}</span>
          </label>
          <div className="admin-create-actions">
            <button type="button" className="button button-secondary button-small" onClick={() => setCreateOpen(false)} disabled={busy}>{t('web.common.cancel')}</button>
            <button type="submit" className="button button-primary button-small" disabled={busy || !username.trim() || !email.trim() || !password}>{t('web.common.save')}</button>
          </div>
        </form>
      )}
      {users.length === 0 ? (
        <EmptyState>{t('web.admin.usersEmpty')}</EmptyState>
      ) : (
        <div className="admin-user-list">
          {users.map((user) => (
            <section key={user.id} className="admin-user-card" aria-label={user.username}>
              <Avatar name={user.username} className="admin-user-avatar" />
              <div className="admin-user-identity">
                <div className="admin-user-name">{user.username}</div>
                <div className="admin-user-meta">
                  {user.email ?? '—'}
                  {user.id === me?.id && <span className="admin-user-you">{t('taskDetail.commentYou')}</span>}
                </div>
              </div>
              <span className={user.isAdmin ? 'admin-role is-admin' : 'admin-role'}>{user.isAdmin ? t('admin.roles.admin') : t('admin.roles.user')}</span>
              <div className="admin-user-actions">
                <button
                  type="button"
                  className="button button-secondary button-small"
                  disabled={busy || user.id === me?.id}
                  onClick={() => void toggleAdmin(user.id, !user.isAdmin, user.version)}
                >
                  {user.isAdmin ? t('web.admin.removeAdmin') : t('web.admin.makeAdmin')}
                </button>
                <IconButton
                  title={t('web.common.delete')}
                  danger
                  disabled={busy || user.id === me?.id}
                  onClick={() => void remove(user.id, user.username, user.version)}
                >
                  <IconTrash />
                </IconButton>
              </div>
            </section>
          ))}
        </div>
      )}
    </section>
  )
}

export default AdminUsersSection
