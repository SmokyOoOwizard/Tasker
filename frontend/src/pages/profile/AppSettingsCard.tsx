import { useEffect, useState } from 'react'
import { useToast } from '../../components/feedback'
import { useT, type StringKey } from '../../i18n'
import { isDesktop } from '../../workspace'
import {
  browserNotificationPermission,
  requestBrowserNotificationPermission,
  type BrowserNotificationPermission,
} from '../../live/browserNotifications'
import type { NotificationKind } from '../../live/liveMessages'
import {
  notificationKinds,
  setNotificationKind,
  setNotificationsEnabled,
  useNotificationPreferences,
} from '../../live/preferences'
import {
  setStartupBehavior,
  startupBehaviors,
  useStartupBehavior,
  type StartupBehavior,
} from '../../startup'

const kindLabels: Record<NotificationKind, StringKey> = {
  created: 'notifications.created',
  status: 'notifications.status',
  changed: 'notifications.changed',
  deleted: 'notifications.deleted',
}

const startupLabels: Record<StartupBehavior, StringKey> = {
  restore: 'startup.restore',
  empty: 'startup.empty',
  lastFolder: 'startup.lastFolder',
}

/** Profile → application settings: browser notifications and the web launch mode. */
function AppSettingsCard() {
  const t = useT()
  const toast = useToast()
  const preferences = useNotificationPreferences()
  const startup = useStartupBehavior()
  const [permission, setPermission] = useState<BrowserNotificationPermission>(browserNotificationPermission)

  useEffect(() => {
    const refresh = () => setPermission(browserNotificationPermission())
    window.addEventListener('focus', refresh)
    document.addEventListener('visibilitychange', refresh)
    return () => {
      window.removeEventListener('focus', refresh)
      document.removeEventListener('visibilitychange', refresh)
    }
  }, [])

  const changeStartup = (next: StartupBehavior) => {
    setStartupBehavior(next)
    toast(t('web.appSettings.startupSaved'))
  }

  const changeNotifications = (enabled: boolean) => {
    setNotificationsEnabled(enabled)
    // Only an explicit switch-on by the user may ask the browser for permission.
    if (enabled && browserNotificationPermission() === 'default') {
      void requestBrowserNotificationPermission().then(setPermission)
    }
  }

  return (
    <section className="profile-card profile-form profile-app" aria-labelledby="profile-app-title">
      <h2 className="profile-card-title" id="profile-app-title">{t('appSettings.title')}</h2>
      {!isDesktop ? (
        <p className="form-hint">{t('web.appSettings.serverLimit')}</p>
      ) : (
        <>
          <fieldset className="profile-app-group">
            <legend className="profile-app-legend">{t('appSettings.startup')}</legend>
            <div className="profile-app-checks">
              {startupBehaviors.map((behavior) => (
                <label key={behavior} className="profile-app-check">
                  <input
                    type="radio"
                    name="profile-startup-behavior"
                    value={behavior}
                    checked={startup === behavior}
                    onChange={() => changeStartup(behavior)}
                  />
                  <span>{t(startupLabels[behavior])}</span>
                </label>
              ))}
            </div>
            <p className="form-hint">{t('startup.note')}</p>
            <p className="form-hint">{t('web.appSettings.startupWebNote')}</p>
            <p className="form-hint">{t('web.appSettings.startupMap')}</p>
          </fieldset>

          <fieldset className="profile-app-group">
            <legend className="profile-app-legend">{t('notifications.heading')}</legend>
            <div className="profile-app-checks">
              <label className="profile-app-check">
                <input
                  type="checkbox"
                  checked={preferences.enabled}
                  onChange={(event) => changeNotifications(event.target.checked)}
                />
                <span>{t('notifications.enabled')}</span>
              </label>
              {notificationKinds.map((kind) => (
                <label key={kind} className="profile-app-check profile-app-kind">
                  <input
                    type="checkbox"
                    checked={preferences.kinds[kind]}
                    disabled={!preferences.enabled}
                    onChange={(event) => setNotificationKind(kind, event.target.checked)}
                  />
                  <span>{t(kindLabels[kind])}</span>
                </label>
              ))}
            </div>
            <p className="form-hint">{t('notifications.note')}</p>
            <p className="form-hint">{t('web.appSettings.notificationsHint')}</p>
            {permission === 'unsupported' && (
              <p className="form-hint">{t('web.appSettings.notificationsUnsupported')}</p>
            )}
            {permission === 'denied' && (
              <p className="form-hint profile-app-warn">{t('web.appSettings.notificationsBlocked')}</p>
            )}
            {permission === 'granted' && preferences.enabled && (
              <p className="form-hint">{t('web.appSettings.notificationsGranted')}</p>
            )}
            {permission === 'default' && preferences.enabled && (
              <div className="profile-actions">
                <button
                  type="button"
                  className="button button-secondary"
                  onClick={() => { void requestBrowserNotificationPermission().then(setPermission) }}
                >
                  {t('web.appSettings.notificationsAllow')}
                </button>
              </div>
            )}
          </fieldset>
          <p className="form-hint">{t('web.appSettings.localNote')}</p>
        </>
      )}
    </section>
  )
}

export default AppSettingsCard
