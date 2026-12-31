import { describe, expect, it } from 'vitest'

import i18n from '../../core/i18n/init'
import { SECURITY_STRINGS } from './securityStrings'

// The security strings live outside the locale JSONs (bundle budget), so the locale-quality rules are applied here.
const LOCALES = ['en', 'nl', 'de', 'fr', 'es', 'it', 'pt', 'tr']
// key -> locales where the text is legitimately identical to English (product names, shared loanwords).
const SAME_AS_EN: Record<string, string[]> = {
  'org.security.heading': ['nl', 'it'],
  'org.security.entra': LOCALES,
  'org.security.tenant': ['nl', 'it'],
}

const en = SECURITY_STRINGS.en
const others = Object.keys(SECURITY_STRINGS).filter((l) => l !== 'en')
const placeholders = (v: string): string[] => Array.from(v.matchAll(/\{\{\s*(\w+)\s*\}\}/g), (m) => m[1]).sort()

describe('T-038-01 security strings quality', () => {
  it('has exactly the 8 locales', () => {
    expect(Object.keys(SECURITY_STRINGS).sort()).toEqual([...LOCALES].sort())
  })

  it('every locale has exactly the en key set', () => {
    for (const lng of others) expect(Object.keys(SECURITY_STRINGS[lng]).sort(), lng).toEqual(Object.keys(en).sort())
  })

  it('every key is org.settings.security or org.security.<name>', () => {
    for (const [lng, bundle] of Object.entries(SECURITY_STRINGS)) {
      for (const key of Object.keys(bundle)) {
        expect(key === 'org.settings.security' || (key.startsWith('org.security.') && key.split('.').length === 3), `${lng}: ${key}`).toBe(true)
      }
    }
  })

  it('no empty value, no exclamation point', () => {
    for (const [lng, bundle] of Object.entries(SECURITY_STRINGS)) {
      for (const [key, value] of Object.entries(bundle)) {
        expect(value.trim(), `${lng}: ${key}`).not.toBe('')
        expect(value, `${lng}: ${key}`).not.toMatch(/[!\u00A1]/)
      }
    }
  })

  it('same {{placeholders}} as en', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(SECURITY_STRINGS[lng])) expect(placeholders(value), `${lng}: ${key}`).toEqual(placeholders(en[key]))
    }
  })

  it('no non-en value equals English unless listed in SAME_AS_EN', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(SECURITY_STRINGS[lng])) {
        if (value !== en[key]) continue
        expect(SAME_AS_EN[key] ?? [], `${lng}: ${key} is English`).toContain(lng)
      }
    }
  })

  it('registers with i18n', () => {
    expect(i18n.getFixedT('nl')('org.settings.security')).toBe(SECURITY_STRINGS.nl['org.settings.security'])
    expect(i18n.getFixedT('en')('org.security.heading')).toBe(SECURITY_STRINGS.en['org.security.heading'])
  })
})
