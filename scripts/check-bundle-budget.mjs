#!/usr/bin/env node
/**
 * T-070-03-02 (F-UXR-011, AC-070-3.2): TA-8.4 landing budget + webfont check over the built src/wa.web/dist.
 *
 * Counted: dist/index.html + every same-origin <script src> and <link rel="modulepreload"> JS file it loads, each
 * gzipped (zlib default level), must total < BUDGET_BYTES. CSS and woff2 sizes are REPORT only.
 * Font gate: exactly one font-family across all built @font-face blocks, font-display: swap on each, every url
 * same-origin and present under dist/.
 * Modes: no argument = check dist (exit 0 pass, 1 listing every failure, 2 when dist/ is missing); `selftest` = prove
 * each failure mode is caught on fake dist folders in os.tmpdir(); anything else exits 2.
 */

import { randomBytes } from 'node:crypto'
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import path from 'node:path'
import process from 'node:process'
import { fileURLToPath } from 'node:url'
import { gzipSync } from 'node:zlib'

/** TA-8.4: "index.html + JS < 316 KB gz" (raised from 312 KB by the owner, 2026-12-28, T-040-01-02; raised from 310 KB by the owner, 2026-12-26, T-033-02; 305 KB on 2026-12-25, T-030-01; 300 KB before T-036-04). KB = 1000 bytes (the stricter reading; 1024 would give 317,440). */
const BUDGET_BYTES = 316_000

const DIST = fileURLToPath(new URL('../src/wa.web/dist/', import.meta.url))

const EXTERNAL = /^(https?:)?\/\//i

/** Extracts the JS and CSS paths the landing HTML loads. */
function landingAssets(html) {
  const js = []
  const css = []
  for (const m of html.matchAll(/<script\b[^>]*>/gi)) {
    const src = /\bsrc="([^"]+)"/i.exec(m[0])
    if (src) js.push(src[1])
  }
  for (const m of html.matchAll(/<link\b[^>]*>/gi)) {
    const rel = /\brel="([^"]+)"/i.exec(m[0])
    const href = /\bhref="([^"]+)"/i.exec(m[0])
    if (!rel || !href) continue
    if (rel[1] === 'modulepreload') js.push(href[1])
    else if (rel[1] === 'stylesheet') css.push(href[1])
  }
  return { js: [...new Set(js)], css: [...new Set(css)] }
}

