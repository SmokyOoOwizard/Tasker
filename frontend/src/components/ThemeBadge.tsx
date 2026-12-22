import type { StringKey } from '../i18n'
import { useT } from '../i18n'
import { setThemePreference, useThemePreference, type ThemePreference } from '../theme'

const choices: { value: ThemePreference; label: StringKey }[] = [
  { value: 'system', label: 'theme.system' },
  { value: 'light', label: 'theme.light' },
  { value: 'dark', label: 'theme.dark' },
]

function ThemeBadge() {
  const t = useT()
  const preference = useThemePreference()

  return (
    <div className="theme-badge" role="group" aria-label={t('menu.theme')}>
      {choices.map((choice) => {
        const label = t(choice.label)
        return (
          <button
            key={choice.value}
            type="button"
            className={preference === choice.value ? 'theme-badge-option active' : 'theme-badge-option'}
            aria-label={label}
            aria-pressed={preference === choice.value}
            title={label}
            onClick={() => setThemePreference(choice.value)}
          >
            {label}
          </button>
        )
      })}
    </div>
  )
}

export default ThemeBadge
