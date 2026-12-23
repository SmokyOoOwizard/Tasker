import { useEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { useNavigate } from 'react-router'
import { currentLanguage, setLanguagePreference, useT } from '../i18n'
import { searchTasks, type TaskSearchHit } from '../reads'
import { getResolvedTheme, setThemePreference } from '../theme'
import type { Board } from '../types'
import { IconAgent, IconAlert, IconBoards, IconPlus, IconSearch, IconSettings, IconTasks, IconUser } from './Icons'
import '../styles/palette.css'

type PaletteItem = {
  key: string
  label: string
  detail: string
  to?: string
  run?: () => void
  icon: React.ReactNode
}

function CommandPalette({
  projectId,
  boards,
  onClose,
}: {
  projectId: string | null
  boards: Board[]
  onClose: () => void
}) {
  const t = useT()
  const navigate = useNavigate()
  const [text, setText] = useState('')
  const [active, setActive] = useState(0)
  const [hits, setHits] = useState<TaskSearchHit[]>([])
  const [searching, setSearching] = useState(false)
  const [failed, setFailed] = useState(false)
  const inputRef = useRef<HTMLInputElement>(null)

  useEffect(() => {
    inputRef.current?.focus()
  }, [])

  useEffect(() => {
    const needle = text.trim()
    if (!needle || !projectId) return
    const timer = window.setTimeout(() => {
      setSearching(true)
      searchTasks(projectId, needle, 20)
        .then((rows) => {
          setHits(rows)
          setFailed(false)
        })
        .catch(() => {
          setFailed(true)
          setHits([])
        })
        .finally(() => setSearching(false))
    }, 180)
    return () => window.clearTimeout(timer)
  }, [text, projectId])

  const pick = (item: PaletteItem | undefined) => {
    if (!item) return
    onClose()
    if (item.run) item.run()
    else if (item.to) navigate(item.to)
  }

  const normalized = text.trim().toLowerCase()
  const commandItems: PaletteItem[] = []
  if (projectId) {
    commandItems.push(
      { key: 'new-task', label: t('taskCreate.action'), detail: t('palette.kindAction'), to: `/projects/${projectId}/tasks?new=1`, icon: <IconPlus /> },
      { key: 'tasks', label: t('taskList.title'), detail: t('palette.kindGo'), to: `/projects/${projectId}/tasks`, icon: <IconTasks /> },
      { key: 'boards', label: t('web.nav.boards'), detail: t('palette.kindGo'), to: `/projects/${projectId}/boards`, icon: <IconBoards /> },
      { key: 'problems', label: t('admin.page.problems'), detail: t('palette.kindGo'), to: `/projects/${projectId}/problems`, icon: <IconAlert /> },
      { key: 'agents', label: t('web.profile.tabAgents'), detail: t('palette.kindGo'), to: '/profile/agents', icon: <IconAgent /> },
      { key: 'settings', label: t('web.nav.settings'), detail: t('palette.kindGo'), to: `/projects/${projectId}/settings/statuses`, icon: <IconSettings /> },
      { key: 'new-board', label: t('palette.newBoard'), detail: t('palette.kindGo'), to: `/projects/${projectId}/boards?new=1`, icon: <IconPlus /> },
    )
  }
  commandItems.push({ key: 'profile', label: t('sidebar.profile'), detail: t('palette.kindGo'), to: '/profile', icon: <IconUser /> })
  commandItems.push({
    key: 'theme',
    label: t('palette.themeSwitch', t(getResolvedTheme() === 'dark' ? 'palette.themeLight' : 'palette.themeDark')),
    detail: t('palette.kindView'),
    run: () => setThemePreference(getResolvedTheme() === 'dark' ? 'light' : 'dark'),
    icon: <span aria-hidden="true">◐</span>,
  })
  commandItems.push({
    key: 'language',
    label: t('palette.language', t(currentLanguage() === 'ru' ? 'web.language.en' : 'web.language.ru')),
    detail: t('palette.kindView'),
    run: () => setLanguagePreference(currentLanguage() === 'ru' ? 'en' : 'ru'),
    icon: <span aria-hidden="true">文</span>,
  })
  commandItems.push({
    key: 'shortcuts',
    label: t('palette.shortcuts'),
    detail: t('palette.kindAction'),
    run: () => window.dispatchEvent(new Event('tasker:show-shortcuts')),
    icon: <span aria-hidden="true">?</span>,
  })

  const commands = commandItems.filter((item) => !normalized || item.label.toLowerCase().includes(normalized))
  const boardItems: PaletteItem[] = projectId
    ? boards
        .filter((board) => !normalized || board.name.toLowerCase().includes(normalized))
        .map((board) => ({
          key: `board:${board.id}`,
      label: board.name,
      detail: t('palette.kindBoard'),
      to: `/projects/${projectId}/boards?board=${board.id}`,
          icon: <IconBoards />,
        }))
    : []
  const taskItems: PaletteItem[] = (normalized ? hits : []).map((hit) => ({
    key: `task:${hit.task.id}`,
    label: hit.task.title,
    detail: hit.task.seriesNumbers[0] ? `#${hit.task.seriesNumbers[0].number}` : t('palette.tasks'),
    to: `/projects/${projectId}/tasks/${hit.task.id}`,
    icon: <IconTasks />,
  }))
  const items = [...commands, ...boardItems, ...taskItems]
  const selected = items[Math.min(active, Math.max(0, items.length - 1))]

  return createPortal(
    <div className="palette-backdrop" onMouseDown={(event) => { if (event.target === event.currentTarget) onClose() }}>
      <div
        className="palette-panel"
        role="dialog"
        aria-modal="true"
        aria-label={t('palette.title')}
        onKeyDown={(event) => {
          if (event.key === 'Escape') {
            event.preventDefault()
            onClose()
          } else if (event.key === 'ArrowDown') {
            event.preventDefault()
            setActive((index) => Math.min(index + 1, Math.max(0, items.length - 1)))
          } else if (event.key === 'ArrowUp') {
            event.preventDefault()
            setActive((index) => Math.max(0, index - 1))
          } else if (event.key === 'Enter') {
            event.preventDefault()
            pick(selected)
          }
        }}
      >
        <label className="palette-search">
          <IconSearch />
          <input
            ref={inputRef}
            value={text}
            onChange={(event) => {
              setText(event.target.value)
              setActive(0)
              setHits([])
              setFailed(false)
            }}
            placeholder={t('palette.placeholder')}
            aria-label={t('palette.title')}
            spellCheck={false}
          />
        </label>
        <div className="palette-results" role="listbox" aria-label={t('palette.title')}>
          {items.map((item, index) => (
            <button
              key={item.key}
              type="button"
              role="option"
              aria-selected={item.key === selected?.key}
              className={`palette-item${item.key === selected?.key ? ' is-active' : ''}`}
              onMouseEnter={() => setActive(index)}
              onClick={() => pick(item)}
            >
              <span className="palette-item-icon" aria-hidden="true">{item.icon}</span>
              <span className="palette-item-label">{item.label}</span>
              <span className="palette-item-detail">{item.detail}</span>
            </button>
          ))}
          {searching && <div className="palette-message" role="status">{t('palette.searching')}</div>}
          {failed && <div className="palette-message is-error" role="alert">{t('palette.searchFailed')}</div>}
          {!searching && !failed && items.length === 0 && <div className="palette-message">{t('palette.empty')}</div>}
        </div>
        <div className="palette-hint">{t('palette.hint')}</div>
      </div>
    </div>,
    document.body,
  )
}

export default CommandPalette
