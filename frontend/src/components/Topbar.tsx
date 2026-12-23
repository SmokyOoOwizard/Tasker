import { useLocation } from 'react-router'
import { useT } from '../i18n'
import { useProjectId, useProjects } from '../projects'

function Topbar() {
  const t = useT()
  const location = useLocation()
  const projectId = useProjectId()
  const { data: projects } = useProjects()

  const path = location.pathname
  const project = projectId ? projects?.find((item) => item.id === projectId) : undefined
  const section = path === '/new-project'
    ? t('web.projects.new')
    : path.startsWith('/admin')
      ? t('section.admin')
    : path.startsWith('/profile')
      ? t('web.nav.profile')
      : projectId
        ? path.includes('/settings')
          ? t('web.nav.settings')
          : path.includes('/boards')
            ? t('web.nav.boards')
            : path.includes('/problems')
              ? t('admin.page.problems')
            : path.includes('/tasks')
              ? t('taskList.title')
              : t('web.nav.tasks')
        : ''

  const rootName = project?.name ?? t('app.name')

  return (
    <header className="app-topbar">
      <div className="app-topbar-crumbs">
        {rootName && (
          <>
            <span className="app-topbar-project" title={rootName}>{rootName}</span>
            <span className="app-topbar-sep" aria-hidden="true">/</span>
          </>
        )}
        <span className="app-topbar-section">{section}</span>
      </div>
      <div className="app-topbar-spacer" />
      <div id="app-topbar-actions" className="app-topbar-actions" />
    </header>
  )
}

export default Topbar
