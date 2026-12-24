import { useState } from 'react'
import { api } from '../api'
import { isConflict, errorText } from '../errors'
import { Dialog } from './Feedback.tsx'
import { useLoad } from '../hooks/useLoad'
import { useT } from '../i18n'
import { loadSeriesConflictPlan } from '../reads'
import '../styles/admin.css'

export type SeriesConflictAction = {
  projectId: string
  projectName: string
  seriesId: string
  prefix: string
}

function SeriesResolveDialog({ action, onClose, onApplied }: {
  action: SeriesConflictAction
  onClose: () => void
  onApplied: (count: number) => void
}) {
  const t = useT()
  const plan = useLoad(() => loadSeriesConflictPlan(action.projectId, action.seriesId), [action.projectId, action.seriesId])
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const apply = async () => {
    if (!plan.data || busy) return
    setBusy(true)
    setError(null)
    try {
      await api(`/projects/${action.projectId}/series/${action.seriesId}/resolve-conflicts`, {
        method: 'POST',
        body: { token: plan.data.token },
      })
      onApplied(plan.data.steps.length)
    } catch (err) {
      if (isConflict(err)) {
        setError(t('series.resolveStale'))
        plan.reload()
      } else {
        setError(t('series.resolveFailed', errorText(err)))
      }
    } finally {
      setBusy(false)
    }
  }

  return (
    <Dialog
      open
      title={t('series.resolveTitle')}
      onClose={() => { if (!busy) onClose() }}
      footer={(
        <>
          <button type="button" className="button button-secondary" onClick={onClose} disabled={busy}>{t('web.common.cancel')}</button>
          {plan.data && plan.data.steps.length > 0 && (
            <button type="button" className="button button-primary" onClick={() => void apply()} disabled={busy}>
              {busy ? t('series.resolveApplying') : t('series.resolveApply')}
            </button>
          )}
        </>
      )}
    >
      {error && <div className="error-message" role="alert">{error}</div>}
      {plan.error && !plan.data && <div className="error-message" role="alert">{t('series.resolvePlanFailed', plan.error)}</div>}
      {!plan.data && !plan.error && <p className="series-plan-loading">{t('series.resolveLoading')}</p>}
      {plan.data && (
        <div className="series-plan">
          <p className="series-plan-hint">{t('series.resolveHint')}</p>
          {plan.data.steps.length === 0 ? (
            <p className="series-plan-empty">{t('series.resolveEmpty')}</p>
          ) : (
            <ul className="series-plan-list">
              {plan.data.steps.map((step) => (
                <li key={step.taskId} className="series-plan-step">
                  <span>{t('series.resolveMove', step.taskTitle, `${action.prefix || '#'}-${step.newNumber}`)}</span>
                  <span className="series-plan-keeper">{t('series.resolveKeeps', step.oldNumber, step.keeperTitle)}</span>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </Dialog>
  )
}

export default SeriesResolveDialog
