import { useMemo, useRef, useState, type FormEvent, type KeyboardEvent } from 'react'
import { api } from '../api'
import Avatar from '../components/Avatar'
import { useConfirm } from '../components/feedback'
import { IconAgent, IconPlus } from '../components/Icons'
import MarkdownView from '../components/MarkdownView'
import { ErrorState, LoadingState } from '../components/ui'
import { useAction } from '../hooks/useAction'
import { useLoad } from '../hooks/useLoad'
import { useTaskReferenceResolver } from '../hooks/useTaskReferenceResolver'
import { useLocale, useT } from '../i18n'
import { loadTaskComments } from '../reads'
import type { TaskComment } from '../types'
import { useTaskTrail } from '../taskTrailContext'

function CommentAvatar({ name, kind, mine = false }: { name?: string; kind?: 'human' | 'agent'; mine?: boolean }) {
  const className = mine ? 'task-comment-avatar is-mine' : 'task-comment-avatar'
  if (kind === 'agent') {
    return (
      <span className={`${className} is-agent`} title={name} aria-hidden="true">
        <IconAgent />
      </span>
    )
  }
  return <Avatar name={name} className={className} />
}

function TaskCommentsSection({ base, projectId, taskId, referencePrefixes }: {
  base: string
  projectId: string
  taskId: string
  referencePrefixes: readonly string[]
}) {
  const t = useT()
  const locale = useLocale()
  const ask = useConfirm()
  const { taskSearch } = useTaskTrail()
  const comments = useLoad(() => loadTaskComments(projectId, taskId), [projectId, taskId])
  const { busy, error, run } = useAction(comments.reload)
  const [body, setBody] = useState('')
  const [replyTo, setReplyTo] = useState<string | null>(null)
  const [replyBody, setReplyBody] = useState('')
  const [editingId, setEditingId] = useState<string | null>(null)
  const [editBody, setEditBody] = useState('')
  const [collapsed, setCollapsed] = useState<Set<string>>(new Set())
  const mainComposerRef = useRef<HTMLTextAreaElement>(null)

  const referenceTexts = useMemo(
    () => (comments.data ?? []).filter((comment) => !comment.deleted).map((comment) => comment.body),
    [comments.data],
  )
  const resolveTaskReference = useTaskReferenceResolver(projectId, base, referenceTexts, referencePrefixes, taskSearch)

  const addRoot = async () => {
    if (busy || !body.trim()) return
    const ok = await run(() => api(`${base}/tasks/${taskId}/comments`, {
      method: 'POST',
      body: { body: body.trim() },
    }))
    if (ok) setBody('')
  }

  const add = async (event: FormEvent) => {
    event.preventDefault()
    await addRoot()
  }

  const addReply = async () => {
    if (busy || !replyTo || !replyBody.trim()) return
    const ok = await run(() => api(`${base}/tasks/${taskId}/comments`, {
      method: 'POST',
      body: { body: replyBody.trim(), parentId: replyTo },
    }))
    if (ok) {
      setReplyBody('')
      setReplyTo(null)
    }
  }

  const saveEdit = async (comment: TaskComment) => {
    if (busy || !editBody.trim()) return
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
    if (await run(() => api(`${base}/tasks/${taskId}/comments/${comment.id}?version=${encodeURIComponent(comment.version)}`, { method: 'DELETE' }))) {
      if (replyTo === comment.id) cancelReply()
      if (editingId === comment.id) setEditingId(null)
    }
  }

  const commentById = new Map((comments.data ?? []).map((comment) => [comment.id, comment]))
  const childrenByParent = new Map<string, TaskComment[]>()
  for (const comment of comments.data ?? []) {
    if (!comment.parentId) continue
    const children = childrenByParent.get(comment.parentId) ?? []
    children.push(comment)
    childrenByParent.set(comment.parentId, children)
  }
  const descendantCount = (id: string): number => {
    let total = 0
    const stack = [...(childrenByParent.get(id) ?? [])]
    while (stack.length > 0) {
      const current = stack.pop()!
      total += 1
      stack.push(...(childrenByParent.get(current.id) ?? []))
    }
    return total
  }
  const hiddenByCollapse = (comment: TaskComment): boolean => {
    let parentId = comment.parentId
    while (parentId) {
      if (collapsed.has(parentId)) return true
      parentId = commentById.get(parentId)?.parentId ?? null
    }
    return false
  }
  const toggleCollapsed = (id: string) => {
    setCollapsed((previous) => {
      const next = new Set(previous)
      if (next.has(id)) next.delete(id)
      else next.add(id)
      return next
    })
  }
  const startReply = (id: string) => {
    setEditingId(null)
    setReplyTo(id)
    setReplyBody('')
    setCollapsed((previous) => {
      if (!previous.has(id)) return previous
      const next = new Set(previous)
      next.delete(id)
      return next
    })
  }
  const cancelReply = () => {
    setReplyTo(null)
    setReplyBody('')
  }
  const startEdit = (comment: TaskComment) => {
    setReplyTo(null)
    setReplyBody('')
    setEditingId(comment.id)
    setEditBody(comment.body)
  }

  const onModEnter = (event: KeyboardEvent<HTMLTextAreaElement>, submit: () => void) => {
    if (event.key === 'Enter' && (event.metaKey || event.ctrlKey)) {
      event.preventDefault()
      submit()
    }
  }

  const focusMainComposer = () => {
    const composer = mainComposerRef.current
    composer?.scrollIntoView({ block: 'nearest' })
    composer?.focus()
  }

  const commentCount = (comments.data ?? []).filter((comment) => !comment.deleted).length

  return (
    <section className="task-comments" aria-labelledby="task-comments-title">
      <div className="task-section-head">
        <div className="task-comments-title">
          <h2 className="task-section-title" id="task-comments-title">{t('taskDetail.comments')}</h2>
          {commentCount > 0 && <span className="task-comment-count">{commentCount}</span>}
        </div>
        <button type="button" className="task-ghost-button" onClick={focusMainComposer}>
          <IconPlus />
          {t('taskDetail.commentAdd')}
        </button>
      </div>
      {comments.error && !comments.data && <ErrorState message={comments.error} />}
      {!comments.data && !comments.error && <LoadingState />}
      {comments.data && comments.data.length === 0 && <p className="task-card-muted">{t('taskDetail.commentsEmpty')}</p>}
      {comments.data && comments.data.length > 0 && (
        <div className="task-comment-list">
          {comments.data.map((comment) => {
            if (hiddenByCollapse(comment)) return null
            const replyCount = descendantCount(comment.id)
            const isCollapsed = collapsed.has(comment.id)
            if (comment.deleted) {
              return (
                <article key={comment.id} className="task-comment is-deleted" style={{ marginLeft: Math.min(comment.depth, 6) * 16 }}>
                  <CommentAvatar mine={comment.mine} />
                  <div className="task-comment-content">
                    <span>{t('taskDetail.commentDeleted')}</span>
                    {replyCount > 0 && (
                      <button type="button" className="task-comment-collapsed" onClick={() => toggleCollapsed(comment.id)} aria-expanded={!isCollapsed}>
                        {t('taskDetail.commentCollapsed', replyCount)} · {t(isCollapsed ? 'taskDetail.commentExpand' : 'taskDetail.commentCollapse')}
                      </button>
                    )}
                  </div>
                </article>
              )
            }
            const editing = editingId === comment.id
            return (
              <article key={comment.id} className="task-comment" style={{ marginLeft: Math.min(comment.depth, 6) * 16 }}>
                <CommentAvatar name={comment.author?.name} kind={comment.author?.kind} mine={comment.mine} />
                <div className="task-comment-content">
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
                        onKeyDown={(event) => {
                          onModEnter(event, () => void saveEdit(comment))
                          if (event.key === 'Escape' && !event.defaultPrevented) {
                            event.preventDefault()
                            setEditingId(null)
                          }
                        }}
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
                    <div className="task-comment-body">
                      <MarkdownView
                        text={comment.body}
                        referencePrefixes={referencePrefixes}
                        resolveTaskReference={resolveTaskReference}
                      />
                    </div>
                  )}
                  {!editing && (
                    <div className="task-comment-actions">
                      {replyCount > 0 && !isCollapsed && (
                        <button type="button" className="task-comment-action" onClick={() => toggleCollapsed(comment.id)} aria-expanded="true">
                          {t('taskDetail.commentCollapse')}
                        </button>
                      )}
                      <button type="button" className="task-comment-action" onClick={() => startReply(comment.id)}>{t('taskDetail.commentReply')}</button>
                      {comment.mine && <button type="button" className="task-comment-action" onClick={() => startEdit(comment)}>{t('taskDetail.commentEdit')}</button>}
                      {comment.mine && <button type="button" className="task-comment-action is-danger" onClick={() => void remove(comment)}>{t('taskDetail.commentDelete')}</button>}
                    </div>
                  )}
                  {replyTo === comment.id && (
                    <form
                      className="task-comment-form task-comment-reply-form"
                      onSubmit={(event) => {
                        event.preventDefault()
                        void addReply()
                      }}
                    >
                      <div className="task-comment-reply">
                        <span>{t('taskDetail.commentReplyTo', comment.author?.name ?? '—')}</span>
                        <button type="button" className="task-comment-action" onClick={cancelReply}>{t('taskDetail.commentReplyCancel')}</button>
                      </div>
                      <textarea
                        className="input textarea"
                        rows={3}
                        value={replyBody}
                        onChange={(event) => setReplyBody(event.target.value)}
                        onKeyDown={(event) => {
                          onModEnter(event, () => void addReply())
                          if (event.key === 'Escape' && !event.defaultPrevented) {
                            event.preventDefault()
                            cancelReply()
                          }
                        }}
                        placeholder={t('taskDetail.commentReplyPlaceholder')}
                        aria-label={t('taskDetail.commentReplyPlaceholder')}
                        disabled={busy}
                        autoFocus
                      />
                      <div className="task-comment-actions">
                        <span className="task-comment-hint">{t('taskDetail.commentHintSend')}</span>
                        <button className="button button-small" type="submit" disabled={busy || !replyBody.trim()}>{t('taskDetail.commentSend')}</button>
                      </div>
                    </form>
                  )}
                  {!editing && isCollapsed && (
                    <button type="button" className="task-comment-collapsed" onClick={() => toggleCollapsed(comment.id)} aria-expanded="false">
                      {t('taskDetail.commentCollapsed', replyCount)} · {t('taskDetail.commentExpand')}
                    </button>
                  )}
                </div>
              </article>
            )
          })}
        </div>
      )}
      {error && <div className="error-message" role="alert">{error}</div>}
      <form className="task-comment-form" onSubmit={add}>
        <textarea
          ref={mainComposerRef}
          className="input textarea"
          rows={3}
          value={body}
          onChange={(event) => setBody(event.target.value)}
          onKeyDown={(event) => onModEnter(event, () => void addRoot())}
          placeholder={t('taskDetail.commentPlaceholder')}
          aria-label={t('taskDetail.commentPlaceholder')}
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
