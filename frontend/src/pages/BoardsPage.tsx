import { useParams } from 'react-router'
import { LockBadge } from '../components/LockBadge'
import { IconBoards } from '../components/Icons'
import { useT } from '../i18n'
import { useLoad } from '../hooks/useLoad'
import { useLocks } from '../hooks/useLocks'
import { loadBoards, loadStatusSets } from '../reads'
import { EmptyState, ErrorState, LoadingState } from '../components/ui'
import '../styles/settings.css'
import '../styles/boards.css'

function BoardsPage() {
  const t = useT()
  const { projectId } = useParams()
  const locks = useLocks(projectId!)
  const { data, error } = useLoad(async () => {
    const [boards, statusSets] = await Promise.all([loadBoards(projectId!), loadStatusSets(projectId!)])
    return { boards, statusSets }
  }, [projectId])

  const setById = new Map(data?.statusSets.map((s) => [s.id, s]))

  return (
    <div className="page page-wide boards-page" aria-busy={!data && !error ? true : undefined}>
      <header className="page-header boards-head">
        <h1 className="page-title">{t('web.boards.title')}</h1>
        {data && (
          <span
            className="boards-count"
            aria-label={`${t('web.boards.title')}: ${data.boards.length}`}
          >
            {data.boards.length}
          </span>
        )}
      </header>

      {error && !data && <ErrorState message={error} />}
      {!data && !error && <LoadingState />}
      {data?.boards.length === 0 && (
        <div className="boards-empty">
          <span className="boards-empty-icon" aria-hidden="true">
            <IconBoards />
          </span>
          <EmptyState>{t('web.boards.empty')}</EmptyState>
        </div>
      )}

      {data && data.boards.length > 0 && (
        <div className="boards-grid">
          {data.boards.map((board) => {
            const other = locks.byOther('board', board.id)
            const titleId = `boards-card-title-${board.id}`
            const setNames = board.statusSetIds.map((id) => setById.get(id)?.name ?? '—').join(', ')
            return (
              <article
                key={board.id}
                className="boards-card"
                tabIndex={0}
                aria-labelledby={titleId}
              >
                <div className="boards-card-head">
                  <h2 id={titleId} className="boards-card-title" title={board.name}>
                    {board.name}
                  </h2>
                  {other && <LockBadge lock={other} />}
                </div>

                {board.columns.length > 0 ? (
                  <ul className="boards-card-columns">
                    {board.columns.map((column) => (
                      <li
                        key={column.id}
                        className="boards-card-column"
                        title={
                          column.fieldConditions.length > 0
                            ? `${column.name} · ${t('web.boards.conditions', column.fieldConditions.length)}`
                            : column.name
                        }
                      >
                        {column.name}
                      </li>
                    ))}
                  </ul>
                ) : (
                  <p className="boards-card-none">—</p>
                )}

                <div className="boards-card-sets">
                  <span className="boards-card-sets-label">{t('web.statusSets.title')}</span>
                  <span className="boards-card-sets-value">{setNames || '—'}</span>
                </div>
              </article>
            )
          })}
        </div>
      )}
    </div>
  )
}

export default BoardsPage
