import { useState, type FormEvent } from 'react'
import { api } from '../../api'
import { IconEdit, IconTrash } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { IconButton } from '../../components/ui'
import { useAction } from '../../hooks/useAction'
import { useT } from '../../i18n'
import type { FullProjectSettings } from '../../reads'
import type { LinkType } from '../../types'
import '../../styles/settings-extra.css'

const emptyDraft = { name: '', outwardName: '', inwardName: '', allowCycles: false, hierarchical: false }
type LinkDraft = typeof emptyDraft

function LinkTypesSection({ base, settings, reload }: { base: string; settings: FullProjectSettings; reload: () => void }) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const { busy, error, usages, setError, run } = useAction(reload)
  const [draft, setDraft] = useState<LinkDraft>(emptyDraft)
  const [editing, setEditing] = useState<LinkType | null>(null)

  const validate = (next: LinkDraft, exceptId?: string) => {
    if (!next.name.trim() || !next.outwardName.trim()) return t('settings.linkRequired')
    if (settings.linkTypes.some((item) => item.id !== exceptId && item.name.toLowerCase() === next.name.trim().toLowerCase())) return t('settings.linkNameTaken')
    if (next.hierarchical && (!next.inwardName.trim() || next.inwardName.trim().toLowerCase() === next.outwardName.trim().toLowerCase())) return t('settings.linkHierarchicalSides')
    return null
  }

  const add = async (event: FormEvent) => {
    event.preventDefault()
    const problem = validate(draft)
    if (problem) { setError(problem); return }
    if (await run(() => api(`${base}/link-types`, {
      method: 'POST',
      body: {
        name: draft.name.trim(),
        outwardName: draft.outwardName.trim(),
        inwardName: draft.inwardName.trim() || null,
        allowCycles: draft.allowCycles,
        hierarchical: draft.hierarchical,
      },
    }))) {
      setDraft(emptyDraft)
      toast(t('settings.linkTypeSaved'))
    }
  }

  const remove = async (item: LinkType) => {
    const ok = await ask({
      title: t('settings.linkTypeDeleteTitle'),
      description: t('settings.linkTypeDeleteBody', item.name),
      confirmLabel: t('web.common.delete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!ok) return
    if (await run(() => api(`${base}/link-types/${item.id}?version=${encodeURIComponent(item.version)}`, { method: 'DELETE' }))) {
      toast(t('settings.linkTypeDeleted'))
    }
  }

  return (
    <section className="settings-section" aria-labelledby="link-types-section-title">
      <h2 className="settings-section-title" id="link-types-section-title">{t('settings.page.linkTypes')}</h2>
      <p className="settings-lead">{t('settings.linkTypesLead')}</p>
      <ul className="item-list">
        {settings.linkTypes.map((item) => (
          <li key={item.id} className={editing?.id === item.id ? 'item-row item-row-editor' : 'item-row'}>
            {editing?.id === item.id ? (
              <LinkEditForm
                item={item}
                busy={busy}
                onCancel={() => setEditing(null)}
                onSave={async (next) => {
                  const problem = validate(next, item.id)
                  if (problem) { setError(problem); return false }
                  if (item.hierarchical && !next.hierarchical) { setError(t('settings.linkHierarchicalSides')); return false }
                  const ok = await run(() => api(`${base}/link-types/${item.id}`, {
                    method: 'PATCH',
                    body: {
                      name: next.name.trim(),
                      outwardName: next.outwardName.trim(),
                      inwardName: next.inwardName.trim() || null,
                      allowCycles: next.allowCycles,
                      hierarchical: next.hierarchical,
                      version: item.version,
                    },
                  }))
                  if (ok) { toast(t('settings.linkTypeSaved')); setEditing(null) }
                  return ok
                }}
              />
            ) : (
              <>
                <span className="item-name">{item.name}</span>
                <span className="item-meta">
                  {item.isSymmetric ? t('settings.linkUndirected', item.outwardName) : `${item.outwardName} → ${item.inwardName}`}
                </span>
                <span className="item-meta">{item.hierarchical ? t('settings.linkHierarchical') : item.allowCycles ? t('settings.linkAllowCycles') : t('settings.linkNoCycles')}</span>
                <span className="item-actions">
                  <IconButton title={t('web.common.edit')} onClick={() => setEditing(item)}><IconEdit /></IconButton>
                  <IconButton title={t('web.common.delete')} danger disabled={busy} onClick={() => remove(item)}><IconTrash /></IconButton>
                </span>
              </>
            )}
          </li>
        ))}
      </ul>
      {error && <div className="error-message" role="alert">{error}</div>}
      <UsagesList usages={usages} />
      <LinkForm draft={draft} onChange={setDraft} busy={busy} submit={t('web.common.add')} onSubmit={add} />
    </section>
  )
}

function LinkForm({ draft, onChange, busy, submit, onSubmit }: {
  draft: LinkDraft
  onChange: (next: LinkDraft) => void
  busy: boolean
  submit: string
  onSubmit: (event: FormEvent) => void
}) {
  const t = useT()
  return (
    <form className="settings-field-form settings-link-form" onSubmit={onSubmit} aria-busy={busy || undefined}>
      <input className="input" value={draft.name} onChange={(event) => onChange({ ...draft, name: event.target.value })} placeholder={t('settings.linkName')} aria-label={t('settings.linkName')} />
      <input className="input" value={draft.outwardName} onChange={(event) => onChange({ ...draft, outwardName: event.target.value })} placeholder={t('settings.linkOutward')} aria-label={t('settings.linkOutward')} />
      <input className="input" value={draft.inwardName} onChange={(event) => onChange({ ...draft, inwardName: event.target.value })} placeholder={t('settings.linkInward')} aria-label={t('settings.linkInward')} />
      <label className="settings-checkbox">
        <input type="checkbox" checked={draft.allowCycles} onChange={(event) => onChange({ ...draft, allowCycles: event.target.checked })} />
        {t('settings.linkAllowCycles')}
      </label>
      <label className="settings-checkbox">
        <input type="checkbox" checked={draft.hierarchical} onChange={(event) => onChange({ ...draft, hierarchical: event.target.checked })} />
        {t('settings.linkHierarchicalLabel')}
      </label>
      <button className="button" type="submit" disabled={busy || !draft.name.trim() || !draft.outwardName.trim()}>{submit}</button>
    </form>
  )
}

function LinkEditForm({ item, busy, onSave, onCancel }: {
  item: LinkType
  busy: boolean
  onSave: (next: LinkDraft) => Promise<boolean>
  onCancel: () => void
}) {
  const [draft, setDraft] = useState<LinkDraft>({
    name: item.name,
    outwardName: item.outwardName,
    inwardName: item.isSymmetric ? '' : item.inwardName,
    allowCycles: item.allowCycles,
    hierarchical: item.hierarchical,
  })
  const t = useT()
  return (
    <div className="settings-link-edit">
      <LinkForm draft={draft} onChange={setDraft} busy={busy} submit={t('web.common.save')} onSubmit={(event) => { event.preventDefault(); void onSave(draft) }} />
      <button className="button button-secondary button-small" type="button" onClick={onCancel}>{t('web.common.cancel')}</button>
    </div>
  )
}

export default LinkTypesSection
