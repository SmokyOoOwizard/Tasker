import { useState, type FormEvent } from 'react'
import { api } from '../../api'
import { IconEdit, IconTrash } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { EmptyState, IconButton } from '../../components/ui'
import { useAction } from '../../hooks/useAction'
import { useEditLock } from '../../hooks/useEditLock'
import { LockBadge } from '../../components/LockBadge'
import { useT } from '../../i18n'
import type { FullProjectSettings } from '../../reads'
import type { FieldEnum, SettingsSectionProps } from '../../types'
import '../../styles/settings-extra.css'

function parseValues(text: string): string[] {
  return text.split(/\r?\n/).map((value) => value.trim()).filter(Boolean)
}

function EnumsSection({ base, settings, reload, locks }: { base: string; settings: FullProjectSettings; reload: () => void; locks: SettingsSectionProps['locks'] }) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const { busy, error, usages, setError, run } = useAction(reload)
  const editLock = useEditLock(setError)
  const [name, setName] = useState('')
  const [valuesText, setValuesText] = useState('')
  const [editing, setEditing] = useState<FieldEnum | null>(null)

  const validate = (nextName: string, values: string[], exceptId?: string) => {
    if (!nextName.trim()) return t('settings.enumNameRequired')
    if (settings.enums.some((item) => item.id !== exceptId && item.name.toLowerCase() === nextName.trim().toLowerCase())) return t('settings.enumNameTaken')
    if (values.length === 0) return t('settings.enumNeedValue')
    const seen = new Set<string>()
    for (const value of values) {
      if (seen.has(value)) return t('settings.enumValueRepeats', value)
      seen.add(value)
    }
    return null
  }

  const startEdit = async (item: FieldEnum) => {
    const result = await editLock.lock(`${base}/enums/${item.id}`)
    if ('cancelled' in result) return
    if (!result.ok) { setEditing(null); setError(result.problem) } else setEditing(item)
  }

  const stopEdit = () => {
    editLock.unlock()
    setEditing(null)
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

  return (
    <section className="settings-section" aria-labelledby="enums-section-title">
      <h2 className="settings-section-title" id="enums-section-title">{t('settings.page.enums')}</h2>
      <p className="settings-lead">{t('settings.enumsLead')}</p>
      {settings.enums.length === 0 ? (
        <EmptyState>{t('web.settings.enumsEmpty')}</EmptyState>
      ) : (
        <ul className="item-list">
          {settings.enums.map((item) => (
            <li key={item.id} className={editing?.id === item.id ? 'item-row item-row-editor' : 'item-row'}>
              {editing?.id === item.id ? (
                <EnumEditForm
                  item={item}
                  busy={busy}
                  onCancel={stopEdit}
                  onSave={async (nextName) => {
                    const problem = validate(nextName, item.values.map((value) => value.name), item.id)
                    if (problem) { setError(problem); return false }
                    const ok = await run(() => api(`${base}/enums/${item.id}`, { method: 'PATCH', body: { name: nextName.trim(), version: item.version } }))
                    if (ok) { toast(t('settings.enumSaved')); stopEdit() }
                    return ok
                  }}
                />
              ) : (
                <>
                  <span className="item-name">{item.name}</span>
                  <span className="item-meta">{item.values.map((value) => value.name).join(' · ') || t('settings.enumEmpty')}</span>
                  {locks.byOther('enum', item.id) && <LockBadge lock={locks.byOther('enum', item.id)!} />}
                  <span className="item-actions">
                    <IconButton title={t('web.common.edit')} disabled={!!locks.byOther('enum', item.id)} onClick={() => void startEdit(item)}><IconEdit /></IconButton>
                    <IconButton title={t('web.common.delete')} danger disabled={busy || !!locks.byOther('enum', item.id)} onClick={() => remove(item)}><IconTrash /></IconButton>
                  </span>
                </>
              )}
            </li>
          ))}
        </ul>
      )}
      {error && <div className="error-message" role="alert">{error}</div>}
      <UsagesList usages={usages} />
      <form className="settings-field-form settings-enum-form" onSubmit={add} aria-busy={busy || undefined}>
        <input className="input" value={name} onChange={(event) => setName(event.target.value)} placeholder={t('settings.enumName')} aria-label={t('settings.enumName')} />
        <textarea className="input textarea" rows={2} value={valuesText} onChange={(event) => setValuesText(event.target.value)} placeholder={t('settings.enumAddPlaceholder')} aria-label={t('settings.enumValues')} />
        <button className="button" type="submit" disabled={busy || !name.trim() || !valuesText.trim()}>{t('web.common.add')}</button>
      </form>
    </section>
  )
}

function EnumEditForm({ item, busy, onSave, onCancel }: {
  item: FieldEnum
  busy: boolean
  onSave: (name: string) => Promise<boolean>
  onCancel: () => void
}) {
  const t = useT()
  const [name, setName] = useState(item.name)
  return (
    <form className="settings-edit-form" onSubmit={(event) => { event.preventDefault(); void onSave(name) }} onKeyDown={(event) => event.key === 'Escape' && onCancel()}>
      <input className="input" value={name} onChange={(event) => setName(event.target.value)} placeholder={t('settings.enumName')} aria-label={t('settings.enumName')} autoFocus />
      <button className="button button-small" type="submit" disabled={busy || !name.trim()}>{t('web.common.save')}</button>
      <button className="button button-secondary button-small" type="button" onClick={onCancel}>{t('web.common.cancel')}</button>
    </form>
  )
}

export default EnumsSection
