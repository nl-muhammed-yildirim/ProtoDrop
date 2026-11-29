import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'

import { makeSparseFiles } from './helpers'

// CHORE-landing-drop (FR-001-1): files dropped anywhere in the window stage exactly once and never navigate away.
// Trusted drag events via CDP: a synthetic `drop` hides the missing dragover cancel that stops a real browser firing drop.

async function drag(page: Page, x: number, y: number, path: string, types: Array<'dragEnter' | 'dragOver' | 'drop'>): Promise<void> {
  const cdp = await page.context().newCDPSession(page)
  for (const type of types) await cdp.send('Input.dispatchDragEvent', { type, x, y, data: { items: [], files: [path], dragOperationsMask: 1 } })
  await cdp.detach()
}

async function centre(page: Page, selector: string): Promise<{ x: number; y: number }> {
  const box = await page.locator(selector).boundingBox()
  if (!box) throw new Error(`no box for ${selector}`)
  return { x: box.x + box.width / 2, y: box.y + box.height / 2 }
}

async function dropAt(page: Page, point: { x: number; y: number }, path: string, name: string): Promise<void> {
  const url = page.url()
  await drag(page, point.x, point.y, path, ['dragEnter', 'dragOver'])
  await expect(page.locator('.dz-dragover')).toHaveCount(1)
  await drag(page, point.x, point.y, path, ['drop'])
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
