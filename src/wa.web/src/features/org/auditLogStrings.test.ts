import { describe, expect, it } from 'vitest'

import i18n from '../../core/i18n/init'
import { AUDIT_ACTIONS } from './auditLog'
import { AUDIT_LOG_STRINGS } from './auditLogStrings'

// T-040-03-02: the audit log strings live outside the locale JSONs, so the locale-quality rules are applied here.
const LOCALES = ['en', 'nl', 'de', 'fr', 'es', 'it', 'pt', 'tr']
// key -> locales where the word is legitimately identical to English.
const SAME_AS_EN: Record<string, string[]> = {
  'org.audit.unknown': LOCALES,
  'org.audit.filterAction': ['fr'],
  'org.audit.colAction': ['fr'],
  'org.audit.filterActor': ['de'],
  'org.audit.colActor': ['de'],
  'org.audit.filterEntity': ['pt'],
  'org.audit.colEntity': ['pt'],
}

const en = AUDIT_LOG_STRINGS.en
const others = Object.keys(AUDIT_LOG_STRINGS).filter((l) => l !== 'en')
const placeholders = (v: string): string[] => Array.from(v.matchAll(/\{\{\s*(\w+)\s*\}\}/g), (m) => m[1]).sort()

describe('T-040-03-02 audit log strings quality', () => {
  it('has exactly the 8 locales', () => {
    expect(Object.keys(AUDIT_LOG_STRINGS).sort()).toEqual([...LOCALES].sort())
  })

  it('every locale has exactly the en key set', () => {
    for (const lng of others) expect(Object.keys(AUDIT_LOG_STRINGS[lng]).sort(), lng).toEqual(Object.keys(en).sort())
  })

  it('every key is org.settings.audit, org.audit.<name> (3 segments) or audit.<action>', () => {
    for (const [lng, bundle] of Object.entries(AUDIT_LOG_STRINGS)) {
      for (const key of Object.keys(bundle)) {
        const ok = key === 'org.settings.audit'
          || (key.startsWith('org.audit.') && key.split('.').length === 3)
          || (key.startsWith('audit.') && (AUDIT_ACTIONS as readonly string[]).includes(key.slice('audit.'.length)))
        expect(ok, `${lng}: ${key}`).toBe(true)
      }
    }
  })

  it('every audit action has its audit.{action} key', () => {
    for (const lng of LOCALES) for (const a of AUDIT_ACTIONS) expect(AUDIT_LOG_STRINGS[lng][`audit.${a}`], `${lng}: ${a}`).toBeTruthy()
  })

  it('no empty value', () => {
    for (const [lng, bundle] of Object.entries(AUDIT_LOG_STRINGS)) {
      for (const [key, value] of Object.entries(bundle)) expect(value.trim(), `${lng}: ${key}`).not.toBe('')
    }
  })

  it('same {{placeholders}} as en', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(AUDIT_LOG_STRINGS[lng])) expect(placeholders(value), `${lng}: ${key}`).toEqual(placeholders(en[key]))
    }
  })

  it('no non-en value equals English unless listed in SAME_AS_EN', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(AUDIT_LOG_STRINGS[lng])) {
        if (value !== en[key]) continue
        expect(SAME_AS_EN[key] ?? [], `${lng}: ${key} is English`).toContain(lng)
      }
    }
  })

  it('no exclamation point', () => {
    for (const [lng, bundle] of Object.entries(AUDIT_LOG_STRINGS)) {
      for (const [key, value] of Object.entries(bundle)) expect(value, `${lng}: ${key}`).not.toMatch(/[!\u00A1]/)
    }
  })

  it('registering the bundle makes the en heading resolve', () => {
    expect(i18n.t('org.audit.heading')).toBe('Audit log')
  })
})
