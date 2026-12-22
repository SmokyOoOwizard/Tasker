import { useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router'
import { api } from '../api'
import { errorText } from '../errors'
import { useT } from '../i18n'
import { useProjects } from '../projects'
import type { Project } from '../types'
import '../styles/forms.css'
import '../styles/new-project.css'

function NewProjectPage() {
  const t = useT()
  const { data: projects, mutate } = useProjects()
  const navigate = useNavigate()
  const [name, setName] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const isFirstProject = projects?.length === 0

  const create = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    const projectName = name.trim()
    if (!projectName) return
    setBusy(true)
    setError(null)
    try {
      const project = await api<Project>('/projects', { method: 'POST', body: { name: projectName } })
      mutate((list) => [...list, project])
      navigate(`/projects/${project.id}/settings`)
    } catch (err) {
      setError(errorText(err))
      setBusy(false)
    }
  }

  return (
    <div className="page new-project-page">
      <header className="new-project-head">
        <h1 className="page-title new-project-title">{t('web.projects.new')}</h1>
        {isFirstProject && <p className="new-project-lead">{t('web.projects.empty')}</p>}
      </header>

      <section className="new-project-panel">
        <form className="form new-project-form" onSubmit={create}>
          <div className="form-group">
            <label htmlFor="project-name">{t('web.project.nameLabel')}</label>
            <input
              id="project-name"
              value={name}
              onChange={(e) => {
                setName(e.target.value)
                if (error) setError(null)
              }}
              required
              autoFocus
              disabled={busy}
              aria-invalid={error ? true : undefined}
              aria-describedby={error ? 'project-name-error' : undefined}
            />
          </div>
          {error && <div id="project-name-error" className="error-message" role="alert">{error}</div>}
          <button
            className="button new-project-submit"
            type="submit"
            disabled={busy || !name.trim()}
            aria-busy={busy || undefined}
          >
            {t('web.common.create')}
          </button>
        </form>
      </section>
    </div>
  )
}

export default NewProjectPage
