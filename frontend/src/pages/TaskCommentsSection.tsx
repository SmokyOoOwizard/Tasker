import { useState, type FormEvent } from 'react'
import { api } from '../api'
import { useConfirm } from '../components/feedback'
import { ErrorState, LoadingState } from '../components/ui'
import { useAction } from '../hooks/useAction'
import { useLoad } from '../hooks/useLoad'
import { useLocale, useT } from '../i18n'
import { loadTaskComments } from '../reads'
import type { TaskComment } from '../types'

function TaskCommentsSection({ base, projectId, taskId }: { base: string; projectId: string; taskId: string }) {
  const t = useT()
  const locale = useLocale()
  const ask = useConfirm()
  const comments = useLoad(() => loadTaskComments(projectId, taskId), [projectId, taskId])
  const { busy, error, run } = useAction(comments.reload)
  const [body, setBody] = useState('')
  const [replyTo, setReplyTo] = useState<string | null>(null)
  const [editingId, setEditingId] = useState<string | null>(null)
  const [editBody, setEditBody] = useState('')

  const add = async (event: FormEvent) => {
    event.preventDefault()
    if (!body.trim()) return
    const ok = await run(() => api(`${base}/tasks/${taskId}/comments`, {
      method: 'POST',
      body: { body: body.trim(), ...(replyTo ? { parentId: replyTo } : {}) },
    }))
    if (ok) {
      setBody('')
      setReplyTo(null)
    }
  }

  const saveEdit = async (comment: TaskComment) => {
    if (!editBody.trim()) return
    const ok = await run(() => api(`${base}/tasks/${taskId}/comments/${comment.id}`, {
      method: 'PATCH',
      body: { body: editBody.trim(), version: comment.version },
    }))
    if (ok) setEditingId(null)
  }

  const remove = async (comment: TaskComment) => {
    const keeps = Boolean(comments.data?.some((item) => item.parentId === comment.id))
    const ok = await ask({
      title: t('taskDetail.commentDeleteTitle'),
      description: keeps ? t('taskDetail.commentDeleteKeeps') : t('taskDetail.commentDeleteGone'),
      confirmLabel: t('taskDetail.commentDelete'),
      cancelLabel: t('web.common.cancel'),
      danger: true,
    })
    if (!ok) return
    await run(() => api(`${base}/tasks/${taskId}/comments/${comment.id}?version=${encodeURIComponent(comment.version)}`, { method: 'DELETE' }))
  }

  const replyTarget = replyTo ? comments.data?.find((item) => item.id === replyTo) : undefined

  return (
    <section className="task-comments" aria-labelledby="task-comments-title">
      <h2 className="task-section-title" id="task-comments-title">{t('taskDetail.comments')}</h2>
      {comments.error && !comments.data && <ErrorState message={comments.error} />}
      {!comments.data && !comments.error && <LoadingState />}
      {comments.data && comments.data.length === 0 && <p className="task-card-muted">{t('taskDetail.commentsEmpty')}</p>}
      {comments.data && comments.data.length > 0 && (
        <div className="task-comment-list">
          {comments.data.map((comment) => {
            if (comment.deleted) {
              return (
                <div key={comment.id} className="task-comment is-deleted" style={{ marginLeft: Math.min(comment.depth, 6) * 16 }}>
                  <span>{t('taskDetail.commentDeleted')}</span>
                </div>
              )
            }
            const editing = editingId === comment.id
            return (
              <article key={comment.id} className="task-comment" style={{ marginLeft: Math.min(comment.depth, 6) * 16 }}>
                <header className="task-comment-head">
                  <strong>{comment.author?.name ?? '—'}</strong>
                  {comment.author?.kind === 'agent' && <span className="task-comment-badge">{t('taskDetail.commentAgent')}</span>}
                  {comment.mine && <span className="task-comment-badge">{t('taskDetail.commentYou')}</span>}
                  <time dateTime={comment.createdAt}>{new Date(comment.createdAt).toLocaleString(locale, { dateStyle: 'short', timeStyle: 'short' })}</time>
                  {comment.editedAt && <span className="task-comment-edited">{t('taskDetail.commentEdited')}</span>}
                </header>
                {editing ? (
                  <form className="task-comment-edit" onSubmit={(event) => { event.preventDefault(); void saveEdit(comment) }}>
                    <textarea
                      className="input textarea"
                      rows={3}
                      value={editBody}
                      onChange={(event) => setEditBody(event.target.value)}
                      placeholder={t('taskDetail.commentPlaceholder')}
                      autoFocus
                    />
                    <div className="task-comment-actions">
                      <span className="task-comment-hint">{t('taskDetail.commentHintSave')}</span>
                      <button className="button button-small" type="submit" disabled={busy || !editBody.trim()}>{t('taskDetail.commentSave')}</button>
                      <button className="button button-secondary button-small" type="button" onClick={() => setEditingId(null)}>{t('web.common.cancel')}</button>
                    </div>
                  </form>
                ) : (
                  <div className="task-comment-body">{comment.body}</div>
                )}
                {!editing && (
                  <div className="task-comment-actions">
                    <button type="button" className="task-comment-action" onClick={() => setReplyTo(comment.id)}>{t('taskDetail.commentReply')}</button>
                    {comment.mine && <button type="button" className="task-comment-action" onClick={() => { setEditingId(comment.id); setEditBody(comment.body) }}>{t('taskDetail.commentEdit')}</button>}
                    {comment.mine && <button type="button" className="task-comment-action is-danger" onClick={() => void remove(comment)}>{t('taskDetail.commentDelete')}</button>}
                  </div>
                )}
              </article>
            )
          })}
        </div>
      )}
      {error && <div className="error-message" role="alert">{error}</div>}
      <form className="task-comment-form" onSubmit={add}>
        {replyTarget && (
          <div className="task-comment-reply">
            <span>{t('taskDetail.commentReplyTo', replyTarget.author?.name ?? '—')}</span>
            <button type="button" className="task-comment-action" onClick={() => setReplyTo(null)}>{t('taskDetail.commentReplyCancel')}</button>
          </div>
        )}
        <textarea
          className="input textarea"
          rows={3}
          value={body}
          onChange={(event) => setBody(event.target.value)}
          placeholder={replyTarget ? t('taskDetail.commentReplyPlaceholder') : t('taskDetail.commentPlaceholder')}
          aria-label={replyTarget ? t('taskDetail.commentReplyPlaceholder') : t('taskDetail.commentPlaceholder')}
          disabled={busy}
        />
        <div className="task-comment-actions">
          <span className="task-comment-hint">{t('taskDetail.commentHintSend')}</span>
          <button className="button button-small" type="submit" disabled={busy || !body.trim()}>{t('taskDetail.commentSend')}</button>
        </div>
      </form>
    </section>
  )
}

export default TaskCommentsSection
