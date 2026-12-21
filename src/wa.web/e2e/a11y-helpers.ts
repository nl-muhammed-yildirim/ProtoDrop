import fs from 'node:fs'
import path from 'node:path'

import { expect } from '@playwright/test'
import type { APIRequestContext, BrowserContext, Page } from '@playwright/test'
import crypto from 'node:crypto'

import { API_BASE } from './seed-transfer'

/**
 * T-070-01-01 (FR-070-1, AC-070-1.1/1.2/1.3): accessibility audit rules. No axe-core (golden rule 1) — the rules are our own
 * in-page checks plus Chromium's real accessible names via locator.ariaSnapshot(). Every rule returns Finding[] and asserts
 * nothing; the spec decides. Test accounts are @example.com only (TA-14.3) and exist in the local dev DB only.
 */

export type Theme = 'light' | 'dark'
export type Access = 'guest' | 'user' | 'admin-stub'
export type Severity = 'blocker' | 'major' | 'minor'

/** One audit finding: the rule id, the WCAG success criterion, the severity and the offending element. */
export interface Finding { rule: string; sc: string; severity: Severity; target: string; detail: string }

/** The signed-up audit account: the session token plus the profile mirrored into localStorage. */
export interface AuditUser { sessionToken: string; profile: { userId: string; email: string; displayName: string; theme: string; planCode: string } }

/** One audited route and the single state the test can reach without new seed infrastructure. */
export interface AuditRoute { id: string; access: Access; path: () => string; setup?: (page: Page) => Promise<void>; state: string }

/** Same selector as mobile-helpers.ts (not exported there): everything a keyboard user can land on. */
const INTERACTIVE = 'a[href], button, input:not([type="hidden"]), select, textarea, [role="button"], [tabindex]:not([tabindex="-1"])'

/** A nameless interactive node in an ariaSnapshot: `- button`, `- button [disabled]`, `- textbox: value`. */
const NAMELESS = /^\s*- (button|link|textbox|searchbox|checkbox|radio|combobox|listbox|switch|slider|spinbutton|tab|menuitem|img)(?: \[[^\]]*\])*(?::.*)?$/

/** Signs up one throwaway account (auth rate limit allows 5/min, so once per run). Body shape = mobile-helpers.ts seedSignedInSession. */
export async function signUpAuditUser(api: APIRequestContext): Promise<AuditUser> {
  const email = `a11y-audit-${crypto.randomUUID()}@example.com`
  const password = `Pw-${crypto.randomUUID()}`
  // A failing test restarts the worker and re-runs beforeAll, so a second signup can hit the 5/min limiter: wait out Retry-After.
  let res = await api.post(`${API_BASE}/api/v1/auth/signup`, { data: { email, password } })
  for (let attempt = 0; res.status() === 429 && attempt < 5; attempt++) {
    const wait = Number(res.headers()['retry-after'] ?? 15)
    await new Promise((resolve) => setTimeout(resolve, (Number.isFinite(wait) ? wait : 15) * 1000 + 500))
    res = await api.post(`${API_BASE}/api/v1/auth/signup`, { data: { email, password } })
  }
  if (res.status() >= 300) throw new Error(`seed: signup failed — ${res.status()} ${await res.text()}`)
  const body = (await res.json()) as { sessionToken: string; userId: string; email: string; displayName: string; theme: string; planCode: string }
  return { sessionToken: body.sessionToken, profile: { userId: body.userId, email: body.email, displayName: body.displayName, theme: body.theme, planCode: body.planCode } }
}

