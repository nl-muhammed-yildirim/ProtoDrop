import type { Page } from '@playwright/test'

export interface Point { x: number; y: number }

/** One-finger swipe through CDP Input.dispatchTouchEvent (Chromium only: Playwright's touchscreen API offers tap only). CSS px in the viewport. */
export async function swipe(page: Page, from: Point, to: Point, steps = 8): Promise<void> {
  const cdp = await page.context().newCDPSession(page)
  try {
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x: from.x, y: from.y }] })
    for (let i = 1; i <= steps; i++) {
      const x = from.x + ((to.x - from.x) * i) / steps
      const y = from.y + ((to.y - from.y) * i) / steps
      await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x, y }] })
    }
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] })
  } finally {
    await cdp.detach()
  }
}

/** Swipe across the middle of the viewport: left/right over 60 % of the width, up over 50 % of the height. */
export async function swipeViewport(page: Page, direction: 'left' | 'right' | 'up'): Promise<void> {
  const { width: w, height: h } = page.viewportSize()!
  if (direction === 'up') return swipe(page, { x: w / 2, y: h * 0.75 }, { x: w / 2, y: h * 0.25 })
  const [a, b] = direction === 'left' ? [0.8, 0.2] : [0.2, 0.8]
  return swipe(page, { x: w * a, y: h / 2 }, { x: w * b, y: h / 2 })
}
