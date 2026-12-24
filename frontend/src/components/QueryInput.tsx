import { useEffect, useId, useRef, useState, type RefObject } from 'react'
import { useT, type StringKey } from '../i18n'
import type { TaskQuerySuggestion } from '../types'

const suggestions = [
  { insert: '.Status == "Todo"', kind: 'query.kind.property' },
  { insert: '.Type == "Bug"', kind: 'query.kind.property' },
  { insert: '.Title.Contains("text")', kind: 'query.kind.function' },
  { insert: '.Series == "TSK"', kind: 'query.kind.property' },
  { insert: '.Field.Estimate > 3', kind: 'query.kind.field' },
  { insert: '.Parent.IsSet()', kind: 'query.kind.link' },
  { insert: '.Link.Blocks.IsSet()', kind: 'query.kind.link' },
  { insert: '.Created >= "today-7d"', kind: 'query.kind.property' },
  { insert: '.Updated < "now"', kind: 'query.kind.property' },
  { insert: '| sort -.Updated', kind: 'query.kind.keyword' },
  { insert: '&&', kind: 'query.kind.operator' },
  { insert: '||', kind: 'query.kind.operator' },
] as const

const suggestionKindKeys: Record<TaskQuerySuggestion['kind'], StringKey> = {
  property: 'query.kind.property',
  field: 'query.kind.field',
  link: 'query.kind.link',
  function: 'query.kind.function',
  operator: 'query.kind.operator',
  value: 'query.kind.value',
  keyword: 'query.kind.keyword',
}

type QueryChoice = {
  key: string
  label: string
  detail: string
  insert: string
  start?: number
  end?: number
  caret?: number
}

