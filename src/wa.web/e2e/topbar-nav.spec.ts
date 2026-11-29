import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'

import { seedSignedInSession } from './mobile-helpers'

// T-060-01-02 (F-UXR-001 / US-060-01): a signed-in user reaches My files and home from the top bar with the keyboard
// alone — no typed URL, no document load — and every stop shows the global focus ring. Local-only (no CI Playwright job).

const wordmark = 'a.tb-wordmark'
const myFilesLink = 'nav.tb-nav a.tb-link[href="/files"]'
const newTransferLink = 'nav.tb-nav a.tb-new'

/** Asserts the element matching selector holds focus AND paints the global 2px solid --accent :focus-visible ring. */
async function expectFocusedRing(page: Page, selector: string): Promise<void> {
  const info = await page.evaluate((sel) => {
    const el = document.activeElement as HTMLElement | null
    if (!el || !el.matches(sel)) return null
    const cs = getComputedStyle(el)
    const accent = getComputedStyle(document.documentElement).getPropertyValue('--accent').trim()
    return { fv: el.matches(':focus-visible'), w: cs.outlineWidth, s: cs.outlineStyle, c: cs.outlineColor, accent }
  }, selector)
  expect(info, `focus should be on ${selector}`).not.toBeNull()
  const a = info!.accent.replace('#', '')
  const rgb = `rgb(${parseInt(a.slice(0, 2), 16)}, ${parseInt(a.slice(2, 4), 16)}, ${parseInt(a.slice(4, 6), 16)})`
  expect(info!.fv).toBe(true)
  expect(info!.s).toBe('solid')
  expect(info!.w).toBe('2px')
  expect(info!.c).toBe(rgb)
}

/** Presses key until selector holds focus; fails the test if it does not within max presses. */
async function keyTo(page: Page, selector: string, key: 'Tab' | 'Shift+Tab', max = 12): Promise<void> {
  for (let i = 0; i < max; i++) {
    if (await page.evaluate((sel) => document.activeElement?.matches(sel) ?? false, selector)) return
    await page.keyboard.press(key)
  }
  expect(
    await page.evaluate((sel) => document.activeElement?.matches(sel) ?? false, selector),
    `${key} never reached ${selector}`,
  ).toBe(true)
}

/** EC-060-1.1: no horizontal page scroll; on a phone also every top-bar target is >= 44x44 and inside the viewport. */
async function expectBarFits(page: Page, phone: boolean): Promise<void> {
  const result = await page.evaluate((checkTargets) => {
    const vw = window.innerWidth
    const overflow = document.documentElement.scrollWidth > vw
    const offenders: string[] = []
    if (checkTargets) {
      for (const el of Array.from(document.querySelectorAll<HTMLElement>('header.tb a[href], header.tb button'))) {
        const cs = getComputedStyle(el)
        const r = el.getBoundingClientRect()
        if (cs.display === 'none' || cs.visibility === 'hidden' || r.width <= 1 || r.height <= 1) continue
        const label = `${el.tagName.toLowerCase()}.${el.className} ${Math.round(r.width)}x${Math.round(r.height)} right=${Math.round(r.right)}`
        if (r.width < 43.5 || r.height < 43.5 || r.left < -0.5 || r.right > vw + 0.5) offenders.push(label)
      }
    }
    return { overflow, offenders }
  }, phone)
  expect(result.overflow, 'page scrolls horizontally').toBe(false)
  expect(result.offenders).toEqual([])
}

/** Marker that survives only in-app (pushState) navigation; a document load resets it. */
async function expectNoReload(page: Page): Promise<void> {
  expect(await page.evaluate(() => (window as unknown as { __tbNoReload?: boolean }).__tbNoReload === true)).toBe(true)
}

async function walkHomeFilesHome(page: Page, phone: boolean): Promise<void> {
  // AC-060-1.1 — signed in, both links present in the Main nav.
  await expect(page.locator('.dz-button')).toBeVisible()
  const nav = page.getByRole('navigation', { name: 'Main' })
  await expect(nav.getByRole('link', { name: 'My files' })).toHaveAttribute('href', '/files')
  await expect(nav.getByRole('link', { name: 'New transfer' })).toHaveAttribute('href', '/')

  // AC-060-1.4 (inverse) — on home, New transfer is current and My files is not.
  await expect(page.locator(newTransferLink)).toHaveAttribute('aria-current', 'page')
  await expect(page.locator(myFilesLink)).not.toHaveAttribute('aria-current')
  await expectBarFits(page, phone)

  await page.evaluate(() => {
    ;(window as unknown as { __tbNoReload?: boolean }).__tbNoReload = true
  })

  // Real Tab presses: wordmark first, My files second.
  await page.keyboard.press('Tab')
  await expectFocusedRing(page, wordmark)
  await page.keyboard.press('Tab')
  await expectFocusedRing(page, myFilesLink)

  // AC-060-1.4 — Enter on My files reaches /files in-app.
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(/\/files$/)
  await expect(page.locator('h1.mf-h1')).toBeVisible()
  await expectNoReload(page)
  await expect(page.locator(myFilesLink)).toHaveAttribute('aria-current', 'page')
  await expect(page.locator(newTransferLink)).not.toHaveAttribute('aria-current')
  await expectBarFits(page, phone)

  // AC-060-1.2 — back to the wordmark, Enter returns home in-app.
  await keyTo(page, wordmark, 'Shift+Tab')
  await expectFocusedRing(page, wordmark)
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(/\/$/)
  await expect(page.locator('.dz-button')).toBeVisible()
  await expectNoReload(page)
  await expect(page.locator(newTransferLink)).toHaveAttribute('aria-current', 'page')
  await expect(page.locator(myFilesLink)).not.toHaveAttribute('aria-current')

  // Second visit closes the loop: the bar still works after a return trip.
  await keyTo(page, myFilesLink, 'Tab')
  await expectFocusedRing(page, myFilesLink)
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(/\/files$/)
  await expect(page.locator('h1.mf-h1')).toBeVisible()
  await expectNoReload(page)
  await expect(page.locator(myFilesLink)).toHaveAttribute('aria-current', 'page')
}

test.describe('US-060-01 top bar keyboard walk — 1280 px', () => {
  test.use({ viewport: { width: 1280, height: 800 } })

  test('home -> My files -> home by keyboard only', async ({ page, context, request }) => {
    await seedSignedInSession(page, context, request)
    await page.goto('/')
    await walkHomeFilesHome(page, false)
  })
})

test.describe('US-060-01 top bar keyboard walk — 390 px (EC-060-1.1)', () => {
  test.use({ viewport: { width: 390, height: 844 } })

  test('home -> My files -> home by keyboard only, targets >= 44 px', async ({ page, context, request }) => {
    await seedSignedInSession(page, context, request)
    await page.goto('/')
    await walkHomeFilesHome(page, true)
  })
})
