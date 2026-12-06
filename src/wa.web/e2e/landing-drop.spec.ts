import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'

import { centre, drag } from './drop-helpers'
import { makeSparseFiles } from './helpers'

// CHORE-landing-drop (FR-001-1): files dropped anywhere in the window stage exactly once and never navigate away.
// Trusted drag events via CDP: a synthetic `drop` hides the missing dragover cancel that stops a real browser firing drop.

async function dropAt(page: Page, point: { x: number; y: number }, path: string, name: string): Promise<void> {
  const url = page.url()
  await drag(page, point.x, point.y, [path], ['dragEnter', 'dragOver'])
  await expect(page.locator('.dz-dragover')).toHaveCount(1)
  await drag(page, point.x, point.y, [path], ['drop'])
  await expect(page.locator('.sl-row')).toHaveCount(1)
  await expect(page.locator('.sl-row')).toContainText(name)
  await expect(page.locator('.dz-dragover')).toHaveCount(0)
  expect(page.url()).toBe(url)
}

test.describe('landing drop', () => {
  let files: ReturnType<typeof makeSparseFiles>
  const name = 'landing-drop.bin'

  test.beforeEach(async ({ page }) => {
    files = makeSparseFiles([{ name, sizeBytes: 1024 }])
    await page.goto('/')
    await expect(page.locator('.dz')).toBeVisible()
  })

  test.afterEach(() => { files.cleanup() })

  test('drop on the zone stages the file', async ({ page }) => {
    await dropAt(page, await centre(page, '.dz'), files.paths[0], name)
  })

  test('drop on the Choose files button stages the file once', async ({ page }) => {
    await dropAt(page, await centre(page, '.dz-button'), files.paths[0], name)
  })

  test('drop outside the zone stages the file', async ({ page }) => {
    const height = page.viewportSize()?.height ?? 600
    await dropAt(page, { x: 5, y: height / 2 }, files.paths[0], name)
  })

  test('drop through a full-viewport overlay stages the file', async ({ page }) => {
    await page.evaluate(() => {
      const d = document.createElement('div')
      d.id = 'drop-overlay'
      d.style.cssText = 'position:fixed;inset:0;z-index:9999'
      document.body.appendChild(d)
    })
    const point = await centre(page, '.dz')
    expect(await page.evaluate(({ x, y }) => document.elementFromPoint(x, y)?.id, point)).toBe('drop-overlay')
    await dropAt(page, point, files.paths[0], name)
  })
})

