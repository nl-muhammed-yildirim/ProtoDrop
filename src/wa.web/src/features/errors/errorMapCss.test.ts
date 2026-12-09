import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

// T-063-04-02 CSS contract: jsdom applies no stylesheet, so read errorMap.css directly (precedent recipientCss.test.ts).
const css = readFileSync(fileURLToPath(new URL('./errorMap.css', import.meta.url)), 'utf8')

/** Declarations of the first rule whose selector list contains `selector` (exact, comma-list aware). */
function decls(source: string, selector: string): string {
  const re = /([^{}]+)\{([^{}]*)\}/g
  for (const m of source.matchAll(re)) {
    const sels = m[1].replace(/\/\*[\s\S]*?\*\//g, '').split(',').map((s) => s.trim())
    if (sels.includes(selector)) return m[2]
  }
  throw new Error(`rule not found: ${selector}`)
}

function mediaBlock(source: string, header: string): string {
  const open = source.indexOf(header)
  if (open < 0) throw new Error('media block not found')
  let depth = 0
  for (let i = source.indexOf('{', open); i < source.length; i++) {
    if (source[i] === '{') depth++
    else if (source[i] === '}' && --depth === 0) return source.slice(open, i + 1)
  }
  throw new Error('unbalanced media block')
}

describe('T-063-04-02 error screen CSS contract', () => {
  it('.es-card is the bordered card from the recipient recipe', () => {
    const card = decls(css, '.es-card')
    expect(card).toContain('padding: 32px')
    expect(card).toContain('border: 1px solid var(--border)')
    expect(card).toContain('max-width: 560px')
    expect(card).toContain('box-sizing: border-box')
  })

  it('the phone block shrinks the card padding', () => {
    const phone = mediaBlock(css, '@media (max-width: 640px) {')
    expect(decls(phone, '.es-card')).toContain('padding: 24px 16px')
    expect(decls(phone, '.es')).toContain('padding: 24px 16px')
  })

  it('.es-sub replaces .es-hint', () => {
    expect(decls(css, '.es-sub')).toContain('overflow-wrap: anywhere')
    expect(css).not.toContain('.es-hint')
  })
})

describe('T-063-04-02 fix: no forced vertical scroll', () => {
  it('.es fills its flex parent instead of forcing 100vh under the header', () => {
    const es = decls(css, '.es')
    expect(es).not.toContain('100vh')
    expect(es).toContain('flex: 1 1 auto')
  })
})
