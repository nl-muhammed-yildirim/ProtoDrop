import { expect, test } from '@playwright/test'
import type { APIRequestContext, Page } from '@playwright/test'
import crypto from 'node:crypto'

import { expectLayoutFacts, JOURNEY_VIEWPORTS } from './mobile-helpers'
import { API_BASE, seedTransfer } from './seed-transfer'

/**
 * T-070-03-01 (US-070-03, AC-070-3.1, EC-070-3.1): sign in → My files → plan on the real local stack (SQL, Azurite, API :8080,
 * Vite :5173) at 1280 and 390 px, asserting layout facts (no screenshots). Local-only, project chromium. Auth budget (5/min/IP):
 * one signup in beforeAll + one form login per width; the account menu is not opened (it calls GET /auth/me).
 */

const account = { email: '', password: '' }
const myFilesLink = 'nav.tb-nav a.tb-link[href="/files"]'

/** Signs up one @example.com account (TA-14.3), waiting out a 429 like signUpAuditUser (a11y-helpers.ts). */
async function signUpJourneyUser(api: APIRequestContext): Promise<void> {
  account.email = `journey-e2e-${crypto.randomUUID()}@example.com`
  account.password = `Pw-${crypto.randomUUID()}`
  const post = () => api.post(`${API_BASE}/api/v1/auth/signup`, { data: { email: account.email, password: account.password } })
  let res = await post()
  for (let attempt = 0; res.status() === 429 && attempt < 5; attempt++) {
    const wait = Number(res.headers()['retry-after'] ?? 15)
    await new Promise((resolve) => setTimeout(resolve, (Number.isFinite(wait) ? wait : 15) * 1000 + 500))
    res = await post()
  }
  if (res.status() >= 300) throw new Error(`seed: signup failed — ${res.status()} ${await res.text()}`)
}

/** Fills the sign-in card and presses Enter in the password field; one retry after 61 s if the auth limiter answered 429. */
async function signInViaForm(page: Page): Promise<void> {
  await page.fill('#auth-email', account.email)
  await page.fill('#auth-password', account.password)
  await page.locator('#auth-password').press('Enter')
  const error = page.locator('#auth-form-error')
  await expect(page.locator(myFilesLink).or(error)).toBeVisible()
  if (await error.isVisible() && /too many requests/i.test((await error.textContent()) ?? '')) {
    await page.waitForTimeout(61_000)
    await page.locator('#auth-password').press('Enter')
  }
  await expect(page).toHaveURL(/\/$/)
  await expect(page.locator(myFilesLink)).toBeVisible()
}

test.beforeAll(async ({ playwright }) => {
  const api = await playwright.request.newContext()
  try {
    await signUpJourneyUser(api)
  } finally {
    await api.dispose()
  }
})

for (const viewport of JOURNEY_VIEWPORTS) {
  test(`AC-070-3.1 — sign in → My files → plan at ${viewport.width}px`, async ({ page }) => {
    test.setTimeout(180_000) // room for one 61 s auth-limiter wait (D5)
    await page.setViewportSize(viewport)
    const w = `${viewport.width}px`

    await page.goto('/account')
    await expect(page.locator('#auth-email')).toBeVisible()
    await expectLayoutFacts(page, `sign in ${w}`, '.au-continue-btn')

    await signInViaForm(page)
    await expect(page.locator('.dz-button')).toBeVisible()
    await expectLayoutFacts(page, `home signed in ${w}`, '.dz-button')

    // page.request shares the context cookie jar (wa.session from the login) → the draft is owned by this user.
    await seedTransfer(page.request, { files: [{ name: 'journey.txt', sizeBytes: 512, contentType: 'text/plain' }] })

    await page.locator(myFilesLink).click()
    await expect(page).toHaveURL(/\/files$/)
    await expect(page.locator('h1.mf-h1')).toBeVisible()
    await expect(page.locator('.mf-row')).toHaveCount(1)
    await expectLayoutFacts(page, `my files ${w}`, '.mf-new-btn')

    await expect(page.locator('.mf-storage-link')).toBeVisible()
    await page.locator('.mf-storage-link').click()
    await expect(page).toHaveURL(/\/account\/plan$/)
    await expect(page.locator('.bp-card')).toBeVisible()
    await expectLayoutFacts(page, `plan ${w}`, '.bp-card')
  })
}
