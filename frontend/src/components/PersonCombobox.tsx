import { useEffect, useId, useMemo, useRef, useState, type KeyboardEvent } from 'react'
import type { User } from '../auth'
import { useT } from '../i18n'
import Avatar from './Avatar'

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
  const rootRef = useRef<HTMLDivElement>(null)
  const singleSearchRef = useRef<HTMLInputElement>(null)
  const multipleInputRef = useRef<HTMLInputElement>(null)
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

  useEffect(() => {
    if (!open) return
    const handlePointer = (event: MouseEvent) => {
      if (rootRef.current && !rootRef.current.contains(event.target as Node)) close()
    }
    document.addEventListener('mousedown', handlePointer)
    return () => document.removeEventListener('mousedown', handlePointer)
  }, [open])

  useEffect(() => {
    if (!open) return
    if (multiple) multipleInputRef.current?.focus()
    else singleSearchRef.current?.focus()
  }, [open, multiple])

  function close() {
    setOpen(false)
    setQuery('')
  }

  function openMenu() {
    if (disabled) return
    setOpen(true)
  }

  function pick(id: string) {
    if (multiple) {
      const next = chosenIds.has(id) ? values.filter((value) => value !== id) : [...values, id]
      onChange(next)
      setQuery('')
      multipleInputRef.current?.focus()
      return
    }
    onChange([id])
    close()
  }

  function clear() {
    onChange([])
    close()
  }

  function onRootKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (event.key === 'Escape' && open) {
      event.stopPropagation()
      close()
    }
  }

  function onSingleKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (event.target !== event.currentTarget) return
    if (event.key === 'Enter' || event.key === ' ' || event.key === 'ArrowDown') {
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
        onClick={() => pick(option.id)}
      >
        <Avatar name={option.username} className="person-avatar" />
        <span className="person-option-name">{option.username}</span>
        {metaFor(option.id, option.kind)}
        {selected && <span className="person-option-check" aria-hidden>✓</span>}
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
          onClick={(event) => {
            if (event.target === event.currentTarget) multipleInputRef.current?.focus()
            openMenu()
          }}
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
                ×
              </button>
            </span>
          ))}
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
            id={controlId}
            placeholder={values.length === 0 ? t('web.person.searchPlaceholder') : t('web.person.addMore')}
            onFocus={openMenu}
            onClick={openMenu}
            onChange={(event) => {
              setQuery(event.target.value)
              openMenu()
            }}
          />
          <span className="person-chevron" aria-hidden>▾</span>
        </div>
      ) : (
        <div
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
                  ×
                </button>
            </>
          ) : (
            <>
              <span className="person-search-glyph" aria-hidden>⌕</span>
              <span className="person-placeholder">{t('web.person.searchPlaceholder')}</span>
            </>
          )}
          <span className="person-chevron" aria-hidden>▾</span>
        </div>
      )}

      {open && (
        <div className="person-menu" id={menuId} role="listbox" aria-label={fieldName}>
          {!multiple && (
            <div className="person-menu-search">
              <span aria-hidden>⌕</span>
              <input
                ref={singleSearchRef}
                value={query}
                autoComplete="off"
                aria-label={t('web.person.searchPlaceholder')}
                placeholder={t('web.person.searchPlaceholder')}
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
