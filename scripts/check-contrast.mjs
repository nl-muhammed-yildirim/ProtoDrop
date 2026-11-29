#!/usr/bin/env node
/**
 * T-016-06 (F-TRF-016, FR-016-4 / AC-016-4) + T-061-01-02 (F-UXR-002, AC-061-1.1): contrast CI check.
 *
 * Parses src/wa.web/src/styles/tokens.css (:root light default + html[data-theme='dark']) and computes the
 * WCAG 2.x relative-luminance contrast ratio for every text-on-background token pair in BOTH themes:
 *   - GATE tier (4.5:1 both themes, no exceptions): --fg, --fg-muted, --accent, --danger, --success, --warning on --bg and
 *     --bg-subtle, plus the button-text pairs --on-accent on --accent / --accent-hover and --on-danger on --danger.
 *     A gated token missing from a theme fails the gate (never skipped).
 *   - REPORT tier: --fg-faint only (placeholders/disabled per F-TRF-016 UI notes) — printed with OK / AA-large(<4.5) / FAIL flags.
 * Modes: no argument = check tokens.css (exit 0 pass, 1 listing every gated failure); `selftest` = prove that planted bad
 * values are caught and the real tokens.css passes (same shape as check-telemetry-pii.mjs); anything else exits 2.
 */

import { readFileSync } from 'node:fs'
import process from 'node:process'

const TOKENS_CSS = new URL('../src/wa.web/src/styles/tokens.css', import.meta.url)

/** GATE tier (FR-016-4, AC-061-1.1): must be >= 4.5:1 in BOTH themes or CI fails before merge. */
const GATED_PAIRS = [
  ['--fg', '--bg'],
  ['--fg', '--bg-subtle'],
  ['--fg-muted', '--bg'],
  ['--fg-muted', '--bg-subtle'],
  ['--accent', '--bg'],
  ['--accent', '--bg-subtle'],
  ['--danger', '--bg'],
  ['--danger', '--bg-subtle'],
  ['--success', '--bg'],
  ['--success', '--bg-subtle'],
  ['--warning', '--bg'],
  ['--warning', '--bg-subtle'],
  ['--on-accent', '--accent'],
  ['--on-accent', '--accent-hover'],
  ['--on-danger', '--danger'],
]

/** REPORT tier: weakest token, placeholder/disabled text only — printed with flags, never fails CI by itself. */
const REPORT_PAIRS = [
  ['--fg-faint', '--bg'],
  ['--fg-faint', '--bg-subtle'],
]

/** [theme label, scope key from parseScopes] — ':root' is the light default. */
const THEME_SCOPES = [
  ['light', 'root'],
  ['dark', 'dark'],
]

/** WCAG 2.x relative luminance from a #RRGGBB hex string. */
function relLuminance(hex) {
  const h = hex.replace('#', '')
  return [0, 1, 2].map((i) => parseInt(h.slice(i * 2, i * 2 + 2), 16) / 255).reduce(
    (sum, v, i) => {
      const c = v <= 0.04045 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4)
      return sum + [0.2126, 0.7152, 0.0722][i] * c
    },
    0,
  )
}

/** WCAG contrast ratio (fg on bg), always >= 1. */
function contrast(fgHex, bgHex) {
  const l = [relLuminance(fgHex), relLuminance(bgHex)].sort((a, b) => a - b)
  return (l[1] + 0.05) / (l[0] + 0.05)
}

/**
 * Extracts { tokenName: value } for each scope in tokens.css — same approach as check-theme-tokens.mjs's parseScopes():
 * strip block comments first (tokens.css carries per-token notes in them), then read the top-level rule blocks whose
 * selector list contains ':root' or "html[data-theme='dark']" / "html[data-theme='light']".
 */
