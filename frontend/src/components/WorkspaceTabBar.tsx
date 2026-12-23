import { useEffect, useState } from 'react'
import { useLocation } from 'react-router'
import { useT } from '../i18n'
import { workspaceBase } from '../workspace'
import { loadWorkspaceTabs, saveWorkspaceTabs, snapshotFor, workspaceTitle, type WorkspaceTabsState } from '../workspaceTabs'
import { IconFolder, IconPlus, IconX } from './Icons'
import '../styles/workspace-tabs.css'

function WorkspaceTabBar() {
  const t = useT()
  const location = useLocation()
  const currentSnapshot = `${location.pathname}${location.search}`
  const [state, setState] = useState<WorkspaceTabsState>(() => loadWorkspaceTabs(workspaceBase, currentSnapshot))

  useEffect(() => {
    // The router location is external here; synchronize the saved tab snapshot with it.
    // oxlint-disable-next-line react/set-state-in-effect
    setState((previous) => {
      const tabs = previous.tabs.includes(workspaceBase) ? previous.tabs : [...previous.tabs, workspaceBase]
      const recents = previous.recents.filter((base) => base !== workspaceBase)
      const snapshot = previous.snapshots[workspaceBase]
      const storedSnapshot = currentSnapshot === '/' ? (snapshot ?? '/') : currentSnapshot
      if (previous.active === workspaceBase && previous.tabs.length === tabs.length && snapshot === storedSnapshot && recents.length === previous.recents.length) {
        return previous
      }
      return {
        ...previous,
        tabs,
        active: workspaceBase,
        recents,
        snapshots: { ...previous.snapshots, [workspaceBase]: storedSnapshot },
      }
    })
  }, [currentSnapshot])

  useEffect(() => {
    saveWorkspaceTabs(state)
  }, [state])

  const switchTo = (base: string) => {
    if (base === workspaceBase) return
    const next: WorkspaceTabsState = {
      ...state,
      active: base,
      recents: state.recents.filter((item) => item !== base),
      snapshots: { ...state.snapshots, [workspaceBase]: currentSnapshot },
    }
    saveWorkspaceTabs(next)
    setState(next)
    window.location.assign(base + snapshotFor(base, next.snapshots))
  }

  const closeTab = (base: string) => {
    const index = state.tabs.indexOf(base)
    if (index < 0) return
    const tabs = state.tabs.filter((item) => item !== base)
    const recents = [...state.recents.filter((item) => item !== base), base].slice(-8)
    let active = state.active
    let destination: string | null = null
    if (state.active === base) {
      active = tabs[Math.min(index, tabs.length - 1)] ?? null
      destination = active ? active + snapshotFor(active, state.snapshots) : '/'
    }
    const next: WorkspaceTabsState = { ...state, tabs, recents, active }
    saveWorkspaceTabs(next)
    if (destination) {
      window.location.assign(destination)
      return
    }
    setState(next)
  }

  const openRecent = (base: string) => {
    const next: WorkspaceTabsState = {
      ...state,
      tabs: state.tabs.includes(base) ? state.tabs : [...state.tabs, base],
      recents: state.recents.filter((item) => item !== base),
      active: base,
      snapshots: { ...state.snapshots, [workspaceBase]: currentSnapshot },
    }
    saveWorkspaceTabs(next)
    setState(next)
    window.location.assign(base + snapshotFor(base, next.snapshots))
  }

  return (
    <header className="workspace-tabbar" aria-label={t('workspace.openTabs')}>
      <div className="workspace-tabbar-scroll">
        {state.tabs.map((base) => {
          const active = base === workspaceBase
          return (
            <div key={base} className={active ? 'workspace-tab is-active' : 'workspace-tab'}>
              <button
                type="button"
                className="workspace-tab-title"
                onClick={() => switchTo(base)}
                title={workspaceTitle(base)}
                aria-current={active ? 'page' : undefined}
              >
                <IconFolder />
                <span className="workspace-tab-name">{workspaceTitle(base)}</span>
              </button>
              <button
                type="button"
                className="workspace-tab-close"
                title={t('workspace.closeTab')}
                aria-label={t('workspace.closeTab')}
                onClick={() => closeTab(base)}
              >
                <IconX />
              </button>
            </div>
          )
        })}
        <a className="workspace-tab-add" href="/" title={t('workspace.open')} aria-label={t('workspace.open')}>
          <IconPlus />
          <span>{t('workspace.open')}</span>
        </a>
      </div>
      {state.recents.length > 0 && (
        <details className="workspace-tab-recent">
          <summary>{t('workspace.recent')}</summary>
          <div className="workspace-tab-recent-menu">
            {state.recents.map((base) => (
              <button key={base} type="button" onClick={() => openRecent(base)} title={workspaceTitle(base)}>
                <IconFolder />
                <span>{workspaceTitle(base)}</span>
              </button>
            ))}
          </div>
        </details>
      )}
    </header>
  )
}

export default WorkspaceTabBar
