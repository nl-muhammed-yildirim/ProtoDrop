import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'

import { centre, drag, makeTree } from './drop-helpers'

// CHORE-folder-drop (US-001-01, AC-001-4): a dropped folder stages the files inside it, at any depth, on the landing page and on the
// collection page. Trusted drag events via CDP: only a real drop carries the file-system entries the folder is walked through.

const TOAST = 'Some files were skipped'

/** Drops `paths` on the drop zone centre: enter and over first (the zone highlights), then the drop. */
async function dropOnZone(page: Page, paths: string[]): Promise<void> {
  await page.locator('.dz').scrollIntoViewIfNeeded()
  const point = await centre(page, '.dz')
  await drag(page, point.x, point.y, paths, ['dragEnter', 'dragOver'])
  await expect(page.locator('.dz-dragover')).toHaveCount(1)
  await drag(page, point.x, point.y, paths, ['drop'])
}

const rowNames = (page: Page): Promise<string[]> => page.locator('.sl-row .sl-name').allTextContents()

/** The bytes of every staged File, in staging order, read from the app's own module instance (Vite dev serves one). */
async function stagedTexts(page: Page): Promise<string[]> {
  return page.evaluate(async (mod) => {
    const { stagedHandles } = await import(mod)
    return Promise.all(Array.from(stagedHandles.values() as Iterable<File>, (f) => f.text()))
  }, '/src/core/upload/UploadEngine.ts')
}

/** What the folder tests drop, with the rows and bytes they must stage. */
const NESTED = { 'top/b.txt': 'bb', 'top/sub/a.txt': 'aa', 'top/sub/deep/c.txt': 'cc' }

function manyFiles(count: number): Record<string, string> {
  const tree: Record<string, string> = {}
  for (let i = 0; i < count; i++) tree[`big/f${String(i).padStart(3, '0')}.txt`] = `content ${i}`
  return tree
}

/** The shared scenarios; `open` leaves the page on a surface with a drop zone and staging rows. */
function scenarios(open: (page: Page) => Promise<void>): void {
  test.beforeEach(async ({ page }) => { await open(page) })

  test('a folder with 250 files stages 250 rows', async ({ page }) => {
    const tree = makeTree(manyFiles(250))
    try {
      await dropOnZone(page, [tree.path('big')])
      await expect(page.locator('.sl-row')).toHaveCount(250)
      const names = await rowNames(page)
      expect(names[0]).toBe('f000.txt')
      expect(names[249]).toBe('f249.txt')
      expect(await stagedTexts(page)).toEqual(Array.from({ length: 250 }, (_, i) => `content ${i}`))
      await expect(page.locator('.dz-toast')).toHaveCount(0)
    } finally { tree.cleanup() }
  })

  test('a nested folder is flattened to its file names, depth first', async ({ page }) => {
    const tree = makeTree(NESTED)
    try {
      await dropOnZone(page, [tree.path('top')])
      await expect(page.locator('.sl-row')).toHaveCount(3)
      expect(await rowNames(page)).toEqual(['b.txt', 'a.txt', 'c.txt'])
      expect(await stagedTexts(page)).toEqual(['bb', 'aa', 'cc'])
      await expect(page.locator('.dz-toast')).toHaveCount(0)
    } finally { tree.cleanup() }
  })

  test('an empty folder stages nothing and shows the skip toast', async ({ page }) => {
    const tree = makeTree({ empty: null })
    try {
      await dropOnZone(page, [tree.path('empty')])
      await expect(page.locator('.dz-toast[role=status]')).toHaveText(TOAST)
      await expect(page.locator('.sl-row')).toHaveCount(0)
    } finally { tree.cleanup() }
  })

  test('a loose file, a nested folder and an empty folder: rows in drop order and the toast', async ({ page }) => {
    const tree = makeTree({ 'loose.txt': 'll', ...NESTED, empty: null })
    try {
      await dropOnZone(page, [tree.path('loose.txt'), tree.path('top'), tree.path('empty')])
      await expect(page.locator('.sl-row')).toHaveCount(4)
      expect(await rowNames(page)).toEqual(['loose.txt', 'b.txt', 'a.txt', 'c.txt'])
      expect(await stagedTexts(page)).toEqual(['ll', 'bb', 'aa', 'cc'])
      await expect(page.locator('.dz-toast[role=status]')).toHaveText(TOAST)
    } finally { tree.cleanup() }
  })

  test('a plain multi-file drop including a 0-byte file stages every file with no toast', async ({ page }) => {
    const tree = makeTree({ 'one.txt': '1', 'zero.txt': '', 'two.txt': '22' })
    try {
      await dropOnZone(page, [tree.path('one.txt'), tree.path('zero.txt'), tree.path('two.txt')])
      await expect(page.locator('.sl-row')).toHaveCount(3)
      expect(await rowNames(page)).toEqual(['one.txt', 'zero.txt', 'two.txt'])
      await expect(page.locator('.dz-toast')).toHaveCount(0)
    } finally { tree.cleanup() }
  })
}

test.describe('folder drop', () => {
  test.describe('landing page', () => {
    scenarios(async (page) => {
      await page.goto('/')
      await expect(page.locator('.dz')).toBeVisible()
    })
  })

  test.describe('collection page', () => {
    scenarios(async (page) => {
      // The collection page's only needs are the public read (response shape: publicCollection.ts); every other call is a 404 the app tolerates.
      const cors = { 'access-control-allow-origin': '*', 'access-control-allow-headers': '*' }
      await page.route('**/api/v1/**', (route) => {
        const request = route.request()
        if (request.method() === 'OPTIONS') return route.fulfill({ status: 204, headers: cors })
        if (request.method() === 'GET' && request.url().endsWith('/public/collections/abcd2345')) {
          return route.fulfill({
            status: 200,
            headers: { ...cors, 'content-type': 'application/json' },
            body: JSON.stringify({ title: 'T', requireName: false, requireEmail: false, requireFiles: true }),
          })
        }
        return route.fulfill({ status: 404, headers: cors, body: '' })
      })
      await page.goto('/collect/abcd2345')
      await expect(page.locator('.dz')).toBeVisible()
    })
  })
})
