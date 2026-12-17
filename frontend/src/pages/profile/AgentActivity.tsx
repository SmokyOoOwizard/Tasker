import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { apiGet } from '../../api'
import { errorText } from '../../errors'
import { useLocale, useT } from '../../i18n'
import '../../styles/agent-activity.css'

type Field = { fieldId: string; values: string[]; own?: { name: string; type: string; required: boolean; multiple: boolean; enumId?: string | null } | null }
type Snapshot = { title: string; description: string | null; fields: Field[]; typeId?: string | null; statusId?: string | null; seriesNumbers?: { seriesId: string; number: number }[] | null; links?: { typeId: string; targetId: string }[] | null }
type Event = { sequence: number; projectName?: string | null; taskTitle?: string | null; entry: { projectId: string | null; taskId: string | null; operation: string; outcome: string; at: string; tool?: string | null; entityKind?: string | null; entityId?: string | null; commentBefore?: string | null; commentAfter?: string | null; before?: Snapshot | null; after?: Snapshot | null } }

export default function AgentActivity({ agent, full, onFull, onBack }: { agent: string; full: boolean; onFull: () => void; onBack: () => void }) {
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
    {full && <><nav className="activity-crumb"><button onClick={onBack}>{t('web.profile.tabAgents')}</button> / {t('web.activity.title')}</nav><button className="button button-secondary button-small" onClick={onBack}>{t('web.activity.back')}</button><h2>{t('web.activity.title')}</h2></>}
    <p className="activity-lead">{t('web.activity.lead')}</p>
    {!items && !error && <p className="muted">{t('web.common.loading')}</p>}
    {error && <div className="error-message">{error} <button onClick={() => items ? void loadMore() : (setError(null), setGeneration(g => g + 1))}>{t('web.activity.retry')}</button></div>}
    {items?.length === 0 && <p className="muted">{t('web.activity.empty')}</p>}
    {items?.map(({ sequence, projectName, taskTitle, entry: e }) => <details className="activity-event" key={sequence}>
      <summary><span className="activity-event-text"><strong>{e.operation === 'create' ? t('web.activity.created') : e.operation === 'update' ? t('web.activity.updated') : e.operation === 'delete' ? t('web.activity.deleted') : (e.tool ?? e.operation)}</strong> <span>{e.outcome === 'success' ? t('web.activity.success') : t('web.activity.error')}</span><span className="activity-meta">{projectName ?? '—'} · {taskTitle ?? '—'} · <code>{e.tool ?? `${e.operation}_task`}</code></span></span><time>{new Date(e.at).toLocaleString(locale)}</time></summary>
      <div className="activity-details">{e.projectId && e.taskId && e.operation !== 'delete' && <p><Link to={`/projects/${e.projectId}/tasks/${e.taskId}`}>{t('web.activity.openTask')}</Link></p>}{e.commentBefore != null || e.commentAfter != null ? <div className="activity-snapshots"><div><b>{t('web.activity.before')}</b><p>{e.commentBefore ?? '—'}</p></div><div><b>{t('web.activity.after')}</b><p>{e.commentAfter ?? '—'}</p></div></div> : !e.before && !e.after ? t('web.activity.noSnapshot') : <div className="activity-snapshots">{([[t('web.activity.before'), e.before], [t('web.activity.after'), e.after]] as const).map(([label, snap]) => <div key={label}><b>{label}</b>{snap ? <><p><strong>{t('web.activity.titleField')}</strong><br />{snap.title}</p><p><strong>{t('web.activity.description')}</strong><br />{snap.description ?? '—'}</p>{snap.typeId && <p><strong>{t('web.activity.type')}</strong><br />{snap.typeId}</p>}{snap.statusId && <p><strong>{t('web.activity.status')}</strong><br />{snap.statusId}</p>}{snap.seriesNumbers && <p><strong>{t('web.activity.series')}</strong><br />{snap.seriesNumbers.length ? snap.seriesNumbers.map(x => `${x.seriesId} · ${x.number}`).join(', ') : '—'}</p>}{snap.links && <p><strong>{t('web.activity.links')}</strong><br />{snap.links.length ? snap.links.map(x => `${x.typeId} → ${x.targetId}`).join(', ') : '—'}</p>}<p><strong>{t('web.activity.fields')}</strong></p>{snap.fields.map(f => <div key={f.fieldId}><b>{f.own?.name ?? f.fieldId}</b>{f.own && <div>{f.fieldId} · {f.own.type} · {String(f.own.required)} · {String(f.own.multiple)} · {f.own.enumId ?? '—'}</div>}{f.values.map((value, i) => <div key={i}>{value}</div>)}</div>)}</> : ' —'}</div>)}</div>}</div>
    </details>)}
    {items && more && (full ? <button className="button button-secondary button-small" disabled={busy} onClick={() => void loadMore()}>{t('web.activity.more')}</button> : <button className="button button-secondary button-small" onClick={onFull}>{t('web.activity.more')}</button>)}
  </div>
}
