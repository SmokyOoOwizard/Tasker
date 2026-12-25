import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router'
import { api } from '../../api'
import { LockBadge } from '../../components/LockBadge'
import { Dialog } from '../../components/Feedback.tsx'
import { useToast } from '../../components/feedback'
import UsagesList from '../../components/UsagesList'
import { errorText, errorUsages, isConflict } from '../../errors'
import { useLocale, useT, type Translate } from '../../i18n'
import { useEditLock } from '../../hooks/useEditLock'
import { useLocks } from '../../hooks/useLocks'
import { useCurrentProvider, useProjectCatalog, useProjects } from '../../projects'
import type { CatalogProject } from '../../projectCatalog'
import { loadProjectStats } from '../../reads'
import type { EditLock, Project, ProjectStats } from '../../types'
import '../../styles/settings.css'
import '../../styles/settings-project.css'

function ProjectSection({ projectId }: { projectId: string }) {
  const t = useT()
  const locale = useLocale()
  const { data: catalog } = useProjectCatalog()
  const provider = useCurrentProvider()
  const locks = useLocks(projectId)
  const [renamedVersion, setRenamedVersion] = useState<string | null>(null)
  const project = catalog?.projects.find((p) => p.id === projectId && p.providerId === provider?.id)
  if (!project) return null

  const created = new Date(project.createdAt).toLocaleDateString(locale, { dateStyle: 'long' })

  return (
    <section className="settings-section settings-project" aria-labelledby="settings-project-title">
      <div className="settings-project-head">
        <h2 className="settings-section-title" id="settings-project-title">
          {t('web.settings.project')}
        </h2>
        <p className="settings-project-created">{t('settings.projectCreated', created)}</p>
      </div>
      <RenameProject
        key={project.version}
        project={project}
        lock={locks.byOther('project', project.id)}
        saved={renamedVersion === project.version}
        onSaved={(version) => setRenamedVersion(version)}
        onEdit={() => setRenamedVersion(null)}
      />
      <DeleteProject project={project} lock={locks.byOther('project', project.id)} />
    </section>
  )
}

function RenameProject({
  project,
  lock,
  saved,
  onSaved,
  onEdit,
}: {
  project: CatalogProject
  lock: EditLock | undefined
  saved: boolean
  onSaved: (version: string) => void
  onEdit: () => void
}) {
  const t = useT()
  const { mutate, reload } = useProjects()
  const fieldId = useId()
  const [name, setName] = useState(project.name)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const editLock = useEditLock((problem) => setError(problem))

  const change = (next: string) => {
    setName(next)
    setError(null)
    onEdit()
    if (next === project.name) {
      editLock.unlock()
      return
    }
    void editLock.lock(`/projects/${project.id}`).then((result) => {
      if ('cancelled' in result) return
      if (!result.ok) setError(result.problem)
    })
  }

  const save = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      const updated = await api<Project>(`/projects/${project.id}`, {
        method: 'PATCH',
        body: { name, version: project.version },
      })
      mutate((list) => list.map((p) =>
        p.id === updated.id && p.providerId === project.providerId
          ? { ...updated, providerId: project.providerId }
          : p))
      editLock.unlock()
      setBusy(false)
      onSaved(updated.version)
    } catch (err) {
      setError(errorText(err))
      if (isConflict(err)) reload()
      setBusy(false)
    }
  }

  const empty = !name.trim()

  return (
    <form className="settings-project-card settings-project-rename" onSubmit={save} aria-busy={busy || undefined}>
      <div className="form-group settings-project-rename-group">
        <div className="settings-project-label-row">
          <label htmlFor={fieldId}>{t('web.project.nameLabel')}</label>
          {lock && <LockBadge lock={lock} />}
        </div>
        <div className="settings-project-rename-row">
          <input
            id={fieldId}
            className="input settings-project-name-input"
            value={name}
            onChange={(e) => change(e.target.value)}
            required
            disabled={!!lock}
            aria-invalid={empty || undefined}
          />
          <button className="button" type="submit" disabled={busy || !!lock || empty || name === project.name}>
            {t('web.agents.rename')}
          </button>
        </div>
      </div>
      {empty && name !== project.name && (
        <div className="error-message" role="alert">
          {t('error.validation.required', t('web.project.nameLabel'))}
        </div>
      )}
      {error && (
        <div className="error-message" role="alert">
          {error}
        </div>
      )}
      {saved && (
        <div className="success-message" role="status">
          {t('web.agents.done')}
        </div>
      )}
    </form>
  )
}

