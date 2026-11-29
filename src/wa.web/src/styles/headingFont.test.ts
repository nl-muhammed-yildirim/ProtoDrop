import { existsSync, readdirSync, readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

// T-061-02-01 (US-061-02): contract for the self-hosted heading font. Node built-ins only (precedent securityHeaders.test.ts).
const path = (rel: string) => fileURLToPath(new URL(rel, import.meta.url))
const read = (rel: string) => readFileSync(path(rel), 'utf8')

const css = read('../index.css')
const indexHtml = read('../../index.html')
const fontsDir = path('../../public/fonts/')

const FAMILY = 'Schibsted Grotesk'

/** Returns every top-level `selector { body }` rule (and `@font-face`) of a flat stylesheet. */
function rules(source: string): { selector: string; body: string }[] {
  const noComments = source.replace(/\/\*[\s\S]*?\*\//g, '')
  return [...noComments.matchAll(/([^{}]+)\{([^{}]*)\}/g)].map((m) => ({
    selector: m[1].replace(/\s+/g, ' ').trim(),
    body: m[2],
  }))
}

const allRules = rules(css)
const fontFaces = allRules.filter((r) => r.selector === '@font-face' && r.body.includes(`"${FAMILY}"`))
const headingRule = allRules.find((r) => r.selector === 'h1, h2, h3')
const bodyRule = allRules.find((r) => r.selector === 'body')
const declaration = (body: string, prop: string) =>
  body.match(new RegExp(`(?:^|[\\s;])${prop}\\s*:\\s*([^;]+);`))?.[1].trim() ?? ''

function cssFiles(dir: string): string[] {
  return (readdirSync(dir, { recursive: true }) as string[])
    .filter((f) => f.endsWith('.css'))
    .map((f) => `${dir}${f}`)
}

describe('heading font (T-061-02-01, US-061-02)', () => {
  it('AC-061-2.1: headings use the self-hosted face, body keeps the system stack', () => {
    expect(headingRule).toBeDefined()
    expect(declaration(headingRule!.body, 'font-family').startsWith(`"${FAMILY}"`)).toBe(true)
    const bodyFamily = declaration(bodyRule!.body, 'font-family')
    expect(bodyFamily.startsWith('-apple-system')).toBe(true)
    expect(bodyFamily).not.toContain('Schibsted')
    expect(fontFaces.length).toBeGreaterThan(0)
    for (const face of fontFaces) {
      const src = declaration(face.body, 'src')
      const m = src.match(/^url\("(\/fonts\/[^"]+\.woff2)"\) format\("woff2"\)$/)
      expect(m, src).not.toBeNull()
      expect(existsSync(`${fontsDir}${m![1].replace('/fonts/', '')}`)).toBe(true)
    }
  })

  it('AC-061-2.2: no font request leaves the origin', () => {
    const sources = [...cssFiles(path('../')).map((f) => readFileSync(f, 'utf8')), indexHtml]
    for (const source of sources) {
      for (const m of source.matchAll(/url\(\s*["']?([^"')]+)/g)) {
        expect(m[1]).not.toMatch(/^(https?:|\/\/)/i)
      }
      expect(source).not.toMatch(/@import\s+(url\(\s*)?["']?(https?:|\/\/)/i)
      expect(source).not.toMatch(/fonts\.googleapis|fonts\.gstatic|fontsource|jsdelivr/i)
    }
  })

  it('AC-061-2.3: text stays visible before the font loads (swap + fallback)', () => {
    for (const face of fontFaces) expect(declaration(face.body, 'font-display')).toBe('swap')
    const families = declaration(headingRule!.body, 'font-family').split(',').map((f) => f.trim())
    expect(families[0]).toBe(`"${FAMILY}"`)
    expect(families.length).toBeGreaterThan(1)
    expect(families).toContain('sans-serif')
  })

  it('AC-061-2.4: Turkish and German characters are covered by the unicode-range of the face', () => {
    const ranges: [number, number][] = []
    for (const face of fontFaces) {
      for (const part of declaration(face.body, 'unicode-range').split(',')) {
        const [a, b] = part.trim().replace(/^U\+/i, '').split('-')
        ranges.push([parseInt(a, 16), parseInt(b ?? a, 16)])
      }
    }
    for (const ch of [...'ÄÖÜäöüßÇçĞğİıŞşÖöÜü']) {
      const cp = ch.codePointAt(0)!
      expect(
        ranges.some(([lo, hi]) => cp >= lo && cp <= hi),
        `U+${cp.toString(16)} ${ch}`,
      ).toBe(true)
    }
  })

  it('EC-061-2.1: the OFL licence ships next to the font files', () => {
    const licence = readFileSync(`${fontsDir}OFL.txt`, 'utf8')
    expect(licence).toMatch(/SIL OPEN FONT LICENSE/i)
    expect(licence).toContain('Schibsted')
  })

  it('EC-061-2.2: exactly two woff2 subsets of one family, valid signature (TA-8.4 one webfont)', () => {
    const woff2 = readdirSync(fontsDir).filter((f) => f.endsWith('.woff2')).sort()
    expect(woff2).toEqual(['schibsted-grotesk-latin-ext.woff2', 'schibsted-grotesk-latin.woff2'])
    for (const f of woff2) {
      const bytes = readFileSync(`${fontsDir}${f}`)
      expect(bytes.length).toBeGreaterThan(0)
      expect(bytes.subarray(0, 4).toString('latin1')).toBe('wOF2')
    }
  })
})