test.describe('landing drop zone redesign (US-062-01)', () => {
  for (const size of [{ width: 390, height: 844 }, { width: 1280, height: 800 }]) {
    test(`shows the limit and the day strip and fills the first screen at ${size.width}px`, async ({ page }) => {
      await page.setViewportSize(size)
      await page.goto('/')
      await expect(page.locator('.dz-lead')).toBeVisible()
      await expect(page.locator('.dz-lead')).toContainText('GB')
      expect(await page.locator('.dz .day-strip-cell').count()).toBeGreaterThanOrEqual(1)
      const { dz, main, scroll, inner } = await page.evaluate(() => ({
        dz: document.querySelector('.dz')?.getBoundingClientRect().height ?? 0,
        main: document.querySelector('main')?.clientHeight ?? 0,
        scroll: document.documentElement.scrollWidth,
        inner: window.innerWidth,
      }))
      expect(dz).toBeGreaterThanOrEqual(main - 1)
      expect(scroll).toBeLessThanOrEqual(inner)
    })

    test(`shows the lifecycle and preview bands below the drop zone at ${size.width}px`, async ({ page }) => {
      await page.setViewportSize(size)
      await page.goto('/')
      await expect(page.locator('.lp-lifecycle')).toBeAttached()
      await expect(page.locator('.lp-preview')).toBeAttached()
      const { dzBottom, bandTop } = await page.evaluate(() => ({
        dzBottom: document.querySelector('.dz')?.getBoundingClientRect().bottom ?? 0,
        bandTop: document.querySelector('.lp-lifecycle')?.getBoundingClientRect().top ?? 0,
      }))
      expect(bandTop).toBeGreaterThanOrEqual(dzBottom - 1)
      await page.locator('.lp-preview').scrollIntoViewIfNeeded()
      await expect(page.locator('.lp-lifecycle')).toBeVisible()
      await expect(page.locator('.lp-preview')).toBeVisible()
      const fit = await page.evaluate(() => ({
        doc: document.documentElement.scrollWidth <= window.innerWidth,
        main: (document.querySelector('main')?.scrollWidth ?? 0) <= (document.querySelector('main')?.clientWidth ?? 0),
      }))
      expect(fit).toEqual({ doc: true, main: true })
      await page.locator('.dz input[type=file]').setInputFiles({ name: 'a.txt', mimeType: 'text/plain', buffer: Buffer.from('a') })
      await expect(page.locator('.lp-lifecycle')).toHaveCount(0)
    })

    test(`Collect band and header link follow feature.collect at ${size.width}px`, async ({ page }) => {
      await page.setViewportSize(size)
      await page.route('**/api/v1/features', (r) => r.fulfill({ json: { 'feature.collect': true } }))
      await page.goto('/')
      await page.locator('#lp-collect').scrollIntoViewIfNeeded()
      await expect(page.locator('#lp-collect')).toBeVisible()
      await expect(page.locator('.tb-collect')).toBeVisible()
      const fit = await page.evaluate(() => ({
        doc: document.documentElement.scrollWidth <= window.innerWidth,
        main: (document.querySelector('main')?.scrollWidth ?? 0) <= (document.querySelector('main')?.clientWidth ?? 0),
      }))
      expect(fit).toEqual({ doc: true, main: true })
    })

    test(`FAQ is the last band at ${size.width}px`, async ({ page }) => {
      await page.setViewportSize(size)
      await page.goto('/')
      await page.locator('#lp-faq').scrollIntoViewIfNeeded()
      await expect(page.locator('#lp-faq')).toBeVisible()
      await expect(page.locator('#lp-faq h3')).toHaveCount(4)
      const fit = await page.evaluate(() => ({
        doc: document.documentElement.scrollWidth <= window.innerWidth,
        main: (document.querySelector('main')?.scrollWidth ?? 0) <= (document.querySelector('main')?.clientWidth ?? 0),
      }))
      expect(fit).toEqual({ doc: true, main: true })
    })

    test(`footer language picker switches and survives reload at ${size.width}px`, async ({ page }) => {
      await page.setViewportSize(size)
      await page.goto('/')
      await expect(page.locator('.dz-title')).toBeVisible()
      await expect(page.locator('.sf')).not.toBeInViewport() // end of page, not a pinned bar
      await page.evaluate(() => { const m = document.querySelector('main'); if (m) m.scrollTop = m.scrollHeight })
      await expect(page.locator('.sf')).toBeInViewport()
      await expect(page.locator('.sf')).toBeVisible()
      const fit = await page.evaluate(() => ({
        doc: document.documentElement.scrollWidth <= window.innerWidth,
        main: (document.querySelector('main')?.scrollWidth ?? 0) <= (document.querySelector('main')?.clientWidth ?? 0),
      }))
      expect(fit).toEqual({ doc: true, main: true })
      await page.selectOption('.sf-select', 'nl')
      await expect(page.locator('.sf-select')).toHaveValue('nl')
      await expect(page.locator('.dz-title')).not.toHaveText('Send your files.')
      await page.reload()
      await expect(page.locator('.sf-select')).toHaveValue('nl')
      await page.evaluate(() => localStorage.removeItem('protoDrop.accountLocale'))
    })

    test(`Collect band and header link are absent when feature.collect is off at ${size.width}px`, async ({ page }) => {
      await page.setViewportSize(size)
      await page.route('**/api/v1/features', (r) => r.fulfill({ json: { 'feature.collect': false } }))
      await page.goto('/')
      await expect(page.locator('.lp-preview')).toBeAttached()
      await expect(page.locator('#lp-collect')).toHaveCount(0)
      await expect(page.locator('.tb-collect')).toHaveCount(0)
    })
  }
})
