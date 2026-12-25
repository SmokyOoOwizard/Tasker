import { NavLink, Navigate, useParams } from 'react-router'
import { useSession } from '../auth'
import { ErrorState } from '../components/ui'
import AdminProblemsBadge from '../components/AdminProblemsBadge'
import { useT } from '../i18n'
import { useIsLocalMode } from '../runtime'
import AdminProblemsSection from './AdminProblemsSection'
import LocalAdminPage from './LocalAdminPage'
import AdminUsersSection from './AdminUsersSection'
import { LanguageCard, ServerProfile } from './ProfilePage'
import AgentsSection from './profile/AgentsSection'
import '../styles/profile-page.css'
import '../styles/admin.css'

function AdminPage() {
  const t = useT()
  const user = useSession()?.user
  const localMode = useIsLocalMode()
  const { tab } = useParams()

  if (localMode) return <LocalAdminPage tab={tab} />
  if (!user?.isAdmin || user.isAgent) {
    return (
      <div className="page profile-page admin-page">
        <h1 className="profile-title">{t('section.admin')}</h1>
        <ErrorState message={t('web.admin.serverOnly')} />
      </div>
    )
  }
  if (!tab) return <Navigate to="/admin/users" replace />
  if (!['users', 'agents', 'problems', 'profile'].includes(tab)) return <Navigate to="/admin/users" replace />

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
          <NavLink to="/admin/problems" className={({ isActive }) => (isActive ? 'profile-tab active' : 'profile-tab')}>
            {t('admin.page.problems')}
            <AdminProblemsBadge allProjects />
          </NavLink>
          <NavLink to="/admin/profile" className={({ isActive }) => (isActive ? 'profile-tab active' : 'profile-tab')}>
            {t('admin.page.profile')}
          </NavLink>
        </nav>
      </header>
      {tab === 'agents' ? (
        <div className="profile-agents"><AgentsSection /></div>
      ) : tab === 'problems' ? (
        <AdminProblemsSection />
      ) : tab === 'profile' ? (
        <div className="profile-content">
          <ServerProfile user={user} />
          <LanguageCard />
        </div>
      ) : (
        <AdminUsersSection />
      )}
    </div>
  )
}

export default AdminPage
