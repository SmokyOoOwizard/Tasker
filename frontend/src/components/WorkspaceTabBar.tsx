import { useEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { useLocation } from 'react-router'
import { useT } from '../i18n'
import { useProjectCatalog } from '../projects'
import { projectAtBasePath } from '../projectCatalog'
import { workspaceBase } from '../workspace'
import {
  closeWorkspaceTab,
  duplicateWorkspaceTab,
  loadWorkspaceTabs,
  newWorkspaceTabId,
  openWorkspaceBase,
  saveWorkspaceTabs,
  snapshotFor,
  switchWorkspaceTab,
  workspaceTabDestination,
  workspaceTitle,
  type WorkspaceTab,
  type WorkspaceTabsState,
} from '../workspaceTabs'
import { IconFolder, IconPlus, IconX } from './Icons'
import '../styles/workspace-tabs.css'

type TabMenu = { tabId: string; x: number; y: number }

function WorkspaceTabBar() {
  const t = useT()
  const location = useLocation()
  const { data: catalog } = useProjectCatalog()
  const currentSnapshot = `${location.pathname}${location.search}`
  const [state, setState] = useState<WorkspaceTabsState>(() => loadWorkspaceTabs(workspaceBase, currentSnapshot))
  const [menu, setMenu] = useState<TabMenu | null>(null)
  const menuRef = useRef<HTMLDivElement>(null)
  const menuReturnFocus = useRef<HTMLElement | null>(null)

  useEffect(() => {
    // The router location is external here; synchronize the selected tab's
    // snapshot with it. A duplicate tab has the same base, so the tab id — not
    // the workspace base — decides which snapshot is updated.
    // oxlint-disable-next-line react/set-state-in-effect
    setState((previous) => {
      let tabs = previous.tabs
      let activeTab = tabs.find((tab) => tab.id === previous.active && tab.base === workspaceBase)
        ?? tabs.find((tab) => tab.base === workspaceBase)
      if (!activeTab) {
        activeTab = { id: newWorkspaceTabId(), base: workspaceBase }
        tabs = [...tabs, activeTab]
      }
      const snapshot = previous.snapshots[activeTab.id]
      const storedSnapshot = currentSnapshot === '/' ? (snapshot ?? '/') : currentSnapshot
      const recents = previous.recents.filter((base) => base !== workspaceBase)
      if (previous.active === activeTab.id && tabs === previous.tabs && snapshot === storedSnapshot && recents.length === previous.recents.length) {
        return previous
      }
      return {
        ...previous,
        tabs,
        active: activeTab.id,
        recents,
        snapshots: { ...previous.snapshots, [activeTab.id]: storedSnapshot },
      }
    })
  }, [currentSnapshot])

  useEffect(() => {
    saveWorkspaceTabs(state)
  }, [state])

  useEffect(() => {
    if (!menu) return
    menuRef.current?.querySelector<HTMLButtonElement>('[role="menuitem"]')?.focus()
    const closeOnOutside = (event: PointerEvent) => {
      if (menuRef.current?.contains(event.target as Node)) return
      setMenu(null)
    }
    const closeOnMove = () => setMenu(null)
    document.addEventListener('pointerdown', closeOnOutside)
    window.addEventListener('resize', closeOnMove)
    window.addEventListener('scroll', closeOnMove, true)
    window.addEventListener('blur', closeOnMove)
    return () => {
      document.removeEventListener('pointerdown', closeOnOutside)
      window.removeEventListener('resize', closeOnMove)
      window.removeEventListener('scroll', closeOnMove, true)
      window.removeEventListener('blur', closeOnMove)
    }
  }, [menu])

  const switchTo = (tabId: string) => {
    const next = switchWorkspaceTab(state, tabId, currentSnapshot)
    if (!next) return
    saveWorkspaceTabs(next)
    setState(next)
    window.location.assign(workspaceTabDestination(next, tabId))
  }

  const closeTab = (tabId: string) => {
    const result = closeWorkspaceTab(state, tabId)
    if (!result) return
    saveWorkspaceTabs(result.state)
    if (result.destination) {
      window.location.assign(result.destination)
      return
    }
    setState(result.state)
  }

  const duplicateTab = (tabId: string) => {
    const next = duplicateWorkspaceTab(state, tabId, currentSnapshot)
    if (!next) return
    saveWorkspaceTabs(next)
    setState(next)
    const destination = workspaceTabDestination(next, next.active)
    if (destination !== `${window.location.pathname}${window.location.search}`) window.location.assign(destination)
  }

  const openRecent = (base: string) => {
    const next = openWorkspaceBase(state, base, currentSnapshot)
    if (!next) return
    saveWorkspaceTabs(next)
    setState(next)
    window.location.assign(workspaceTabDestination(next, next.active))
  }

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.defaultPrevented || !state.active) return
      const mod = event.metaKey || event.ctrlKey
      const key = event.key.toLowerCase()
      if (mod && !event.altKey && !event.shiftKey && (key === 't' || key === 'w')) {
        // Matches native "New Tab" (its command duplicates the selected tab) and "Close tab".
        event.preventDefault()
        if (key === 't') duplicateTab(state.active)
        else closeTab(state.active)
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  })

  const openMenu = (event: React.MouseEvent, tabId: string) => {
    event.preventDefault()
    const rect = event.currentTarget.getBoundingClientRect()
    menuReturnFocus.current = event.currentTarget.querySelector<HTMLElement>('.workspace-tab-title')
    setMenu({
      tabId,
      x: event.clientX || rect.left,
      y: event.clientY || rect.bottom,
    })
  }

  const moveMenuFocus = (event: React.KeyboardEvent<HTMLDivElement>) => {
    if (event.key === 'Escape') {
      event.preventDefault()
      event.stopPropagation()
      setMenu(null)
      menuReturnFocus.current?.focus()
      return
    }
    if (event.key === 'Tab') {
      setMenu(null)
      return
    }
    if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp' && event.key !== 'Home' && event.key !== 'End') return
    event.preventDefault()
    const items = Array.from(menuRef.current?.querySelectorAll<HTMLButtonElement>('[role="menuitem"]') ?? [])
    if (items.length === 0) return
    const current = items.indexOf(document.activeElement as HTMLButtonElement)
    let next = 0
    if (event.key === 'End') next = items.length - 1
    else if (event.key === 'ArrowUp') next = current <= 0 ? items.length - 1 : current - 1
    else if (event.key === 'ArrowDown') next = current < 0 || current === items.length - 1 ? 0 : current + 1
    items[next]?.focus()
  }

  const hasDuplicate = (base: string) => state.tabs.filter((tab) => tab.base === base).length > 1
  const titleForTab = (tab: WorkspaceTab) => {
    const title = workspaceTitle(tab.base)
    if (!hasDuplicate(tab.base)) return title
    const match = /^\/projects\/([^/]+)(?:\/|$)/.exec(snapshotFor(tab.id, state.snapshots))
    const project = match && catalog ? projectAtBasePath(catalog, match[1], tab.base) : undefined
    return project ? `${title} · ${project.name}` : title
  }

  return (
    <header className="workspace-tabbar" aria-label={t('workspace.openTabs')}>
      <div className="workspace-tabbar-scroll">
        {state.tabs.map((tab) => {
          const active = tab.id === state.active
          return (
            <div
              key={tab.id}
              data-workspace-tab={tab.id}
              className={active ? 'workspace-tab is-active' : 'workspace-tab'}
              onContextMenu={(event) => openMenu(event, tab.id)}
            >
              <button
                type="button"
                className="workspace-tab-title"
                onClick={() => switchTo(tab.id)}
                title={workspaceTitle(tab.base)}
                aria-current={active ? 'page' : undefined}
              >
                <IconFolder />
                <span className="workspace-tab-name">{titleForTab(tab)}</span>
              </button>
              <button
                type="button"
                className="workspace-tab-close"
                title={t('workspace.closeTab')}
                aria-label={t('workspace.closeTab')}
                onClick={() => closeTab(tab.id)}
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
              <button key={base} type="button" onClick={() => openRecent(base)} title={base}>
                <IconFolder />
                <span>{workspaceTitle(base)}</span>
              </button>
            ))}
          </div>
        </details>
      )}
      {menu && createPortal(
        <div
          ref={menuRef}
          className="workspace-tab-menu"
          role="menu"
          aria-label={t('workspace.openTabs')}
          tabIndex={-1}
          onKeyDown={moveMenuFocus}
          style={{
            left: Math.max(8, Math.min(menu.x, window.innerWidth - 220)),
            top: Math.max(8, Math.min(menu.y, window.innerHeight - 90)),
          }}
        >
          <button
            type="button"
            role="menuitem"
            className="workspace-tab-menu-item"
            onClick={() => {
              const tabId = menu.tabId
              setMenu(null)
              duplicateTab(tabId)
            }}
          >
            {t('tab.duplicate')}
          </button>
          <div className="workspace-tab-menu-separator" role="separator" />
          <button
            type="button"
            role="menuitem"
            className="workspace-tab-menu-item"
            onClick={() => {
              const tabId = menu.tabId
              setMenu(null)
              closeTab(tabId)
            }}
          >
            {t('workspace.closeTab')}
          </button>
        </div>,
        document.body,
      )}
    </header>
  )
}

export default WorkspaceTabBar
