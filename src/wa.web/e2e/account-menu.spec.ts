import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'

// T-060-02-01 (F-UXR-001 / US-060-02): the avatar opens an account panel that is readable at 390 px in all 8 locales and
// both themes, walks in Tab order, and closes predictably (Escape, outside click, Tab away) while returning focus.
// Local-only (project chromium, like topbar-nav). No signup: the session mirror is seeded and the API is a route stub, so the
// 5/min auth rate limiter is never involved and no stack is needed beyond the Vite dev server.

const USER_ID = 'e2e-account-menu-user'
const LOCALES = ['en', 'nl', 'fr', 'es', 'pt', 'it', 'de', 'tr'] as const
const THEMES = ['light', 'dark'] as const
const LONG_NAME = 'W'.repeat(100) // 100 unbroken characters: the panel must wrap it, not overflow

interface Stub {
  /** Role the stubbed GET /auth/me reports; undefined = none. */
  role?: string
  /** Status of the stubbed GET /auth/me. */
  status?: number
}

/** Seeds the signed-in session mirror (and optional locale) before navigation. */
async function seedSession(page: Page, theme: 'light' | 'dark', locale: string, displayName: string): Promise<void> {
  await page.addInitScript(
    ({ userId, name, th, lng }) => {
      window.localStorage.setItem('protoDrop.session', JSON.stringify({ userId, email: 'menu@example.com', displayName: name, theme: th, planCode: 'free' }))
      window.localStorage.setItem('protoDrop.accountLocale', lng)
    },
    { userId: USER_ID, name: displayName, th: theme, lng: locale },
  )
}

/** Routes every API call to a JSON stub (CORS-correct for credentialed requests); /auth/me answers the seeded user + role. */
async function stubApi(page: Page, stub: Stub = {}): Promise<{ meCalls: () => number }> {
  let me = 0
  await page.route('**/api/v1/**', async (route) => {
    const req = route.request()
    const origin = req.headers()['origin'] ?? 'http://localhost'
    const cors = {
      'access-control-allow-origin': origin,
      'access-control-allow-credentials': 'true',
      'access-control-allow-headers': 'traceparent, content-type',
      'access-control-allow-methods': 'GET, POST, PATCH, DELETE, OPTIONS',
    }
    if (req.method() === 'OPTIONS') return route.fulfill({ status: 204, headers: cors })
    if (new URL(req.url()).pathname.endsWith('/auth/me') && req.method() === 'GET') {
      me++
      const body = stub.role ? { userId: USER_ID, role: stub.role } : { userId: USER_ID }
      return route.fulfill({ status: stub.status ?? 200, headers: cors, contentType: 'application/json', body: JSON.stringify(body) })
    }
    return route.fulfill({ status: 404, headers: cors, contentType: 'application/json', body: '{}' })
  })
  return { meCalls: () => me }
}

const avatar = '.tb-avatar'
const panel = '.tb-dropdown'

async function openMenu(page: Page): Promise<void> {
  await page.locator(avatar).click()
  await expect(page.locator(panel)).toBeVisible()
}

/** Asserts the element matching selector holds focus AND paints the global 2px solid --accent :focus-visible ring. */
async function expectFocusedRing(page: Page, selector: string): Promise<void> {
  const info = await page.evaluate((sel) => {
    const el = document.activeElement as HTMLElement | null
    if (!el || !el.matches(sel)) return null
    const cs = getComputedStyle(el)
    return { fv: el.matches(':focus-visible'), w: cs.outlineWidth, s: cs.outlineStyle }
  }, selector)
  expect(info, `focus should be on ${selector}`).not.toBeNull()
  expect(info!.fv).toBe(true)
  expect(info!.s).toBe('solid')
  expect(info!.w).toBe('2px')
}

async function activeMatches(page: Page, selector: string): Promise<boolean> {
  return page.evaluate((sel) => document.activeElement?.matches(sel) ?? false, selector)
}

