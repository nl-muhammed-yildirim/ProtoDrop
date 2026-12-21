import fs from 'node:fs'
import path from 'node:path'

import { expect, test } from '@playwright/test'

import { cutOff, labelCut, localeLeaks, openRoute, recordFindings, signUpAuditUser } from './a11y-helpers'
import type { AuditUser } from './a11y-helpers'
import { auditRoutes } from './audit-routes'
import type { AuditLinks } from './audit-routes'
import { seedTransfer } from './seed-transfer'

/**
 * T-070-02-01 (FR-070-2, AC-070-2.1 runtime, AC-070-2.2): German and Turkish labels fit at 390 and 1280 px, and no English
 * text or raw i18n key shows on any of the 22 routes. Run from src/wa.web against the real local stack. A red test is a
 * finding: it is not waived or marked to fail. Set A11Y_AUDIT_OUT=<dir> to collect findings.jsonl for the review doc.
 */

const LOCALES = ['de', 'tr']
const SIZES = [{ width: 390, height: 844 }, { width: 1280, height: 800 }]

let user: AuditUser
const links: AuditLinks = { recipient: '', gate: '' }
const ROUTES = auditRoutes(links)

function bundle(lng: string): Record<string, string> {
  return JSON.parse(fs.readFileSync(path.join(process.cwd(), 'src', 'core', 'i18n', 'locales', `${lng}.json`), 'utf-8')) as Record<string, string>
}

/** English values the locale translates differently: seeing one on a translated page is a fallback leak. */
function englishOnly(lng: string): string[] {
  const en = bundle('en')
  const own = bundle(lng)
  const ownValues = new Set(Object.values(own))
  return Object.entries(en)
    .filter(([key, value]) => own[key] !== value && !value.includes('{{') && value.length >= 4 && !ownValues.has(value))
    .map(([, value]) => value)
}

test.beforeAll(async ({ playwright }) => {
  const api = await playwright.request.newContext()
  try {
    const files = [{ name: 'a11y-audit.txt', sizeBytes: 512, contentType: 'text/plain' }]
    links.recipient = (await seedTransfer(api, { files })).linkId
    links.gate = (await seedTransfer(api, { files, password: 'a11y-audit-pass' })).linkId
    user = await signUpAuditUser(api)
  } finally {
    await api.dispose()
  }
})

for (const locale of LOCALES) {
  const english = englishOnly(locale)
  for (const route of ROUTES) {
    for (const { width, height } of SIZES) {
      test(`AC-070-2.2 — ${locale} ${route.id} — no label cut off at ${width} px`, async ({ page, context }) => {
        await page.setViewportSize({ width, height })
        await openRoute(page, context, route, 'light', user, locale)
        const findings = [...(await cutOff(page)), ...(await labelCut(page))]
        recordFindings({ route: `${route.id}:${locale}`, theme: 'light', viewport: `${width}`, check: 'label-length', findings })
        expect(findings, JSON.stringify(findings, null, 1)).toEqual([])
      })
    }

    test(`AC-070-2.1 — ${locale} ${route.id} — no English fallback or raw key`, async ({ page, context }) => {
      await page.setViewportSize({ width: 390, height: 844 })
      await openRoute(page, context, route, 'light', user, locale)
      const findings = await localeLeaks(page, english)
      recordFindings({ route: `${route.id}:${locale}`, theme: 'light', viewport: '390', check: 'locale-leaks', findings })
      expect(findings, JSON.stringify(findings, null, 1)).toEqual([])
    })
  }
}