/** Routes every API call to a CORS-correct JSON stub; /auth/me answers the superadmin (account-menu.spec.ts shape). */
async function stubAdminApi(page: Page, userId: string): Promise<void> {
  await page.route('**/api/v1/**', async (route) => {
    const req = route.request()
    const origin = req.headers()['origin'] ?? 'http://localhost'
    const cors = {
      'access-control-allow-origin': origin,
      'access-control-allow-credentials': 'true',
      'access-control-allow-headers': 'traceparent, content-type',
      'access-control-allow-methods': 'GET, POST, PATCH, DELETE, OPTIONS',
    }
    if (req.method() === 'OPTIONS') return route.fulfill({ status: 204, headers: cors })
    if (new URL(req.url()).pathname.endsWith('/auth/me') && req.method() === 'GET') {
      return route.fulfill({ status: 200, headers: cors, contentType: 'application/json', body: JSON.stringify({ userId, role: 'superadmin' }) })
    }
    return route.fulfill({ status: 404, headers: cors, contentType: 'application/json', body: '{}' })
  })
}

/** Installs theme + session for the route's access level, opens the route, runs its setup and asserts html[data-theme]. */
export async function openRoute(page: Page, context: BrowserContext, route: AuditRoute, theme: Theme, user: AuditUser, locale?: string): Promise<void> {
  await page.emulateMedia({ colorScheme: theme })
  if (locale) {
    // T-070-02-01: same seeding as account-menu.spec.ts — the stored account locale (init.ts) picks the bundle.
    await page.addInitScript((lng) => {
      window.localStorage.setItem('protoDrop.accountLocale', lng)
    }, locale)
  }
  if (route.access !== 'guest') {
    const stored = { ...user.profile, theme }
    await page.addInitScript((profile) => {
      window.localStorage.setItem('protoDrop.session', JSON.stringify(profile))
    }, stored)
    if (route.access === 'user') {
      await context.addCookies([{ name: 'wa.session', value: user.sessionToken, url: API_BASE, httpOnly: true, sameSite: 'Lax' }])
    } else {
      await stubAdminApi(page, user.profile.userId)
    }
  }
  await page.goto(route.path())
  await page.waitForLoadState('networkidle')
  if (route.setup) await route.setup(page)
  await expect(page.locator('html')).toHaveAttribute('data-theme', theme)
}

