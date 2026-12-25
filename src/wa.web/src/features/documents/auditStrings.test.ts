import { describe, expect, it } from 'vitest'

import i18n from '../../core/i18n/init'
import { AUDIT_STRINGS } from './auditStrings'

// R2-1: the audit strings live outside the locale JSONs, so the locale-quality rules are applied here.
const LOCALES = ['en', 'nl', 'de', 'fr', 'es', 'it', 'pt', 'tr']
// key -> locales where the word is legitimately identical to English.
const SAME_AS_EN: Record<string, string[]> = {}
const KEY = 'documents.audit.gdpr'

const en = AUDIT_STRINGS.en
const others = Object.keys(AUDIT_STRINGS).filter((l) => l !== 'en')
const placeholders = (v: string): string[] => Array.from(v.matchAll(/\{\{\s*(\w+)\s*\}\}/g), (m) => m[1]).sort()

// Per locale: hashed IP, timestamp, no raw IP.
const FACTS: Record<string, [string, string, string]> = {
  en: ['hashed IP', 'timestamp', 'No raw IP'],
  nl: ['gehasht IP-adres', 'tijdstempel', 'geen onbewerkt IP-adres'],
  fr: ['adresse IP hachée', 'horodatage', 'Aucune adresse IP brute'],
  es: ['IP con hash', 'marca de tiempo', 'ninguna IP sin procesar'],
  pt: ['IP com hash', 'marca temporal', 'Nenhum IP em bruto'],
  it: ['IP sottoposto a hash', 'marca temporale', 'Nessun IP in chiaro'],
  de: ['gehashten IP-Adresse', 'Zeitstempel', 'vollständige IP-Adresse wird nie gespeichert'],
  tr: ["hash'lenmiş bir IP", 'zaman damgası', 'Ham IP saklanmaz'],
}

describe('R2-1 audit strings quality', () => {
  it('has exactly the 8 locales', () => {
    expect(Object.keys(AUDIT_STRINGS).sort()).toEqual([...LOCALES].sort())
  })

  it('every locale has exactly the en key set', () => {
    for (const lng of others) expect(Object.keys(AUDIT_STRINGS[lng]).sort(), lng).toEqual(Object.keys(en).sort())
  })

  it('every key is documents.audit.<name> (3 segments)', () => {
    for (const [lng, bundle] of Object.entries(AUDIT_STRINGS)) {
      for (const key of Object.keys(bundle)) {
        expect(key.split('.'), `${lng}: ${key}`).toHaveLength(3)
        expect(key.startsWith('documents.audit.'), `${lng}: ${key}`).toBe(true)
      }
    }
  })

  it('no empty value', () => {
    for (const [lng, bundle] of Object.entries(AUDIT_STRINGS)) {
      for (const [key, value] of Object.entries(bundle)) expect(value.trim(), `${lng}: ${key}`).not.toBe('')
    }
  })

  it('same {{placeholders}} as en', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(AUDIT_STRINGS[lng])) expect(placeholders(value), `${lng}: ${key}`).toEqual(placeholders(en[key]))
    }
  })

  it('no non-en value equals English unless listed in SAME_AS_EN', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(AUDIT_STRINGS[lng])) {
        if (value !== en[key]) continue
        expect(SAME_AS_EN[key] ?? [], `${lng}: ${key} is English`).toContain(lng)
      }
    }
  })

  it('no exclamation point', () => {
    for (const [lng, bundle] of Object.entries(AUDIT_STRINGS)) {
      for (const [key, value] of Object.entries(bundle)) expect(value, `${lng}: ${key}`).not.toMatch(/[!\u00A1]/)
    }
  })
})

describe('US-032-03 audit statement content', () => {
  it('every locale names the hashed IP, the timestamp and no raw IP (US-032-03 AC 2)', () => {
    expect(Object.keys(FACTS).sort()).toEqual([...LOCALES].sort())
    for (const lng of LOCALES) {
      for (const fact of FACTS[lng]) expect(AUDIT_STRINGS[lng][KEY], `${lng}: ${fact}`).toContain(fact)
    }
  })

  it('names no retention day count until it is read from the registry (D-40)', () => {
    for (const [lng, bundle] of Object.entries(AUDIT_STRINGS)) {
      for (const value of Object.values(bundle)) expect(value, lng).not.toMatch(/\d/)
    }
  })

  it('registers with i18n', () => {
    expect(i18n.getFixedT('nl')(KEY)).toBe(AUDIT_STRINGS.nl[KEY])
    expect(i18n.getFixedT('en')(KEY)).toBe(AUDIT_STRINGS.en[KEY])
  })
})
