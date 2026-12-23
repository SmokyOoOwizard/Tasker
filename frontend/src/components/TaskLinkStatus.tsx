import type { FullProjectSettings } from '../reads'

export default function TaskLinkStatus({ statusId, settings }: { statusId: string; settings: FullProjectSettings }) {
  const status = settings.statuses.find((item) => item.id === statusId)
  return <span className="task-link-status" style={{ borderColor: status?.color ?? 'var(--dim)' }} aria-hidden="true" />
}
