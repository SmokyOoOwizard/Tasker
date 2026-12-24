import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import type { KeyboardEvent as ReactKeyboardEvent } from 'react'
import { createPortal } from 'react-dom'
import { useT } from '../i18n'
import type { TaskListColumns } from '../taskViewState'
import type { FieldDefinition, Status } from '../types'
import { IconCheck } from './Icons'
import StatusGlyph, { type GlyphSettings } from './StatusGlyph'

type ColumnKey = 'key' | 'type' | 'fields' | 'updated'
type Submenu = 'status' | 'fields' | null

type TaskRowContextMenuProps = {
  x: number
  y: number
  reference: string
  statuses: Status[]
  currentStatusId: string
  typeId: string
  settings: GlyphSettings
  fields: FieldDefinition[]
  columns: TaskListColumns
  onStatus: (statusId: string) => void
  onToggleColumn: (column: ColumnKey) => void
  onToggleField: (fieldId: string) => void
  onResetFields: () => void
  onClose: () => void
}

function clamp(value: number, min: number, max: number): number {
  return Math.max(min, Math.min(value, max))
}

/**
 * Native TaskOutlineView context menu: Change status, the Show column toggles
 * and the field-chip submenu. Columns live in SavedTaskView, so toggling a
 * checkbox here has the same effect as the persisted task list preferences.
 */
