import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import { IconCheck, IconChevronDown } from './Icons'
import '../styles/select-menu.css'

export type SelectMenuOption = { value: string; label: string }

export default function SelectMenu({
  id,
  value,
  options,
  onChange,
  labelledBy,
  displayValue,
}: {
  id: string
  value: string
  options: SelectMenuOption[]
  onChange: (value: string) => void
  labelledBy?: string
  displayValue?: string
}) {
  const [open, setOpen] = useState(false)
  const [menuUp, setMenuUp] = useState(false)
  const rootRef = useRef<HTMLDivElement>(null)
  const triggerRef = useRef<HTMLButtonElement>(null)
  const listId = useId()
  const selectedIndex = Math.max(0, options.findIndex((option) => option.value === value))
  const selectedLabel = options[selectedIndex]?.label ?? ''

  useEffect(() => {
    if (!open) return
    const onPointerDown = (event: MouseEvent) => {
      if (rootRef.current && !rootRef.current.contains(event.target as Node)) {
        setOpen(false)
        setMenuUp(false)
      }
    }
    document.addEventListener('mousedown', onPointerDown)
    return () => document.removeEventListener('mousedown', onPointerDown)
  }, [open])

  useEffect(() => {
    if (!open) return
    const options = rootRef.current?.querySelectorAll<HTMLButtonElement>('.select-menu-option')
    options?.[selectedIndex]?.focus()
  }, [open, selectedIndex])

  useEffect(() => {
    if (!open) return
    const updatePlacement = () => {
      const root = rootRef.current
      const popover = root?.querySelector<HTMLElement>('.select-menu-popover')
      if (!root || !popover) return
      const rootRect = root.getBoundingClientRect()
      const spaceBelow = window.innerHeight - rootRect.bottom
      setMenuUp(popover.offsetHeight + 8 > spaceBelow && rootRect.top > spaceBelow)
    }
    updatePlacement()
    window.addEventListener('resize', updatePlacement)
    return () => window.removeEventListener('resize', updatePlacement)
  }, [open])

  function choose(next: string) {
    onChange(next)
    setOpen(false)
    setMenuUp(false)
    triggerRef.current?.focus()
  }

  function onTriggerKeyDown(event: KeyboardEvent<HTMLButtonElement>) {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      setOpen(true)
    } else if (event.key === 'Escape') {
      setOpen(false)
      setMenuUp(false)
    }
  }

  function onListKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    const items = Array.from(rootRef.current?.querySelectorAll<HTMLButtonElement>('.select-menu-option') ?? [])
    if (items.length === 0) return
    const current = items.indexOf(document.activeElement as HTMLButtonElement)
    let next = current
    if (event.key === 'ArrowDown') next = current < 0 ? 0 : (current + 1) % items.length
    else if (event.key === 'ArrowUp') next = current < 0 ? items.length - 1 : (current - 1 + items.length) % items.length
    else if (event.key === 'Home') next = 0
    else if (event.key === 'End') next = items.length - 1
    else if (event.key === 'Escape') {
      event.preventDefault()
      event.stopPropagation()
      setOpen(false)
      setMenuUp(false)
      triggerRef.current?.focus()
      return
    } else if (event.key === 'Tab') {
      setOpen(false)
      setMenuUp(false)
      return
    } else {
      return
    }
    event.preventDefault()
    items[next]?.focus()
  }

  return (
    <div className="select-menu" ref={rootRef}>
      <button
        ref={triggerRef}
        id={id}
        type="button"
        className="select-menu-trigger"
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={open ? listId : undefined}
        aria-labelledby={labelledBy}
        onClick={() => {
          if (open) setMenuUp(false)
          setOpen((current) => !current)
        }}
        onKeyDown={onTriggerKeyDown}
      >
        <span className="select-menu-value">{displayValue ?? selectedLabel}</span>
        <IconChevronDown />
      </button>
      {open && (
        <div id={listId} className={menuUp ? 'select-menu-popover is-up' : 'select-menu-popover'} role="listbox" tabIndex={-1} onKeyDown={onListKeyDown}>
          {options.map((option) => {
            const selected = option.value === value
            return (
              <button
                key={option.value}
                type="button"
                role="option"
                aria-selected={selected}
                tabIndex={-1}
                className={selected ? 'select-menu-option active' : 'select-menu-option'}
                onClick={() => choose(option.value)}
              >
                <span className="select-menu-option-label">{option.label}</span>
                {selected && <IconCheck />}
              </button>
            )
          })}
        </div>
      )}
    </div>
  )
}
