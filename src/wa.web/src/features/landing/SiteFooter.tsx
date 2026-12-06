import { useId, useState } from 'react'

import i18n, { setAccountLocale, SUPPORTED_LOCALES } from '../../core/i18n/init'
import type { SupportedLocale } from '../../core/i18n/init'

/**
 * Guest site footer with the language picker (US-062-05: AC-062-5.1/5.2, EC-062-5.1/5.2).
 * The choice switches the UI at once and is persisted through the existing client language
 * storage (setAccountLocale); blocked storage still switches. Privacy/terms links are left out
 * until their pages exist (D-17 open) - no placeholders.
 */
export default function SiteFooter() {
  const selectId = useId()
  const [language, setLanguage] = useState(() => i18n.language)

  function pick(next: SupportedLocale) {
    setLanguage(next)
    void setAccountLocale(next)
  }

  return (
    <footer className="sf">
      <label className="sf-label" htmlFor={selectId}>{i18n.t('profile.language.label')}</label>
      <select
        id={selectId}
        className="input sf-select"
        value={language}
        onChange={(e) => pick(e.target.value as SupportedLocale)}
      >
        {SUPPORTED_LOCALES.map((code) => (
          <option key={code} value={code} lang={code}>{i18n.t(`profile.language.${code}`)}</option>
        ))}
      </select>
    </footer>
  )
}
