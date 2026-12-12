import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

// T-028-03 review r1 (finding 5): jsdom applies no CSS, so read the stylesheet directly (precedent filesRowsCss.test.ts).
const css = readFileSync(fileURLToPath(new URL('../../index.css', import.meta.url)), 'utf8')

describe('re-open date input in the dark theme', () => {
  it("sets color-scheme: dark on date .cc-input under the dark theme scope (system dark resolves to data-theme='dark')", () => {
    expect(css).toMatch(/html\[data-theme='dark'\] \.cc-input\[type='date'\]\s*\{\s*color-scheme:\s*dark;\s*\}/)
  })

  it('leaves light unchanged: no color-scheme rule outside the dark scope', () => {
    const rules = [...css.replace(/\/\*[\s\S]*?\*\//g, '').matchAll(/([^{}]+)\{[^{}]*color-scheme[^{}]*\}/g)].map((m) => m[1].trim())
    expect(rules).toEqual(["html[data-theme='dark'] .cc-input[type='date']"])
  })
})
