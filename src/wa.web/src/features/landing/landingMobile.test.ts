import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

// T-017-01 CSS contract: jsdom applies no media queries, so read index.css directly (precedent recipientRoute.test.ts).
const css = readFileSync(fileURLToPath(new URL('../../index.css', import.meta.url)), 'utf8')

function mediaBlock(source: string, marker: string): string {
  const at = source.indexOf(marker)
  if (at < 0) throw new Error(`marker not found: ${marker}`)
  const open = source.indexOf('@media (max-width: 640px) {', at)
  if (open < 0) throw new Error('media block not found')
  let depth = 0
  for (let i = source.indexOf('{', open); i < source.length; i++) {
    if (source[i] === '{') depth++
    else if (source[i] === '}' && --depth === 0) return source.slice(open, i + 1)
  }
  throw new Error('unbalanced media block')
}

function rule(source: string, selector: string): string {
  const at = source.indexOf(`  ${selector} {`)
  if (at < 0) throw new Error(`rule not found: ${selector}`)
  return source.slice(source.indexOf('{', at) + 1, source.indexOf('}', at))
}

const block = mediaBlock(css, 'T-017-01')

describe('T-017-01 mobile upload surface CSS contract', () => {
  it('the pinned send bar is gone: Send lives in the details form (T-064-05-02)', () => {
    expect(css).not.toContain('.sl-footer')
    expect(css).not.toContain('.sl-send-wrap')
  })

  it('.lf is two columns from 1000px with a 40px gap, one column below (spec 5.4)', () => {
    const at = css.indexOf('@media (min-width: 1000px) {\n  .lf:not(.lf-empty)')
    expect(at).toBeGreaterThan(-1)
    const rest = css.slice(at, css.indexOf('}\n}', at))
    expect(rest).toContain('display: grid')
    expect(rest).toContain('grid-template-columns: minmax(0, 1fr) minmax(0, 1fr)')
    expect(rest).toContain('gap: 40px')
    const base = /\n\.lf \{([^}]*)\}/.exec(css)?.[1] ?? ''
    expect(base).toContain('flex-direction: column')
  })

  it('the landing buttons are full width on phones (spec 5.4)', () => {
    const flow = mediaBlock(css, 'T-064-05-02')
    expect(rule(flow, '.lf-sheet .ls-actions,\n  .lf-panel-actions')).toContain('flex-direction: column')
  })

  it('.dz drops the tall drag target on phones (FR-017-2)', () => {
    expect(rule(block, '.dz')).toContain('min-height: auto')
  })

  it('row actions stay >= 44px tap targets (FR-017-4)', () => {
    expect(rule(block, '.sl-retry')).toContain('min-height: 44px')
    const base = css.slice(0, css.indexOf('T-017-01'))
    const remove = /\.sl-remove\s*\{([^}]*)\}/.exec(base)?.[1] ?? ''
    expect(remove).toContain('min-width: 44px')
    expect(remove).toContain('min-height: 44px')
  })

  it('.sl-name keeps ellipsis truncation', () => {
    const name = /\.sl-name\s*\{([^}]*)\}/.exec(css)?.[1] ?? ''
    expect(name).toContain('text-overflow: ellipsis')
  })
})

describe('T-062-01-01 landing drop zone CSS contract', () => {
  // Owner design change (7470a2c / ffef326, confirmed 2026-12-11): the landing drop zone sizes to its content
  // with fluid padding and margin instead of filling the first screen.
  it('.dz.dz-landing sizes to its content with fluid padding (EC-062-1.3)', () => {
    const at = css.indexOf('.dz.dz-landing {')
    expect(at).toBeGreaterThanOrEqual(0)
    const block = css.slice(at, css.indexOf('}', at))
    expect(block).toContain('min-height: auto')
    expect(block).toContain('padding: clamp(24px, 5vw, 64px)')
  })
})

describe('T-062-02-01 landing bands CSS contract', () => {
  it('bands are full width and grids have no fixed column minimum (no overflow at 390 px)', () => {
    const band = css.slice(css.indexOf('.lp-band {'), css.indexOf('}', css.indexOf('.lp-band {')))
    expect(band).toContain('width: 100%')
    for (const sel of ['.lp-g3 {', '.lp-wrap.lp-g2 {']) {
      const at = css.indexOf(sel)
      expect(at, sel).toBeGreaterThanOrEqual(0)
      expect(css.slice(at, css.indexOf('}', at)), sel).toMatch(/minmax\(min\(/)
    }
  })
})

describe('T-062-04-01 Collect band CSS contract', () => {
  it('.lp-collect uses the fg token as background and no hex literal', () => {
    const at = css.indexOf('.lp-collect {')
    expect(at).toBeGreaterThanOrEqual(0)
    const block = css.slice(at, css.indexOf('}', at))
    expect(block).toContain('background: var(--fg)')
    expect(block).not.toContain('#')
  })

  it('.lp-cta keeps a 48 px target', () => {
    const at = css.indexOf('.lp-cta {')
    expect(at).toBeGreaterThanOrEqual(0)
    expect(css.slice(at, css.indexOf('}', at))).toContain('min-height: 48px')
  })
})

describe('T-062-05-01 FAQ band CSS contract', () => {
  it('.lp-faq separates itself with the border token and no hex literal', () => {
    const at = css.indexOf('.lp-faq {')
    expect(at).toBeGreaterThanOrEqual(0)
    const block = css.slice(at, css.indexOf('}', at))
    expect(block).toContain('var(--border)')
    expect(block).not.toContain('#')
  })
})

describe('T-062-05-02 site footer CSS contract', () => {
  it('.sf wraps, uses the border token and no hex literal', () => {
    const at = css.indexOf('.sf {')
    expect(at).toBeGreaterThanOrEqual(0)
    const block = css.slice(at, css.indexOf('}', at))
    expect(block).toContain('var(--border)')
    expect(block).toContain('flex-wrap: wrap')
    expect(block).not.toContain('#')
  })

  it('.sf-select never exceeds its container', () => {
    const at = css.indexOf('.sf-select {')
    expect(at).toBeGreaterThanOrEqual(0)
    expect(css.slice(at, css.indexOf('}', at))).toContain('max-width: 100%')
  })
})
