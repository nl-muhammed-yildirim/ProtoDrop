import { expect, test } from '@playwright/test'

import { isStagePut, makeSparseFiles } from './helpers'
import { expectLayoutFacts, JOURNEY_VIEWPORTS } from './mobile-helpers'

/**
 * T-064-05-02 (F-UXR-005, spec 5.8.4): the send flow on the real stack. Files upload as soon as they are chosen; the sender fills in
 * the details meanwhile and presses "Get a link without emailing" EARLY, while one file has failed. The panel waits, nothing is
 * finalized, and after Retry the transfer finishes by itself: exactly one finalize and one send, the send body holds the typed
 * name and note and `emails: []`. Run at a desktop and a phone width; the page never scrolls sideways.
 * T-070-03-01: layout facts at details, waiting and sent.
 */
for (const viewport of JOURNEY_VIEWPORTS) {
  test.describe(`T-064-05-02 send flow at ${viewport.width}px`, { mode: 'serial' }, () => {
    test.use({ viewport })

    test('upload starts on the file choice; an early link-only press waits for the failed file, then finishes once', async ({ page }) => {
      const fixtures = makeSparseFiles([
        { name: 'sf failing.bin', sizeBytes: 4096 }, // one 8 MiB block: every attempt targets the same minted path.
        { name: 'sf good.txt', sizeBytes: 1024 },
      ])
      const requests = { finalize: 0, send: 0, sendBody: '' }
      let failSuffix = ''
      let failing = true

      try {
        page.on('request', (req) => {
          if (req.method() !== 'POST') return
          if (req.url().endsWith('/finalize')) requests.finalize += 1
          if (req.url().endsWith('/send')) { requests.send += 1; requests.sendBody = req.postData() ?? '' }
        })
        await page.route('**/*', async (route) => {
          if (failing && failSuffix !== '' && isStagePut(route.request(), failSuffix)) return route.abort()
          await route.continue()
        })
        // The upload starts on the choice, so the failure is armed from the draft answer, before the first block goes out.
        await page.route('**/api/v1/transfers/draft', async (route) => {
          const response = await route.fetch()
          const minted = (await response.json()) as { files: Array<{ uploadUrl: string }> }
          failSuffix = new URL(minted.files[0].uploadUrl).pathname
          await route.fulfill({ response })
        })

        await page.goto('/')
        await page.setInputFiles('input[type="file"]', fixtures.paths)
        await expect(page.locator('.sl-row')).toHaveCount(2)

        // No press: the good file reaches "done" on its own while the failing one runs through its retries.
        await expect(page.locator('.sl-row.sl-done')).toHaveCount(1, { timeout: 60_000 })
        await expect(page.locator('.sl-row-failed')).toBeVisible({ timeout: 60_000 })
        await expect(page.locator('#lf-files-heading')).toHaveText('Some files did not upload')

        // Fill in the details while the files are in this state, then press early.
        await page.fill('#from-name', 'Sam Sender')
        await page.fill('#note-textarea', 'Hello from the e2e')
        await page.fill('#recipients-textarea', 'typed-but-not-sent@example.com') // link only must never email this
        await expectLayoutFacts(page, `send details ${viewport.width}px`, '.ls-copyonly-btn')
        await page.locator('.ls-copyonly-btn').click()

        await expect(page.locator('.lf-panel-heading')).toHaveText('Your link is not ready yet')
        await expectLayoutFacts(page, `send waiting ${viewport.width}px`)
        await expect(page.locator('.sl-row-failed')).toBeVisible() // the failed row stays marked
        await expect(page.locator('.lf-summary')).toContainText('Sam Sender')
        expect(requests.finalize, 'no finalize before every file is uploaded').toBe(0)
        expect(requests.send).toBe(0)

        // Open the route and retry the failed file: the rest happens by itself.
        failing = false
        await page.locator('.sl-retry').first().click()
        await expect(page.locator('.ls-heading')).toHaveText('Your link is ready to share.', { timeout: 60_000 })
        await expect(page.locator('.ls-url')).toContainText('/t/')

        expect(requests.finalize, 'exactly one finalize').toBe(1)
        expect(requests.send, 'exactly one send').toBe(1)
        const body = JSON.parse(requests.sendBody) as { emails: string[]; senderName: string; note: string }
        expect(body.emails).toEqual([])
        expect(body.senderName).toBe('Sam Sender')
        expect(body.note).toBe('Hello from the e2e')

        await expectLayoutFacts(page, `send sent ${viewport.width}px`, '.ls-copy-btn')
      } finally {
        fixtures.cleanup()
      }
    })
  })
}
