import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'

/** T-061-01-01 (D-30): palette token values, on-accent contrast, scope parity and index.css usage. Reads CSS text (same pattern as adSlotCss.test.ts). */
const tokensCss = readFileSync(new URL('./tokens.css', import.meta.url), 'utf8')
const indexCss = readFileSync(new URL('../index.css', import.meta.url), 'utf8')

type Scope = Record<string, string>

function parseScopes(css: string): Record<'root' | 'dark' | 'light', Scope> {
  const source = css.replace(/\/\*[\s\S]*?\*\//g, '')
  const scopes: Record<string, Scope> = {}
  for (const match of source.matchAll(/^([^{}]+)\{([\s\S]*?)\}/gm)) {
    const tokens = Object.fromEntries([...match[2].matchAll(/(--[\w-]+)\s*:\s*([^;]+);/g)].map((m) => [m[1], m[2].trim()]))
    for (const selector of match[1].split(',')) {
      const sel = selector.trim()
      if (/html\[data-theme='dark'\]/.test(sel)) scopes.dark = tokens
      else if (/html\[data-theme='light'\]/.test(sel)) scopes.light = tokens
      else if (sel === ':root') scopes.root = tokens
    }
  }
  return scopes as Record<'root' | 'dark' | 'light', Scope>
}

function luminance(hex: string): number {
  const h = hex.replace('#', '')
  return [0, 1, 2]
    .map((i) => parseInt(h.slice(i * 2, i * 2 + 2), 16) / 255)
    .reduce((sum, v, i) => sum + [0.2126, 0.7152, 0.0722][i] * (v <= 0.04045 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4)), 0)
}

function contrast(a: string, b: string): number {
  const [lo, hi] = [luminance(a), luminance(b)].sort((x, y) => x - y)
  return (hi + 0.05) / (lo + 0.05)
}

const scopes = parseScopes(tokensCss)

describe('D-30 palette tokens (T-061-01-01)', () => {
  it('sets the D-30 accent and on-accent values (AC-061-1.2)', () => {
    expect(scopes.root['--accent'].toUpperCase()).toBe('#1F5FD6')
    expect(scopes.light['--accent'].toUpperCase()).toBe('#1F5FD6')
    expect(scopes.dark['--accent'].toUpperCase()).toBe('#8FB4FF')
    expect(scopes.root['--on-accent'].toUpperCase()).toBe('#FFFFFF')
    expect(scopes.light['--on-accent'].toUpperCase()).toBe('#FFFFFF')
    expect(scopes.dark['--on-accent'].toUpperCase()).toBe('#101418')
  })

  it('keeps on-accent text at >= 4.5:1 on accent in every scope (AC-061-1.1)', () => {
    for (const scope of ['root', 'light', 'dark'] as const) {
      expect(contrast(scopes[scope]['--on-accent'], scopes[scope]['--accent'])).toBeGreaterThanOrEqual(4.5)
    }
  })

  it('defines --on-accent in all three scopes with dark != light (EC-061-1.1)', () => {
    for (const scope of ['root', 'light', 'dark'] as const) expect(scopes[scope]['--on-accent']).toBeTruthy()
    expect(scopes.dark['--on-accent']).not.toBe(scopes.light['--on-accent'])
  })

  it('uses --on-accent, never white, for text on accent backgrounds in index.css (AC-061-1.2)', () => {
    let accentRules = 0
    for (const rule of indexCss.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
      const body = rule[2]
      if (!/background:\s*var\(--accent\)/.test(body)) continue
      accentRules++
      const color = body.match(/(?:^|[;\s])color:\s*([^;]+);/)
      if (color) expect(color[1].trim().split(/\s+/)[0]).toBe('var(--on-accent)')
      expect(body).not.toMatch(/#FFFFFF/i)
    }
    expect(accentRules).toBeGreaterThan(0)
  })
})
