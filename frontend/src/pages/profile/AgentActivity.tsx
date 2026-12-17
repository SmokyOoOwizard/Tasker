import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { apiGet } from '../../api'
import { errorText } from '../../errors'
import { useLocale, useT, type Translate } from '../../i18n'
import '../../styles/agent-activity.css'

type Field = { fieldId: string; values: string[]; own?: { name: string; type: string; required: boolean; multiple: boolean; enumId?: string | null } | null }
type Snapshot = { seriesReferences?: { seriesId: string; number: number; prefix: string | null }[] | null; title: string; description: string | null; fields: Field[]; typeId?: string | null; statusId?: string | null; seriesNumbers?: { seriesId: string; number: number }[] | null; links?: { typeId: string; targetId: string }[] | null }
type Event = { sequence: number; projectName?: string | null; taskTitle?: string | null; entry: { projectId: string | null; taskId: string | null; operation: string; outcome: string; at: string; tool?: string | null; entityKind?: string | null; entityId?: string | null; commentBefore?: string | null; commentAfter?: string | null; entityBefore?: Record<string, unknown> | null; entityAfter?: Record<string, unknown> | null; before?: Snapshot | null; after?: Snapshot | null } }

type Row = { key: string; label: string; before: string | null; after: string | null }
function snapshotRows(before: Snapshot | null | undefined, after: Snapshot | null | undefined, t: Translate): Row[] {
  const rows: Row[] = []
  const add = (key: string, label: string, a: string | null | undefined, b: string | null | undefined) => {
    if (a != null || b != null) rows.push({ key, label, before: a ?? null, after: b ?? null })
  }
  add('title', t('web.activity.titleField'), before?.title, after?.title)
  add('description', t('web.activity.description'), before?.description, after?.description)
  add('type', t('web.activity.type'), before?.typeId, after?.typeId)
  add('status', t('web.activity.status'), before?.statusId, after?.statusId)
  const series = (s?: Snapshot | null) => s?.seriesNumbers ? (s.seriesNumbers.length ? s.seriesNumbers.map(x => `${x.seriesId} · ${x.number}`).join('\n') : '[]') : null
  const links = (s?: Snapshot | null) => s?.links ? (s.links.length ? s.links.map(x => `${x.typeId} → ${x.targetId}`).join('\n') : '[]') : null
  add('series', t('web.activity.series'), series(before), series(after))
  add('links', t('web.activity.links'), links(before), links(after))
  const ids = new Set([...(before?.fields ?? []), ...(after?.fields ?? [])].map(f => f.fieldId))
  const fieldValue = (f?: Field) => f ? [f.own ? `${f.own.name} · ${f.fieldId} · ${f.own.type} · ${String(f.own.required)} · ${String(f.own.multiple)} · ${f.own.enumId ?? '—'}` : null, ...f.values].filter(x => x != null).join('\n') : null
  for (const id of ids) {
    const a = before?.fields.find(f => f.fieldId === id), b = after?.fields.find(f => f.fieldId === id)
    add(`field:${id}`, b?.own?.name ?? a?.own?.name ?? id, fieldValue(a), fieldValue(b))
  }
  return rows
}

