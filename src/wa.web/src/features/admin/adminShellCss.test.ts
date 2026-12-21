import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

// T-069-01-01 (AC-069-1.3) CSS contract: jsdom applies no layout, so read the stylesheet directly (precedent filesRowsCss.test.ts).
const css = readFileSync(fileURLToPath(new URL('../../index.css', import.meta.url)), 'utf8')

/** Declarations of the rule whose selector list contains `selector` (exact, comma-list aware). */
function decls(source: string, selector: string): string {
  const re = /([^{}]+)\{([^{}]*)\}/g
  for (const m of source.matchAll(re)) {
    const sels = m[1].replace(/\/\*[\s\S]*?\*\//g, '').split(',').map((s) => s.trim())
    if (sels.includes(selector)) return m[2]
  }
  throw new Error(`rule not found: ${selector}`)
}

describe('admin shell stacking CSS (T-069-01-01)', () => {
  it('AdminLayout_Wraps_SoNavStacksAboveContentWhenNarrow', () => {
    expect(decls(css, '.ad-layout')).toContain('flex-wrap: wrap')
  })

  it('AdminLayout_StretchesToFullWidth_SoNavDoesNotWrapAtDesktop', () => {
    const d = decls(css, '.ad-layout')
    expect(d).toContain('align-self: stretch')
    expect(d).toContain('width: 100%')
  })

  it('AdminHeadingsAndStatValues_UseDisplayHeadingSizeAndBold', () => {
    expect(decls(css, '.ad-h2')).toContain('font-size: var(--fs-h1)')
    expect(decls(css, '.ad-h2')).toContain('font-weight: 700')
    expect(decls(css, '.ad-card-value')).toContain('font-weight: 700')
  })

  it('AdminNav_IsFlexBasis200_NotFixedWidth', () => {
    const d = decls(css, '.ad-nav')
    expect(d).toContain('flex: 1 1 200px')
    expect(d).not.toContain('width: 200px')
  })

  it('AdminContent_GrowsFirst_AndMayShrink', () => {
    const d = decls(css, '.ad-content')
    expect(d).toContain('flex: 999 1 560px')
    expect(d).toContain('min-width: 0')
  })

  it('AdminTransfersSearch_FieldsShrink_NoOverflowAt390 (T-069-02-01)', () => {
    expect(decls(css, '.ad-search .field')).toContain('min-width: 0')
    expect(decls(css, '.ad-search .field')).toContain('flex: 0 1 auto')
    expect(decls(css, '.ad-search .ad-search-q')).toContain('flex: 1 1 260px')
    expect(decls(css, '.ad-search .ad-search-status')).toContain('flex: 0 1 116px')
    expect(decls(css, '.ad-search .ad-search-size')).toContain('flex: 0 1 150px')
    expect(decls(css, '.ad-transfers > .mf-h1')).toContain('margin-bottom: 32px')
    expect(decls(css, '.ad-search .input')).toContain('width: 100%')
  })

  it('AdminUsers_HeadingHintAndDialogCopy_Css (T-069-03-01)', () => {
    expect(decls(css, '.ad-users > .mf-h1')).toContain('margin-bottom: 32px')
    expect(decls(css, '.ad-users .ad-hint')).toContain('margin: 0 0 16px')
    expect(decls(css, '.ad-users .pf-modal-copy')).toContain('overflow-wrap: anywhere')
    expect(decls(css, '.ad-users .ad-row-action')).toContain('white-space: nowrap')
    expect(decls(css, '.ad-users .ad-scroll > .ad-table')).toContain('min-width: 760px')
  })

  it('AdminFlags_HeadingHintKeyAndEffect_Css (T-069-03-02)', () => {
    expect(decls(css, '.ad-flags > .mf-h1')).toContain('margin-bottom: 32px')
    expect(decls(css, '.ad-flags > .ad-hint')).toContain('margin: 0 0 16px')
    expect(decls(css, '.ad-flags .ad-flag-key')).toContain('overflow-wrap: anywhere')
    expect(decls(css, '.ad-flags .ad-table .input')).toContain('width: 100%')
    expect(decls(css, '.ad-flags .ad-row-action')).toContain('white-space: nowrap')
    expect(decls(css, '.ad-flags td.ad-flag-actions')).toContain('display: table-cell')
    expect(decls(css, '.ad-flags .ad-table caption')).toContain('text-align: left')
    expect(decls(css, '.ad-flags .ad-flag-switch')).toContain('min-height: 44px')
  })

  it('AdminSuppressionsErasures_Css (T-069-04-01)', () => {
    expect(decls(css, '.ad-suppressions > .mf-h1')).toContain('margin-bottom: 32px')
    expect(decls(css, '.ad-suppressions > .ad-hint')).toContain('margin: 0 0 16px')
    expect(decls(css, '.ad-erasures > .ad-hint')).toContain('margin: 0 0 16px')
    expect(decls(css, '.ad-suppressions .pf-modal-copy')).toContain('overflow-wrap: anywhere')
    expect(decls(css, '.ad-suppressions .ad-row-action')).toContain('white-space: nowrap')
    expect(decls(css, '.ad-suppressions td.ad-row-actions')).toContain('display: table-cell')
    expect(decls(css, '.ad-suppressions .ad-scroll > .ad-table')).toContain('min-width: 760px')
    expect(decls(css, '.ad-erasures .ad-scroll > .ad-table')).toContain('min-width: 760px')
    const head = decls(css, '.ad-erasures-head')
    expect(head).toContain('flex-wrap: wrap')
    expect(head).toContain('justify-content: space-between')
  })

  it('AdminScroll_ScrollsTableHorizontally', () => {
    expect(decls(css, '.ad-scroll')).toContain('overflow-x: auto')
  })

  it('AdminNavItem_MarksCurrentViaAriaCurrent', () => {
    expect(decls(css, ".ad-nav-item[aria-current='page']")).toContain('font-weight: 600')
  })
})
