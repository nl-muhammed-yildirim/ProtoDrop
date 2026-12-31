import { describe, expect, it } from 'vitest'

import i18n from '../../core/i18n/init'
import { PROVISIONING_STRINGS } from './provisioningStrings'

// The provisioning strings live outside the locale JSONs (bundle budget), so the locale-quality rules are applied here.
const LOCALES = ['en', 'nl', 'de', 'fr', 'es', 'it', 'pt', 'tr']
// key -> locales where the text is legitimately identical to English (product names, shared loanwords).
const SAME_AS_EN: Record<string, string[]> = {
  'org.provisioning.heading': ['nl', 'it'],
}

const en = PROVISIONING_STRINGS.en
const others = Object.keys(PROVISIONING_STRINGS).filter((l) => l !== 'en')
const placeholders = (v: string): string[] => Array.from(v.matchAll(/\{\{\s*(\w+)\s*\}\}/g), (m) => m[1]).sort()

describe('T-039-03 provisioning strings quality', () => {
  it('has exactly the 8 locales', () => {
    expect(Object.keys(PROVISIONING_STRINGS).sort()).toEqual([...LOCALES].sort())
  })

  it('every locale has exactly the en key set', () => {
    for (const lng of others) expect(Object.keys(PROVISIONING_STRINGS[lng]).sort(), lng).toEqual(Object.keys(en).sort())
  })

  it('every key is org.provisioning.<name>', () => {
    for (const [lng, bundle] of Object.entries(PROVISIONING_STRINGS)) {
      for (const key of Object.keys(bundle)) expect(key.startsWith('org.provisioning.') && key.split('.').length === 3, `${lng}: ${key}`).toBe(true)
    }
  })

  it('no empty value, no exclamation point', () => {
    for (const [lng, bundle] of Object.entries(PROVISIONING_STRINGS)) {
      for (const [key, value] of Object.entries(bundle)) {
        expect(value.trim(), `${lng}: ${key}`).not.toBe('')
        expect(value, `${lng}: ${key}`).not.toMatch(/[!\u00A1]/)
      }
    }
  })

  it('same {{placeholders}} as en', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(PROVISIONING_STRINGS[lng])) expect(placeholders(value), `${lng}: ${key}`).toEqual(placeholders(en[key]))
    }
  })

  it('no non-en value equals English unless listed in SAME_AS_EN', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(PROVISIONING_STRINGS[lng])) {
        if (value !== en[key]) continue
        expect(SAME_AS_EN[key] ?? [], `${lng}: ${key} is English`).toContain(lng)
      }
    }
  })

  it('registers with i18n', () => {
    expect(i18n.getFixedT('nl')('org.provisioning.off')).toBe(PROVISIONING_STRINGS.nl['org.provisioning.off'])
    expect(i18n.getFixedT('en')('org.provisioning.heading')).toBe(en['org.provisioning.heading'])
  })
})