test.describe('US-060-02 account menu — 390 px layout (EC-060-2.1, AC-060-2.1)', () => {
  test.use({ viewport: { width: 390, height: 844 } })

  for (const locale of LOCALES) {
    for (const theme of THEMES) {
      test(`${locale} / ${theme}: panel inside the viewport, no horizontal scroll, targets >= 44 px`, async ({ page }) => {
        await seedSession(page, theme, locale, LONG_NAME)
        await stubApi(page, { role: 'superadmin' })
        await page.goto('/')
        await openMenu(page)
        // The Admin row arrives with the lazy lookup; wait for it so the tallest variant is measured.
        await expect(page.locator(`${panel} a[href="/admin/overview"]`)).toBeVisible()

        const m = await page.evaluate(() => {
          const p = document.querySelector('.tb-dropdown') as HTMLElement
          const r = p.getBoundingClientRect()
          const small: string[] = []
          for (const el of Array.from(p.querySelectorAll<HTMLElement>('a, button'))) {
            const b = el.getBoundingClientRect()
            if (b.width < 43.5 || b.height < 43.5) small.push(`${el.className} ${Math.round(b.width)}x${Math.round(b.height)}`)
          }
          return {
            left: r.left,
            right: r.right,
            bottom: r.bottom,
            vw: window.innerWidth,
            vh: window.innerHeight,
            pageScrollX: document.documentElement.scrollWidth > window.innerWidth,
            panelScrollX: p.scrollWidth > p.clientWidth,
            small,
          }
        })
        expect(m.left).toBeGreaterThanOrEqual(15.5)
        expect(m.right).toBeLessThanOrEqual(m.vw - 15.5)
        expect(m.bottom).toBeLessThanOrEqual(m.vh)
        expect(m.pageScrollX, 'page scrolls horizontally').toBe(false)
        expect(m.panelScrollX, 'panel scrolls horizontally').toBe(false)
        expect(m.small).toEqual([])
      })
    }
  }
})

test.describe('US-060-02 account menu — short viewport (D-5)', () => {
  test.use({ viewport: { width: 390, height: 320 } })

  test('panel fits, scrolls inside itself, and a keyboard-focused Sign out is scrolled into view', async ({ page }) => {
    await seedSession(page, 'light', 'en', 'Ada Lovelace')
    await stubApi(page, { role: 'operator' })
    await page.goto('/')
    await openMenu(page)
    await expect(page.locator(`${panel} a[href="/admin/overview"]`)).toBeVisible()

    const dims = await page.evaluate(() => {
      const p = document.querySelector('.tb-dropdown') as HTMLElement
      return { bottom: p.getBoundingClientRect().bottom, vh: window.innerHeight, scrolls: p.scrollHeight > p.clientHeight }
    })
    expect(dims.bottom).toBeLessThanOrEqual(dims.vh)
    expect(dims.scrolls).toBe(true)

    // Tab through the whole panel; the last stop (Sign out) must end up inside the panel's visible rect.
    for (let i = 0; i < 7; i++) await page.keyboard.press('Tab')
    await expect(page.getByRole('button', { name: 'Sign out' })).toBeFocused()
    const visible = await page.evaluate(() => {
      const p = (document.querySelector('.tb-dropdown') as HTMLElement).getBoundingClientRect()
      const s = (document.activeElement as HTMLElement).getBoundingClientRect()
      return s.top >= p.top - 0.5 && s.bottom <= p.bottom + 0.5
    })
    expect(visible).toBe(true)
  })
})

