import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'

import { makeSparseFiles } from './helpers'

/**
 * T-016-04 (F-TRF-016 / AC-016-1): keyboard-only full guest flow — real stack. One serial test walks the exact chain:
 * seed files → remove one → add recipient → Send transfer (the upload runs meanwhile) → copy link, using ONLY Tab/Shift+Tab/Enter/type
 * after seeding (page.setInputFiles is the sanctioned stand-in for the native file picker). No mouse events; no
 * positive tabindex anywhere — every stop in the tab sequence must be a natural DOM-order focusable.
 */

/** Installs the live-region recorder before any page script runs — must precede navigation (ariaLive.spec.ts pattern). */
function installAriaRecorder(page: Page): void {
  page.addInitScript(() => {
    const w = window as unknown as { __ariaLog?: Array<{ role: string; text: string }> }
    if (!w.__ariaLog) w.__ariaLog = []
    const observer = new MutationObserver((mutations) => {
      for (const m of mutations) {
        // A region mounted with its text already in it (e.g. SentScreen's `{copied && <p role="status">}`) arrives as an added
        // node under a parent outside any region — record each region inside the added subtree.
        for (const n of Array.from(m.addedNodes)) {
          if (!(n instanceof Element)) continue
          const added = n.matches('[role="status"], [role="alert"]') ? [n] : Array.from(n.querySelectorAll('[role="status"], [role="alert"]'))
          for (const r of added) w.__ariaLog!.push({ role: r.getAttribute('role')!, text: r.textContent ?? '' })
        }
        // characterData/childList changes land on the text node or its parent — climb to the live region.
        const el = m.target instanceof Element ? m.target : (m.target.parentElement ?? null)
        if (!el || !el.closest('[role="status"], [role="alert"]')) continue
        const region = el.closest('[role="status"], [role="alert"]')!
        w.__ariaLog!.push({ role: region.getAttribute('role')!, text: region.textContent ?? '' })
      }
    })
    // Init scripts run before the document has an <html> element (documentElement is null) — observe the Document node itself.
    observer.observe(document, { subtree: true, characterData: true, childList: true })
  })
}

/** The focusable stops this flow can land on — matched in order so a shared button class disambiguates. */
const FOCUS_STOPS = [
  '.tb-signin', '.dz-button', '.sl-remove', '.lf-add-button', '.ls-copy-btn', '#recipients-textarea',
  '#from-name', '#sender-email', '#note-textarea', '#link-password', '.ls-password-toggle', '.ls-send-btn',
] as const

/** Returns the selector of whichever known stop holds focus, or 'body'/'other:<tag>' when none does. */
function focusStop(page: Page): Promise<string> {
  return page.evaluate((stops) => {
    const el = document.activeElement instanceof HTMLElement ? (document.activeElement as HTMLElement) : null
    if (!el || !el.matches('button, input, textarea')) return 'body' // <body>/<html> or an unknown focusable.
    for (const s of stops) if (el.matches(s)) return s
    return `other:${el.tagName.toLowerCase()}`
  }, [...FOCUS_STOPS])
}

/** Tabs forward until the given stop holds focus; returns true when it landed within maxSteps. */
async function tabTo(page: Page, selector: string, maxSteps = 16): Promise<boolean> {
  for (let i = 0; i < maxSteps; i++) {
    await page.keyboard.press('Tab')
    if ((await focusStop(page)) === selector) return true
  }
  return false
}