function QueryInput({ value, onChange, onApply, inputRef, hints, invalid, describedBy, onCursorChange, disabled, className, ariaLabel }: {
  value: string
  onChange: (value: string) => void
  onApply: () => void
  inputRef?: RefObject<HTMLInputElement | null>
  hints?: TaskQuerySuggestion[]
  invalid?: boolean
  describedBy?: string
  onCursorChange?: (cursor: number) => void
  disabled?: boolean
  className?: string
  ariaLabel?: string
}) {
  const t = useT()
  const instanceId = useId()
  const suggestionsId = `${instanceId}-suggestions`
  const suggestionId = (index: number) => `${instanceId}-suggestion-${index}`
  const wrapRef = useRef<HTMLSpanElement>(null)
  const dismissedRef = useRef(false)
  const [open, setOpen] = useState(false)
  const [index, setIndex] = useState(0)
  const [picked, setPicked] = useState(false)
  const token = value.trim().split(/\s+/).at(-1) ?? ''
  const inputElement = () => inputRef?.current ?? wrapRef.current?.querySelector<HTMLInputElement>('input') ?? null
  const staticChoices: QueryChoice[] = suggestions
    .filter((item) => !token || item.insert.toLowerCase().includes(token.toLowerCase()))
    .slice(0, 10)
    .map((item) => ({ key: item.insert, label: item.insert, detail: t(item.kind), insert: item.insert }))
  const hintChoices: QueryChoice[] = (hints ?? []).map((hint) => ({
    key: `${hint.kind}:${hint.label}:${hint.start}:${hint.end}:${hint.insert}`,
    label: hint.label,
    detail: hint.detail ?? t(suggestionKindKeys[hint.kind]),
    insert: hint.insert,
    start: hint.start,
    end: hint.end,
    caret: hint.caret,
  }))
  const choices = hintChoices.length > 0 ? hintChoices : staticChoices
  const active = Math.min(index, Math.max(0, choices.length - 1))

  useEffect(() => {
    if (!open) return
    const close = (event: PointerEvent) => {
      if (wrapRef.current && !wrapRef.current.contains(event.target as Node)) setOpen(false)
    }
    document.addEventListener('pointerdown', close)
    return () => document.removeEventListener('pointerdown', close)
  }, [open])

  useEffect(() => {
    if (value.trim()) return
    dismissedRef.current = false
    // oxlint-disable-next-line react/set-state-in-effect
    setOpen(false)
  }, [value])

  useEffect(() => {
    // Server hints appear when the analysis for the text the user is typing arrives.
    if (disabled || dismissedRef.current || (hints?.length ?? 0) === 0 || !wrapRef.current?.contains(document.activeElement)) return
    // oxlint-disable-next-line react/set-state-in-effect
    setOpen(true)
    setIndex(0)
    setPicked(false)
  }, [hints, inputRef, disabled])

  const reportCursor = (input: HTMLInputElement) => {
    onCursorChange?.(input.selectionStart ?? input.value.length)
  }

  const apply = (choice: QueryChoice) => {
    dismissedRef.current = false
    if (choice.start !== undefined && choice.end !== undefined) {
      const start = Math.max(0, Math.min(choice.start, value.length))
      const end = Math.max(start, Math.min(choice.end, value.length))
      const next = value.slice(0, start) + choice.insert + value.slice(end)
      const caret = Math.min(Math.max(0, start + (choice.caret ?? choice.insert.length)), next.length)
      onChange(next)
      onCursorChange?.(caret)
      setOpen(false)
      window.requestAnimationFrame(() => {
        const input = inputElement()
        if (!input) return
        input.focus()
        input.setSelectionRange(caret, caret)
        onCursorChange?.(caret)
      })
      return
    }
    onChange(choice.insert)
    onCursorChange?.(choice.insert.length)
    setOpen(false)
    inputElement()?.focus()
  }

  return (
    <span className="query-input-wrap" ref={wrapRef}>
      <input
        ref={inputRef}
        className={className}
        value={value}
        disabled={disabled}
        onChange={(event) => {
          dismissedRef.current = false
          onChange(event.target.value)
          reportCursor(event.target)
          setOpen(false)
          setPicked(false)
        }}
        onSelect={(event) => reportCursor(event.currentTarget)}
        onKeyUp={(event) => reportCursor(event.currentTarget)}
        onClick={(event) => reportCursor(event.currentTarget)}
        onKeyDown={(event) => {
          if ((event.key === 'Tab' && !event.shiftKey) || (event.ctrlKey && event.code === 'Space')) {
            event.preventDefault()
            if (open && picked && choices[active]) apply(choices[active])
            else {
              dismissedRef.current = false
              setIndex(0)
              setPicked(true)
              setOpen(true)
            }
            return
          }
          if (open) {
            if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
              event.preventDefault()
              if (choices.length > 0) {
                const delta = event.key === 'ArrowDown' ? 1 : -1
                setIndex((active + delta + choices.length) % choices.length)
                setPicked(true)
              }
              return
            }
            if (event.key === 'Escape') {
              event.preventDefault()
              dismissedRef.current = true
              setOpen(false)
              return
            }
            if (event.key === 'Enter' && picked && choices[active]) {
              event.preventDefault()
              apply(choices[active])
              return
            }
          }
          if (event.key === 'Enter') {
            event.preventDefault()
            dismissedRef.current = true
            setOpen(false)
            onApply()
          }
        }}
        placeholder={t('query.placeholder')}
        aria-label={ariaLabel ?? t('query.label')}
        aria-expanded={open}
        aria-controls={open ? suggestionsId : undefined}
        aria-invalid={invalid || undefined}
        aria-describedby={invalid ? describedBy : undefined}
        role="combobox"
        aria-autocomplete="list"
        aria-activedescendant={open && choices[active] ? suggestionId(active) : undefined}
        spellCheck={false}
      />
      {open && (
        <span className="query-suggestions" id={suggestionsId} role="listbox" aria-label={t('query.hint')}>
          {choices.length === 0 ? (
            <span className="query-suggestion-empty">{t('query.hint')}</span>
          ) : choices.map((choice, itemIndex) => (
            <button
              key={choice.key}
              id={suggestionId(itemIndex)}
              type="button"
              role="option"
              aria-selected={itemIndex === active}
              className={itemIndex === active ? 'query-suggestion is-active' : 'query-suggestion'}
              onMouseEnter={() => { setIndex(itemIndex); setPicked(true) }}
              onClick={() => apply(choice)}
            >
              <code>{choice.label}</code>
              <span>{choice.detail}</span>
            </button>
          ))}
          <span className="query-suggestion-hint">{t('query.hint')}</span>
        </span>
      )}
    </span>
  )
}

export default QueryInput
