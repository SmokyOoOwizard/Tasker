import { useEffect, useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import { apiGet } from '../../api'
import { errorText } from '../../errors'
import { EmptyState, ErrorState, LoadingState } from '../../components/ui'
import { useLocale, useT, type Translate } from '../../i18n'
import '../../styles/agent-activity.css'

type SeriesReference = { seriesId: string; number: number; prefix: string | null }
type LinkReference = { typeId: string; targetId: string; typeName?: string | null; targetTitle?: string | null; targetSeriesReferences?: SeriesReference[] | null }
type FieldReference = { fieldId: string; name?: string | null; type?: string | null; required?: boolean | null; multiple?: boolean | null; enumId?: string | null; texts?: string[] | null }
type Field = { fieldId: string; values: string[]; own?: { name: string; type: string; required: boolean; multiple: boolean; enumId?: string | null } | null }
type Snapshot = { seriesReferences?: SeriesReference[] | null; title: string; description: string | null; fields: Field[]; typeId?: string | null; statusId?: string | null; typeName?: string | null; statusName?: string | null; seriesNumbers?: { seriesId: string; number: number }[] | null; links?: { typeId: string; targetId: string }[] | null; linkReferences?: LinkReference[] | null; fieldReferences?: FieldReference[] | null }
type Event = { sequence: number; projectName?: string | null; taskTitle?: string | null; entry: { projectId: string | null; taskId: string | null; operation: string; outcome: string; at: string; tool?: string | null; entityKind?: string | null; entityId?: string | null; commentBefore?: string | null; commentAfter?: string | null; entityBefore?: Record<string, unknown> | null; entityAfter?: Record<string, unknown> | null; before?: Snapshot | null; after?: Snapshot | null } }

type Row = { key: string; label: string; before: string | null; after: string | null; mono?: boolean }

const UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const SERIES_REF_RE = /^[A-Za-z0-9][A-Za-z0-9_-]*-\d+$/

function isIdentifier(value: string) {
  return UUID_RE.test(value) || SERIES_REF_RE.test(value)
}

function cellValue(value: string | null, mono = false): ReactNode {
  if (value == null) return '—'
  if (value === '') return '""'
  return mono || isIdentifier(value) ? <code>{value}</code> : value
}

function snapshotRows(before: Snapshot | null | undefined, after: Snapshot | null | undefined, t: Translate): Row[] {
  const rows: Row[] = []
  const add = (key: string, label: string, a: string | null | undefined, b: string | null | undefined, mono = false) => {
    if (a != null || b != null) rows.push({ key, label, before: a ?? null, after: b ?? null, mono })
  }
  const none = t('web.activity.none')
  const nameOrID = (name?: string | null, id?: string | null) => name && name.length ? name : id ?? null
  const taskLabel = (title?: string | null, references?: SeriesReference[] | null) => {
    const pieces = (references ?? []).flatMap(r => r.prefix ? [`${r.prefix}-${r.number}`] : [])
    if (title) pieces.push(title)
    return pieces.length ? pieces.join(' · ') : null
  }
  add('title', t('web.activity.titleField'), before?.title, after?.title)
  add('description', t('web.activity.description'), before?.description, after?.description)
  add('type', t('web.activity.type'), nameOrID(before?.typeName, before?.typeId), nameOrID(after?.typeName, after?.typeId))
  add('status', t('web.activity.status'), nameOrID(before?.statusName, before?.statusId), nameOrID(after?.statusName, after?.statusId))
  const series = (s?: Snapshot | null) => {
    if (s?.seriesReferences) return s.seriesReferences.length ? s.seriesReferences.map(x => x.prefix ? `${x.prefix}-${x.number}` : `#${x.number}`).join('\n') : none
    if (s?.seriesNumbers) return s.seriesNumbers.length ? s.seriesNumbers.map(x => `#${x.number}`).join('\n') : none
    return null
  }
  const links = (s?: Snapshot | null) => {
    if (s?.linkReferences) return s.linkReferences.length ? s.linkReferences.map(x => `${nameOrID(x.typeName, x.typeId) ?? x.typeId} → ${taskLabel(x.targetTitle, x.targetSeriesReferences) ?? x.targetId}`).join('\n') : none
    if (s?.links) return s.links.length ? s.links.map(x => `${x.typeId} → ${x.targetId}`).join('\n') : none
    return null
  }
  add('series', t('web.activity.series'), series(before), series(after), true)
  add('links', t('web.activity.links'), links(before), links(after), true)
  const ids = new Set([...(before?.fields ?? []), ...(after?.fields ?? [])].map(f => f.fieldId))
  const fieldValue = (f?: Field, reference?: FieldReference) => f ? (reference?.texts ?? f.values).join('\n') : null
  for (const id of ids) {
    const a = before?.fields.find(f => f.fieldId === id), b = after?.fields.find(f => f.fieldId === id)
    const refA = before?.fieldReferences?.find(x => x.fieldId === id), refB = after?.fieldReferences?.find(x => x.fieldId === id)
    const label = [refB?.name, refA?.name, b?.own?.name, a?.own?.name].find(x => x && x.length) ?? id
    add(`field:${id}`, label, fieldValue(a, refA), fieldValue(b, refB))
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
    {full && <header className="activity-full-header">
      <button type="button" className="activity-back" onClick={onBack}>{t('web.activity.back')}</button>
      <div className="activity-full-title"><h1>{t('web.activity.title')}</h1>{agentName && <span className="activity-agent-name">{agentName}</span>}</div>
    </header>}
    <p className="activity-lead">{t('web.activity.lead')}</p>
    {!items && !error && <LoadingState />}
    {error && <ErrorState message={error}><button type="button" className="button button-secondary button-small" onClick={() => items ? void loadMore() : (setError(null), setGeneration(g => g + 1))}>{t('web.activity.retry')}</button></ErrorState>}
    {items?.length === 0 && <EmptyState>{t('web.activity.empty')}</EmptyState>}
    {items?.map(({ sequence, projectName, taskTitle, entry: e }) => {
      const snapshot = e.after ?? e.before
      const references = snapshot?.seriesReferences?.filter(x => x.prefix).map(x => `${x.prefix}-${x.number}`) ?? []
      const historicalTitle = snapshot?.title ?? taskTitle
      const taskLabel = [...references, historicalTitle].filter(Boolean).join(' · ')
      const rows = snapshotRows(e.before, e.after, t)
      const entityKeys = new Set([...Object.keys(e.entityBefore ?? {}), ...Object.keys(e.entityAfter ?? {})])
      const entityValue = (entity: Record<string, unknown> | null | undefined, key: string): string | null => entity && Object.hasOwn(entity, key) ? JSON.stringify(entity[key], null, 2) ?? null : null
      for (const key of entityKeys) rows.push({ key: `entity:${key}`, label: key, before: entityValue(e.entityBefore, key), after: entityValue(e.entityAfter, key), mono: true })
      if (e.commentBefore != null || e.commentAfter != null) rows.push({ key: 'comment', label: t('web.activity.comment'), before: e.commentBefore ?? null, after: e.commentAfter ?? null })
      const meta: ReactNode[] = []
      if (references.length > 0) meta.push(<code key="references">{references.join(' · ')}</code>)
      if (historicalTitle) meta.push(historicalTitle)
      if (projectName) meta.push(projectName)
      meta.push(<code key="tool">{e.tool ?? e.operation}</code>)
      const operation = e.operation === 'create' ? t('web.activity.created') : e.operation === 'update' ? t('web.activity.updated') : e.operation === 'delete' ? t('web.activity.deleted') : (e.tool ?? e.operation)
      return <details className="activity-event" key={sequence}>
        <summary><span className="activity-event-text"><strong>{operation}</strong><span className={`activity-outcome ${e.outcome === 'success' ? 'activity-success' : 'activity-error'}`}>{e.outcome === 'success' ? t('web.activity.success') : t('web.activity.error')}</span><span className="activity-meta">{meta.map((value, i) => <span className="activity-meta-item" key={i}>{value}</span>)}</span></span><time dateTime={e.at}>{new Date(e.at).toLocaleString(locale)}</time></summary>
        <div className="activity-details">{e.projectId && e.taskId && e.operation !== 'delete' && <p><Link to={`/projects/${e.projectId}/tasks/${e.taskId}`}>{taskLabel ? `${taskLabel} ↗` : t('web.activity.openTask')}</Link></p>}
          {rows.length ? <div className="activity-table-wrap"><table className="activity-table"><thead><tr><th scope="col">{t('web.activity.field')}</th><th scope="col">{t('web.activity.before')}</th><th scope="col">{t('web.activity.after')}</th></tr></thead><tbody>{rows.map(row => <tr key={row.key}><th scope="row">{isIdentifier(row.label) ? <code>{row.label}</code> : row.label}</th><td>{cellValue(row.before, row.mono)}</td><td>{cellValue(row.after, row.mono)}</td></tr>)}</tbody></table></div> : t('web.activity.noSnapshot')}
        </div>
      </details>
    })}
    {full ? items && more && <button type="button" className="button button-secondary button-small activity-more" disabled={busy} aria-busy={busy || undefined} onClick={() => void loadMore()}>{t('web.activity.more')}</button> : items && items.length > 0 && <button type="button" className="button button-secondary button-small activity-more" onClick={onFull}>{t('web.activity.more')}</button>}
  </div>
}
