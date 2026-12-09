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

  it('the phone Download all bar is untouched', () => {
    expect(decls(phoneBlock(css), '.rp-download-all')).toContain('position: fixed')
  })
})
