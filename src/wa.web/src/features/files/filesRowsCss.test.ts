import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

// T-065-01-01 (AC-065-1.3) CSS contract: jsdom applies no media queries, so read the stylesheet directly (precedent touchTargets.test.ts).
const css = readFileSync(fileURLToPath(new URL('../../index.css', import.meta.url)), 'utf8')

function mediaBlock(source: string, marker: string, query: string): string {
  const at = source.indexOf(marker)
  if (at < 0) throw new Error(`marker not found: ${marker}`)
  const open = source.indexOf(`@media (${query}) {`, at)
  if (open < 0) throw new Error('media block not found')
  let depth = 0
  for (let i = source.indexOf('{', open); i < source.length; i++) {
    if (source[i] === '{') depth++
    else if (source[i] === '}' && --depth === 0) return source.slice(open, i + 1)
  }
  throw new Error('unbalanced media block')
}

/** Declarations of the rule whose selector list contains `selector` (exact, comma-list aware). */
function decls(source: string, selector: string): string {
  const re = /([^{}]+)\{([^{}]*)\}/g
  for (const m of source.matchAll(re)) {
    const sels = m[1].replace(/\/\*[\s\S]*?\*\//g, '').split(',').map((s) => s.trim())
    if (sels.includes(selector)) return m[2]
  }
  throw new Error(`rule not found: ${selector}`)
}

const wide = mediaBlock(css, 'T-065-01-01 (US-065-01', 'min-width: 1000px')
const phone = mediaBlock(css, 'T-017-03 (FR-017-4/5', 'max-width: 640px')

describe('T-065-01-01 My Files row columns (AC-065-1.3)', () => {
  it('at >= 1000 px the life, status and actions columns have fixed widths and the name column flexes', () => {
    expect(decls(wide, '.mf-main')).toMatch(/flex:\s*1 1 0/)
    expect(decls(wide, '.mf-life')).toContain('flex: 0 0 160px')
    expect(decls(wide, '.mf-status')).toContain('flex: 0 0 180px')
    expect(decls(wide, '.mf-actions')).toContain('flex: 0 0 400px')
    expect(decls(wide, '.mf-actions')).toContain('justify-content: flex-end')
  })

  it('rows wrap and the name column can shrink without overflowing', () => {
    expect(decls(css, '.mf-row')).toContain('flex-wrap: wrap')
    expect(decls(css, '.mf-main')).toContain('min-width: 0')
    expect(decls(css, '.mf-name')).toContain('text-overflow: ellipsis')
    expect(decls(css, '.mf-name')).toContain('overflow: hidden')
    expect(decls(css, '.mf-meta')).toContain('overflow-wrap: anywhere')
  })

  it('the page container is definite-width so a long file name cannot widen it past the viewport', () => {
    expect(decls(css, '.mf')).toContain('width: 100%')
    expect(decls(css, '.mf')).toContain('box-sizing: border-box')
    expect(decls(css, '.mf')).toContain('max-width: 1136px')
  })

  it('at <= 640 px the name column takes the full row so the rest stacks below it', () => {
    expect(decls(phone, '.mf-main')).toContain('flex-basis: 100%')
  })
})

describe('T-065-02-01 toolbar and empty-state CSS (US-065-02)', () => {
  it('the toolbar, pills and empty sheet wrap and can shrink', () => {
    expect(decls(css, '.mf-toolbar')).toContain('flex-wrap: wrap')
    expect(decls(css, '.mf-pills')).toContain('flex-wrap: wrap')
    expect(decls(css, '.mf-search')).toContain('min-width: 0')
    expect(decls(css, '.mf-empty')).toContain('flex-wrap: wrap')
    expect(decls(css, '.mf-empty-copy')).toContain('min-width: 0')
  })

  it('a long no-match query wraps instead of overflowing', () => {
    expect(decls(css, '.mf-empty-text')).toContain('overflow-wrap: anywhere')
  })

  it('at <= 640 px the search takes its own full-width row', () => {
    expect(decls(phone, '.mf-search')).toContain('flex-basis: 100%')
  })

  it('review r1: pills use the page font, the empty heading uses --fs-h1, the native search cancel is hidden', () => {
    expect(decls(css, '.mf-pill')).toContain('font-family: inherit')
    expect(decls(css, '.mf-empty-heading')).toContain('font-size: var(--fs-h1)')
    expect(decls(css, '.mf-empty-heading')).toContain('overflow-wrap: anywhere')
    expect(decls(css, '.mf-search-input::-webkit-search-cancel-button')).toContain('display: none')
  })
})

describe('T-065-03-01 downloads panel and delete dialog CSS (US-065-03)', () => {
  it('the panel row takes its own full line inside the row and can shrink', () => {
    expect(decls(css, '.mf-dl-row')).toContain('flex: 1 1 100%')
    expect(decls(css, '.mf-dl-row')).toContain('min-width: 0')
  })

  it('review r1: at >= 1000 px the panel still takes its own line (wrapping flex row, no wide-media override)', () => {
    expect(decls(css, '.mf-row')).toContain('flex-wrap: wrap')
    expect(decls(css, '.mf-dl-row')).toContain('flex: 1 1 100%')
    expect(wide).not.toContain('.mf-dl-row')
  })

  it('the Free view wraps so the plans link drops under the copy on a phone', () => {
    expect(decls(css, '.mf-dl-pro')).toContain('flex-wrap: wrap')
    expect(decls(css, '.mf-dl-pro-copy')).toContain('min-width: 0')
  })

  it('the delete dialog is a sheet with side gutters, tighter padding on a phone', () => {
    expect(decls(css, '.mf-delete')).toContain('width: calc(100% - 32px)')
    expect(decls(phone, '.mf-delete')).toContain('padding: 24px')
  })
})

describe('T-065-04-01 collections and storage CSS (US-065-04)', () => {
  it('the collections header row wraps and its heading can shrink', () => {
    expect(decls(css, '.mf-collections-head')).toContain('flex-wrap: wrap')
    expect(decls(css, '.mf-collections-heading')).toContain('min-width: 0')
  })

  it('the storage line wraps at the 44 px floor and the plan link is a 44 px target', () => {
    expect(decls(css, '.mf-storage')).toContain('flex-wrap: wrap')
    expect(decls(css, '.mf-storage')).toContain('min-height: 44px')
    expect(decls(css, '.mf-storage-link')).toContain('min-height: 44px')
  })
})
