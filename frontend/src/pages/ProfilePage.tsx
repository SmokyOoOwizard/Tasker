import { useState, type FormEvent } from 'react'
import { NavLink, Navigate, useParams } from 'react-router'
import { api } from '../api'
import { signIn, updateSessionUser, useSession, type User } from '../auth'
import Avatar from '../components/Avatar'
import LanguageSelect from '../components/LanguageSelect'
import { ApiError, errorText } from '../errors'
import { useLocale, useT } from '../i18n'
import { loadMe } from '../reads'
import { useIsLocalMode } from '../runtime'
import { useCurrentProvider } from '../projects'
import AgentsSection from './profile/AgentsSection'
import AppSettingsCard from './profile/AppSettingsCard'
import '../styles/forms.css'
import '../styles/settings.css'
import '../styles/profile-page.css'

function ProfilePage() {
  const t = useT()
  const user = useSession()?.user
  const localMode = useIsLocalMode()
  const { tab } = useParams()

  if (tab && tab !== 'agents') return <Navigate to="/profile" replace />

  return (
    <div className="page profile-page">
      <header className="profile-head">
        <h1 className="page-title profile-title">{t('web.profile.title')}</h1>
        <nav className="profile-tabs" aria-label={t('web.profile.title')}>
          <NavLink to="/profile" end className={({ isActive }) => (isActive ? 'profile-tab active' : 'profile-tab')}>
            {t('web.profile.tabProfile')}
          </NavLink>
          <NavLink to="/profile/agents" className={({ isActive }) => (isActive ? 'profile-tab active' : 'profile-tab')}>
            {t('web.profile.tabAgents')}
          </NavLink>
        </nav>
      </header>
      {tab === 'agents' ? (
        <div className="profile-agents">
          <AgentsSection />
        </div>
      ) : (
        <div className="profile-content">
          {localMode || !user ? <LocalProfile /> : <ServerProfile user={user} />}
          <LanguageCard />
          <AppSettingsCard />
        </div>
      )}
    </div>
  )
}

function LanguageCard() {
  const t = useT()
  return (
    <section className="profile-card profile-form profile-language" aria-labelledby="profile-language-title">
      <h2 className="profile-card-title" id="profile-language-title">{t('web.language.title')}</h2>
      <LanguageSelect id="profile-language" />
    </section>
  )
}

export function LocalProfile() {
  const t = useT()
  const provider = useCurrentProvider()
  const folder = provider?.path ?? provider?.name ?? ''
  return (
    <>
      <section className="profile-card profile-user">
        <Avatar className="profile-avatar" />
        <div className="profile-user-body">
          <div className="profile-name">{t('web.profile.localMode')}</div>
          <div className="profile-meta">{t('web.profile.folder', folder)}</div>
        </div>
      </section>
      <section className="profile-card profile-local-note">
        <p>{t('web.profile.localInfo')}</p>
      </section>
    </>
  )
}

function ServerProfile({ user }: { user: User }) {
  const t = useT()
  const locale = useLocale()
  return (
    <>
      <section className="profile-card profile-user">
        <Avatar name={user.username} className="profile-avatar" />
        <div className="profile-user-body">
          <div className="profile-name">
            <span className="profile-username">{user.username}</span>
            {user.isAdmin && <span className="badge profile-badge">{t('web.profile.admin')}</span>}
          </div>
          <div className="profile-meta">
            {t('web.profile.since', user.email ?? '', new Date(user.createdAt).toLocaleDateString(locale, { dateStyle: 'long' }))}
          </div>
        </div>
      </section>
      <AccountForm key={user.version} user={user} />
      <PasswordForm user={user} />
    </>
  )
}

type Status = { kind: 'error' | 'success'; text: string } | null

function StatusMessage({ status }: { status: Status }) {
  if (!status) return null
  return (
    <div
      className={status.kind === 'error' ? 'error-message' : 'success-message'}
      role={status.kind === 'error' ? 'alert' : 'status'}
    >
      {status.text}
    </div>
  )
}

