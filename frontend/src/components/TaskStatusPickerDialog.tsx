import { useEffect } from 'react'
import { useT } from '../i18n'
import type { Status } from '../types'
import { Dialog } from './Feedback.tsx'
import StatusGlyph, { type GlyphSettings } from './StatusGlyph'

type TaskStatusPickerDialogProps = {
  title: string
  statuses: Status[]
  currentStatusId: string
  typeId: string
  settings: GlyphSettings
  busy: boolean
  onChoose: (statusId: string) => void
  onClose: () => void
}

/**
 * The native status menu supports 1–9 shortcuts; its web counterpart is the
 * same dialog on the task card and on the task list. The numbers are shown on
 * the rows so they are discoverable without the Shortcuts help.
 */
export default function TaskStatusPickerDialog({
  title,
  statuses,
  currentStatusId,
  typeId,
  settings,
  busy,
  onChoose,
  onClose,
}: TaskStatusPickerDialogProps) {
  const t = useT()

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.defaultPrevented || event.metaKey || event.ctrlKey || event.altKey || event.shiftKey) return
      if (!/^[1-9]$/.test(event.key) || busy) return
      // Another dialog may be sitting above this one.
      if (document.querySelectorAll('.dialog-backdrop').length > 1) return
      const status = statuses[Number(event.key) - 1]
      if (!status) return
      event.preventDefault()
      onChoose(status.id)
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [statuses, busy, onChoose])

  return (
    <Dialog
      open
      title={title}
      onClose={onClose}
      footer={<button type="button" className="button button-secondary" onClick={onClose}>{t('web.common.cancel')}</button>}
    >
      <div className="tasks-status-picker">
        {statuses.map((item, index) => (
          <button
            key={item.id}
            type="button"
            className={item.id === currentStatusId ? 'tasks-status-pick is-current' : 'tasks-status-pick'}
            disabled={busy}
            onClick={() => onChoose(item.id)}
          >
            <StatusGlyph status={item} settings={settings} typeId={typeId} size={14} />
            <span className="tasks-status-pick-name">{item.name}</span>
            {index < 9 && <span className="tasks-status-pick-key" aria-hidden="true">{index + 1}</span>}
          </button>
        ))}
      </div>
    </Dialog>
  )
}
