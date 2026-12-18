import { readdirSync, readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { describe, expect, it } from 'vitest'

// T-061-03-01 (US-061-03, FR-061-3): contract for the shared button / field / chip styles. Node built-ins only
// (precedent headingFont.test.ts).
const css = readFileSync(fileURLToPath(new URL('../index.css', import.meta.url)), 'utf8')

const MARKER = 'T-061-03-01 shared controls'
const markerAt = css.indexOf(MARKER)
const commentAt = css.lastIndexOf('/*', markerAt)
const before = css.slice(0, commentAt)
const shared = css.slice(commentAt)

const MAP = {
  primary: ['.ls-send-btn', '.ls-copy-btn', '.pf-save-btn', '.mf-new-btn', '.rs-error-retry'],
  secondary: ['.au-continue-btn'],
  quiet: ['.ls-copyonly-btn', '.au-ghost-btn', '.pf-modal-cancel'],
  danger: ['.pf-delete-btn', '.pf-modal-confirm'],
  label: ['.ls-recipients-label', '.ls-sender-label', '.au-label', '.pf-label'],
  help: ['.ls-recipients-helper', '.au-helper', '.cc-helper'],
  error: ['.ls-recipients-error', '.ls-sender-error', '.cp-field-error'],
  input: [
    '.au-input', '.pf-input', '.pf-theme-select', '.ls-sender-input', '.ls-password-input',
    '.ls-recipients-textarea', '.ls-note-textarea', '.cc-input', '.mf-search-input',
  ],
  textarea: ['.ls-recipients-textarea', '.ls-note-textarea', '.cc-textarea'],
  wrapper: ['.ls-sender'],
  chip: ['.mf-chip', '.ad-chip', '.cd-chip'],
  chipColor: [
    '.mf-chip-green', '.mf-chip-amber', '.mf-chip-gray', '.ad-chip-green', '.ad-chip-amber', '.ad-chip-gray',
    '.cd-chip-green', '.cd-chip-amber', '.cd-chip-gray', '.cd-chip-blue',
  ],
}
const SHARED = [
  '.btn', '.btn-primary', '.btn-secondary', '.btn-quiet', '.btn-danger', '.field', '.field-label', '.field-help',
  '.field-error', '.input', '.chip', '.chip-ok', '.chip-warn', '.chip-bad', '.chip-info', '.chip-off',
]
const BUTTONS = [...MAP.primary, ...MAP.secondary, ...MAP.quiet, ...MAP.danger]

interface Rule { sels: string[]; body: string }

/** Top-level rules (and rules inside @media, flattened) of a stylesheet slice, comments stripped. */
function rules(source: string): Rule[] {
  const noComments = source.replace(/\/\*[\s\S]*?\*\//g, '')
  return [...noComments.matchAll(/([^{}]+)\{([^{}]*)\}/g)].map((m) => ({
    sels: m[1].split(',').map((s) => s.replace(/\s+/g, ' ').trim()),
    body: m[2],
  }))
}

const sharedRules = rules(shared)
const find = (sels: string[]) => sharedRules.filter((r) => sels.every((s) => r.sels.includes(s)))

describe('T-061-03-01 shared controls CSS contract', () => {
  it('the shared block exists and is the last block of index.css', () => {
    expect(markerAt).toBeGreaterThan(0)
    expect(shared.indexOf(MARKER)).toBeLessThan(5)
  })

  describe('AC-061-3.1 buttons', () => {
    it('all variants share a 44 px base', () => {
      const base = find(['.btn', '.btn-secondary', '.btn-quiet', '.btn-danger', ...BUTTONS]).filter((r) => r.body.includes('min-height'))
      expect(base.length).toBe(1)
      expect(base[0].body).toContain('min-height: 44px')
    })

    it('every variant has rest, hover and disabled states for the shared and mapped classes', () => {
      const variants: [string[], string[]][] = [
        [['.btn', '.btn-primary', ...MAP.primary], ['background', 'color']],
        [['.btn-secondary', ...MAP.secondary], ['background', 'color']],
        [['.btn-quiet', ...MAP.quiet], ['background', 'color']],
        [['.btn-danger', ...MAP.danger], ['background', 'color']],
      ]
      for (const [classes, props] of variants) {
        const rest = find(classes).filter((r) => props.every((p) => new RegExp(`(^|[\\s;])${p}:`).test(r.body)))
        expect(rest.length, `rest ${classes[0]}`).toBeGreaterThan(0)
        expect(find(classes.map((c) => `${c}:hover:not(:disabled)`)).length, `hover ${classes[0]}`).toBeGreaterThan(0)
      }
      const disabled = find(['.btn', '.btn-primary', '.btn-secondary', '.btn-quiet', '.btn-danger', ...BUTTONS].map((c) => `${c}:disabled`))
      expect(disabled.length).toBeGreaterThan(0)
      expect(disabled[0].body).toContain('opacity: 0.55')
    })

    it('no rule in the block sets outline; the global :focus-visible ring is the focus state', () => {
      for (const r of sharedRules) expect(r.body).not.toContain('outline')
      const focus = rules(css).find((r) => r.sels.includes(':focus-visible'))
      expect(focus?.body).toContain('outline: 2px solid var(--accent)')
    })

    it('single source: no earlier rule re-declares the visual style of a mapped class', () => {
      const mapped = new Set([...BUTTONS, ...MAP.input, ...MAP.chip, ...MAP.label, ...MAP.help, ...MAP.error])
      // Strip @media blocks (the T-017-03 phone block is asserted by touchTargets.test.ts).
      let flat = before.replace(/\/\*[\s\S]*?\*\//g, '')
      for (;;) {
        const at = flat.indexOf('@media')
        if (at < 0) break
        const open = flat.indexOf('{', at)
        let depth = 0
        let end = open
        for (; end < flat.length; end++) {
          if (flat[end] === '{') depth++
          else if (flat[end] === '}' && --depth === 0) break
        }
        flat = flat.slice(0, at) + flat.slice(end + 1)
      }
      const visual = /(^|[\s;])(background|color|border|border-radius|padding|font-size)\s*:/
      for (const r of rules(flat)) {
        for (const sel of r.sels) {
          const cls = sel.replace(/:(hover|disabled|not\(:disabled\))/g, '')
          if (mapped.has(cls)) expect(r.body, sel).not.toMatch(visual)
        }
      }
    })
  })

  describe('AC-061-3.2 fields', () => {
    it('label, help, error and input groups contain their mapped classes', () => {
      expect(find(['.field-label', ...MAP.label]).length).toBe(1)
      expect(find(['.field-help', ...MAP.help]).length).toBe(1)
      expect(find(['.field-error', ...MAP.error]).length).toBe(1)
      expect(find(['.field', ...MAP.wrapper]).length).toBe(1)
      expect(find(['.input', ...MAP.input]).length).toBeGreaterThan(0)
      expect(find(['.ls-recipients-textarea', '.ls-note-textarea', '.cc-textarea']).length).toBeGreaterThan(0)
    })

    it('inputs use the 44 px height and the 16 px body font', () => {
      const input = find(['.input', ...MAP.input])[0]
      expect(input.body).toContain('font-size: var(--fs-body)')
      expect(input.body).toContain('min-height: 44px')
    })

    it('an invalid input gets the danger border', () => {
      const invalid = find(['.input', ...MAP.input].map((c) => `${c}[aria-invalid='true']`))
      expect(invalid.length).toBeGreaterThan(0)
      expect(invalid[0].body).toContain('border-color: var(--danger)')
    })
  })

  describe('AC-061-3.3 chips', () => {
    it('base and color groups exist and every color is a token', () => {
      expect(find(['.chip', ...MAP.chip]).length).toBeGreaterThan(0)
      for (const v of ['ok', 'warn', 'bad', 'info', 'off']) {
        const group = find([`.chip-${v}`])
        expect(group.length, v).toBe(1)
        expect(group[0].body).toMatch(/color: var\(--[a-z-]+\)/)
      }
      for (const cls of MAP.chipColor) expect(find([cls]).length, cls).toBe(1)
    })

    it('no chip is rendered without text (self-closing chip element)', () => {
      const dir = fileURLToPath(new URL('../features/', import.meta.url))
      const files = (readdirSync(dir, { recursive: true }) as string[]).filter((f) => f.endsWith('.tsx') && !f.endsWith('.test.tsx'))
      expect(files.length).toBeGreaterThan(0)
      for (const f of files) {
        const src = readFileSync(`${dir}${f}`, 'utf8')
        expect(src, f).not.toMatch(/<[a-z]+[^<>]*className=[^<>]*\b(mf|ad|cd)-chip\b[^<>]*\/>/)
      }
    })
  })

  describe('EC-061-3.2 motion', () => {
    it('transitions exist only inside prefers-reduced-motion: no-preference', () => {
      const media = shared.indexOf('@media (prefers-reduced-motion: no-preference)')
      expect(media).toBeGreaterThan(0)
      const outside = shared.slice(0, media)
      expect(outside).not.toContain('transition')
      expect(shared.slice(media)).toContain('transition')
    })
  })

  describe('EC-061-3.3 scope', () => {
    it('every class in the block is a shared class or in the map', () => {
      const allowed = new Set<string>([...SHARED, ...Object.values(MAP).flat()])
      const classes = new Set<string>()
      for (const r of sharedRules) {
        for (const sel of r.sels) for (const m of sel.matchAll(/\.[a-z][\w-]*/g)) classes.add(m[0])
      }
      for (const cls of classes) expect(allowed.has(cls), cls).toBe(true)
    })
  })

  describe('review round 1 overrides', () => {
    const all = rules(css)
    const body = (sel: string) => all.find((r) => r.sels.includes(sel))?.body ?? ''

    it('admin destructive row actions stay danger red despite the shared quiet colour', () => {
      expect(body('.au-ghost-btn.ad-danger')).toContain('color: var(--danger)')
    })

    it('collection row buttons keep their compact padding', () => {
      expect(body('.cd-actions-row .cd-action')).toContain('padding: 0 14px')
      expect(body('.cd-actions-row .cd-zip')).toContain('padding: 0 14px')
    })

    it('.pf-label stays a block element', () => {
      expect(body('.pf-label')).toContain('display: block')
    })
  })
})
