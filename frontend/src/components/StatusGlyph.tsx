import type { Status } from '../types'

export type GlyphSettings = {
  statuses: Status[]
  statusSets: { id: string; statusIds: string[] }[]
  taskTypes: { id: string; statusSetId: string }[]
}

type Primitive = { shape: 'circle' | 'pie' | 'path'; d?: string; r?: number; fill?: boolean; stroke?: number; opacity?: number; color?: string; dash?: string }

function circleStroke(width = 1.4): Primitive { return { shape: 'circle', stroke: width, r: 5.5 } }
function dashed(): Primitive[] { return [{ shape: 'circle', stroke: 1.4, dash: '2 2.1', r: 5.5 }] }

function primitivesFor(name: string): Primitive[] {
  switch (name) {
    case 'dashed': return dashed()
    case 'empty': return [circleStroke()]
    case 'quarter': return [circleStroke(), { shape: 'pie', fill: true, opacity: 1 }]
    case 'half': return [circleStroke(), { shape: 'pie', fill: true, opacity: 1 }]
    case 'three': return [circleStroke(), { shape: 'pie', fill: true, opacity: 1 }]
    case 'review': return [circleStroke(), { shape: 'circle', fill: true, stroke: 0, opacity: 1, r: 2.2 }]
    case 'pause': return [circleStroke(), { shape: 'path', d: 'M5.6 4.8v4.4M8.4 4.8v4.4', stroke: 1.4 }]
    case 'blocked': return [circleStroke(), { shape: 'path', d: 'M3.3 10.7l7.4-7.4', stroke: 1.4 }]
    case 'done': return [{ shape: 'circle', fill: true, stroke: 0, opacity: 1, r: 6.2 }, { shape: 'path', d: 'M4.2 7.2l2 2 3.6-4', stroke: 1.5, color: 'var(--on-acc)' }]
    case 'cancel': return [circleStroke(), { shape: 'path', d: 'M4.9 4.9l4.2 4.2M9.1 4.9L4.9 9.1', stroke: 1.3 }]
    case 'flag': return [{ shape: 'path', d: 'M3.5 12.5V2m0 .6h6.3l-1.4 2.6 1.4 2.6H3.5', stroke: 1.3, fill: true, opacity: 0.25 }]
    case 'star': return [{ shape: 'path', d: 'M7 1.8l1.6 3.3 3.6.5-2.6 2.5.6 3.6L7 10l-3.2 1.7.6-3.6L1.8 5.6l3.6-.5z', stroke: 1.2, fill: true, opacity: 0.25 }]
    case 'progress': return [circleStroke(), { shape: 'pie', fill: true, opacity: 1 }]
    default: return dashed()
  }
}

function resolveStatusGlyph(status: Status | undefined, settings: GlyphSettings | undefined, typeId?: string, statusSetId?: string, statusIds?: string[]): { kind: string; fraction?: number } {
  const icons = new Set(['dashed', 'empty', 'quarter', 'half', 'three', 'review', 'pause', 'blocked', 'done', 'cancel', 'flag', 'star'])
  if (status?.icon && icons.has(status.icon)) return { kind: status.icon }
  if (!status || !settings) return { kind: 'dashed' }
  const type = typeId ? settings.taskTypes.find((item) => item.id === typeId) : undefined
  const set = statusSetId
    ? settings.statusSets.find((item) => item.id === statusSetId)
    : type
      ? settings.statusSets.find((item) => item.id === type.statusSetId)
      : settings.statusSets.find((item) => item.statusIds.includes(status.id))
  const ids = statusIds ?? set?.statusIds ?? settings.statuses.map((item) => item.id)
  const index = ids.indexOf(status.id)
  if (index <= 0) return { kind: 'dashed' }
  const last = ids.length - 1
  if (last > 0 && index >= last) return { kind: 'done' }
  return { kind: 'progress', fraction: index / Math.max(1, last) }
}

// oxlint-disable-next-line react/only-export-components
export function isDoneStatus(status: Status | undefined, settings?: GlyphSettings): boolean {
  return resolveStatusGlyph(status, settings).kind === 'done'
}

function ProgressShape({ fill, fraction }: { fill?: boolean; fraction?: number }) {
  if (!fill) return <circle cx="7" cy="7" r="5.5" fill="none" stroke="currentColor" strokeWidth="1.4" />
  const f = Math.max(0, Math.min(1, fraction ?? 0))
  if (f <= 0) return null
  if (f >= 1) return <circle cx="7" cy="7" r="5.5" fill="currentColor" />
  const angle = (-90 + 360 * f) * Math.PI / 180
  const x = 7 + 5.5 * Math.cos(angle)
  const y = 7 + 5.5 * Math.sin(angle)
  return <path d={`M7 7 L7 1.5 A5.5 5.5 0 ${f > 0.5 ? 1 : 0} 1 ${x.toFixed(3)} ${y.toFixed(3)} Z`} fill="currentColor" />
}

export default function StatusGlyph({ status, settings, typeId, statusSetId, statusIds, size = 14, className, color }: {
  status: Status | undefined
  settings?: GlyphSettings
  typeId?: string
  statusSetId?: string
  statusIds?: string[]
  size?: number
  className?: string
  color?: string
}) {
  const glyph = resolveStatusGlyph(status, settings, typeId, statusSetId, statusIds)
  const list = primitivesFor(glyph.kind)
  return (
    <svg className={`status-glyph${className ? ` ${className}` : ''}`} width={size} height={size} viewBox="0 0 14 14" aria-hidden="true" focusable="false" style={{ color: color ?? status?.color ?? 'var(--dim)' }}>
      {list.map((primitive, index) => {
        if (primitive.shape === 'pie') {
          const fraction = glyph.kind === 'quarter' ? 0.25 : glyph.kind === 'half' ? 0.5 : glyph.kind === 'three' ? 0.75 : glyph.fraction
          return <ProgressShape key={index} fill fraction={fraction} />
        }
        if (primitive.shape === 'circle') {
          const r = primitive.r ?? 5.5
          return (
            <circle
              key={index}
              cx="7"
              cy="7"
              r={r}
              fill={primitive.fill ? 'currentColor' : 'none'}
              stroke={primitive.stroke ? 'currentColor' : 'none'}
              strokeWidth={primitive.stroke || undefined}
              strokeDasharray={primitive.dash}
            />
          )
        }
        return (
          <path
            key={index}
            d={primitive.d}
            fill={primitive.fill ? 'currentColor' : 'none'}
            fillOpacity={primitive.opacity}
            stroke={primitive.stroke ? (primitive.color ?? 'currentColor') : 'none'}
            strokeWidth={primitive.stroke || undefined}
            strokeLinecap="round"
            strokeLinejoin="round"
          />
        )
      })}
    </svg>
  )
}