function parseScopes(css) {
  const source = css.replace(/\/\*[\s\S]*?\*\//g, '')
  const scopes = {}
  for (const match of source.matchAll(/^([^{}]+)\{([\s\S]*?)\}/gm)) {
    const selectorList = match[1].trim()
    const declarations = match[2]
    const tokens = Object.fromEntries(
      [...declarations.matchAll(/(--[\w-]+)\s*:\s*([^;]+);/g)].map((m) => [m[1], m[2].trim()]),
    )
    if (Object.keys(tokens).length === 0) continue // non-token blocks never land here — this file is colors only
    for (const selector of selectorList.split(',')) {
      const sel = selector.trim()
      let scopeName = null
      if (/html\[data-theme='dark'\]/.test(sel)) scopeName = 'dark'
      else if (/html\[data-theme='light'\]/.test(sel)) scopeName = 'light'
      else if (sel === ':root') scopeName = 'root' // the plain :root block is the light default
      if (scopeName) scopes[scopeName] = tokens
    }
  }
  return scopes
}

/**
 * Evaluates every gated and report pair in both themes. Pure: takes parsed scopes, returns failures (gate breaks, missing
 * tokens/blocks) and rows (every ratio) for printing.
 */
function evaluate(scopes) {
  const failures = []
  const rows = []
  for (const [theme, scopeName] of THEME_SCOPES) {
    const scope = scopes[scopeName]
    if (!scope) {
      failures.push(`missing entire ${scopeName === 'root' ? ':root' : "html[data-theme='dark']"} block in tokens.css`)
      continue
    }
    for (const [tier, pairs] of [['gate', GATED_PAIRS], ['report', REPORT_PAIRS]]) {
      for (const [fgToken, bgToken] of pairs) {
        const fg = scope[fgToken]
        const bg = scope[bgToken]
        if (!fg || !bg) {
          if (tier === 'gate') failures.push(`${theme}: ${!fg ? fgToken : bgToken} missing (gated pair ${fgToken} on ${bgToken})`)
          continue
        }
        const ratio = contrast(fg, bg)
        rows.push({ theme, tier, fgToken, bgToken, ratio })
        if (tier === 'gate' && ratio < 4.5) failures.push(`${theme}: ${fgToken} on ${bgToken} is ${ratio.toFixed(2)}:1 (< 4.5:1 gate)`)
      }
    }
  }
  return { failures, rows }
}

function runCheck() {
  const scopes = parseScopes(readFileSync(TOKENS_CSS, 'utf8'))
  const { failures, rows } = evaluate(scopes)
  console.log('Contrast check (T-016-06 / T-061-01-02, FR-016-4 / AC-061-1.1):')
  for (const [theme] of THEME_SCOPES) {
    console.log(`\n${theme === 'light' ? ':root (light default)' : "html[data-theme='dark']"} - GATE tier (>= 4.5:1 required, CI fails below):`)
    for (const r of rows.filter((x) => x.theme === theme && x.tier === 'gate')) {
      console.log(`  ${r.fgToken.padEnd(12)} on ${r.bgToken.padEnd(12)} ${r.ratio.toFixed(2).padStart(6)}:1  ${r.ratio >= 4.5 ? 'OK' : 'FAIL'}`)
    }
    console.log('REPORT tier (placeholder/disabled, not gated):')
    for (const r of rows.filter((x) => x.theme === theme && x.tier === 'report')) {
      const flag = r.ratio >= 4.5 ? 'OK' : r.ratio >= 3.0 ? 'AA-large(<4.5)' : 'FAIL'
      console.log(`  ${r.fgToken.padEnd(12)} on ${r.bgToken.padEnd(12)} ${r.ratio.toFixed(2).padStart(6)}:1  ${flag}`)
    }
  }
  if (failures.length > 0) {
    console.error('\nFAIL - contrast gate broken:')
    for (const f of failures) console.error(`  - ${f}`)
    process.exit(1)
  }
  console.log(`\nPASS - all ${GATED_PAIRS.length * THEME_SCOPES.length} gated pairs >= 4.5:1 in both themes.`)
}

/** Self-test: planted bad values must be reported for exactly the planted pair; the real tokens.css must pass. */
function runSelfTest() {
  const real = parseScopes(readFileSync(TOKENS_CSS, 'utf8'))
  const mutate = (fn) => {
    const copy = { root: { ...real.root }, dark: { ...real.dark }, light: { ...real.light } }
    fn(copy)
    return copy
  }
  const seeded = [
    ['S1', mutate((c) => { c.root['--warning'] = '#C77C11' }), 'light: --warning on --bg is'],
    ['S2', mutate((c) => { c.dark['--on-accent'] = '#FFFFFF' }), 'dark: --on-accent on --accent is'],
    ['S3', mutate((c) => { c.root['--danger'] = '#E3645C' }), 'light: --on-danger on --danger is'],
    ['S4', mutate((c) => { c.dark['--fg-muted'] = '#4A5260' }), 'dark: --fg-muted on --bg is'],
    ['S5', mutate((c) => { delete c.root['--success'] }), 'light: --success missing'],
    ['S6', mutate((c) => { delete c.dark['--on-danger'] }), 'dark: --on-danger missing'],
  ]
  const clean = [['C1', real]]
  let caught = 0
  let passed = 0
  const problems = []
  for (const [id, scopes, expected] of seeded) {
    const { failures } = evaluate(scopes)
    if (failures.some((f) => f.startsWith(expected))) caught++
    else problems.push(`${id}: expected a failure starting '${expected}', got [${failures.join(' | ') || 'nothing'}]`)
  }
  for (const [id, scopes] of clean) {
    const { failures } = evaluate(scopes)
    if (failures.length === 0) passed++
    else problems.push(`${id}: expected clean, got ${failures.join('; ')}`)
  }
  console.log(`self-test: ${caught}/${seeded.length} seeded violations caught, ${passed}/${clean.length} clean shapes passed`)
  if (problems.length > 0) {
    for (const p of problems) console.error(`  - ${p}`)
    console.error('\nFAIL - self-test expectations not met.')
    process.exit(1)
  }
  console.log('PASS - every seeded violation is flagged and the real tokens.css passes.')
}

const mode = process.argv[2]
if (mode === undefined) runCheck()
else if (mode === 'selftest') runSelfTest()
else {
  console.error(`unknown argument '${mode}' - usage: node scripts/check-contrast.mjs [selftest]`)
  process.exit(2)
}
