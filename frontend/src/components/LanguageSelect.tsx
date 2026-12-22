import { setLanguagePreference, useLanguagePreference, useT, type LanguagePreference, type StringKey } from '../i18n'
import SelectMenu from './SelectMenu'

const options: LanguagePreference[] = ['system', 'ru', 'en']
const labels: Record<LanguagePreference, StringKey> = {
  system: 'web.language.system',
  ru: 'web.language.ru',
  en: 'web.language.en',
}

function LanguageSelect({ id }: { id: string }) {
  const t = useT()
  const preference = useLanguagePreference()
  return (
    <div className="form-group">
      <label id={`${id}-label`} htmlFor={id}>{t('web.language.label')}</label>
      <SelectMenu
        id={id}
        labelledBy={`${id}-label`}
        value={preference}
        options={options.map((option) => ({ value: option, label: t(labels[option]) }))}
        onChange={(next) => setLanguagePreference(next as LanguagePreference)}
      />
    </div>
  )
}

export default LanguageSelect