/** AC-070-1.1: document, landmark, heading, name, alt and contrast rules. */
export async function auditRules(page: Page): Promise<Finding[]> {
  const dom = await page.evaluate((): Finding[] => {
    const out: Finding[] = []
    const add = (rule: string, sc: string, severity: Severity, target: string, detail: string) => out.push({ rule, sc, severity, target, detail })
    const describe = (el: Element): string => {
      const id = el.id ? `#${el.id}` : ''
      const cls = typeof (el as HTMLElement).className === 'string' ? (el as HTMLElement).className.trim().split(/\s+/).filter(Boolean).slice(0, 3).join('.') : ''
      const txt = (el.textContent ?? '').trim().replace(/\s+/g, ' ').slice(0, 40)
      return `${el.tagName.toLowerCase()}${id}${cls ? `.${cls}` : ''}${txt ? ` "${txt}"` : ''}`
    }
    const visible = (el: Element): boolean => {
      const cs = getComputedStyle(el)
      if (cs.display === 'none' || cs.visibility === 'hidden') return false
      const r = el.getBoundingClientRect()
      return r.width > 1 && r.height > 1
    }
    const hiddenByAncestor = (el: Element): boolean => !!el.closest('[hidden], [aria-hidden="true"], [inert]')

    if (!document.documentElement.getAttribute('lang')?.trim()) add('document-lang', '3.1.1', 'major', 'html', 'missing lang attribute')
    if (!document.title.trim()) add('document-title', '2.4.2', 'major', 'document', 'empty <title>')

    const seen = new Set<string>()
    for (const el of Array.from(document.querySelectorAll('[id]'))) {
      if (seen.has(el.id)) add('duplicate-id', '4.1.1', 'minor', describe(el), `duplicate id "${el.id}"`)
      seen.add(el.id)
    }

    const mains = Array.from(document.querySelectorAll('main, [role="main"]')).filter(visible)
    if (mains.length !== 1) add('landmark-main', '1.3.1', 'major', 'document', `expected exactly 1 visible main landmark, found ${mains.length}`)

    const headings = Array.from(document.querySelectorAll('h1, h2, h3, h4, h5, h6, [role="heading"]')).filter((h) => visible(h) && !hiddenByAncestor(h))
    const levelOf = (h: Element): number => (h.matches('[role="heading"]') ? Number(h.getAttribute('aria-level') ?? 2) : Number(h.tagName.slice(1)))
    if (!headings.some((h) => levelOf(h) === 1)) add('page-heading', '1.3.1', 'major', 'document', 'no visible h1')
    let prev = 0
    for (const h of headings) {
      const lvl = levelOf(h)
      if (prev > 0 && lvl > prev + 1) add('heading-order', '1.3.1', 'minor', describe(h), `h${prev} followed by h${lvl}`)
      prev = lvl
    }

    // color-contrast: canvas normalises any CSS color syntax (rgb, oklch, color-mix, ...) to sRGB rgba.
    const ctx = document.createElement('canvas').getContext('2d', { willReadFrequently: true })!
    const toRgba = (css: string): [number, number, number, number] => {
      ctx.clearRect(0, 0, 1, 1)
      ctx.fillStyle = '#000'
      ctx.fillStyle = css
      ctx.fillRect(0, 0, 1, 1)
      const d = ctx.getImageData(0, 0, 1, 1).data
      return [d[0], d[1], d[2], d[3] / 255]
    }
    const over = (fg: [number, number, number, number], bg: [number, number, number, number]): [number, number, number, number] => {
      const a = fg[3] + bg[3] * (1 - fg[3])
      if (a === 0) return [0, 0, 0, 0]
      const mix = (i: number) => (fg[i] * fg[3] + bg[i] * bg[3] * (1 - fg[3])) / a
      return [mix(0), mix(1), mix(2), a]
    }
    const lum = (c: [number, number, number, number]): number => {
      const f = (v: number) => { const s = v / 255; return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4) }
      return 0.2126 * f(c[0]) + 0.7152 * f(c[1]) + 0.0722 * f(c[2])
    }
    const backdrop = (el: Element): [number, number, number, number] | null => {
      let acc: [number, number, number, number] = [0, 0, 0, 0]
      for (let n: Element | null = el; n; n = n.parentElement) {
        const cs = getComputedStyle(n)
        if (cs.backgroundImage !== 'none') return null
        if (Number(cs.opacity) < 1) return null
        acc = over(acc, toRgba(cs.backgroundColor))
        if (acc[3] >= 0.999) return acc
      }
      return over(acc, [255, 255, 255, 1])
    }
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_ELEMENT)
    for (let n = walker.nextNode() as HTMLElement | null; n; n = walker.nextNode() as HTMLElement | null) {
      if (!Array.from(n.childNodes).some((c) => c.nodeType === Node.TEXT_NODE && (c.textContent ?? '').trim() !== '')) continue
      if (/^(SCRIPT|STYLE|NOSCRIPT)$/.test(n.tagName)) continue
      if (!visible(n) || hiddenByAncestor(n) || n.matches(':disabled') || n.closest('[disabled], [aria-disabled="true"]')) continue
      const cs = getComputedStyle(n)
      const bg = backdrop(n)
      if (!bg) continue
      const fg = over(toRgba(cs.color), bg)
      const l1 = lum(fg)
      const l2 = lum(bg)
      const ratio = (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05)
      const size = parseFloat(cs.fontSize)
      const large = size >= 24 || (size >= 18.66 && Number(cs.fontWeight) >= 700)
      const need = large ? 3 : 4.5
      if (ratio + 0.005 < need) add('color-contrast', '1.4.3', 'major', describe(n), `contrast ${ratio.toFixed(2)}:1 < ${need}:1 (${cs.color} on rgb(${bg.slice(0, 3).map(Math.round).join(',')}))`)
    }
    return out
  })

  const snap = await page.locator('body').ariaSnapshot()
  const lines = snap.split('\n')
  const indentOf = (l: string): number => l.length - l.trimStart().length
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i]
    const m = NAMELESS.exec(line)
    if (!m) continue
    if (m[1] === 'img') {
      // An icon inside a named button/link gets its name from the parent: not a finding (rule note R-1).
      let p = i - 1
      while (p >= 0 && indentOf(lines[p]) >= indentOf(line)) p--
      if (p >= 0 && /^\s*- (button|link|tab|menuitem|checkbox|radio|switch) "/.test(lines[p])) continue
    }
    if (m[1] === 'img') dom.push({ rule: 'img-alt', sc: '1.1.1', severity: 'major', target: line.trim(), detail: 'image without an accessible name' })
    else dom.push({ rule: 'name-role', sc: '4.1.2', severity: 'blocker', target: line.trim(), detail: `${m[1]} without an accessible name` })
  }
  return dom
}

