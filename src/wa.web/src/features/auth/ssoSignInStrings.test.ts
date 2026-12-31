import { describe, expect, it } from 'vitest'

import i18n from '../../core/i18n/init'
import { SSO_SIGN_IN_STRINGS } from './ssoSignInStrings'
import { SSO_SIGN_IN_OUTCOMES, ssoLinkFailureKey, ssoOutcomeKey } from './ssoSignIn'
import { SSO_LINK_FAILURES } from './ssoLinkResult'

// The SSO sign-in strings live outside the locale JSONs (bundle budget), so the locale-quality rules are applied here.
const LOCALES = ['en', 'nl', 'de', 'fr', 'es', 'it', 'pt', 'tr']
// key -> locales where the text is legitimately identical to English (shared loanwords).
const SAME_AS_EN: Record<string, string[]> = {}

const en = SSO_SIGN_IN_STRINGS.en
const others = Object.keys(SSO_SIGN_IN_STRINGS).filter((l) => l !== 'en')
const placeholders = (v: string): string[] => Array.from(v.matchAll(/\{\{\s*(\w+)\s*\}\}/g), (m) => m[1]).sort()

describe('US-038-02 SSO sign-in strings quality', () => {
  it('has exactly the 8 locales', () => {
    expect(Object.keys(SSO_SIGN_IN_STRINGS).sort()).toEqual([...LOCALES].sort())
  })

  it('every locale has exactly the en key set', () => {
    for (const lng of others) expect(Object.keys(SSO_SIGN_IN_STRINGS[lng]).sort(), lng).toEqual(Object.keys(en).sort())
  })

  it('every key is auth.sso.<name>', () => {
    for (const [lng, bundle] of Object.entries(SSO_SIGN_IN_STRINGS)) {
      for (const key of Object.keys(bundle)) expect(key.startsWith('auth.sso.') && key.split('.').length === 3, `${lng}: ${key}`).toBe(true)
    }
  })

  it('no empty value, no exclamation point', () => {
    for (const [lng, bundle] of Object.entries(SSO_SIGN_IN_STRINGS)) {
      for (const [key, value] of Object.entries(bundle)) {
        expect(value.trim(), `${lng}: ${key}`).not.toBe('')
        expect(value, `${lng}: ${key}`).not.toMatch(/[!\u00A1]/)
      }
    }
  })

  it('same {{placeholders}} as en', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(SSO_SIGN_IN_STRINGS[lng])) expect(placeholders(value), `${lng}: ${key}`).toEqual(placeholders(en[key]))
    }
  })

  it('no non-en value equals English unless listed in SAME_AS_EN', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(SSO_SIGN_IN_STRINGS[lng])) {
        if (value !== en[key]) continue
        expect(SAME_AS_EN[key] ?? [], `${lng}: ${key} is English`).toContain(lng)
      }
    }
  })

  it('every outcome maps to an existing key in every locale', () => {
    for (const outcome of SSO_SIGN_IN_OUTCOMES) {
      for (const lng of LOCALES) expect(SSO_SIGN_IN_STRINGS[lng][ssoOutcomeKey(outcome)], `${lng}: ${outcome}`).toBeTruthy()
    }
  })

  it('every ssoLink failure maps to an existing key in every locale', () => {
    for (const value of SSO_LINK_FAILURES) {
      for (const lng of LOCALES) expect(SSO_SIGN_IN_STRINGS[lng][ssoLinkFailureKey(value)], `${lng}: ${value}`).toBeTruthy()
    }
    for (const lng of LOCALES) expect(SSO_SIGN_IN_STRINGS[lng]['auth.sso.continue'], lng).toBeTruthy()
  })

  it('notice aria-label key exists in every locale', () => {
    for (const lng of LOCALES) expect(SSO_SIGN_IN_STRINGS[lng]['auth.sso.noticeAria'], lng).toBeTruthy()
  })

  it('registers with i18n', () => {
    expect(i18n.getFixedT('nl')('auth.sso.button')).toBe(SSO_SIGN_IN_STRINGS.nl['auth.sso.button'])
  })
})