const gz = (buf) => gzipSync(buf).length
const resolveIn = (dist, p) => path.join(dist, p.split(/[?#]/)[0].replace(/^\//, ''))

/** Measures a dist folder; returns every failure and the report rows. */
function checkDist(dist) {
  const errors = []
  const rows = []
  const html = readFileSync(path.join(dist, 'index.html'))
  const { js, css } = landingAssets(html.toString('utf8'))
  let counted = gz(html)
  rows.push(`index.html: ${html.length} raw, ${counted} gz`)

  for (const p of js) {
    if (EXTERNAL.test(p)) { errors.push(`external script cannot be self-hosted or measured: ${p}`); continue }
    const file = resolveIn(dist, p)
    if (!existsSync(file)) { errors.push(`referenced JS missing under dist: ${p}`); continue }
    const buf = readFileSync(file)
    const size = gz(buf)
    counted += size
    rows.push(`${p}: ${buf.length} raw, ${size} gz`)
  }
  if (counted >= BUDGET_BYTES) errors.push(`landing payload ${counted} bytes gz reaches the budget of ${BUDGET_BYTES} (TA-8.4)`)
  rows.push(`index.html + JS: ${counted} / ${BUDGET_BYTES} bytes gz`)

  let cssText = ''
  for (const p of css) {
    if (EXTERNAL.test(p)) { errors.push(`external stylesheet cannot be self-hosted or measured: ${p}`); continue }
    const file = resolveIn(dist, p)
    if (!existsSync(file)) { errors.push(`referenced CSS missing under dist: ${p}`); continue }
    const buf = readFileSync(file)
    cssText += buf.toString('utf8')
    rows.push(`${p} (REPORT): ${buf.length} raw, ${gz(buf)} gz`)
  }

  const families = new Set()
  let faces = 0
  let fontBytes = 0
  for (const m of cssText.matchAll(/@font-face\s*\{([^}]*)\}/g)) {
    faces++
    const body = m[1]
    const fam = /font-family\s*:\s*([^;]+)/i.exec(body)
    if (fam) families.add(fam[1].trim().replace(/^["']|["']$/g, ''))
    const display = /font-display\s*:\s*([^;]+)/i.exec(body)
    if (!display || display[1].trim() !== 'swap') errors.push(`@font-face ${fam ? fam[1].trim() : '?'} lacks font-display: swap`)
    for (const u of body.matchAll(/url\(\s*["']?([^"')]+)/gi)) {
      const p = u[1].trim()
      if (EXTERNAL.test(p)) { errors.push(`font url is not same-origin: ${p}`); continue }
      const file = resolveIn(dist, p)
      if (!existsSync(file)) { errors.push(`font file missing under dist: ${p}`); continue }
      const size = statSync(file).size
      fontBytes += size
      rows.push(`${p} (REPORT): ${size} bytes`)
    }
  }
  if (faces === 0) errors.push('no webfont found (UI-Reference.md requires the heading face)')
  else if (families.size !== 1) errors.push(`expected exactly one font family, found ${families.size}: ${[...families].join(', ')}`)
  rows.push(`fonts (REPORT): ${faces} faces, ${fontBytes} bytes`)
  return { errors, rows }
}

function runCheck() {
  if (!existsSync(path.join(DIST, 'index.html'))) {
    console.error('dist/ not found - run npm run build in src/wa.web first')
    process.exit(2)
  }
  const { errors, rows } = checkDist(DIST)
  for (const r of rows) console.log(r)
  if (errors.length > 0) {
    for (const e of errors) console.error(`FAIL: ${e}`)
    process.exit(1)
  }
  console.log('PASS - landing budget and webfont rules hold.')
}

const FONT_CSS = '@font-face{font-family:Schibsted Grotesk;font-display:swap;src:url(/fonts/f.woff2) format("woff2")}'

/** Writes a fake dist folder and returns its path. */
function makeDist({ js = 'console.log(1)', cssText = FONT_CSS, scriptSrc = '/assets/a.js', skipJs = false }) {
  const dir = mkdtempSync(path.join(tmpdir(), 'pd-budget-'))
  mkdirSync(path.join(dir, 'assets'))
  mkdirSync(path.join(dir, 'fonts'))
  writeFileSync(path.join(dir, 'index.html'),
    `<!doctype html><html><head><link rel="stylesheet" href="/assets/a.css"></head><body><script type="module" src="${scriptSrc}"></script></body></html>`)
  if (!skipJs) writeFileSync(path.join(dir, 'assets', 'a.js'), js)
  writeFileSync(path.join(dir, 'assets', 'a.css'), cssText)
  writeFileSync(path.join(dir, 'fonts', 'f.woff2'), 'x')
  return dir
}

function runSelfTest() {
  const cases = [
    ['a valid dist passes', {}, false],
    ['JS over budget fails', { js: randomBytes(316_000) }, true],
    ['two families fail', { cssText: FONT_CSS + FONT_CSS.replace('Schibsted Grotesk', 'Other') }, true],
    ['font-display block fails', { cssText: FONT_CSS.replace('swap', 'block') }, true],
    ['external font url fails', { cssText: FONT_CSS.replace('/fonts/f.woff2', 'https://fonts.gstatic.com/x.woff2') }, true],
    ['external script fails', { scriptSrc: 'https://cdn.example/x.js', skipJs: true }, true],
    ['missing JS file fails', { skipJs: true }, true],
    ['quoted and unquoted family count as one',
      { cssText: FONT_CSS + FONT_CSS.replace('Schibsted Grotesk', '"Schibsted Grotesk"') }, false],
  ]
  const problems = []
  for (const [name, opts, shouldFail] of cases) {
    const dir = makeDist(opts)
    try {
      const failed = checkDist(dir).errors.length > 0
      if (failed !== shouldFail) problems.push(`${name}: expected ${shouldFail ? 'failure' : 'pass'}`)
    } finally {
      rmSync(dir, { recursive: true, force: true })
    }
  }
  if (problems.length > 0) {
    for (const p of problems) console.error(`  - ${p}`)
    console.error('FAIL - self-test expectations not met.')
    process.exit(1)
  }
  console.log(`selftest: ${cases.length}/${cases.length} cases OK`)
}

const mode = process.argv[2]
if (mode === undefined) runCheck()
else if (mode === 'selftest') runSelfTest()
else {
  console.error(`unknown argument '${mode}' - usage: node scripts/check-bundle-budget.mjs [selftest]`)
  process.exit(2)
}
