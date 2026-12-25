import { useEffect, useId, useMemo, useRef, useState } from 'react'
import { useLocation, useNavigate } from 'react-router'
import { useT } from '../i18n'
import { projectSwitchTarget, useCurrentProjectId, useCurrentProvider, useProjectCatalog } from '../projects'
import {
  projectDisplayLabelMap,
  projectDisplayLabels,
  projectHref,
  projectIdentityKey,
  projectRoutePath,
  sameBasePath,
  type CatalogProject,
  type ProjectLabel,
} from '../projectCatalog'
import { workspaceBase } from '../workspace'
import { IconCheck, IconChevronDown, IconFolder, IconPlus } from './Icons'
import '../styles/project-switcher.css'

const closeDelayMs = 150

function ProjectSwitcher() {
  const t = useT()
  const { data: catalog } = useProjectCatalog()
  const projectId = useCurrentProjectId()
  const currentProvider = useCurrentProvider()
  const location = useLocation()
  const navigate = useNavigate()
  const [open, setOpen] = useState(false)
  const closeTimer = useRef<number | null>(null)
  const rootRef = useRef<HTMLDivElement>(null)
  const triggerRef = useRef<HTMLButtonElement>(null)
  const menuId = useId()

  const cancelClose = () => {
    if (closeTimer.current !== null) {
      window.clearTimeout(closeTimer.current)
      closeTimer.current = null
    }
  }

  const openNow = () => {
    cancelClose()
    setOpen(true)
  }

  const scheduleClose = () => {
    cancelClose()
    closeTimer.current = window.setTimeout(() => {
      setOpen(false)
      closeTimer.current = null
    }, closeDelayMs)
  }

  useEffect(() => cancelClose, [])

  useEffect(() => {
    if (!open) return
    const onPointerDown = (event: MouseEvent) => {
      if (rootRef.current && !rootRef.current.contains(event.target as Node)) setOpen(false)
    }
    document.addEventListener('mousedown', onPointerDown)
    return () => document.removeEventListener('mousedown', onPointerDown)
  }, [open])

  const labels = useMemo(
    () => (catalog ? projectDisplayLabelMap(projectDisplayLabels(catalog)) : new Map<string, ProjectLabel>()),
    [catalog],
  )

  if (!catalog) return null

  const projects = catalog.projects
  const current = projects.find((p) => p.id === projectId && p.providerId === currentProvider?.id)
  const isCurrent = (project: CatalogProject) => project.id === projectId && project.providerId === currentProvider?.id
  const labelFor = (project: CatalogProject) =>
    labels.get(projectIdentityKey(project.providerId, project.id))?.label ?? project.name
  const fullPathFor = (project: CatalogProject) =>
    labels.get(projectIdentityKey(project.providerId, project.id))?.fullPath ?? project.name

  const select = (project: CatalogProject) => {
    setOpen(false)
    const provider = catalog.providers.find((item) => item.id === project.providerId)
    if (!provider) return
    const target = current ? projectSwitchTarget(location.pathname) : 'tasks'
    if (sameBasePath(provider.basePath, workspaceBase)) {
      navigate(projectRoutePath(project.id, target))
    } else {
      // The router's basename is this provider's base; another provider needs
      // a full page load into its own scoped URL.
      window.location.assign(projectHref(provider, project.id, target))
    }
  }

  const create = () => {
    setOpen(false)
    navigate('/new-project')
  }

  const menuItems = () =>
    Array.from(rootRef.current?.querySelectorAll<HTMLElement>('[data-project-menu-item]') ?? [])

  const focusEdgeItem = (edge: 'first' | 'last') => {
    window.setTimeout(() => {
      const items = menuItems()
      ;(edge === 'first' ? items[0] : items[items.length - 1])?.focus()
    }, 0)
  }

  return (
    <div
      ref={rootRef}
      className="project-switcher"
      onMouseEnter={openNow}
      onMouseLeave={scheduleClose}
      onKeyDown={(e) => {
        if (e.key === 'Escape') {
          if (open) {
            e.stopPropagation()
            setOpen(false)
            triggerRef.current?.focus()
          }
          return
        }
        if (!open && e.target === triggerRef.current && projects.length > 0 && (e.key === 'Enter' || e.key === ' ' || e.key === 'ArrowDown' || e.key === 'ArrowUp')) {
          e.preventDefault()
          openNow()
          focusEdgeItem(e.key === 'ArrowUp' ? 'last' : 'first')
          return
        }
        if (!open || !['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(e.key)) return
        const items = menuItems()
        if (items.length === 0) return
        const currentIndex = items.indexOf(document.activeElement as HTMLElement)
        let next = 0
        if (e.key === 'End') next = items.length - 1
        else if (e.key === 'ArrowUp') next = currentIndex <= 0 ? items.length - 1 : currentIndex - 1
        else if (e.key === 'ArrowDown') next = currentIndex < 0 || currentIndex === items.length - 1 ? 0 : currentIndex + 1
        e.preventDefault()
        items[next]?.focus()
      }}
    >
      <button
        ref={triggerRef}
        type="button"
        className="project-switcher-trigger"
        aria-haspopup="menu"
        aria-expanded={open}
        aria-controls={open ? menuId : undefined}
        aria-label={current ? labelFor(current) : (projects.length ? t('web.settings.project') : t('web.projects.none'))}
        title={current ? fullPathFor(current) : t('web.projects.noneSelected')}
        onBlur={scheduleClose}
        onClick={projects.length === 0 ? create : openNow}
      >
        <span className="project-switcher-icon" aria-hidden="true">
          {current
            ? <span className="project-switcher-logo">{(current.name.trim()[0] ?? 'T').toUpperCase()}</span>
            : <IconFolder />}
        </span>
        <span className="project-switcher-name">{current ? labelFor(current) : (projects.length ? t('web.settings.project') : t('web.projects.none'))}</span>
        <span className="project-switcher-chevron">
          <IconChevronDown />
        </span>
      </button>

      {open && (
        <div id={menuId} className="project-switcher-flyout" role="menu" aria-label={t('web.projects.title')}>
          <div className="project-switcher-flyout-title">{t('web.projects.title')}</div>
          <ul className="project-switcher-list" role="none">
            {projects.map((project) => (
              <li key={`${project.providerId}:${project.id}`} role="none">
                <button
                  type="button"
                  role="menuitemradio"
                  aria-checked={isCurrent(project)}
                  data-project-menu-item
                  className={isCurrent(project) ? 'project-switcher-option active' : 'project-switcher-option'}
                  onClick={() => select(project)}
                  onFocus={openNow}
                  onBlur={scheduleClose}
                  title={fullPathFor(project)}
                >
                  <span className="project-switcher-option-name">{labelFor(project)}</span>
                  {isCurrent(project) && (
                    <span className="project-switcher-option-check">
                      <IconCheck />
                    </span>
                  )}
                </button>
              </li>
            ))}
          </ul>
          <button type="button" role="menuitem" data-project-menu-item className="project-switcher-create" onClick={create} onFocus={openNow} onBlur={scheduleClose}>
            <IconPlus />
            {t('web.projects.new')}
          </button>
        </div>
      )}
    </div>
  )
}

export default ProjectSwitcher