export default function TaskRowContextMenu({
  x,
  y,
  reference,
  statuses,
  currentStatusId,
  typeId,
  settings,
  fields,
  columns,
  onStatus,
  onToggleColumn,
  onToggleField,
  onResetFields,
  onClose,
}: TaskRowContextMenuProps) {
  const t = useT()
  const rootRef = useRef<HTMLDivElement>(null)
  const submenuRef = useRef<HTMLDivElement>(null)
  const previousFocus = useRef<HTMLElement | null>(null)
  const focusSubmenuOnOpen = useRef(false)
  const [submenu, setSubmenu] = useState<Submenu>(null)
  const [position, setPosition] = useState({ left: x, top: y })
  const [submenuPosition, setSubmenuPosition] = useState<{ left: number; top: number } | null>(null)

  const defaultFieldIds = fields.filter((field) => field.type === 'enum').map((field) => field.id)
  const chosenFieldIds = new Set(columns.fieldIds ?? defaultFieldIds)

  useLayoutEffect(() => {
    const menu = rootRef.current
    if (!menu) return
    const rect = menu.getBoundingClientRect()
    const left = clamp(x, 8, Math.max(8, window.innerWidth - rect.width - 8))
    const top = clamp(y, 8, Math.max(8, window.innerHeight - rect.height - 8))
    setPosition((current) => (current.left === left && current.top === top ? current : { left, top }))
  }, [x, y, fields.length, statuses.length])

  useLayoutEffect(() => {
    if (!submenu) return
    const trigger = rootRef.current?.querySelector<HTMLElement>(`[data-submenu="${submenu}"]`)
    const menu = submenuRef.current
    if (!trigger || !menu) return
    const anchor = trigger.getBoundingClientRect()
    const size = menu.getBoundingClientRect()
    // A slight overlap keeps the pointer inside the submenu while crossing
    // from the trigger (a 2px gap would close it through onPointerOver).
    let left = anchor.right - 1
    if (left + size.width > window.innerWidth - 8) left = anchor.left - size.width + 1
    left = Math.max(8, left)
    const top = clamp(anchor.top - 4, 8, Math.max(8, window.innerHeight - size.height - 8))
    setSubmenuPosition((current) => (current?.left === left && current.top === top ? current : { left, top }))
    if (focusSubmenuOnOpen.current) {
      focusSubmenuOnOpen.current = false
      submenuRef.current?.querySelector<HTMLElement>('button:not(:disabled)')?.focus()
    }
  }, [submenu])

  useEffect(() => {
    previousFocus.current = document.activeElement instanceof HTMLElement ? document.activeElement : null
    rootRef.current?.querySelector<HTMLElement>('button[role^="menuitem"]:not(:disabled)')?.focus()
    return () => previousFocus.current?.focus?.()
  }, [])

  useEffect(() => {
    const onPointerDown = (event: PointerEvent) => {
      if (!rootRef.current?.contains(event.target as Node)) onClose()
    }
    const onScroll = (event: Event) => {
      if (rootRef.current?.contains(event.target as Node)) return
      onClose()
    }
    const onResize = () => onClose()
    document.addEventListener('pointerdown', onPointerDown)
    window.addEventListener('scroll', onScroll, true)
    window.addEventListener('resize', onResize)
    return () => {
      document.removeEventListener('pointerdown', onPointerDown)
      window.removeEventListener('scroll', onScroll, true)
      window.removeEventListener('resize', onResize)
    }
  }, [onClose])

  const closeSubmenu = (refocus: boolean) => {
    const trigger = submenu ? rootRef.current?.querySelector<HTMLElement>(`[data-submenu="${submenu}"]`) : null
    setSubmenu(null)
    setSubmenuPosition(null)
    if (refocus) trigger?.focus()
  }

  const chooseStatus = (statusId: string) => {
    onStatus(statusId)
    onClose()
  }

  const handleKeyDown = (event: ReactKeyboardEvent<HTMLDivElement>) => {
    event.stopPropagation()
    if (event.key === 'Escape') {
      event.preventDefault()
      if (submenu) closeSubmenu(true)
      else onClose()
      return
    }
    if (event.key === 'Tab') {
      onClose()
      return
    }
    if (submenu === 'status' && !event.metaKey && !event.ctrlKey && !event.altKey && /^[1-9]$/.test(event.key)) {
      const status = statuses[Number(event.key) - 1]
      if (status) {
        event.preventDefault()
        chooseStatus(status.id)
      }
      return
    }
    const items = Array.from(rootRef.current?.querySelectorAll<HTMLButtonElement>('button[role^="menuitem"]:not(:disabled)') ?? [])
    if (items.length === 0) return
    const active = document.activeElement as HTMLElement | null
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp' || event.key === 'Home' || event.key === 'End') {
      event.preventDefault()
      const index = active instanceof HTMLButtonElement ? items.indexOf(active) : -1
      let next: number
      if (event.key === 'Home') next = 0
      else if (event.key === 'End') next = items.length - 1
      else if (index < 0) next = event.key === 'ArrowDown' ? 0 : items.length - 1
      else next = (index + (event.key === 'ArrowDown' ? 1 : -1) + items.length) % items.length
      items[next]?.focus()
      return
    }
    if (event.key === 'ArrowRight') {
      const name = active?.dataset.submenu as Submenu
      if (name) {
        event.preventDefault()
        if (submenu === name) submenuRef.current?.querySelector<HTMLElement>('button:not(:disabled)')?.focus()
        else {
          focusSubmenuOnOpen.current = true
          setSubmenu(name)
        }
      }
      return
    }
    if (event.key === 'ArrowLeft' && submenu) {
      event.preventDefault()
      closeSubmenu(true)
    }
  }

  const windowMenu = (
    <div className="tasks-context-backdrop" onContextMenu={(event) => event.preventDefault()}>
      <div
        ref={rootRef}
        className="tasks-context-menu"
        role="menu"
        aria-label={reference}
        tabIndex={-1}
        style={{ left: position.left, top: position.top }}
        onKeyDown={handleKeyDown}
        onPointerOver={(event) => {
          const target = event.target as HTMLElement
          const item = target.closest<HTMLElement>('button[role^="menuitem"]')
          if (item && !item.closest('.tasks-context-submenu') && !item.dataset.submenu) setSubmenu(null)
        }}
      >
        <div className="tasks-context-entry">
          <button
            type="button"
            role="menuitem"
            className="tasks-context-item"
            aria-haspopup="menu"
            aria-expanded={submenu === 'status'}
            data-submenu="status"
            onPointerEnter={() => {
              if (submenu !== 'status') setSubmenu('status')
            }}
            onClick={() => {
              if (submenu === 'status') closeSubmenu(false)
              else {
                focusSubmenuOnOpen.current = true
                setSubmenu('status')
              }
            }}
          >
            <span className="tasks-context-check" aria-hidden="true" />
            <span className="tasks-context-label-text">{t('taskList.changeStatus')}</span>
            <span className="tasks-context-arrow" aria-hidden="true">›</span>
          </button>
          {submenu === 'status' && (
            <div
              ref={submenuRef}
              className="tasks-context-submenu tasks-context-status-menu"
              role="menu"
              aria-label={t('taskList.changeStatus')}
              style={submenuPosition ? { left: submenuPosition.left, top: submenuPosition.top } : undefined}
            >
              <div className="tasks-context-heading">{t('taskList.statusTitle', reference)}</div>
              {statuses.map((status, index) => (
                <button
                  key={status.id}
                  type="button"
                  role="menuitemradio"
                  aria-checked={status.id === currentStatusId}
                  className="tasks-context-item"
                  onClick={() => chooseStatus(status.id)}
                >
                  <span className="tasks-context-check" aria-hidden="true">{status.id === currentStatusId && <IconCheck />}</span>
                  <StatusGlyph status={status} settings={settings} typeId={typeId} size={14} />
                  <span className="tasks-context-label-text">{status.name}</span>
                  {index < 9 && <span className="tasks-context-shortcut">{index + 1}</span>}
                </button>
              ))}
            </div>
          )}
        </div>

        <div className="tasks-context-separator" role="separator" />
        <div className="tasks-context-heading">{t('taskList.columns')}</div>
        {(
          [
            ['key', t('taskList.column.key')],
            ['type', t('taskList.column.type')],
            ['fields', t('taskList.column.fields')],
            ['updated', t('taskList.column.updated')],
          ] as [ColumnKey, string][]
        ).map(([key, label]) => (
          <button
            key={key}
            type="button"
            role="menuitemcheckbox"
            aria-checked={columns[key]}
            className="tasks-context-item"
            onClick={() => onToggleColumn(key)}
          >
            <span className="tasks-context-check" aria-hidden="true">{columns[key] && <IconCheck />}</span>
            <span className="tasks-context-label-text">{label}</span>
          </button>
        ))}

        {fields.length > 0 && (
          <>
            <div className="tasks-context-separator" role="separator" />
            <div className="tasks-context-entry">
              <button
                type="button"
                role="menuitem"
                className="tasks-context-item"
                aria-haspopup="menu"
                aria-expanded={submenu === 'fields'}
                data-submenu="fields"
                onPointerEnter={() => {
                  if (submenu !== 'fields') setSubmenu('fields')
                }}
                onClick={() => {
                  if (submenu === 'fields') closeSubmenu(false)
                  else {
                    focusSubmenuOnOpen.current = true
                    setSubmenu('fields')
                  }
                }}
              >
                <span className="tasks-context-check" aria-hidden="true" />
                <span className="tasks-context-label-text">{t('taskList.fieldsMenu')}</span>
                <span className="tasks-context-arrow" aria-hidden="true">›</span>
              </button>
              {submenu === 'fields' && (
                <div
                  ref={submenuRef}
                  className="tasks-context-submenu tasks-context-fields-menu"
                  role="menu"
                  aria-label={t('taskList.fieldsMenu')}
                  style={submenuPosition ? { left: submenuPosition.left, top: submenuPosition.top } : undefined}
                >
                  <button
                    type="button"
                    role="menuitemradio"
                    aria-checked={columns.fieldIds === null}
                    className="tasks-context-item"
                    onClick={() => onResetFields()}
                  >
                    <span className="tasks-context-check" aria-hidden="true">{columns.fieldIds === null && <IconCheck />}</span>
                    <span className="tasks-context-label-text">{t('taskList.fieldsDefault')}</span>
                  </button>
                  <div className="tasks-context-separator" role="separator" />
                  {fields.map((field) => (
                    <button
                      key={field.id}
                      type="button"
                      role="menuitemcheckbox"
                      aria-checked={chosenFieldIds.has(field.id)}
                      className="tasks-context-item"
                      onClick={() => onToggleField(field.id)}
                    >
                      <span className="tasks-context-check" aria-hidden="true">{chosenFieldIds.has(field.id) && <IconCheck />}</span>
                      <span className="tasks-context-label-text">{field.name}</span>
                    </button>
                  ))}
                </div>
              )}
            </div>
          </>
        )}
      </div>
    </div>
  )

  return createPortal(windowMenu, document.body)
}
