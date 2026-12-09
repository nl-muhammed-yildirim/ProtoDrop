import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

// T-063-02-01 CSS contract: jsdom applies no stylesheet, so read recipient.css directly (precedent touchTargets.test.ts).
const css = readFileSync(fileURLToPath(new URL('./recipient.css', import.meta.url)), 'utf8')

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

function desktopBlock(source: string): string {
  return mediaBlock(source, '@media (min-width: 641px) {')
}

function phoneBlock(source: string): string {
  const open = source.indexOf('@media (max-width: 640px) {')
  if (open < 0) throw new Error('media block not found')
  let depth = 0
  for (let i = source.indexOf('{', open); i < source.length; i++) {
    if (source[i] === '{') depth++
    else if (source[i] === '}' && --depth === 0) return source.slice(open, i + 1)
  }
  throw new Error('unbalanced media block')
}

describe('T-063-02-01 recipient desktop CSS contract', () => {
  it('the programmatically focused section draws no focus frame', () => {
    expect(decls(css, '.rp-active:focus-visible')).toContain('outline: none')
  })

  it('EC-063-2.3: a collapsed ad slot is removed from the flex flow', () => {
    expect(decls(css, ".rp-active > .rp-ad[data-state='collapsed']")).toContain('display: none')
  })

  it('EC-063-2.2: long names wrap instead of truncating', () => {
    const name = decls(css, '.rp-name')
    expect(name).toContain('overflow-wrap: anywhere')
    expect(name).not.toContain('white-space: nowrap')
    expect(decls(css, '.rp-file')).toContain('min-width: 0')
  })

  it('the grid collapses to one column without overflow', () => {
    expect(decls(css, '.rp-grid')).toContain('minmax(min(380px, 100%), 1fr)')
  })

  it('rows do not clip the focus ring', () => {
    expect(decls(css, '.rp-row')).not.toContain('overflow: hidden')
  })

  it('the phone block pins exactly one fixed element: the download bar', () => {
    const phone = phoneBlock(css)
    expect(phone.match(/position: fixed/g)).toHaveLength(1)
    expect(decls(phone, '.rp-download-bar')).toContain('position: fixed')
  })
})

describe('T-063-03-01 phone CSS contract', () => {
  const phone = phoneBlock(css)

  it('EC-063-3.1: the bar is opaque, edge to edge, bottom-pinned and safe-area aware', () => {
    const bar = decls(phone, '.rp-download-bar')
    expect(bar).toContain('position: fixed')
    expect(bar).toContain('left: 0')
    expect(bar).toContain('right: 0')
    expect(bar).toContain('bottom: 0')
    expect(bar).toMatch(/z-index: \d+/)
    expect(bar).toContain('env(safe-area-inset-bottom, 0px)')
    expect(bar).toContain('background: var(--bg-elevated)')
    expect(bar).toContain('border-top')
  })

  it('AC-063-3.1: the page reserves the bar height plus the safe-area inset', () => {
    expect(decls(phone, '.rp-download-bar .rp-download-all')).toContain('min-height: 60px')
    expect(decls(phone, '.rp-download-single')).toContain('min-height: 60px')
    const section = decls(phone, '.rp.rp-active')
    const m = section.match(/calc\((\d+)px \+ env\(safe-area-inset-bottom, 0px\)\)/)
    expect(m).not.toBeNull()
    // bar = 1 border + 12 + 60 + 12 = 85 px, plus a 16 px gap.
    expect(Number(m?.[1])).toBeGreaterThanOrEqual(101)
  })

  it('D2: 16 px gutters and a flat, card-less file list', () => {
    expect(decls(phone, '.rp.rp-active')).toMatch(/padding: 24px 16px /)
    const files = decls(phone, '.rp-files')
    expect(files).toContain('padding: 0')
    expect(files).toContain('border: 0')
  })

  it('D7: rows stay on one line; AC-063-3.2: file buttons keep a 44 px target', () => {
    expect(decls(phone, '.rp-row')).toContain('flex-wrap: nowrap')
    const dl = decls(css, '.rp-download')
    expect(dl).toContain('min-height: 44px')
    expect(dl).toContain('min-width: 44px')
  })

  it('EC-063-3.2: the single-file bar button is hidden on desktop', () => {
    expect(decls(desktopBlock(css), '.rp-download-bar-single')).toContain('display: none')
  })
})

describe('T-063-04-01 state screens CSS', () => {
  it('D10: the gate and terminal screens are a bordered 32 px card', () => {
    const card = decls(css, '.rp.rp-gate')
    expect(card).toContain('padding: 32px')
    expect(card).toContain('border: 1px solid var(--border)')
    expect(card).toContain('background: var(--bg-elevated)')
  })

  it('D10: the phone block tightens the card padding (and replaces the pinned-bar reserve)', () => {
    expect(decls(phoneBlock(css), '.rp.rp-gate')).toContain('padding: 24px 16px')
  })

  it('D10: the password input takes its visuals from .input and only keeps layout', () => {
    const input = decls(css, '.rp-password-input')
    expect(input).toContain('padding-right: 52px')
    expect(input).not.toMatch(/background\s*:/)
    expect(input).not.toMatch(/(^|[\s;])border\s*:/)
  })

  it('T-063-04-01: the gate card centres its org row; the base .rp-org stays start-aligned for the active screen', () => {
    expect(decls(css, '.rp-gate .rp-org')).toContain('justify-content: center')
    expect(decls(css, '.rp-org')).not.toContain('justify-content')
  })
})