function lossText(s: ProjectStats, t: Translate) {
  return [
    s.tasks > 0 && t('web.project.lossTasks', s.tasks),
    s.boards > 0 && t('web.project.lossBoards', s.boards),
    s.statuses > 0 && t('web.project.lossStatuses', s.statuses),
    s.statusSets > 0 && t('web.project.lossStatusSets', s.statusSets),
    s.taskTypes > 0 && t('web.project.lossTaskTypes', s.taskTypes),
    s.series > 0 && t('web.project.lossSeries', s.series),
    s.linkTypes > 0 && t('web.project.lossLinkTypes', s.linkTypes),
  ]
    .filter(Boolean)
    .join(', ')
}

function DeleteProject({ project, lock }: { project: CatalogProject; lock: EditLock | undefined }) {
  const t = useT()
  const [open, setOpen] = useState(false)
  const [stats, setStats] = useState<ProjectStats | null>(null)

  useEffect(() => {
    let current = true
    loadProjectStats(project.id)
      .then((s) => current && setStats(s))
      .catch(() => current && setStats(null))
    return () => {
      current = false
    }
  }, [project.id])

  return (
    <>
      <div className="settings-project-card settings-project-danger">
        <h3 className="settings-project-card-title settings-project-danger-title">{t('settings.projectDeleteHeading')}</h3>
        <p className="settings-project-danger-lead">
          {t('web.project.deleteLead', stats ? lossText(stats, t) || t('web.project.empty') : t('web.project.fallbackLoss'))}
        </p>
        <p className="settings-project-danger-hint">{t('settings.projectDeleteHint')}</p>
        <div className="settings-project-actions">
          <button
            type="button"
            className="button button-danger"
            disabled={!!lock}
            onClick={() => setOpen(true)}
          >
            {t('settings.projectDeleteButton')}
          </button>
          {lock && <LockBadge lock={lock} />}
        </div>
      </div>
      {open && <ProjectDeleteDialog project={project} onClose={() => setOpen(false)} />}
    </>
  )
}

function ProjectDeleteDialog({ project, onClose }: { project: CatalogProject; onClose: () => void }) {
  const t = useT()
  const toast = useToast()
  const { mutate, reload } = useProjects()
  const navigate = useNavigate()
  const confirmId = useId()
  const confirmRef = useRef<HTMLInputElement>(null)
  const [confirmation, setConfirmation] = useState('')
  const [failure, setFailure] = useState<unknown>(null)
  const [busy, setBusy] = useState(false)
  const [lockReady, setLockReady] = useState(false)
  const { lock, unlock } = useEditLock((problem) => {
    setFailure(problem)
    setLockReady(false)
  })

  useEffect(() => {
    let cancelled = false
    void lock(`/projects/${project.id}`).then((result) => {
      if (cancelled || 'cancelled' in result) return
      if (!result.ok) {
        setFailure(result.problem)
        return
      }
      setLockReady(true)
    })
    return () => {
      cancelled = true
      unlock()
    }
  }, [lock, unlock, project.id])

  const cancel = () => {
    if (busy) return
    unlock()
    onClose()
  }

  const remove = async () => {
    if (busy || !lockReady || confirmation !== project.name) return
    setBusy(true)
    setFailure(null)
    try {
      await api(`/projects/${project.id}?version=${encodeURIComponent(project.version)}`, { method: 'DELETE' })
      unlock()
      mutate((list) => list.filter((p) => p.id !== project.id || p.providerId !== project.providerId))
      toast(t('settings.projectDeleted'))
      navigate('/', { replace: true })
    } catch (err) {
      setFailure(err)
      if (isConflict(err)) reload()
      setBusy(false)
    }
  }

  const mismatch = confirmation !== '' && confirmation !== project.name

  return (
    <Dialog
      open
      title={t('settings.projectDeleteTitle', project.name)}
      onClose={cancel}
      initialFocusRef={confirmRef}
      footer={
        <>
          <button type="button" className="button button-secondary" onClick={cancel} disabled={busy}>
            {t('web.common.cancel')}
          </button>
          <button
            type="button"
            className="button button-danger"
            disabled={busy || !lockReady || confirmation !== project.name}
            onClick={() => void remove()}
          >
            {t('settings.projectDeleteForever')}
          </button>
        </>
      }
    >
      <div className="project-delete-dialog">
        <div className="form-group">
          <label htmlFor={confirmId}>{t('settings.projectDeleteType', project.name)}</label>
          <input
            ref={confirmRef}
            id={confirmId}
            className="input settings-project-confirm-input"
            value={confirmation}
            onChange={(e) => setConfirmation(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') {
                e.preventDefault()
                void remove()
              }
            }}
            aria-invalid={mismatch || undefined}
            autoComplete="off"
            spellCheck={false}
          />
        </div>
        {failure !== null && (
          <div className="error-message" role="alert">
            {errorText(failure)}
          </div>
        )}
        <UsagesList usages={errorUsages(failure)} />
      </div>
    </Dialog>
  )
}

export default ProjectSection
