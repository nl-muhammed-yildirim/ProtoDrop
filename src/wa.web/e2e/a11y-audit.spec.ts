import { expect, test } from '@playwright/test'

import { auditRules, cutOff, keyboardWalk, motion, openRoute, recordFindings, signUpAuditUser } from './a11y-helpers'
import type { AuditRoute, AuditUser, Theme } from './a11y-helpers'
import { seedTransfer } from './seed-transfer'
import { UNKNOWN_LINK_ID } from './sql'

/**
 * T-070-01-01 (FR-070-1, AC-070-1.1/1.2/1.3, EC-070-1.1): accessibility audit of every web route against the real local
 * stack (SQL, Azurite, API :8080, Vite :5173), like keyboard.spec.ts. A red test is a finding: it is not waived or marked
 * to fail — it stays red until its fix task lands. Set A11Y_AUDIT_OUT=<dir> to collect findings.jsonl for the report.
 */

const ADMIN_PATHS = ['overview', 'transfers', 'users', 'flags', 'suppressions', 'erasures']
const ZERO_UUID = '00000000-0000-0000-0000-000000000000'

let user: AuditUser
let recipientLink = ''
let gateLink = ''

const ROUTES: AuditRoute[] = [
  { id: 'landing', access: 'guest', path: () => '/', state: 'empty' },
  {
    id: 'landing-staged',
    access: 'guest',
    path: () => '/',
    state: 'staging list',
    setup: async (page) => {
      await page.locator('.dz input[type=file]').setInputFiles({ name: 'a11y-audit.txt', mimeType: 'text/plain', buffer: Buffer.from('a11y') })
      await page.waitForLoadState('networkidle')
    },
  },
  { id: 'sign-in', access: 'guest', path: () => '/account', state: 'form' },
  { id: 'recipient', access: 'guest', path: () => `/t/${recipientLink}`, state: 'active, 1 file' },
  { id: 'recipient-gate', access: 'guest', path: () => `/t/${gateLink}`, state: 'password gate' },
  { id: 'recipient-missing', access: 'guest', path: () => `/t/${UNKNOWN_LINK_ID}`, state: 'not found' },
  { id: 'collect-missing', access: 'guest', path: () => `/collect/${UNKNOWN_LINK_ID}`, state: 'not found' },
  { id: 'unsubscribe', access: 'guest', path: () => '/unsubscribe/a11y-audit-token', state: 'invalid token' },
  { id: 'magic-link', access: 'guest', path: () => '/auth?ml=invalid', state: 'invalid or expired token' },
  { id: 'not-found', access: 'guest', path: () => '/a11y-audit-missing', state: 'SPA 404' },
  { id: 'profile', access: 'user', path: () => '/account/profile', state: 'own profile' },
  { id: 'plan', access: 'user', path: () => '/account/plan', state: 'Free plan' },
  { id: 'files', access: 'user', path: () => '/files', state: 'empty list' },
  { id: 'new-collection', access: 'user', path: () => '/collections/new', state: 'Free (plan requirement)' },
  { id: 'collection-missing', access: 'user', path: () => `/collections/${'0'.repeat(32)}`, state: 'not found' },
  { id: 'resend-missing', access: 'user', path: () => `/resend/${ZERO_UUID}`, state: 'not found' },
  ...ADMIN_PATHS.map((p): AuditRoute => ({ id: `admin-${p}`, access: 'admin-stub', path: () => `/admin/${p}`, state: 'shell + empty or error state' })),
]

const THEMES: Theme[] = ['light', 'dark']

test.beforeAll(async ({ playwright }) => {
  const api = await playwright.request.newContext()
  try {
    const files = [{ name: 'a11y-audit.txt', sizeBytes: 512, contentType: 'text/plain' }]
    recipientLink = (await seedTransfer(api, { files })).linkId
    gateLink = (await seedTransfer(api, { files, password: 'a11y-audit-pass' })).linkId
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
