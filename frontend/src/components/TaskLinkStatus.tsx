import type { FullProjectSettings } from '../reads'
import StatusGlyph from './StatusGlyph'

export default function TaskLinkStatus({ statusId, settings }: { statusId: string; settings: FullProjectSettings }) {
  const status = settings.statuses.find((item) => item.id === statusId)
  return <StatusGlyph status={status} settings={settings} size={12} className="task-link-status" />
}
