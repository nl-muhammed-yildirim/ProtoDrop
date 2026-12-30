import { expect, test } from '@playwright/test'
import type { APIRequestContext, Page } from '@playwright/test'

import { expectPhoneLayout } from './mobile-helpers'
import { PNG_1X1, enableAlbumsGate, seedAlbum } from './seed-album'
import type { SeededAlbum } from './seed-album'
import { swipe, swipeViewport } from './touch-helpers'

/**
 * T-037-01-02 (US-037-01, F-ALB-004 Mobile Album View, AC-037-1…5): the album on a phone. The projects mobile-iphone-14
 * (WebKit) and mobile-pixel-7 (Chromium) pick this file up through the `mobile.spec.ts` suffix in playwright.config.ts.
 * The album (3 photos + 1 video) is seeded once through the real local API and Azurite (seed-album.ts).
 *
 * Coverage: Pixel 7 runs 8 tests and skips 1 (the iOS download). iPhone 14 runs 4 (grid, tap, iOS download, video) and
 * skips 5: the four swipe tests, because CDP Input.dispatchTouchEvent is Chromium-only, and the Android download.
 * Not automatable here: AC-037-1 "within 1.5 s (4G, p95)" is the TA-15 load gate; AC-037-3 "opens in Files/Photos" is OS
 * behaviour (manual pass on a real iPhone); AC-037-5 real playback (no codec-free fixture, Chromium has no H.264) is manual.
 */

const CDP_ONLY = 'CDP Input.dispatchTouchEvent is Chromium-only; Playwright WebKit touchscreen offers tap only'
const VIDEO = Buffer.from('e2e-not-a-decodable-video')

let api: APIRequestContext
let album: SeededAlbum
let restoreGate = async (): Promise<void> => undefined

test.beforeAll(async ({ playwright }, testInfo) => {
  testInfo.setTimeout(120_000)
  api = await playwright.request.newContext()
  restoreGate = await enableAlbumsGate(api)
  album = await seedAlbum(api, 'E2E phone album', [
    { name: 'photo-1.png', contentType: 'image/png', bytes: PNG_1X1, thumb: PNG_1X1 },
    { name: 'clip.mp4', contentType: 'video/mp4', bytes: VIDEO },
    { name: 'photo-2.png', contentType: 'image/png', bytes: PNG_1X1, thumb: PNG_1X1 },
    { name: 'photo-3.png', contentType: 'image/png', bytes: PNG_1X1, thumb: PNG_1X1 },
  ])
})

test.afterAll(async () => {
  await restoreGate()
  await api.dispose()
})

