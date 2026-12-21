import { expect, test } from '@playwright/test'

import { auditRules, cutOff, keyboardWalk, motion, openRoute, recordFindings, signUpAuditUser } from './a11y-helpers'
import type { AuditUser, Theme } from './a11y-helpers'
import { auditRoutes } from './audit-routes'
import type { AuditLinks } from './audit-routes'
import { seedTransfer } from './seed-transfer'

/**
 * T-070-01-01 (FR-070-1, AC-070-1.1/1.2/1.3, EC-070-1.1): accessibility audit of every web route against the real local
 * stack (SQL, Azurite, API :8080, Vite :5173), like keyboard.spec.ts. A red test is a finding: it is not waived or marked
 * to fail — it stays red until its fix task lands. Set A11Y_AUDIT_OUT=<dir> to collect findings.jsonl for the report.
 */

let user: AuditUser
const links: AuditLinks = { recipient: '', gate: '' }
const ROUTES = auditRoutes(links)

const THEMES: Theme[] = ['light', 'dark']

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

for (const route of ROUTES) {
  for (const theme of THEMES) {
    test(`AC-070-1.1 — ${route.id} (${theme}) — WCAG rules`, async ({ page, context }) => {
      await page.setViewportSize({ width: 1280, height: 800 })
      await openRoute(page, context, route, theme, user)
      const findings = await auditRules(page)
      recordFindings({ route: route.id, theme, viewport: '1280x800', check: 'rules', findings })
      expect(findings, JSON.stringify(findings, null, 1)).toEqual([])
    })

    test(`AC-070-1.1 — ${route.id} (${theme}) — keyboard walk`, async ({ page, context }) => {
      await page.setViewportSize({ width: 1280, height: 800 })
      await openRoute(page, context, route, theme, user)
      const findings = await keyboardWalk(page)
      recordFindings({ route: route.id, theme, viewport: '1280x800', check: 'keyboard', findings })
      expect(findings, JSON.stringify(findings, null, 1)).toEqual([])
    })
  }

  for (const width of [390, 640]) {
    test(`AC-070-1.2 — ${route.id} — nothing cut off at ${width} px`, async ({ page, context }) => {
      await page.setViewportSize({ width, height: width === 390 ? 844 : 800 })
      await openRoute(page, context, route, 'light', user)
      const findings = await cutOff(page)
      recordFindings({ route: route.id, theme: 'light', viewport: `${width}`, check: 'reflow', findings })
      expect(findings, JSON.stringify(findings, null, 1)).toEqual([])
    })
  }

  test(`AC-070-1.3 — ${route.id} — reduced motion`, async ({ page, context }) => {
    await page.setViewportSize({ width: 1280, height: 800 })
    await page.emulateMedia({ reducedMotion: 'reduce' })
    await openRoute(page, context, route, 'light', user)
    const findings = await motion(page)
    recordFindings({ route: route.id, theme: 'light', viewport: '1280x800', check: 'motion', findings })
    expect(findings, JSON.stringify(findings, null, 1)).toEqual([])
  })
}