export default function AgentActivity({ agent, agentName, full, onFull, onBack }: { agent: string; agentName?: string; full: boolean; onFull: () => void; onBack: () => void }) {
  const t = useT(), locale = useLocale()
  const [items, setItems] = useState<Event[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [more, setMore] = useState(false)
  const [generation, setGeneration] = useState(0)
  useEffect(() => {
    const abort = new AbortController()
    apiGet<Event[]>(`/agents/${agent}/activity?limit=3`, abort.signal).then(rows => { setItems(rows); setMore(rows.length === 3) }, e => { if (!abort.signal.aborted) setError(errorText(e)) })
    return () => abort.abort()
  }, [agent, generation])
  const loadMore = async () => {
    if (!items?.length || busy) return
    setBusy(true); setError(null)
    try {
      const rows = await apiGet<Event[]>(`/agents/${agent}/activity?limit=30&beforeSequence=${items[items.length - 1].sequence}`)
      setItems([...items, ...rows]); setMore(rows.length === 30)
    } catch (e) { setError(errorText(e)) } finally { setBusy(false) }
  }
  return <div className={full ? 'activity-full' : 'activity-section'}>
    {full && <><nav className="activity-crumb"><button onClick={onBack}>{t('web.profile.tabAgents')}</button> / {t('web.activity.title')}</nav><button className="button button-secondary button-small" onClick={onBack}>{t('web.activity.back')}</button><div className="activity-full-title"><h2>{t('web.activity.title')}</h2>{agentName && <span className="activity-agent-name">{agentName}</span>}</div></>}
    <p className="activity-lead">{t('web.activity.lead')}</p>
    {!items && !error && <p className="muted">{t('web.common.loading')}</p>}
    {error && <div className="error-message">{error} <button onClick={() => items ? void loadMore() : (setError(null), setGeneration(g => g + 1))}>{t('web.activity.retry')}</button></div>}
    {items?.length === 0 && <p className="muted">{t('web.activity.empty')}</p>}
    {items?.map(({ sequence, projectName, taskTitle, entry: e }) => {
      const snapshot = e.after ?? e.before
      const references = snapshot?.seriesReferences?.filter(x => x.prefix).map(x => `${x.prefix}-${x.number}`) ?? []
      const historicalTitle = snapshot?.title ?? taskTitle
      const taskLabel = [...references, historicalTitle].filter(Boolean).join(' · ')
      const rows = snapshotRows(e.before, e.after, t)
      const entityKeys = new Set([...Object.keys(e.entityBefore ?? {}), ...Object.keys(e.entityAfter ?? {})])
      const entityValue = (entity: Record<string, unknown> | null | undefined, key: string): string | null => entity && Object.hasOwn(entity, key) ? JSON.stringify(entity[key], null, 2) ?? null : null
      for (const key of entityKeys) rows.push({ key: `entity:${key}`, label: key, before: entityValue(e.entityBefore, key), after: entityValue(e.entityAfter, key) })
      if (e.commentBefore != null || e.commentAfter != null) rows.push({ key: 'comment', label: locale === 'ru-RU' ? 'Комментарий' : 'Comment', before: e.commentBefore ?? null, after: e.commentAfter ?? null })
      return <details className="activity-event" key={sequence}>
        <summary><span className="activity-event-text"><strong>{e.operation === 'create' ? t('web.activity.created') : e.operation === 'update' ? t('web.activity.updated') : e.operation === 'delete' ? t('web.activity.deleted') : (e.tool ?? e.operation)}</strong><span className={`activity-outcome ${e.outcome === 'success' ? 'activity-success' : 'activity-error'}`}>{e.outcome === 'success' ? t('web.activity.success') : t('web.activity.error')}</span><span className="activity-meta">{[taskLabel, projectName, e.tool ?? e.operation].filter(Boolean).map((value, i, all) => <span key={i}>{i > 0 && ' · '}{i === all.length - 1 ? <code>{value}</code> : value}</span>)}</span></span><time dateTime={e.at}>{new Date(e.at).toLocaleString(locale)}</time></summary>
        <div className="activity-details">{e.projectId && e.taskId && e.operation !== 'delete' && <p><Link to={`/projects/${e.projectId}/tasks/${e.taskId}`}>{taskLabel ? `${taskLabel} ↗` : t('web.activity.openTask')}</Link></p>}
          {rows.length ? <div className="activity-table-wrap"><table className="activity-table"><thead><tr><th scope="col">{locale === 'ru-RU' ? 'Поле' : 'Field'}</th><th scope="col">{t('web.activity.before')}</th><th scope="col">{t('web.activity.after')}</th></tr></thead><tbody>{rows.map(row => <tr key={row.key}><th scope="row">{row.label}</th><td>{row.before == null ? '—' : row.before === '' ? '""' : row.before}</td><td>{row.after == null ? '—' : row.after === '' ? '""' : row.after}</td></tr>)}</tbody></table></div> : t('web.activity.noSnapshot')}
        </div>
      </details>
    })}
    {full ? items && more && <button className="button button-secondary button-small" disabled={busy} onClick={() => void loadMore()}>{t('web.activity.more')}</button> : items && items.length > 0 && <button className="button button-secondary button-small" onClick={onFull}>{t('web.activity.more')}</button>}
  </div>
}
