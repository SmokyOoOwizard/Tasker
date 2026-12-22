import { useCallback, useEffect, useId, useMemo, useRef, useState, type KeyboardEvent, type MouseEvent as ReactMouseEvent } from 'react'
import type { User } from '../auth'
import { useT } from '../i18n'
import Avatar from './Avatar'
import { IconCheck, IconChevronDown, IconSearch, IconX } from './Icons'

type Person = Pick<User, 'id' | 'username' | 'kind'>

type Props = {
  fieldName: string
  controlId?: string
  values: string[]
  options: Person[]
  texts?: string[]
  multiple?: boolean
  required?: boolean
  invalid?: boolean
  disabled?: boolean
  currentUserId?: string | null
  catalogLabel: string
  describedBy?: string
  onChange: (values: string[]) => void
}

/**
 * A Person field as an inline search combobox.
 * Single values show an avatar, a name and a clear button; multiple values use tokens in the same control.
 */
export default function PersonCombobox({
  fieldName,
  controlId,
  values,
  options,
  texts = [],
  multiple = false,
  required = false,
  invalid = false,
  disabled = false,
  currentUserId,
  catalogLabel,
  describedBy,
  onChange,
}: Props) {
  const t = useT()
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState('')
  const [menuUp, setMenuUp] = useState(false)
  const [menuLeft, setMenuLeft] = useState(0)
  const rootRef = useRef<HTMLDivElement>(null)
  const singleControlRef = useRef<HTMLDivElement>(null)
  const singleSearchRef = useRef<HTMLInputElement>(null)
  const multipleInputRef = useRef<HTMLInputElement>(null)
  const suppressFocusOpen = useRef(false)
  const focusInputAfterPick = useRef(false)
  const menuId = useId()

  const chosen = useMemo(
    () =>
      values.map((id, index) => {
        const option = options.find((item) => item.id === id)
        return { id, name: option?.username ?? texts[index] ?? id, kind: option?.kind }
      }),
    [values, options, texts],
  )
  const chosenIds = useMemo(() => new Set(values), [values])
  const needle = query.trim().toLowerCase()
  const shown = useMemo(
    () => options.filter((option) => !needle || option.username.toLowerCase().includes(needle)),
    [options, needle],
  )

  const close = useCallback((restoreFocus = false) => {
    setOpen(false)
    setQuery('')
    setMenuUp(false)
    setMenuLeft(0)
    if (restoreFocus) {
      const target = multiple ? multipleInputRef.current : singleControlRef.current
      if (multiple) suppressFocusOpen.current = true
      target?.focus()
      if (multiple) window.setTimeout(() => { suppressFocusOpen.current = false }, 0)
    }
  }, [multiple])

  useEffect(() => {
    if (!open) return
    const handlePointer = (event: MouseEvent) => {
      if (rootRef.current && !rootRef.current.contains(event.target as Node)) close(false)
    }
    document.addEventListener('mousedown', handlePointer)
    return () => document.removeEventListener('mousedown', handlePointer)
  }, [open, close])

  useEffect(() => {
    if (!open) return
    if (multiple) multipleInputRef.current?.focus()
    else singleSearchRef.current?.focus()
  }, [open, multiple])

  useEffect(() => {
    if (!focusInputAfterPick.current) return
    focusInputAfterPick.current = false
    if (multiple && open) multipleInputRef.current?.focus()
  }, [values, open, multiple])

  useEffect(() => {
    if (!open) return
    const updatePlacement = () => {
      const root = rootRef.current
      const menu = root?.querySelector<HTMLElement>('.person-menu')
      if (!root || !menu) return
      const rootRect = root.getBoundingClientRect()
      const menuHeight = menu.offsetHeight
      const spaceBelow = window.innerHeight - rootRect.bottom
      setMenuUp(menuHeight + 8 > spaceBelow && rootRect.top > spaceBelow)
      const left = Math.min(Math.max(rootRect.left, 12), window.innerWidth - 12 - menu.offsetWidth)
      setMenuLeft(left - rootRect.left)
    }
    updatePlacement()
    window.addEventListener('resize', updatePlacement)
    return () => window.removeEventListener('resize', updatePlacement)
  }, [open, shown.length, query.length])

  function openMenu() {
    if (disabled) return
    setMenuUp(false)
    setMenuLeft(0)
    setOpen(true)
  }

  function pick(id: string) {
    if (multiple) {
      const next = chosenIds.has(id) ? values.filter((value) => value !== id) : [...values, id]
      onChange(next)
      setQuery('')
      focusInputAfterPick.current = true
      return
    }
    onChange([id])
    close(true)
  }

  function clear() {
    onChange([])
    close(true)
  }

  function onRootKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (!open) return
    if (event.key === 'Escape') {
      event.stopPropagation()
      close(true)
      return
    }
    if (event.key === 'Enter' && event.target instanceof HTMLInputElement && query.trim() !== '' && shown.length > 0) {
      event.preventDefault()
      pick(shown[0].id)
      return
    }
    if (!['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) return
    const items = Array.from(rootRef.current?.querySelectorAll<HTMLButtonElement>('.person-menu .person-option') ?? [])
    if (items.length === 0) return
    const currentIndex = items.indexOf(document.activeElement as HTMLButtonElement)
    let next = 0
    if (event.key === 'End') next = items.length - 1
    else if (event.key === 'ArrowUp') next = currentIndex <= 0 ? items.length - 1 : currentIndex - 1
    else if (event.key === 'ArrowDown') next = currentIndex < 0 || currentIndex === items.length - 1 ? 0 : currentIndex + 1
    event.preventDefault()
    items[next]?.focus()
  }

  function onMultipleFocus() {
    if (!suppressFocusOpen.current) openMenu()
  }

  function onMultipleClick(event: ReactMouseEvent<HTMLDivElement>) {
    if (event.target === event.currentTarget) multipleInputRef.current?.focus()
    openMenu()
  }

  function onSingleKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (event.target !== event.currentTarget) return
    if (event.key === 'Enter' || event.key === ' ' || event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      openMenu()
    }
  }

  function metaFor(id: string, kind: Person['kind'] | undefined) {
    return (
      <span className="person-meta-slot">
        {id === currentUserId && <span className="person-meta person-meta-you">{t('web.person.you')}</span>}
        {kind === 'agent' && <span className="person-meta">{t('web.person.agent')}</span>}
      </span>
    )
  }

  function optionMarkup(option: Person) {
    const selected = chosenIds.has(option.id)
    return (
      <button
        key={option.id}
        type="button"
        role="option"
        aria-selected={selected}
        className={`person-option${selected ? ' is-selected' : ''}`}
        tabIndex={-1}
        onClick={() => pick(option.id)}
      >
        <Avatar name={option.username} className="person-avatar" />
        <span className="person-option-name">{option.username}</span>
        {metaFor(option.id, option.kind)}
        {selected && <span className="person-option-check" aria-hidden><IconCheck /></span>}
      </button>
    )
  }

  return (
    <div
      ref={rootRef}
      className={`person-field${open ? ' is-open' : ''}${invalid ? ' is-invalid' : ''}`}
      onKeyDown={onRootKeyDown}
    >
      {multiple ? (
        <div
          className={`person-control person-multiple${disabled ? ' is-disabled' : ''}`}
          onClick={onMultipleClick}
        >
          {chosen.map((item) => (
            <span className="person-token" key={item.id}>
              <Avatar name={item.name} className="person-avatar" />
              <span className="person-token-name">{item.name}</span>
              {item.id === currentUserId && <span className="person-meta person-meta-you">{t('web.person.you')}</span>}
              {item.kind === 'agent' && <span className="person-meta">{t('web.person.agent')}</span>}
              <button
                type="button"
                className="person-token-x"
                aria-label={t('web.person.remove', item.name)}
                disabled={disabled}
                onClick={(event) => {
                  event.stopPropagation()
                  onChange(values.filter((value) => value !== item.id))
                }}
              >
                <IconX />
              </button>
            </span>
          ))}
          <span className="person-search-glyph" aria-hidden><IconSearch /></span>
          <input
            ref={multipleInputRef}
            className="person-search"
            value={query}
            autoComplete="off"
            disabled={disabled}
            aria-label={fieldName}
            aria-expanded={open}
            aria-controls={open ? menuId : undefined}
            aria-invalid={invalid || undefined}
            aria-required={required || undefined}
            aria-describedby={describedBy}
            aria-autocomplete="list"
            id={controlId}
            placeholder={values.length === 0 ? t('web.person.searchPlaceholder') : t('web.person.addMore')}
            onFocus={onMultipleFocus}
            onClick={openMenu}
            onChange={(event) => {
              setQuery(event.target.value)
              openMenu()
            }}
          />
          <span className="person-chevron" aria-hidden><IconChevronDown /></span>
        </div>
      ) : (
        <div
          ref={singleControlRef}
          className={`person-control person-single${disabled ? ' is-disabled' : ''}${chosen.length === 0 ? ' is-empty' : ''}`}
          role="combobox"
          tabIndex={disabled ? -1 : 0}
          aria-label={fieldName}
          aria-expanded={open}
          aria-controls={open ? menuId : undefined}
          aria-invalid={invalid || undefined}
          aria-required={required || undefined}
          aria-describedby={describedBy}
          id={controlId}
          onClick={() => (open ? close() : openMenu())}
          onKeyDown={onSingleKeyDown}
        >
          {chosen.length > 0 ? (
            <>
              <Avatar name={chosen[0].name} className="person-avatar" />
              <span className="person-value">{chosen[0].name}</span>
              {metaFor(chosen[0].id, chosen[0].kind)}
              <button
                  type="button"
                  className="person-clear"
                  aria-label={t('web.person.clear')}
                  disabled={disabled}
                  onClick={(event) => {
                    event.stopPropagation()
                    clear()
                  }}
                >
                  <IconX />
                </button>
            </>
          ) : (
            <>
              <span className="person-search-glyph" aria-hidden><IconSearch /></span>
              <span className="person-placeholder">{t('web.person.searchPlaceholder')}</span>
            </>
          )}
          <span className="person-chevron" aria-hidden><IconChevronDown /></span>
        </div>
      )}

      {open && (
        <div
          className={menuUp ? 'person-menu is-up' : 'person-menu'}
          style={{ left: menuLeft }}
          id={menuId}
          role="listbox"
          aria-label={fieldName}
        >
          {!multiple && (
            <div className="person-menu-search">
              <span className="person-search-glyph" aria-hidden><IconSearch /></span>
              <input
                ref={singleSearchRef}
                value={query}
                autoComplete="off"
                aria-label={t('web.person.searchPlaceholder')}
                placeholder={t('web.person.searchPlaceholder')}
                aria-autocomplete="list"
                onChange={(event) => setQuery(event.target.value)}
              />
              <span className="person-menu-escape" aria-hidden>Esc</span>
            </div>
          )}
          <div className="person-menu-label">{catalogLabel}</div>
          {query.trim() === '' && (
            <button
              type="button"
              className="person-option person-option-clear"
              role="option"
              aria-selected={false}
              tabIndex={-1}
              onClick={clear}
            >
              <span className="person-avatar person-avatar-none" aria-hidden>–</span>
              <span className="person-option-name">{t('web.person.noAssignee')}</span>
            </button>
          )}
          <div className="person-options">
            {shown.length === 0 ? (
              <p className="person-nothing">{t('web.person.notFound')}</p>
            ) : (
              shown.map(optionMarkup)
            )}
          </div>
        </div>
      )}
    </div>
  )
}
