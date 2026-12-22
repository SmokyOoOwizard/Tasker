import { useEffect, useState, type FormEvent } from 'react'
import { register, signIn } from '../auth'
import { errorText } from '../errors'
import { useT } from '../i18n'
import LanguageSelect from '../components/LanguageSelect'
import { ErrorState, LoadingState } from '../components/ui'
import { loadRegistrationOpen } from '../reads'
import '../styles/forms.css'
import '../styles/auth.css'

function LoginPage() {
  const t = useT()
  const [registrationOpen, setRegistrationOpen] = useState<boolean | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [generation, setGeneration] = useState(0)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    let cancelled = false
    loadRegistrationOpen().then(
      (open) => {
        if (!cancelled) {
          setRegistrationOpen(open)
          setLoadError(null)
        }
      },
      (err: unknown) => {
        if (!cancelled) {
          setRegistrationOpen(null)
          setLoadError(errorText(err))
        }
      },
    )
    return () => {
      cancelled = true
    }
  }, [generation])

  const submit = (action: (form: FormData) => Promise<unknown>) => async (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault()
    if (busy) return
    setBusy(true)
    setError(null)
    try {
      await action(new FormData(e.currentTarget))
    } catch (err) {
      setError(errorText(err))
      setBusy(false)
    }
  }

  const field = (form: FormData, name: string) => String(form.get(name) ?? '')

  const retry = () => {
    setRegistrationOpen(null)
    setLoadError(null)
    setGeneration((value) => value + 1)
  }

  return (
    <main className="auth-container">
      <section className="auth-box" aria-label="Tasker">
        <div className="auth-brand">
          <span className="auth-logo" aria-hidden="true">T</span>
          <span className="auth-brand-name">Tasker</span>
        </div>

        {registrationOpen === null ? (
          loadError ? (
            <ErrorState message={loadError}>
              <button type="button" className="button button-secondary button-small" onClick={retry}>
                {t('web.activity.retry')}
              </button>
            </ErrorState>
          ) : (
            <LoadingState />
          )
        ) : (
          <>
            <div className="auth-tabs">
              <span className="auth-tab active">
                {registrationOpen ? t('web.login.firstRunTab') : t('web.login.title')}
              </span>
            </div>
            <div className="auth-header">
              <h1>{registrationOpen ? t('web.login.welcome') : t('web.login.title')}</h1>
              <p>{registrationOpen ? t('web.login.firstUserHint') : t('web.login.hint')}</p>
            </div>
            {registrationOpen ? (
              <form
                className="form auth-form"
                onSubmit={submit((f) => register(field(f, 'username'), field(f, 'email'), field(f, 'password')))}
              >
                <div className="form-group">
                  <label htmlFor="username">{t('web.common.username')}</label>
                  <input id="username" name="username" autoComplete="username" required autoFocus disabled={busy} />
                </div>
                <div className="form-group">
                  <label htmlFor="email">{t('web.common.email')}</label>
                  <input id="email" name="email" type="email" autoComplete="email" required disabled={busy} />
                </div>
                <div className="form-group">
                  <label htmlFor="password">{t('web.common.password')}</label>
                  <input
                    id="password"
                    name="password"
                    type="password"
                    autoComplete="new-password"
                    minLength={8}
                    required
                    disabled={busy}
                    aria-describedby="password-hint"
                  />
                  <span id="password-hint" className="form-hint">{t('web.common.passwordMin')}</span>
                </div>
                {error && <div className="error-message" role="alert">{error}</div>}
                <button className="button auth-submit" type="submit" disabled={busy} aria-busy={busy || undefined}>
                  {t('web.login.register')}
                </button>
              </form>
            ) : (
              <form className="form auth-form" onSubmit={submit((f) => signIn(field(f, 'login'), field(f, 'password')))}>
                <div className="form-group">
                  <label htmlFor="login">{t('web.login.loginLabel')}</label>
                  <input id="login" name="login" autoComplete="username" required autoFocus disabled={busy} />
                </div>
                <div className="form-group">
                  <label htmlFor="password">{t('web.common.password')}</label>
                  <input
                    id="password"
                    name="password"
                    type="password"
                    autoComplete="current-password"
                    required
                    disabled={busy}
                  />
                </div>
                {error && <div className="error-message" role="alert">{error}</div>}
                <button className="button auth-submit" type="submit" disabled={busy} aria-busy={busy || undefined}>
                  {t('web.login.signIn')}
                </button>
              </form>
            )}
          </>
        )}

        <div className="auth-language">
          <LanguageSelect id="login-language" />
        </div>
      </section>
    </main>
  )
}

export default LoginPage
