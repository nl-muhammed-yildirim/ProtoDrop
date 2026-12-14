import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

// T-068-04-01 CSS contract: jsdom applies no stylesheet, so read index.css directly (precedent recipientCss.test.ts).
const css = readFileSync(fileURLToPath(new URL('../../index.css', import.meta.url)), 'utf8')

/** Declarations of the first rule whose selector list contains `selector` (exact, comma-list aware). */
function decls(source: string, selector: string): string {
  const re = /([^{}]+)\{([^{}]*)\}/g
  for (const m of source.matchAll(re)) {
    const sels = m[1].replace(/\/\*[\s\S]*?\*\//g, '').split(',').map((s) => s.trim())
    if (sels.includes(selector)) return m[2]
  }
  throw new Error(`rule not found: ${selector}`)
}

describe('T-068-04-01 contributor page CSS contract', () => {
  it('the programmatically focused section draws no focus frame', () => {
    expect(decls(css, '.cp:focus-visible')).toContain('outline: none')
  })

  it('the no-frame rule comes after the global :focus-visible rule and out-ranks it', () => {
    expect(css.indexOf('.cp:focus-visible {')).toBeGreaterThan(css.indexOf('\n:focus-visible {'))
  })
})