test.describe('US-060-02 account menu — keyboard 1280 px (AC-060-2.2)', () => {
  test.use({ viewport: { width: 1280, height: 800 } })

  test('Enter opens, Tab walks every control with the focus ring, one more Tab leaves, Escape returns to the avatar', async ({ page }) => {
    await seedSession(page, 'light', 'en', 'Ada Lovelace')
    await stubApi(page, { role: 'superadmin' })
    await page.goto('/')
    await page.locator(avatar).focus()
    await page.keyboard.press('Enter')
    await expect(page.locator(panel)).toBeVisible()
    await expect(page.locator(`${panel} a[href="/admin/overview"]`)).toBeVisible()
    expect(await activeMatches(page, avatar)).toBe(true)

    const stops: Array<[string, string]> = [
      ['Profile', `${panel} a[href="/account/profile"]`],
      ['Plan and billing', `${panel} a[href="/account/plan"]`],
      ['Admin', `${panel} a[href="/admin/overview"]`],
      ['System', `${panel} .tb-theme-option:nth-child(1)`],
      ['Light', `${panel} .tb-theme-option:nth-child(2)`],
      ['Dark', `${panel} .tb-theme-option:nth-child(3)`],
      ['Sign out', `${panel} button.tb-dropdown-row`],
    ]
    for (const [label, selector] of stops) {
      await page.keyboard.press('Tab')
      await expectFocusedRing(page, selector)
      expect((await page.evaluate(() => document.activeElement?.textContent)) ?? '', `stop ${label}`).toBe(label)
    }

    // One more Tab leaves the panel: it closes and focus is not pulled back to the avatar.
    await page.keyboard.press('Tab')
    await expect(page.locator(panel)).toHaveCount(0)
    expect(await activeMatches(page, avatar)).toBe(false)
    expect(await page.evaluate(() => document.activeElement === document.body)).toBe(false)

    // Escape from inside returns to the avatar.
    await page.locator(avatar).focus()
    await page.keyboard.press('Enter')
    await expect(page.locator(panel)).toBeVisible()
    await page.keyboard.press('Tab')
    await expectFocusedRing(page, `${panel} a[href="/account/profile"]`)
    await page.keyboard.press('Escape')
    await expect(page.locator(panel)).toHaveCount(0)
    await expectFocusedRing(page, avatar)
  })
})

test.describe('US-060-02 account menu — outside click (AC-060-2.2)', () => {
  test.use({ viewport: { width: 1280, height: 800 } })

  test('a click on another control only closes the panel (consumed); the next click activates it', async ({ page }) => {
    await seedSession(page, 'light', 'en', 'Ada Lovelace')
    await stubApi(page)
    await page.goto('/')
    await openMenu(page)

    const link = page.locator('nav.tb-nav a.tb-link[href="/files"]')
    const box = (await link.boundingBox())!
    await page.mouse.click(box.x + box.width / 2, box.y + box.height / 2)
    await expect(page.locator(panel)).toHaveCount(0)
    expect(new URL(page.url()).pathname).toBe('/')
    await expect(page.locator(avatar)).toBeFocused()

    await page.mouse.click(box.x + box.width / 2, box.y + box.height / 2)
    await expect(page).toHaveURL(/\/files$/)
  })

  test('a click on empty page space closes the panel and focuses the avatar', async ({ page }) => {
    await seedSession(page, 'light', 'en', 'Ada Lovelace')
    await stubApi(page)
    await page.goto('/')
    await openMenu(page)
    await page.mouse.click(40, 700)
    await expect(page.locator(panel)).toHaveCount(0)
    await expect(page.locator(avatar)).toBeFocused()
  })
})

test.describe('US-060-02 account menu — role lookup (EC-060-2.2)', () => {
  test.use({ viewport: { width: 1280, height: 800 } })

  test('/auth/me 500: no Admin link, rest of the panel intact', async ({ page }) => {
    await seedSession(page, 'light', 'en', 'Ada Lovelace')
    const api = await stubApi(page, { role: 'superadmin', status: 500 })
    await page.goto('/')
    expect(api.meCalls()).toBe(0) // nothing on page load
    await openMenu(page)
    await expect.poll(() => api.meCalls()).toBe(1) // the lookup ran and failed
    await expect(page.locator(`${panel} a[href="/account/plan"]`)).toBeVisible()
    await expect(page.locator(`${panel} a[href="/admin/overview"]`)).toHaveCount(0)
  })
})
