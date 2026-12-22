import { afterAll, describe, expect, it } from 'vitest'

import i18n from './init'
import enBundle from './locales/en.json'
import nlBundle from './locales/nl.json'
import frBundle from './locales/fr.json'
import esBundle from './locales/es.json'
import ptBundle from './locales/pt.json'
import itBundle from './locales/it.json'
import deBundle from './locales/de.json'
import trBundle from './locales/tr.json'

// T-070-02-01 (FR-070-2): translation quality of the 8 locale bundles. Key parity and the key scheme stay in init.test.ts.

const bundles: Record<string, Record<string, string>> = {
  en: enBundle,
  nl: nlBundle,
  fr: frBundle,
  es: esBundle,
  pt: ptBundle,
  it: itBundle,
  de: deBundle,
  tr: trBundle,
}
const locales = Object.keys(bundles).filter((l) => l !== 'en')
const en = bundles.en

/** Values that may equal English: names, cognates, placeholders and formats (reviewed in docs/reviews/T-070-02-01-locale-review.md). */
const SAME_AS_EN: Record<string, string[]> = {
  "landing.preview.sampleSender": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "link.ready.linkLabel": ["nl", "pt", "it", "de"],
  "files.row.downloads_one": ["nl", "pt", "it"],
  "files.row.downloads_other": ["nl", "pt"],
  "profile.language.en": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "profile.language.nl": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "profile.language.fr": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "profile.language.es": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "profile.language.pt": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "profile.language.it": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "profile.language.de": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "profile.language.tr": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "error.ref.label": ["nl", "es", "pt"],
  "link.ready.recipientsPlaceholder": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "link.ready.emailPlaceholder": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "billing.plan.namePro": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "billing.plan.nameBusiness": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "billing.meter.unlimited": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "app.title.album": ["nl", "fr", "it", "de"],
  "albums.unlock.passwordLabel": ["it"],
  "billing.compare.rowDownloads": ["nl"],
  "admin.erasures.colEmail": ["nl", "it"],
  "files.analytics.toggle": ["nl", "de"],
  "files.analytics.countColumn": ["nl", "de"],
  "collect.dashboard.colStatus": ["nl", "pt", "de"],
  "collect.dashboard.statusOpen": ["nl"],
  "collect.dashboard.actionZip": ["nl", "fr", "es", "pt", "it", "tr"],
  "landing.flow.summaryAt": ["nl", "fr", "es", "pt", "it", "de", "tr"],
  "admin.overview.colLink": ["nl", "it", "de"],
  "admin.overview.colStatus": ["nl", "de"],
  "admin.transfers.statusLabel": ["nl", "de"],
  "admin.transfers.colLink": ["nl", "it", "de"],
  "admin.transfers.colStatus": ["nl", "de"],
  "admin.transfers.colDownloads": ["nl", "pt", "de"],
  "admin.flags.colActor": ["nl", "es"],
  "files.collections.heading": ["fr"],
  "collect.dashboard.colActions": ["fr"],
  "landing.flow.summaryNote": ["fr"],
  "admin.nav.label": ["fr", "es", "pt", "it", "de"],
  "admin.nav.suppressions": ["fr"],
  "admin.overview.dlqCount_one": ["fr"],
  "admin.overview.dlqCount_other": ["fr"],
  "admin.transfers.colActions": ["fr"],
  "admin.users.colActions": ["fr"],
  "admin.flags.colActions": ["fr"],
  "admin.flags.colAction": ["fr"],
  "admin.suppressions.title": ["fr"],
  "admin.suppressions.colDate": ["fr"],
  "admin.suppressions.colActions": ["fr"],
  "admin.users.colPlan": ["es", "tr"],
  "landing.plans.rowPassword": ["it"],
  "landing.staging.totalSingle": ["it"],
  "recipient.gate.passwordLabel": ["it"],
  "auth.field.passwordLabel": ["it"],
  "files.row.oneFile": ["it"],
  "files.delete.oneFile": ["it"],
  "plural.test.files_one": ["it"],
  "files.analytics.fileColumn": ["it"],
  "landing.flow.summaryPassword": ["it"],
  "link.ready.optionalPlaceholder": ["de"],
  "profile.theme.system": ["de"],
  "billing.plan.upgrade": ["de"],
  "collect.dashboard.colPerson": ["de"],
  "collect.guest.optional": ["de"],
  "albums.contribute.optional": ["de"],
  "admin.nav.flags": ["de"],
  "admin.flags.title": ["de"],
  "admin.flags.limitsTitle": ["de"],
}

const placeholders = (value: string): string[] => Array.from(value.matchAll(/\{\{\s*(\w+)\s*\}\}/g), (m) => m[1]).sort()

afterAll(async () => {
  await i18n.changeLanguage('en')
})

describe('AC-070-2.1 every locale is complete and translated', () => {
  it('AC-070-2.1 no empty or whitespace-only value', () => {
    for (const [lng, bundle] of Object.entries(bundles)) {
      for (const [key, value] of Object.entries(bundle)) expect(value.trim(), `${lng}: ${key}`).not.toBe('')
    }
  })

  it('AC-070-2.1 every value has the same {{placeholders}} as en', () => {
    for (const lng of locales) {
      for (const [key, value] of Object.entries(bundles[lng])) expect(placeholders(value), `${lng}: ${key}`).toEqual(placeholders(en[key]))
    }
  })

  it('AC-070-2.1 no value equals the English text unless it is on the SAME_AS_EN list', () => {
    for (const lng of locales) {
      for (const [key, value] of Object.entries(bundles[lng])) {
        if (value !== en[key]) continue
        expect(SAME_AS_EN[key] ?? [], `${lng}: ${key} is English`).toContain(lng)
      }
    }
  })

  it('AC-070-2.1 every SAME_AS_EN entry is still equal to en (no stale entry)', () => {
    for (const [key, list] of Object.entries(SAME_AS_EN)) {
      for (const lng of list) expect(bundles[lng][key], `${lng}: ${key} differs from en: remove it from SAME_AS_EN`).toBe(en[key])
    }
  })
})

describe('AC-070-2.3 calm tone', () => {
  it('AC-070-2.3 no exclamation point in any value', () => {
    for (const [lng, bundle] of Object.entries(bundles)) {
      for (const [key, value] of Object.entries(bundle)) expect(value, `${lng}: ${key}`).not.toMatch(/[!\u00A1]/)
    }
  })
})

describe('EC-070-2.1 plural forms', () => {
  const bases = Object.keys(en).filter((k) => k.endsWith('_one')).map((k) => k.slice(0, -4)).filter((b) => `${b}_other` in en)

  it('EC-070-2.1 there are plural keys to check', () => {
    expect(bases.length).toBeGreaterThan(0)
  })

  it('EC-070-2.1 t() picks the form Intl.PluralRules selects, in every locale', () => {
    for (const lng of Object.keys(bundles)) {
      const rules = new Intl.PluralRules(lng)
      for (const base of bases) {
        for (const count of [0, 1, 2, 5, 21, 1000000]) {
          const suffix = rules.select(count) === 'one' ? '_one' : '_other'
          expect(i18n.t(base, { lng, count }), `${lng}: ${base} @ ${count}`).toBe(i18n.t(base + suffix, { lng, count }))
        }
      }
    }
  })
})
