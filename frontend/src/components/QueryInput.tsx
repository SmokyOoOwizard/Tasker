import { useEffect, useRef, useState, type RefObject } from 'react'
import { useT } from '../i18n'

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

function QueryInput({ value, onChange, onApply, inputRef }: {
  value: string
  onChange: (value: string) => void
  onApply: () => void
  inputRef?: RefObject<HTMLInputElement | null>
}) {
  const t = useT()
  const wrapRef = useRef<HTMLSpanElement>(null)
  const [open, setOpen] = useState(false)
  const [index, setIndex] = useState(0)
  const token = value.trim().split(/\s+/).at(-1) ?? ''
  const filtered = suggestions.filter((item) => !token || item.insert.toLowerCase().includes(token.toLowerCase())).slice(0, 10)
  const active = Math.min(index, Math.max(0, filtered.length - 1))

  useEffect(() => {
    if (!open) return
    const close = (event: PointerEvent) => {
      if (wrapRef.current && !wrapRef.current.contains(event.target as Node)) setOpen(false)
    }
    document.addEventListener('pointerdown', close)
    return () => document.removeEventListener('pointerdown', close)
  }, [open])

  const apply = (insert: string) => {
    onChange(insert)
    setOpen(false)
    inputRef?.current?.focus()
  }

  return (
    <span className="query-input-wrap" ref={wrapRef}>
      <input
        ref={inputRef}
        value={value}
        onChange={(event) => {
          onChange(event.target.value)
          setOpen(false)
        }}
        onKeyDown={(event) => {
          if ((event.key === 'Tab' && !event.shiftKey) || (event.ctrlKey && event.code === 'Space')) {
            event.preventDefault()
            if (open && filtered[active]) apply(filtered[active].insert)
            else {
              setIndex(0)
              setOpen(true)
            }
            return
          }
          if (open) {
            if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
              event.preventDefault()
              if (filtered.length > 0) {
                const delta = event.key === 'ArrowDown' ? 1 : -1
                setIndex((active + delta + filtered.length) % filtered.length)
              }
              return
            }
            if (event.key === 'Escape') {
              event.preventDefault()
              setOpen(false)
              return
            }
            if (event.key === 'Enter' && filtered[active]) {
              event.preventDefault()
              apply(filtered[active].insert)
              return
            }
          }
          if (event.key === 'Enter') {
            event.preventDefault()
            onApply()
          }
        }}
        placeholder={t('query.placeholder')}
        aria-label={t('query.label')}
        aria-expanded={open}
        aria-controls={open ? 'query-suggestions' : undefined}
        role="combobox"
        aria-autocomplete="list"
        aria-activedescendant={open && filtered[active] ? `query-suggestion-${active}` : undefined}
        spellCheck={false}
      />
      {open && (
        <span className="query-suggestions" id="query-suggestions" role="listbox" aria-label={t('query.hint')}>
          {filtered.length === 0 ? (
            <span className="query-suggestion-empty">{t('query.hint')}</span>
          ) : filtered.map((item, itemIndex) => (
            <button
              key={item.insert}
              id={`query-suggestion-${itemIndex}`}
              type="button"
              role="option"
              aria-selected={itemIndex === active}
              className={itemIndex === active ? 'query-suggestion is-active' : 'query-suggestion'}
              onMouseEnter={() => setIndex(itemIndex)}
              onClick={() => apply(item.insert)}
            >
              <code>{item.insert}</code>
              <span>{t(item.kind)}</span>
            </button>
          ))}
          <span className="query-suggestion-hint">{t('query.hint')}</span>
        </span>
      )}
    </span>
  )
}

export default QueryInput