test.describe('T-016-04 keyboard-only full guest flow', { mode: 'serial' }, () => {
  test('AC-016-1 — seed → remove one → recipient → Send transfer → copy link, all via Tab/Enter/type', async ({ page }) => {
    const fixtures = makeSparseFiles([
      { name: 'kbf one.bin', sizeBytes: 4096 }, // three small files — the upload finishes in seconds.
      { name: 'kbf two.txt', sizeBytes: 1024 },
      { name: 'kbf three.pdf', sizeBytes: 512 },
    ])

    try {
      installAriaRecorder(page) // before goto so the observer is live for every later region.
      await page.context().grantPermissions(['clipboard-write']) // handleCopy's navigator.clipboard path needs it in headless.
      await page.goto('/')

      // ---- Seed (programmatic — the native file picker has no keyboard path in a test). ----
      await page.setInputFiles('input[type="file"]', fixtures.paths)
      await expect(page.locator('.sl-row')).toHaveCount(3)

      // ---- Seeding the first row moves focus to the files heading (T-064-05-02, spec 5.4 focus table, U-01). ----
      await expect.poll(() => page.evaluate(() => document.activeElement?.id ?? ''), { timeout: 5_000 }).toBe('lf-files-heading')

      // ---- Tab-sequence assertion: from the heading, record every stop until the recipients field. ----
      const stops: string[] = []
      let landedRecipients = false
      for (let i = 0; i < 16 && !landedRecipients; i++) {
        await page.keyboard.press('Tab')
        if ((await focusStop(page)) === '#recipients-textarea') { landedRecipients = true } else stops.push(await focusStop(page))
      }
      // The file input is display:none — Chromium's tab order skips it, so the natural sequence between the heading and the
      // form is the three remove buttons and the compact "Add more files" button. Any positive tabindex or DOM reorder breaks this list.
      expect(landedRecipients).toBe(true)
      expect(stops).toEqual(['.sl-remove', '.sl-remove', '.sl-remove', '.lf-add-button'])

      // ---- Remove one file (row 1): Shift+Tab back to it, Enter; focus must survive removal (D-2 fix). ----
      for (let i = 0; i < 4; i++) await page.keyboard.press('Shift+Tab') // recipients → add button → row 3 → row 2 → row 1.
      expect(await focusStop(page), 'focus should be on row 1\'s remove button').toBe('.sl-remove')
      const removeOne = page.locator('.sl-remove[aria-label^="Remove kbf one"]') // pins exactly this button (en locale).
      await expect(removeOne).toHaveCount(1)
      await page.keyboard.press('Enter')
      await expect(page.locator('.sl-row')).toHaveCount(2)
      // Poll — the D-2 fix focuses via requestAnimationFrame (next frame); a one-shot read could race it. If the fix is
      // absent, focus sits on <body> and this times out with the message below.
      await expect.poll(() => page.evaluate(() => (document.activeElement ? document.activeElement.tagName : 'NULL')), { timeout: 5_000 })
        .not.toBe('BODY')

      // ---- Add recipient: Tab to #recipients-textarea and type. The details are filled in while the files upload. ----
      const reachedRecipients = await tabTo(page, '#recipients-textarea', 8)
      expect(reachedRecipients).toBe(true)
      await page.keyboard.type('test@example.com')

      // ---- Send transfer: tab through sender fields to .ls-send-btn and Enter. ----
      const reachedSendTransfer = await tabTo(page, '.ls-send-btn', 10) // from-name → sender-email → note → password → toggle → send.
      expect(reachedSendTransfer, 'tabbing from the recipients field must reach Send transfer').toBe(true)
      await page.keyboard.press('Enter') // early or not, the press is what sends; the panel then waits and finishes by itself.

      // ---- Sent state: D-3 mount focus puts focus on the sent-state Copy button. ----
      const headingSent = page.locator('.ls-heading')
      await expect(headingSent).toContainText(/Your transfer is on its way/, { timeout: 60_000 })
      const sentCopyBtn = page.locator('.ls-copy-btn')
      await expect(sentCopyBtn).toHaveCount(1) // the form-phase button is gone — only the sent-state one remains.
      // Poll — D-3's focus() runs in a post-commit useEffect after setSendState('sent'); if it regresses, focus stays on <body>.
      await expect.poll(() => focusStop(page), { timeout: 5_000 })
        .toBe('.ls-copy-btn')

      // ---- Copy link in sent state: Enter → visible confirmation + live-region announcement (FR-016-3). ----
      await page.keyboard.press('Enter')
      const copySuccess = page.locator('.ls-copy-success[role="status"]')
      await expect(copySuccess).toContainText(/Copied/) // the 2 s revert window is generous for this assertion.
      await page.waitForFunction(() => {
        const log = (window as unknown as { __ariaLog?: Array<{ role: string; text: string }> }).__ariaLog ?? []
        return log.some((e) => e.role === 'status' && /Copied/.test(e.text)) // the polite region announced it.
      }, null, { timeout: 10_000 })
    } finally {
      fixtures.cleanup()
    }
  })
})
