import { describe, expect, it } from 'vitest'

import i18n from '../../core/i18n/init'
import { OVERVIEW_STRINGS } from './overviewStrings'

// The overview strings live outside the locale JSONs (bundle budget), so the locale-quality rules are applied here.
const LOCALES = ['en', 'nl', 'de', 'fr', 'es', 'it', 'pt', 'tr']
// key -> locales where the word is legitimately identical to English.
const SAME_AS_EN: Record<string, string[]> = {}

const en = OVERVIEW_STRINGS.en
const others = Object.keys(OVERVIEW_STRINGS).filter((l) => l !== 'en')
const placeholders = (v: string): string[] => Array.from(v.matchAll(/\{\{\s*(\w+)\s*\}\}/g), (m) => m[1]).sort()

describe('overview strings quality', () => {
  it('has exactly the 8 locales', () => {
    expect(Object.keys(OVERVIEW_STRINGS).sort()).toEqual([...LOCALES].sort())
  })

  it('every locale has exactly the en key set', () => {
    for (const lng of others) expect(Object.keys(OVERVIEW_STRINGS[lng]).sort(), lng).toEqual(Object.keys(en).sort())
  })

  it('every key is org.<area>.<name> (3 segments)', () => {
    for (const [lng, bundle] of Object.entries(OVERVIEW_STRINGS)) {
      for (const key of Object.keys(bundle)) {
        expect(key.split('.'), `${lng}: ${key}`).toHaveLength(3)
        expect(key.startsWith('org.'), `${lng}: ${key}`).toBe(true)
      }
    }
  })

  it('no empty value', () => {
    for (const [lng, bundle] of Object.entries(OVERVIEW_STRINGS)) {
      for (const [key, value] of Object.entries(bundle)) expect(value.trim(), `${lng}: ${key}`).not.toBe('')
    }
  })

  it('same {{placeholders}} as en', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(OVERVIEW_STRINGS[lng])) expect(placeholders(value), `${lng}: ${key}`).toEqual(placeholders(en[key]))
    }
  })

  it('no non-en value equals English unless listed in SAME_AS_EN', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(OVERVIEW_STRINGS[lng])) {
        if (value !== en[key]) continue
        expect(SAME_AS_EN[key] ?? [], `${lng}: ${key} is English`).toContain(lng)
      }
    }
  })

  it('no exclamation point', () => {
    for (const [lng, bundle] of Object.entries(OVERVIEW_STRINGS)) {
      for (const [key, value] of Object.entries(bundle)) expect(value, `${lng}: ${key}`).not.toMatch(/[!\u00A1]/)
    }
  })

  it('registers with i18n', () => {
    expect(i18n.getFixedT('nl')('org.overview.saved')).toBe(OVERVIEW_STRINGS.nl['org.overview.saved'])
    expect(i18n.getFixedT('en')('org.overview.saved')).toBe(OVERVIEW_STRINGS.en['org.overview.saved'])
  })
})
