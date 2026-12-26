import { describe, expect, it } from 'vitest'
import { DOCUMENT_VIEW_STRINGS } from './documentViewStrings'

// R2-1: the document-view strings live outside the locale JSONs, so the locale-quality rules are applied here.
const LOCALES = ['en', 'nl', 'de', 'fr', 'es', 'it', 'pt', 'tr']
// key -> locales where the word is legitimately identical to English.
const SAME_AS_EN: Record<string, string[]> = {}

const en = DOCUMENT_VIEW_STRINGS.en
const others = Object.keys(DOCUMENT_VIEW_STRINGS).filter((l) => l !== 'en')
const placeholders = (v: string): string[] => Array.from(v.matchAll(/\{\{\s*(\w+)\s*\}\}/g), (m) => m[1]).sort()

describe('R2-1 document-view strings quality', () => {
  it('has exactly the 8 locales', () => {
    expect(Object.keys(DOCUMENT_VIEW_STRINGS).sort()).toEqual([...LOCALES].sort())
  })

  it('every locale has exactly the en key set', () => {
    for (const lng of others) expect(Object.keys(DOCUMENT_VIEW_STRINGS[lng]).sort(), lng).toEqual(Object.keys(en).sort())
  })

  it('every key is documents.docView.<name> (3 segments)', () => {
    for (const [lng, bundle] of Object.entries(DOCUMENT_VIEW_STRINGS)) {
      for (const key of Object.keys(bundle)) {
        expect(key.split('.'), `${lng}: ${key}`).toHaveLength(3)
        expect(key.startsWith('documents.docView.'), `${lng}: ${key}`).toBe(true)
      }
    }
  })

  it('no empty value', () => {
    for (const [lng, bundle] of Object.entries(DOCUMENT_VIEW_STRINGS)) {
      for (const [key, value] of Object.entries(bundle)) expect(value.trim(), `${lng}: ${key}`).not.toBe('')
    }
  })

  it('same {{placeholders}} as en', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(DOCUMENT_VIEW_STRINGS[lng])) expect(placeholders(value), `${lng}: ${key}`).toEqual(placeholders(en[key]))
    }
  })

  it('no non-en value equals English unless listed in SAME_AS_EN', () => {
    for (const lng of others) {
      for (const [key, value] of Object.entries(DOCUMENT_VIEW_STRINGS[lng])) {
        if (value !== en[key]) continue
        expect(SAME_AS_EN[key] ?? [], `${lng}: ${key} is English`).toContain(lng)
      }
    }
  })

  it('no exclamation point', () => {
    for (const [lng, bundle] of Object.entries(DOCUMENT_VIEW_STRINGS)) {
      for (const [key, value] of Object.entries(bundle)) expect(value, `${lng}: ${key}`).not.toMatch(/[!\u00A1]/)
    }
  })
})
