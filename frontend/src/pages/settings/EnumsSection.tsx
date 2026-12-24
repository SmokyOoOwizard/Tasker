import { useRef, useState, type FormEvent } from 'react'
import { api, ApiError } from '../../api'
import { Dialog } from '../../components/Feedback.tsx'
import { IconArrowDown, IconArrowUp, IconEdit, IconTrash, IconX } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { EmptyState, IconButton } from '../../components/ui'
import { useAction } from '../../hooks/useAction'
import { useEditLock } from '../../hooks/useEditLock'
import { useLoad } from '../../hooks/useLoad'
import { LockBadge } from '../../components/LockBadge'
import { useT } from '../../i18n'
import type { FullProjectSettings } from '../../reads'
import type { FieldEnum, FieldEnumValue, SettingsSectionProps } from '../../types'
import { countRemovedEnumUsage, scanEnumValueUsage } from './settingsUsage'
import '../../styles/settings-extra.css'

type EnumDraft = { key: string; id: string | null; name: string }
type EnumRemoval = { clear?: boolean; reassignTo?: string }

let enumDraftSequence = 0

function newDraft(name: string): EnumDraft {
  return { key: `new-${++enumDraftSequence}`, id: null, name }
}

function draftFromValue(value: FieldEnumValue): EnumDraft {
  return { key: `id-${value.id}`, id: value.id, name: value.name }
}

function parseValues(text: string): string[] {
  return text.split(/\r?\n/).map((value) => value.trim()).filter(Boolean)
}

type PendingEnumRemoval = {
  item: FieldEnum
  name: string
  drafts: EnumDraft[]
  removedIds: string[]
  removedNames: string[]
  count: number | null
}

