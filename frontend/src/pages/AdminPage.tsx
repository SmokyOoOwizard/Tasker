import { NavLink, Navigate, useParams } from 'react-router'
import { useSession } from '../auth'
import { ErrorState } from '../components/ui'
import { useT } from '../i18n'
import { isDesktop } from '../workspace'
import AdminUsersSection from './AdminUsersSection'
import AgentsSection from './profile/AgentsSection'
import '../styles/profile-page.css'
import '../styles/admin.css'

function AdminPage() {
  const t = useT()
  const user = useSession()?.user
  const { tab } = useParams()

  if (isDesktop || !user?.isAdmin || user.isAgent) {
    return (
      <div className="page profile-page admin-page">
        <h1 className="profile-title">{t('section.admin')}</h1>
        <ErrorState message={t('web.admin.serverOnly')} />
      </div>
    )
  }
  if (!tab) return <Navigate to="/admin/users" replace />
  if (tab !== 'users' && tab !== 'agents') return <Navigate to="/admin/users" replace />

  return (
    <div className="page profile-page admin-page">
      <header className="profile-head">
        <h1 className="profile-title">{t('section.admin')}</h1>
        <p className="admin-lead">{t('web.admin.lead')}</p>
        <nav className="profile-tabs" aria-label={t('section.admin')}>
          <NavLink to="/admin/users" className={({ isActive }) => (isActive ? 'profile-tab active' : 'profile-tab')}>
            {t('admin.users.title')}
          </NavLink>
          <NavLink to="/admin/agents" className={({ isActive }) => (isActive ? 'profile-tab active' : 'profile-tab')}>
            {t('admin.page.agents')}
          </NavLink>
        </nav>
      </header>
      {tab === 'agents' ? (
        <div className="profile-agents"><AgentsSection /></div>
      ) : (
        <AdminUsersSection />
      )}
    </div>
  )
}

export default AdminPage
