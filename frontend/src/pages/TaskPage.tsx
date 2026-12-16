import { Link, useParams } from 'react-router'
import { graphql } from '../api'
import { useLoad } from '../hooks/useLoad'
import { useT } from '../i18n'
import type { Task } from '../types'

export default function TaskPage() {
  const t = useT()
  const { projectId, taskId } = useParams()
  const { data, error } = useLoad(() => graphql<{ project: { task: Task | null } | null }>(
    'query($projectId: UUID!, $taskId: UUID!) { project(id: $projectId) { task(id: $taskId) { id projectId title description typeId statusId createdAt updatedAt version } } }',
    { projectId, taskId }), [projectId, taskId])
  const task = data?.project?.task
  return <div className="page"><nav><Link to={`/projects/${projectId}/tasks`}>{t('web.tasks.title')}</Link> / {task?.title ?? taskId}</nav>
    {error ? <div className="error-message">{error}</div> : !data ? <p className="muted">{t('web.common.loading')}</p> : !task ? <p className="muted">{t('web.activity.taskMissing')}</p> : <section className="card"><h1 className="page-title">{task.title}</h1><p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{task.description}</p></section>}
  </div>
}
