import { readdirSync, readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

// T-070-01-01 (AC-070-1.3, UI-Reference §8): every stylesheet under src/ may declare transitions, animations and smooth
// scrolling only inside @media (prefers-reduced-motion: no-preference). Generalises the one-file check in sharedControls.test.ts.
const MOTION_PROP = /^(transition|animation)(-[a-z-]+)?$/
const SAFE = /^(none|0s|0ms)$/

/** Returns every motion declaration that is not inside a no-preference media block or a @keyframes rule. */
function unguardedMotion(css: string): string[] {
  const src = css.replace(/\/\*[\s\S]*?\*\//g, '')
  const stack: string[] = []
  const out: string[] = []
  let buf = ''
  const check = (decl: string) => {
    const i = decl.indexOf(':')
    if (i < 0) return
    const prop = decl.slice(0, i).trim().toLowerCase()
    const value = decl.slice(i + 1).trim().toLowerCase()
    if (stack.some((p) => p.startsWith('@keyframes') || /prefers-reduced-motion\s*:\s*no-preference/.test(p))) return
    if ((MOTION_PROP.test(prop) && !SAFE.test(value)) || (prop === 'scroll-behavior' && value === 'smooth')) out.push(`${stack.join(' > ')} { ${prop}: ${value} }`)
  }
  for (const ch of src) {
    if (ch === '{') { stack.push(buf.trim()); buf = '' }
    else if (ch === '}') { check(buf); stack.pop(); buf = '' }
    else if (ch === ';') { check(buf); buf = '' }
    else buf += ch
  }
  return out
}

const root = fileURLToPath(new URL('../', import.meta.url))
const files = (readdirSync(root, { recursive: true }) as string[]).filter((f) => f.endsWith('.css'))

describe('reduced motion (AC-070-1.3)', () => {
  it('finds the stylesheets', () => {
    expect(files.length).toBeGreaterThan(0)
  })

  it.each(files)('%s has no unguarded motion', (file) => {
    expect(unguardedMotion(readFileSync(`${root}${file}`, 'utf8')), file).toEqual([])
  })

  it('flags an unguarded transition', () => {
    expect(unguardedMotion('.a { transition: color 1s; }')).toHaveLength(1)
  })

  it('accepts a transition inside the no-preference media query', () => {
    expect(unguardedMotion('@media (prefers-reduced-motion: no-preference) { .a { transition: color 1s; } }')).toEqual([])
  })

  it('ignores declarations inside @keyframes', () => {
    expect(unguardedMotion('@keyframes k { from { opacity: 0 } to { animation-timing-function: ease } }')).toEqual([])
  })
})