/** AC-070-1.1: Tab through the page; every control reachable, focus visible, no trap. */
export async function keyboardWalk(page: Page): Promise<Finding[]> {
  const total = await page.evaluate((selector) => {
    let i = 0
    for (const el of Array.from(document.querySelectorAll<HTMLElement>(selector))) {
      const cs = getComputedStyle(el)
      const r = el.getBoundingClientRect()
      if (cs.display === 'none' || cs.visibility === 'hidden' || r.width <= 1 || r.height <= 1) continue
      if (el.matches(':disabled') || el.tabIndex < 0 || el.closest('[inert], [hidden], [aria-hidden="true"]')) continue
      el.setAttribute('data-a11y-walk', String(i++))
    }
    return i
  }, INTERACTIVE)

  const findings: Finding[] = []
  const reached = new Set<string>()
  let last = ''
  let same = 0
  let budget = total + 3
  let presses = 0
  while (budget > 0 && presses < (total + 3) * 8) {
    presses++
    budget--
    await page.keyboard.press('Tab')
    const info = await page.evaluate(() => {
      const el = document.activeElement as HTMLElement | null
      if (!el || el === document.body) return null
      const cs = getComputedStyle(el)
      const id = el.getAttribute('data-a11y-walk')
      const txt = (el.textContent ?? '').trim().replace(/\s+/g, ' ').slice(0, 40)
      const target = `${el.tagName.toLowerCase()}${el.id ? `#${el.id}` : ''}${typeof el.className === 'string' && el.className ? `.${el.className.trim().split(/\s+/).slice(0, 3).join('.')}` : ''}${txt ? ` "${txt}"` : ''}`
      const noOutline = cs.outlineStyle === 'none' || parseFloat(cs.outlineWidth) < 1
      const type = (el as HTMLInputElement).type
      // The date/time picker button lives in the input's UA shadow DOM: the input then is not :focus-visible and the browser paints that ring (rule note R-3).
      const segmented = el.tagName === 'INPUT' && ['date', 'time', 'datetime-local', 'month', 'week'].includes(type)
      return { id, target, noRing: noOutline && cs.boxShadow === 'none' && (!segmented || el.matches(':focus-visible')), name: el.getAttribute('name'), isRadio: type === 'radio', segmented }
    })
    if (!info) { last = ''; same = 0; continue }
    const key = info.id ?? info.target
    if (info.id) {
      reached.add(info.id)
      if (info.isRadio && info.name) {
        await page.evaluate((nm) => {
          for (const r of Array.from(document.querySelectorAll<HTMLInputElement>(`input[type="radio"][name="${CSS.escape(nm)}"]`))) r.setAttribute('data-a11y-reached', '1')
        }, info.name)
      }
    }
    if (info.noRing && !findings.some((f) => f.rule === 'no-visible-focus' && f.target === info.target)) {
      findings.push({ rule: 'no-visible-focus', sc: '2.4.7', severity: 'major', target: info.target, detail: 'focused element paints no outline and no box-shadow' })
    }
    // A date/time input holds several internal Tab stops (day, month, year...): staying on it is not a trap (rule note R-2).
    if (info.segmented) { if (key === last) budget++; last = key; same = 0 } else if (key === last) same++
    else { last = key; same = 1 }
    if (same >= 3) {
      findings.push({ rule: 'focus-trap', sc: '2.1.2', severity: 'blocker', target: info.target, detail: 'focus stayed on the same element for 3 Tab presses' })
      break
    }
  }

  const missed = await page.evaluate((hit) => {
    const reachedIds = new Set(hit)
    const out: string[] = []
    for (const el of Array.from(document.querySelectorAll<HTMLElement>('[data-a11y-walk]'))) {
      if (reachedIds.has(el.getAttribute('data-a11y-walk')!)) continue
      if (el.getAttribute('data-a11y-reached') === '1') continue
      if (el instanceof HTMLInputElement && el.type === 'radio' && el.name) {
        const group = Array.from(document.querySelectorAll<HTMLInputElement>(`input[type="radio"][name="${CSS.escape(el.name)}"]`))
        if (group.some((r) => reachedIds.has(r.getAttribute('data-a11y-walk') ?? '') || r.getAttribute('data-a11y-reached') === '1')) continue
      }
      const txt = (el.textContent ?? '').trim().replace(/\s+/g, ' ').slice(0, 40)
      out.push(`${el.tagName.toLowerCase()}${el.id ? `#${el.id}` : ''}${typeof el.className === 'string' && el.className ? `.${el.className.trim().split(/\s+/).slice(0, 3).join('.')}` : ''}${txt ? ` "${txt}"` : ''}`)
    }
    return out
  }, Array.from(reached))
  if (!findings.some((f) => f.rule === 'focus-trap')) {
    for (const target of missed) findings.push({ rule: 'unreachable', sc: '2.1.1', severity: 'blocker', target, detail: 'tabbable element never received focus' })
  }
  return findings
}

/** AC-070-1.2: nothing cut off or scrolled sideways at the current viewport (SC 1.4.10 / 1.4.4). */
export async function cutOff(page: Page): Promise<Finding[]> {
  return page.evaluate((): Finding[] => {
    const out: Finding[] = []
    const describe = (el: Element): string => {
      const txt = (el.textContent ?? '').trim().replace(/\s+/g, ' ').slice(0, 40)
      return `${el.tagName.toLowerCase()}${el.id ? `#${el.id}` : ''}${typeof (el as HTMLElement).className === 'string' && (el as HTMLElement).className ? `.${(el as HTMLElement).className.trim().split(/\s+/).slice(0, 3).join('.')}` : ''}${txt ? ` "${txt}"` : ''}`
    }
    const iw = window.innerWidth
    if (document.documentElement.scrollWidth > iw) {
      out.push({ rule: 'page-scroll-x', sc: '1.4.10', severity: 'major', target: 'document', detail: `scrollWidth ${document.documentElement.scrollWidth} > innerWidth ${iw}` })
    }
    const inScroller = (el: Element): boolean => {
      for (let n = el.parentElement; n; n = n.parentElement) {
        const ox = getComputedStyle(n).overflowX
        if (ox === 'auto' || ox === 'scroll') return true
      }
      return false
    }
    for (const el of Array.from(document.body.querySelectorAll<HTMLElement>('*'))) {
      const cs = getComputedStyle(el)
      if (cs.display === 'none' || cs.visibility === 'hidden') continue
      const r = el.getBoundingClientRect()
      if (r.width <= 1 || r.height <= 1) continue
      const ownText = Array.from(el.childNodes).some((c) => c.nodeType === Node.TEXT_NODE && (c.textContent ?? '').trim() !== '')
      if (ownText && (r.left < -0.5 || r.right > iw + 0.5) && !inScroller(el)) {
        out.push({ rule: 'text-outside-viewport', sc: '1.4.10', severity: 'major', target: describe(el), detail: `rect ${Math.round(r.left)}..${Math.round(r.right)} outside 0..${iw}` })
      }
      const clips = cs.overflowX === 'hidden' || cs.overflowX === 'clip' || cs.overflowY === 'hidden' || cs.overflowY === 'clip'
      if (clips && ownText && el.scrollWidth > el.clientWidth + 1 && cs.textOverflow !== 'ellipsis') {
        out.push({ rule: 'text-clipped', sc: '1.4.10', severity: 'major', target: describe(el), detail: `scrollWidth ${el.scrollWidth} > clientWidth ${el.clientWidth}` })
      }
    }
    return out
  })
}

/** AC-070-1.3: with prefers-reduced-motion: reduce nothing animates, transitions or scrolls smoothly (SC 2.3.3). */
export async function motion(page: Page): Promise<Finding[]> {
  return page.evaluate((): Finding[] => {
    const out: Finding[] = []
    const describe = (el: Element, pseudo: string): string => `${el.tagName.toLowerCase()}${el.id ? `#${el.id}` : ''}${typeof (el as HTMLElement).className === 'string' && (el as HTMLElement).className ? `.${(el as HTMLElement).className.trim().split(/\s+/).slice(0, 3).join('.')}` : ''}${pseudo}`
    const positive = (list: string): boolean => list.split(',').some((d) => parseFloat(d) > 0)
    if (getComputedStyle(document.documentElement).scrollBehavior === 'smooth') {
      out.push({ rule: 'smooth-scroll', sc: '2.3.3', severity: 'major', target: 'html', detail: 'scroll-behavior: smooth' })
    }
    for (const el of Array.from(document.querySelectorAll('*'))) {
      for (const pseudo of ['', '::before', '::after']) {
        const cs = getComputedStyle(el, pseudo || null)
        if (cs.animationName !== 'none' && positive(cs.animationDuration)) {
          out.push({ rule: 'animation', sc: '2.3.3', severity: 'major', target: describe(el, pseudo), detail: `animation ${cs.animationName} ${cs.animationDuration}` })
        }
        if (cs.transitionProperty !== 'none' && positive(cs.transitionDuration)) {
          out.push({ rule: 'transition', sc: '2.3.3', severity: 'major', target: describe(el, pseudo), detail: `transition ${cs.transitionProperty} ${cs.transitionDuration}` })
        }
      }
    }
    const running = document.getAnimations().length
    if (running > 0) out.push({ rule: 'running-animation', sc: '2.3.3', severity: 'major', target: 'document', detail: `${running} animation(s) running` })
    return out
  })
}

/**
 * T-070-02-01 (AC-070-2.2): a label (button, link, label, table head, legend, h1-h3, tab, menu item) must show all of its
 * text. Unlike cutOff, an ellipsis counts as a cut-off here: a translated label that needs "..." does not fit.
 */
export async function labelCut(page: Page): Promise<Finding[]> {
  return page.evaluate((): Finding[] => {
    const out: Finding[] = []
    const describe = (el: Element): string => {
      const txt = (el.textContent ?? '').trim().replace(/\s+/g, ' ').slice(0, 40)
      return `${el.tagName.toLowerCase()}${el.id ? `#${el.id}` : ''}${typeof (el as HTMLElement).className === 'string' && (el as HTMLElement).className ? `.${(el as HTMLElement).className.trim().split(/\s+/).slice(0, 3).join('.')}` : ''}${txt ? ` "${txt}"` : ''}`
    }
    const LABELS = 'button, a[href], label, th, legend, h1, h2, h3, [role="tab"], [role="menuitem"], [role="button"]'
    for (const el of Array.from(document.body.querySelectorAll<HTMLElement>(LABELS))) {
      const cs = getComputedStyle(el)
      if (cs.display === 'none' || cs.visibility === 'hidden') continue
      const r = el.getBoundingClientRect()
      if (r.width <= 1 || r.height <= 1) continue
      if (el.closest('[hidden], [aria-hidden="true"], [inert]')) continue
      if (!(el.textContent ?? '').trim()) continue
      const clips = cs.overflowX === 'hidden' || cs.overflowX === 'clip' || cs.overflowY === 'hidden' || cs.overflowY === 'clip' || cs.textOverflow === 'ellipsis'
      if (!clips) continue
      if (el.scrollWidth > el.clientWidth + 1 || el.scrollHeight > el.clientHeight + 1) {
        out.push({ rule: 'label-cut', sc: '1.4.10', severity: 'major', target: describe(el), detail: `scroll ${el.scrollWidth}x${el.scrollHeight} > client ${el.clientWidth}x${el.clientHeight} (overflow ${cs.overflowX}, text-overflow ${cs.textOverflow})` })
      }
    }
    return out
  })
}

/**
 * T-070-02-01 (AC-070-2.1): visible text, aria-label, placeholder or title that is an English value the locale translates
 * differently (english-fallback), or that looks like an i18n key (raw-key: a missed t() or a missing key).
 */
export async function localeLeaks(page: Page, englishOnly: string[]): Promise<Finding[]> {
  return page.evaluate((english): Finding[] => {
    const out: Finding[] = []
    const en = new Set(english)
    const keyScheme = /^[a-z][a-zA-Z0-9]*\.[a-z][a-zA-Z0-9]*\.[a-z][a-zA-Z0-9]*(?:_(?:one|other))?$/
    const describe = (el: Element): string => `${el.tagName.toLowerCase()}${el.id ? `#${el.id}` : ''}${typeof (el as HTMLElement).className === 'string' && (el as HTMLElement).className ? `.${(el as HTMLElement).className.trim().split(/\s+/).slice(0, 3).join('.')}` : ''}`
    const check = (el: Element, where: string, raw: string | null): void => {
      const text = (raw ?? '').trim().replace(/\s+/g, ' ')
      if (!text) return
      if (en.has(text)) out.push({ rule: 'english-fallback', sc: '3.1.2', severity: 'major', target: `${describe(el)} ${where}`, detail: `English text "${text.slice(0, 60)}" in a translated page` })
      else if (keyScheme.test(text)) out.push({ rule: 'raw-key', sc: '3.1.2', severity: 'major', target: `${describe(el)} ${where}`, detail: `i18n key shown as text "${text}"` })
    }
    for (const el of Array.from(document.body.querySelectorAll('*'))) {
      if (/^(SCRIPT|STYLE|NOSCRIPT)$/.test(el.tagName)) continue
      const cs = getComputedStyle(el)
      if (cs.display === 'none' || cs.visibility === 'hidden' || el.closest('[hidden]')) continue
      for (const c of Array.from(el.childNodes)) if (c.nodeType === Node.TEXT_NODE) check(el, 'text', c.textContent)
      for (const attr of ['aria-label', 'placeholder', 'title']) check(el, attr, el.getAttribute(attr))
    }
    return out
  }, englishOnly)
}

/** EC-070-1.1: appends one JSON line per test to $A11Y_AUDIT_OUT/findings.jsonl; no-op when the variable is unset. */
export function recordFindings(entry: { route: string; theme: Theme; viewport: string; check: string; findings: Finding[] }): void {
  const dir = process.env.A11Y_AUDIT_OUT
  if (!dir) return
  fs.mkdirSync(dir, { recursive: true })
  fs.appendFileSync(path.join(dir, 'findings.jsonl'), `${JSON.stringify(entry)}\n`)
}
