import { useState, type FormEvent } from 'react'
import { api } from '../../api'
import { IconEdit, IconTrash } from '../../components/Icons'
import { useConfirm, useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { EmptyState, IconButton } from '../../components/ui'
import { useAction } from '../../hooks/useAction'
import { useT } from '../../i18n'
import type { FullProjectSettings } from '../../reads'
import type { Series } from '../../types'
import '../../styles/settings-extra.css'

const seriesPrefix = /^[A-Za-z0-9]{1,20}$/

function SeriesSection({ base, settings, reload }: { base: string; settings: FullProjectSettings; reload: () => void }) {
  const t = useT()
  const ask = useConfirm()
  const toast = useToast()
  const { busy, error, usages, setError, run } = useAction(reload)
  const [name, setName] = useState('')
  const [prefix, setPrefix] = useState('')
  const [editing, setEditing] = useState<Series | null>(null)

  const validate = (nextName: string, nextPrefix: string, exceptId?: string) => {
    if (!nextName.trim()) return t('settings.seriesNameRequired')
    if (!seriesPrefix.test(nextPrefix.trim())) return t('settings.seriesPrefixInvalid')
    const duplicate = settings.series.some((item) => item.id !== exceptId && item.prefix.toLowerCase() === nextPrefix.trim().toLowerCase())
    return duplicate ? t('settings.seriesPrefixTaken', nextPrefix.trim()) : null
  }

  const add = async (event: FormEvent) => {
    event.preventDefault()
    const problem = validate(name, prefix)
    if (problem) { setError(problem); return }
    if (await run(() => api(`${base}/series`, { method: 'POST', body: { name: name.trim(), prefix: prefix.trim().toUpperCase() } }))) {
      setName('')
      setPrefix('')
      toast(t('settings.seriesSaved'))
    }
  }

  const remove = async (series: Series) => {
    const ok = await ask({
      title: t('settings.seriesDeleteTitle'),
      description: t('settings.seriesDeleteSimpleBody', series.name),
      confirmLabel: t('web.common.delete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!ok) return
    if (await run(() => api(`${base}/series/${series.id}?version=${encodeURIComponent(series.version)}`, { method: 'DELETE' }))) {
      toast(t('settings.seriesDeleted'))
    }
  }

  return (
    <section className="settings-section" aria-labelledby="series-section-title">
      <h2 className="settings-section-title" id="series-section-title">{t('settings.page.series')}</h2>
      <p className="settings-lead">{t('settings.seriesLead')}</p>
      {settings.series.length === 0 ? (
        <EmptyState>{t('web.settings.seriesEmpty')}</EmptyState>
      ) : (
        <ul className="item-list">
          {settings.series.map((series) => (
            <li key={series.id} className={editing?.id === series.id ? 'item-row item-row-editor' : 'item-row'}>
              {editing?.id === series.id ? (
                <SeriesEditForm
                  series={series}
                  busy={busy}
                  onCancel={() => setEditing(null)}
                  onSave={async (nextName, nextPrefix) => {
                    const problem = validate(nextName, nextPrefix, series.id)
                    if (problem) { setError(problem); return false }
                    const ok = await run(() => api(`${base}/series/${series.id}`, {
                      method: 'PATCH',
                      body: { name: nextName.trim(), prefix: nextPrefix.trim().toUpperCase(), version: series.version },
                    }))
                    if (ok) { toast(t('settings.seriesSaved')); setEditing(null) }
                    return ok
                  }}
                />
              ) : (
                <>
                  <span className="item-name">{series.name}</span>
                  <code className="settings-code">{series.prefix}</code>
                  <span className="item-actions">
                    <IconButton title={t('web.common.edit')} onClick={() => setEditing(series)}><IconEdit /></IconButton>
                    <IconButton title={t('web.common.delete')} danger disabled={busy} onClick={() => remove(series)}><IconTrash /></IconButton>
                  </span>
                </>
              )}
            </li>
          ))}
        </ul>
      )}
      {error && <div className="error-message" role="alert">{error}</div>}
      <UsagesList usages={usages} />
      <form className="settings-add-form" onSubmit={add} aria-busy={busy || undefined}>
        <input className="input" value={name} onChange={(event) => setName(event.target.value)} placeholder={t('settings.seriesName')} aria-label={t('settings.seriesName')} />
        <input className="input settings-prefix-input" value={prefix} onChange={(event) => setPrefix(event.target.value)} placeholder={t('settings.seriesPrefix')} aria-label={t('settings.seriesPrefix')} maxLength={20} />
        <button className="button" type="submit" disabled={busy || !name.trim() || !prefix.trim()}>{t('web.common.add')}</button>
      </form>
    </section>
  )
}

function SeriesEditForm({ series, busy, onSave, onCancel }: {
  series: Series
  busy: boolean
  onSave: (name: string, prefix: string) => Promise<boolean>
  onCancel: () => void
}) {
  const t = useT()
  const [name, setName] = useState(series.name)
  const [prefix, setPrefix] = useState(series.prefix)
  return (
    <form className="settings-edit-form" onSubmit={(event) => { event.preventDefault(); void onSave(name, prefix) }} onKeyDown={(event) => event.key === 'Escape' && onCancel()}>
      <input className="input" value={name} onChange={(event) => setName(event.target.value)} placeholder={t('settings.seriesName')} aria-label={t('settings.seriesName')} autoFocus />
      <input className="input settings-prefix-input" value={prefix} onChange={(event) => setPrefix(event.target.value)} placeholder={t('settings.seriesPrefix')} aria-label={t('settings.seriesPrefix')} maxLength={20} />
      <button className="button button-small" type="submit" disabled={busy || !name.trim() || !prefix.trim()}>{t('web.common.save')}</button>
      <button className="button button-secondary button-small" type="button" onClick={onCancel}>{t('web.common.cancel')}</button>
    </form>
  )
}

export default SeriesSection