function AccountForm({ user }: { user: User }) {
  const t = useT()
  const [username, setUsername] = useState(user.username)
  const [email, setEmail] = useState(user.email ?? '')
  const [status, setStatus] = useState<Status>(null)
  const [busy, setBusy] = useState(false)

  const changed = username !== user.username || email !== (user.email ?? '')

  const save = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setStatus(null)
    try {
      const updated = await api<User>(`/users/${user.id}`, {
        method: 'PATCH',
        body: { username, email, version: user.version },
      })
      updateSessionUser(updated)
    } catch (err) {
      if (err instanceof ApiError && err.code === 'entity.modified') {
        updateSessionUser(await loadMe())
        return
      }
      setStatus({ kind: 'error', text: errorText(err) })
    } finally {
      setBusy(false)
    }
  }

  return (
    <form className="profile-card profile-form" onSubmit={save} aria-labelledby="profile-account-title">
      <h2 className="profile-card-title" id="profile-account-title">{t('web.profile.tabProfile')}</h2>
      <div className="profile-field-row">
        <div className="form-group">
          <label htmlFor="profile-username">{t('web.common.username')}</label>
          <input id="profile-username" value={username} onChange={(e) => setUsername(e.target.value)} required />
        </div>
        <div className="form-group">
          <label htmlFor="profile-email">{t('web.common.email')}</label>
          <input id="profile-email" type="email" value={email} onChange={(e) => setEmail(e.target.value)} required />
        </div>
      </div>
      <StatusMessage status={status} />
      <div className="profile-actions">
        <button className="button" type="submit" disabled={busy || !changed} aria-busy={busy || undefined}>
          {t('web.common.save')}
        </button>
      </div>
    </form>
  )
}

function PasswordForm({ user }: { user: User }) {
  const t = useT()
  const [status, setStatus] = useState<Status>(null)
  const [busy, setBusy] = useState(false)

  const save = async (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault()
    const form = e.currentTarget
    const data = new FormData(form)
    const currentPassword = String(data.get('currentPassword'))
    const newPassword = String(data.get('newPassword'))
    if (newPassword !== data.get('repeatPassword')) {
      setStatus({ kind: 'error', text: t('web.profile.passwordMismatch') })
      return
    }

    setBusy(true)
    setStatus(null)
    try {
      await api(`/users/${user.id}/password`, { method: 'POST', body: { currentPassword, newPassword } })
      await signIn(user.username, newPassword)
      form.reset()
      setStatus({ kind: 'success', text: t('web.profile.passwordChanged') })
    } catch (err) {
      setStatus({ kind: 'error', text: errorText(err) })
    } finally {
      setBusy(false)
    }
  }

  return (
    <form className="profile-card profile-form" onSubmit={save} aria-labelledby="profile-password-title">
      <h2 className="profile-card-title" id="profile-password-title">{t('web.profile.changePassword')}</h2>
      <input type="text" name="username" autoComplete="username" value={user.username} readOnly hidden />
      <div className="form-group">
        <label htmlFor="current-password">{t('web.profile.currentPassword')}</label>
        <input id="current-password" name="currentPassword" type="password" autoComplete="current-password" required />
      </div>
      <div className="profile-field-row">
        <div className="form-group">
          <label htmlFor="new-password">{t('web.profile.newPassword')}</label>
          <input
            id="new-password"
            name="newPassword"
            type="password"
            autoComplete="new-password"
            minLength={8}
            required
            aria-describedby="new-password-hint"
          />
          <span id="new-password-hint" className="form-hint">{t('web.profile.passwordHint')}</span>
        </div>
        <div className="form-group">
          <label htmlFor="repeat-password">{t('web.profile.repeatPassword')}</label>
          <input id="repeat-password" name="repeatPassword" type="password" autoComplete="new-password" minLength={8} required />
        </div>
      </div>
      <StatusMessage status={status} />
      <div className="profile-actions">
        <button className="button button-secondary" type="submit" disabled={busy} aria-busy={busy || undefined}>
          {t('web.profile.changePassword')}
        </button>
      </div>
    </form>
  )
}

export { LanguageCard, ServerProfile }
export default ProfilePage