/** D4 precondition: the first and the last two grid items are photos (the lightbox ignores a touch that starts on a video). */
function photoIndexes(): void {
  const n = album.items.length
  for (const i of [0, n - 2, n - 1]) expect(album.items[i].contentType).toMatch(/^image\//)
}

const dialog = (page: Page) => page.getByRole('dialog')

/**
 * The grid scrolls inside the app shell's `main` (overflow auto), not the window. Finds that nearest scrolling ancestor of the
 * grid and returns scroll helpers on it (deviation from the plan, which assumed window scroll).
 */
function gridScroller(page: Page) {
  const find = `(() => { for (let e = document.querySelector('.al-grid'); e; e = e.parentElement) { const o = getComputedStyle(e).overflowY; if ((o === 'auto' || o === 'scroll') && e.scrollHeight > e.clientHeight) return e } return document.scrollingElement })()`
  return {
    top: () => page.evaluate(`(${find}).scrollTop`) as Promise<number>,
    toBottom: () => page.evaluate(`(() => { const e = ${find}; e.scrollTop = e.scrollHeight })()`),
    boxTop: () => page.evaluate(`(() => { const e = ${find}; return e === document.scrollingElement ? 0 : e.getBoundingClientRect().top })()`) as Promise<number>,
  }
}

async function openAlbum(page: Page): Promise<void> {
  await page.goto(`/album/${album.linkId}`)
  await expect(page.locator('.al-tile-btn')).toHaveCount(album.items.length)
}

async function openByTap(page: Page, i: number): Promise<void> {
  await openAlbum(page)
  await page.locator('.al-tile-btn').nth(i).tap()
  await expect(dialog(page)).toHaveAttribute('aria-label', album.items[i].name)
}

test('AC-037-1 grid: one column, sticky title bar, 44 px targets', async ({ page }) => {
  photoIndexes()
  await openAlbum(page)
  await expect(page.locator('.al-tile')).toHaveCount(album.items.length)
  const facts = await page.locator('.al-tile').evaluateAll((els) =>
    els.map((el) => {
      const r = el.getBoundingClientRect()
      return { left: r.left, width: r.width }
    }),
  )
  const vw = page.viewportSize()!.width
  for (const f of facts) {
    expect(Math.abs(f.left - facts[0].left)).toBeLessThanOrEqual(1)
    expect(f.width).toBeGreaterThan(vw * 0.8)
  }
  const scroller = gridScroller(page)
  await scroller.toBottom()
  expect(await scroller.top()).toBeGreaterThan(0)
  const bar = await page.locator('.al-bar').boundingBox()
  expect(Math.abs(bar!.y - (await scroller.boxTop()))).toBeLessThanOrEqual(1)
  await expectPhoneLayout(page, 'album grid')
})

test('AC-037-1 a tap on a tile opens the lightbox', async ({ page }) => {
  await openByTap(page, 1)
})

test('AC-037-1 a sideways swipe on a tile opens the lightbox', async ({ page, browserName }) => {
  test.skip(browserName !== 'chromium', CDP_ONLY)
  await openAlbum(page)
  const tile = page.locator('.al-tile-btn').nth(1)
  await tile.scrollIntoViewIfNeeded()
  const box = (await tile.boundingBox())!
  const y = box.y + box.height / 2
  await swipe(page, { x: box.x + box.width * 0.8, y }, { x: box.x + box.width * 0.2, y })
  await expect(dialog(page)).toHaveAttribute('aria-label', album.items[1].name)
})

test('AC-037-2 swipe left shows the next item and wraps from the last to the first', async ({ page, browserName }) => {
  test.skip(browserName !== 'chromium', CDP_ONLY)
  photoIndexes()
  const n = album.items.length
  await openByTap(page, n - 2)
  await swipeViewport(page, 'left')
  await expect(dialog(page)).toHaveAttribute('aria-label', album.items[n - 1].name)
  await swipeViewport(page, 'left')
  await expect(dialog(page)).toHaveAttribute('aria-label', album.items[0].name)
})

test('AC-037-2 swipe right shows the previous item and wraps from the first to the last', async ({ page, browserName }) => {
  test.skip(browserName !== 'chromium', CDP_ONLY)
  photoIndexes()
  const n = album.items.length
  await openByTap(page, 0)
  await swipeViewport(page, 'right')
  await expect(dialog(page)).toHaveAttribute('aria-label', album.items[n - 1].name)
  await swipeViewport(page, 'right')
  await expect(dialog(page)).toHaveAttribute('aria-label', album.items[n - 2].name)
})

test('AC-037-2 swipe up closes the lightbox and keeps the grid scroll', async ({ page, browserName }) => {
  test.skip(browserName !== 'chromium', CDP_ONLY)
  await openAlbum(page)
  const tile = page.locator('.al-tile-btn').nth(2)
  await tile.scrollIntoViewIfNeeded()
  const scroller = gridScroller(page)
  const before = await scroller.top()
  expect(before).toBeGreaterThan(0)
  await tile.tap()
  await expect(dialog(page)).toBeVisible()
  await swipeViewport(page, 'up')
  await expect(dialog(page)).toHaveCount(0)
  expect(Math.abs((await scroller.top()) - before)).toBeLessThanOrEqual(1)
})

test('AC-037-3 Download on iOS sends platform=ios and saves an attachment with the original name', async ({ page, browserName }) => {
  test.skip(browserName !== 'webkit', 'iOS UA only: the Pixel UA sends platform=android')
  await openByTap(page, 0)
  const download = page.locator('.al-lb-download')
  await expect(download).toBeVisible()
  const [, dl] = await Promise.all([
    page.waitForRequest((r) => r.url().includes('/download-url') && r.url().includes('platform=ios')),
    page.waitForEvent('download'),
    download.tap(),
  ])
  const rscd = new URL(dl.url()).searchParams.get('rscd') ?? ''
  expect(rscd).toMatch(/^attachment/i)
  expect(rscd).toContain(encodeURIComponent(album.items[0].name))
})

test('AC-037-4 Download on Android sends platform=android and downloads the file', async ({ page, browserName }) => {
  test.skip(browserName !== 'chromium', 'Android UA only: the iPhone UA sends platform=ios')
  await openByTap(page, 0)
  const download = page.locator('.al-lb-download')
  await expect(download).toBeVisible()
  const [, dl] = await Promise.all([
    page.waitForRequest((r) => r.url().includes('/download-url') && r.url().includes('platform=android')),
    page.waitForEvent('download'),
    download.tap(),
  ])
  expect(dl.suggestedFilename()).toBe(album.items[0].name)
})

test('AC-037-5 a video opens inline with controls', async ({ page }) => {
  const idx = album.items.findIndex((it) => it.contentType.startsWith('video/'))
  expect(idx).toBeGreaterThanOrEqual(0)
  await openByTap(page, idx)
  const video = page.locator('video.al-lb-img')
  await expect(video).toHaveAttribute('controls', '')
  await expect(video).toHaveAttribute('playsinline', '')
  await expect(video).toHaveAttribute('src', /sig=/)
  expect(await page.evaluate(() => document.fullscreenElement)).toBeNull()
})
