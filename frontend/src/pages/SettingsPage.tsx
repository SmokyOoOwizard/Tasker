import { NavLink, Navigate, useParams } from 'react-router'
import { useT } from '../i18n'
import { useLoad } from '../hooks/useLoad'
import { useLocks } from '../hooks/useLocks'
import { loadFullProjectSettings } from '../reads'
import { ErrorState, LoadingState } from '../components/ui'
import type { StringKey } from '../i18n'
import { useIsLocalMode } from '../runtime'
import EnumsSection from './settings/EnumsSection'
import FieldsSection from './settings/FieldsSection'
import LinkTypesSection from './settings/LinkTypesSection'
import MembersSection from './settings/MembersSection'
import ProjectSection from './settings/ProjectSection'
import SeriesSection from './settings/SeriesSection'
import StatusesSection from './settings/StatusesSection'
import StatusSetsSection from './settings/StatusSetsSection'
import TaskTypesSection from './settings/TaskTypesSection'
import '../styles/forms.css'
import '../styles/settings.css'

function settingsTabs(localMode: boolean): { key: string; label: StringKey }[] {
  return [
    { key: 'statuses', label: 'settings.page.statuses' },
    { key: 'status-sets', label: 'settings.page.statusSets' },
    { key: 'task-types', label: 'settings.page.types' },
    { key: 'series', label: 'settings.page.series' },
    { key: 'link-types', label: 'settings.page.linkTypes' },
    { key: 'fields', label: 'settings.page.fields' },
    { key: 'enums', label: 'settings.page.enums' },
    ...(localMode ? [] : [{ key: 'members', label: 'settings.page.members' as const }]),
    { key: 'project', label: 'settings.page.project' },
  ]
}

function SettingsPage() {
  const t = useT()
  const localMode = useIsLocalMode()
  const tabs = settingsTabs(localMode)
  const { projectId, tab } = useParams()
  const base = `/projects/${projectId}`

  if (!tabs.some((item) => item.key === tab)) return <Navigate to={`${base}/settings/statuses`} replace />

  return (
    <div className="page settings-page">
      <header className="settings-header">
        <h1 className="page-title settings-title">{t('web.settings.title')}</h1>
        <nav className="settings-tabs" aria-label={t('web.settings.title')}>
          {tabs.map((item) => (
            <NavLink
              key={item.key}
              to={`${base}/settings/${item.key}`}
              className={({ isActive }) => (isActive ? 'settings-tab active' : 'settings-tab')}
            >
              {t(item.label)}
            </NavLink>
          ))}
        </nav>
      </header>

      {tab === 'members' ? (
        <MembersSection projectId={projectId!} />
      ) : tab === 'project' ? (
        <ProjectSection projectId={projectId!} />
      ) : (
        <WorkflowTab projectId={projectId!} tab={tab!} />
      )}
    </div>
  )
}

function WorkflowTab({ projectId, tab }: { projectId: string; tab: string }) {
  const base = `/projects/${projectId}`
  const locks = useLocks(projectId)
  const { data, error, reload } = useLoad(() => loadFullProjectSettings(projectId), [projectId])

  if (!data) return error ? <ErrorState message={error} /> : <LoadingState />

  return tab === 'task-types' ? (
    <TaskTypesSection base={base} settings={data} reload={reload} locks={locks} />
  ) : tab === 'series' ? (
    <SeriesSection projectId={projectId} base={base} settings={data} reload={reload} locks={locks} />
  ) : tab === 'link-types' ? (
    <LinkTypesSection base={base} settings={data} reload={reload} locks={locks} />
  ) : tab === 'fields' ? (
    <FieldsSection base={base} projectId={projectId} settings={data} reload={reload} locks={locks} />
  ) : tab === 'enums' ? (
    <EnumsSection base={base} projectId={projectId} settings={data} reload={reload} locks={locks} />
  ) : tab === 'status-sets' ? (
    <StatusSetsSection base={base} projectId={projectId} settings={data} reload={reload} locks={locks} />
  ) : (
    <StatusesSection base={base} settings={data} reload={reload} locks={locks} />
  )
}

export default SettingsPage
