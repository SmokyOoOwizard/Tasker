import { useState, type ReactNode } from 'react'
import { useT } from '../i18n'
import type { Status } from '../types'
import StatusGlyph, { type GlyphSettings } from './StatusGlyph'

export function LoadingState() {
  const t = useT()
  return <p className="state-block state-loading" role="status">{t('web.common.loading')}</p>
}

export function EmptyState({ children }: { children: ReactNode }) {
  return <p className="state-block state-empty">{children}</p>
}

export function ErrorState({ message, children }: { message: string; children?: ReactNode }) {
  return (
    <div className="state-block error-message" role="alert">
      {message}
      {children && <div className="state-block-action">{children}</div>}
    </div>
  )
}

export function StatusChip({
  status,
  settings,
  typeId,
  statusSetId,
  statusIds,
}: {
  status: Status | undefined
  settings?: GlyphSettings
  typeId?: string
  statusSetId?: string
  statusIds?: string[]
}) {
  if (!status) return <span className="chip muted">—</span>
  return (
    <span className="chip" title={status.description || undefined}>
      <StatusGlyph status={status} settings={settings} typeId={typeId} statusSetId={statusSetId} statusIds={statusIds} size={12} />
      {status.name}
    </span>
  )
}

export function DescriptionInput({
  value,
  onChange,
  placeholder,
}: {
  value: string
  onChange: (value: string) => void
  placeholder: string
}) {
  const t = useT()
  return (
    <textarea
      className="input textarea"
      rows={2}
      placeholder={placeholder}
      aria-label={t('web.common.description')}
      value={value}
      onChange={(e) => onChange(e.target.value)}
    />
  )
}

export function ItemDescription({ text }: { text: string }) {
  if (!text) return null
  return (
    <span className="item-description" title={text}>
      {text}
    </span>
  )
}

export function IconButton({
  title,
  danger,
  disabled,
  onClick,
  children,
}: {
  title: string
  danger?: boolean
  disabled?: boolean
  onClick: () => void
  children: ReactNode
}) {
  return (
    <button
      type="button"
      className={danger ? 'icon-btn icon-btn-danger' : 'icon-btn'}
      title={title}
      aria-label={title}
      disabled={disabled}
      onClick={onClick}
    >
      {children}
    </button>
  )
}

export function RenameForm({
  initial,
  busy,
  onSave,
  onCancel,
}: {
  initial: string
  busy: boolean
  onSave: (name: string) => void
  onCancel: () => void
}) {
  const t = useT()
  const [name, setName] = useState(initial)
  return (
    <form
      className="inline-form inline-form-row"
      onSubmit={(e) => {
        e.preventDefault()
        onSave(name)
      }}
      onKeyDown={(e) => e.key === 'Escape' && onCancel()}
    >
      <input className="input" value={name} onChange={(e) => setName(e.target.value)} autoFocus />
      <button className="button" type="submit" disabled={busy || !name.trim()}>
        {t('web.common.save')}
      </button>
      <button className="button button-secondary" type="button" onClick={onCancel}>
        {t('web.common.cancel')}
      </button>
    </form>
  )
}