function EnumsSection({ base, projectId, settings, reload, locks }: {
  base: string
  projectId: string
  settings: FullProjectSettings
  reload: () => void
  locks: SettingsSectionProps['locks']
}) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const { busy, error, usages, setError, run, runWithResult } = useAction(reload)
  const editLock = useEditLock(setError)
  const [name, setName] = useState('')
  const [valuesText, setValuesText] = useState('')
  const [editing, setEditing] = useState<FieldEnum | null>(null)
  const [pending, setPending] = useState<PendingEnumRemoval | null>(null)
  const countSequence = useRef(0)

  const validate = (nextName: string, values: string[], exceptId?: string) => {
    if (!nextName.trim()) return t('settings.enumNameRequired')
    if (settings.enums.some((item) => item.id !== exceptId && item.name.toLowerCase() === nextName.trim().toLowerCase())) return t('settings.enumNameTaken')
    if (values.length === 0) return t('settings.enumNeedValue')
    if (values.some((value) => !value.trim())) return t('settings.enumValueEmpty')
    const seen = new Set<string>()
    for (const value of values) {
      const key = value.trim().toLowerCase()
      if (seen.has(key)) return t('settings.enumValueRepeats', value.trim())
      seen.add(key)
    }
    return null
  }

  const startEdit = async (item: FieldEnum) => {
    const result = await editLock.lock(`${base}/enums/${item.id}`)
    if ('cancelled' in result) return
    if (!result.ok) { setEditing(null); setError(result.problem) } else setEditing(item)
  }

  const stopEdit = () => {
    countSequence.current += 1
    editLock.unlock()
    setEditing(null)
    setPending(null)
  }

  const closePending = () => {
    countSequence.current += 1
    setPending(null)
    setError(null)
  }

  const add = async (event: FormEvent) => {
    event.preventDefault()
    const values = parseValues(valuesText)
    const problem = validate(name, values)
    if (problem) { setError(problem); return }
    if (await run(() => api(`${base}/enums`, { method: 'POST', body: { name: name.trim(), values } }))) {
      setName('')
      setValuesText('')
      toast(t('settings.enumSaved'))
    }
  }

  const remove = async (item: FieldEnum) => {
    const ok = await ask({
      title: t('settings.enumDeleteTitle'),
      description: t('settings.enumDeleteBody', item.name),
      confirmLabel: t('web.common.delete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!ok) return
    if (await run(() => api(`${base}/enums/${item.id}?version=${encodeURIComponent(item.version)}`, { method: 'DELETE' }))) {
      toast(t('settings.enumDeleted'))
    }
  }

  const saveEnum = async (item: FieldEnum, nextName: string, drafts: EnumDraft[]) => {
    const kept = new Set(drafts.map((draft) => draft.id).filter((id): id is string => id !== null))
    const removed = item.values.filter((value) => !kept.has(value.id))
    const result = await runWithResult(() => api(`${base}/enums/${item.id}`, {
      method: 'PATCH',
      body: {
        name: nextName.trim(),
        values: drafts.map((draft) => ({ id: draft.id, name: draft.name.trim() })),
        version: item.version,
      },
    }))
    if (result.ok) {
      toast(t('settings.enumSaved'))
      stopEdit()
      return true
    }
    if (result.error instanceof ApiError && result.error.code === 'enum.valuesInUse') {
      setError(null)
      const errorNames = Array.isArray(result.error.params.values) ? result.error.params.values.map(String) : []
      const errorKeys = new Set(errorNames.map((value) => value.toLowerCase()))
      const named = removed.filter((value) => errorKeys.size === 0 || errorKeys.has(value.name.toLowerCase()))
      const removedMatches = named.length > 0 ? named : removed
      const removedIds = removedMatches.map((value) => value.id)
      setPending({
        item,
        name: nextName.trim(),
        drafts: drafts.map((draft) => ({ ...draft, name: draft.name.trim() })),
        removedIds,
        removedNames: removedMatches.map((value) => value.name),
        count: null,
      })
      const sequence = ++countSequence.current
      void countRemovedEnumUsage(projectId, settings, item, removedIds)
        .then((count) => {
          if (sequence === countSequence.current) setPending((current) => (current ? { ...current, count } : current))
        })
        .catch(() => {
          if (sequence === countSequence.current) setPending((current) => (current ? { ...current, count: 0 } : current))
        })
      return false
    }
    return false
  }

  const applyRemoval = async (removed: EnumRemoval) => {
    if (!pending) return
    const result = await runWithResult(() => api(`${base}/enums/${pending.item.id}`, {
      method: 'PATCH',
      body: {
        name: pending.name,
        values: pending.drafts.map((draft) => ({ id: draft.id, name: draft.name })),
        version: pending.item.version,
        removed,
      },
    }))
    if (result.ok) {
      toast(t('settings.enumSaved'))
      countSequence.current += 1
      setPending(null)
      stopEdit()
    }
  }

  return (
    <section className="settings-section" aria-labelledby="enums-section-title">
      <h2 className="settings-section-title" id="enums-section-title">{t('settings.page.enums')}</h2>
      <p className="settings-lead">{t('settings.enumsLead')}</p>
      {settings.enums.length === 0 ? (
        <EmptyState>{t('web.settings.enumsEmpty')}</EmptyState>
      ) : (
        <ul className="item-list">
          {settings.enums.map((item) => {
            const fields = settings.fields.filter((field) => field.enumId === item.id)
            return (
              <li key={item.id} className={editing?.id === item.id ? 'item-row item-row-editor' : 'item-row'}>
                {editing?.id === item.id ? (
                  <EnumEditForm
                    item={item}
                    projectId={projectId}
                    settings={settings}
                    busy={busy}
                    onCancel={stopEdit}
                    onSave={async (nextName, drafts) => {
                      const problem = validate(nextName, drafts.map((draft) => draft.name), item.id)
                      if (problem) { setError(problem); return false }
                      return saveEnum(item, nextName, drafts)
                    }}
                  />
                ) : (
                  <>
                    <span className="item-name">{item.name}</span>
                    <span className="item-meta enum-row-meta">
                      <span className="enum-row-count">{t('settings.enumValuesCount', item.values.length)}</span>
                      <span className="enum-row-values">{item.values.map((value) => value.name).join(' · ') || t('settings.enumEmpty')}</span>
                      {fields.length > 0 && (
                        <span className="enum-row-fields">{t('settings.enumFields', fields.map((field) => field.name).join(', '))}</span>
                      )}
                    </span>
                    {locks.byOther('enum', item.id) && <LockBadge lock={locks.byOther('enum', item.id)!} />}
                    <span className="item-actions">
                      <IconButton title={t('web.common.edit')} disabled={!!locks.byOther('enum', item.id)} onClick={() => void startEdit(item)}><IconEdit /></IconButton>
                      <IconButton title={t('web.common.delete')} danger disabled={busy || !!locks.byOther('enum', item.id)} onClick={() => remove(item)}><IconTrash /></IconButton>
                    </span>
                  </>
                )}
              </li>
            )
          })}
        </ul>
      )}
      {error && !pending && <div className="error-message" role="alert">{error}</div>}
      <UsagesList usages={usages} />
      <form className="settings-field-form settings-enum-form" onSubmit={add} aria-busy={busy || undefined}>
        <input className="input" value={name} onChange={(event) => setName(event.target.value)} placeholder={t('settings.enumName')} aria-label={t('settings.enumName')} />
        <textarea className="input textarea" rows={2} value={valuesText} onChange={(event) => setValuesText(event.target.value)} placeholder={t('settings.enumAddPlaceholder')} aria-label={t('settings.enumValues')} />
        <button className="button" type="submit" disabled={busy || !name.trim() || !valuesText.trim()}>{t('web.common.add')}</button>
      </form>

      {pending && (
        <EnumRemovalDialog
          pending={pending}
          busy={busy}
          error={error}
          onCancel={closePending}
          onApply={(removed) => void applyRemoval(removed)}
        />
      )}
    </section>
  )
}

function EnumRemovalDialog({ pending, busy, error, onCancel, onApply }: {
  pending: PendingEnumRemoval
  busy: boolean
  error: string | null
  onCancel: () => void
  onApply: (removed: EnumRemoval) => void
}) {
  const t = useT()
  const candidates = pending.drafts.filter((draft) => draft.id !== null && !pending.removedIds.includes(draft.id))
  const [mode, setMode] = useState<'clear' | 'reassign'>('clear')
  const [replacement, setReplacement] = useState(candidates[0]?.id ?? '')
  const noTarget = mode === 'reassign' && !replacement
  const submit = () => {
    if (mode === 'reassign' && replacement) onApply({ reassignTo: replacement })
    else if (mode === 'clear') onApply({ clear: true })
  }

  return (
    <Dialog
      open
      title={t('settings.removalTitle')}
      onClose={busy ? () => undefined : onCancel}
      footer={(
        <>
          <button type="button" className="button button-secondary" onClick={onCancel} disabled={busy}>{t('web.common.cancel')}</button>
          <button type="button" className="button button-primary" onClick={submit} disabled={busy || noTarget}>{t('settings.changeApply')}</button>
        </>
      )}
    >
      {error && <div className="error-message" role="alert">{error}</div>}
      {pending.count !== null && pending.count > 0 ? (
        <p>{t('settings.removalBody', pending.removedNames.join(', '), pending.count)}</p>
      ) : (
        <p>{pending.removedNames.join(', ')}</p>
      )}
      {(pending.count === null || pending.count === 0) && <p className="settings-lead">{t('settings.changePrompt')}</p>}
      <div className="settings-change-options" role="radiogroup" aria-label={t('settings.removalTitle')}>
        <label className="settings-change-option">
          <input type="radio" name="enum-removal-mode" checked={mode === 'clear'} onChange={() => setMode('clear')} disabled={busy} />
          <span>{t('settings.removalClear')}</span>
        </label>
        <label className="settings-change-option">
          <input type="radio" name="enum-removal-mode" checked={mode === 'reassign'} onChange={() => setMode('reassign')} disabled={busy} />
          <span>{t('settings.removalReplace')}</span>
        </label>
      </div>
      {mode === 'reassign' && (
        candidates.length === 0 ? (
          <p className="error-message" role="alert">{t('settings.removalNoTarget')}</p>
        ) : (
          <select
            className="select"
            value={replacement}
            onChange={(event) => setReplacement(event.target.value)}
            aria-label={t('settings.removalReplace')}
            disabled={busy}
          >
            {candidates.map((draft) => <option key={draft.key} value={draft.id ?? ''}>{draft.name}</option>)}
          </select>
        )
      )}
    </Dialog>
  )
}

function EnumEditForm({ item, projectId, settings, busy, onSave, onCancel }: {
  item: FieldEnum
  projectId: string
  settings: FullProjectSettings
  busy: boolean
  onSave: (name: string, drafts: EnumDraft[]) => Promise<boolean>
  onCancel: () => void
}) {
  const t = useT()
  const toast = useToast()
  const [name, setName] = useState(item.name)
  const [values, setValues] = useState<EnumDraft[]>(() => item.values.map(draftFromValue))
  const [newValue, setNewValue] = useState('')
  const [query, setQuery] = useState('')
  const { data: usage } = useLoad(
    () => scanEnumValueUsage(projectId, settings.fields, item),
    [projectId, item.id, item.version, settings.fields],
  )
  const fields = settings.fields.filter((field) => field.enumId === item.id)
  const needle = query.trim().toLocaleLowerCase()
  const filtering = needle.length > 0
  const visible = values
    .map((value, index) => ({ value, index }))
    .filter(({ value }) => !needle || value.name.toLocaleLowerCase().includes(needle))

  const addValues = (text: string) => {
    const names = parseValues(text)
    if (names.length === 0) return
    setValues((current) => [...current, ...names.map(newDraft)])
    setNewValue('')
    if (names.length > 1) toast(t('settings.enumAdded', names.length))
  }

  const move = (index: number, delta: number) => {
    setValues((current) => {
      const target = index + delta
      if (index < 0 || index >= current.length || target < 0 || target >= current.length) return current
      const next = current.slice()
      const [moved] = next.splice(index, 1)
      next.splice(target, 0, moved)
      return next
    })
  }

  return (
    <form
      className="settings-edit-form enum-edit-form"
      onSubmit={(event) => { event.preventDefault(); void onSave(name, values) }}
      onKeyDown={(event) => event.key === 'Escape' && onCancel()}
    >
      <input
        className="input"
        value={name}
        onChange={(event) => setName(event.target.value)}
        placeholder={t('settings.enumName')}
        aria-label={t('settings.enumName')}
        autoFocus
      />
      <div className="enum-edit-values-head">
        <span className="enum-edit-values-label">{t('settings.enumValues')}</span>
        <span className="item-meta">{values.length}</span>
        {values.length > 6 && (
          <input
            className="input enum-edit-search"
            value={query}
            onChange={(event) => setQuery(event.target.value)}
            placeholder={t('settings.enumSearch')}
            aria-label={t('settings.enumSearch')}
            disabled={busy}
          />
        )}
      </div>
      {fields.length > 0 && (
        <p className="enum-edit-fields">{t('settings.enumFields', fields.map((field) => field.name).join(', '))}</p>
      )}
      {values.length === 0 ? (
        <p className="settings-lead">{t('settings.enumEmpty')}</p>
      ) : visible.length === 0 ? (
        <p className="settings-lead">{t('settings.enumNoMatch')}</p>
      ) : (
        <ol className="enum-edit-values">
          {visible.map(({ value, index }) => {
            const count = value.id ? (usage?.counts[value.id.toLocaleLowerCase()] ?? 0) : 0
            return (
              <li key={value.key} className="enum-edit-value">
                <span className="enum-edit-value-index">{index + 1}</span>
                <input
                  className="input"
                  value={value.name}
                  onChange={(event) => setValues((current) => current.map((draft) => (
                    draft.key === value.key ? { ...draft, name: event.target.value } : draft
                  )))}
                  aria-label={t('settings.enumValues')}
                  disabled={busy}
                />
                {count > 0 && <span className="enum-edit-value-count">{t('count.tasks', count)}</span>}
                <IconButton title={t('settings.enumUp')} disabled={busy || filtering || index === 0} onClick={() => move(index, -1)}><IconArrowUp /></IconButton>
                <IconButton title={t('settings.enumDown')} disabled={busy || filtering || index === values.length - 1} onClick={() => move(index, 1)}><IconArrowDown /></IconButton>
                <IconButton title={t('settings.enumRemove')} danger disabled={busy} onClick={() => setValues((current) => current.filter((draft) => draft.key !== value.key))}><IconX /></IconButton>
              </li>
            )
          })}
        </ol>
      )}
      <div className="enum-edit-add">
        <input
          className="input"
          value={newValue}
          onChange={(event) => setNewValue(event.target.value)}
          placeholder={t('settings.enumAddPlaceholder')}
          aria-label={t('settings.enumAdd')}
          disabled={busy}
          onKeyDown={(event) => {
            if (event.key === 'Enter') { event.preventDefault(); addValues(newValue) }
          }}
          onPaste={(event) => {
            const text = event.clipboardData.getData('text')
            if (text.includes('\n') || text.includes('\r')) {
              event.preventDefault()
              addValues(newValue + text)
            }
          }}
        />
        <button type="button" className="button button-secondary button-small" onClick={() => addValues(newValue)} disabled={busy || !newValue.trim()}>
          {t('settings.enumAdd')}
        </button>
      </div>
      <div className="enum-edit-actions">
        <button className="button button-small" type="submit" disabled={busy || !name.trim()}>{t('web.common.save')}</button>
        <button className="button button-secondary button-small" type="button" onClick={onCancel}>{t('web.common.cancel')}</button>
      </div>
    </form>
  )
}

export default EnumsSection
