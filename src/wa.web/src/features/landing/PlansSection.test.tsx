// @vitest-environment jsdom
import { readFileSync } from 'node:fs'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import type { Root } from 'react-dom/client'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { resetFeatureGates } from '../../core/features/featureGates'
import i18n from '../../core/i18n/init'
import { formatMoney } from '../billing/planCatalog'
import type { PlanCatalogItemDto } from '../billing/planCatalog'
import PlansSection from './PlansSection'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const GB = 1024 * 1024 * 1024
let host: HTMLElement
let root: Root
const inits: Array<RequestInit | undefined> = []

function catalog(priced = true): { plans: PlanCatalogItemDto[] } {
  const limits = (n: number, extra: Partial<PlanCatalogItemDto['limits']> = {}): PlanCatalogItemDto['limits'] => ({
    maxTransferSize: 5 * n * GB, maxSingleFile: 5 * n * GB, storageQuota: 7 * n * GB, retentionDays: 7 * n, maxDownloads: 7777, maxEmails: 11 * n, activeTransfersMax: 20 * n, ...extra,
  })
  const price = (monthly: number, annual: number) => (priced
    ? { currency: 'USD', monthly, annual, perSeatMonthly: null, billedPer: 'plan' as const }
    : { currency: null, monthly: null, annual: null, perSeatMonthly: null, billedPer: 'plan' as const })
  return {
    plans: [
      { code: 'free', name: 'Free', price: { currency: 'USD', monthly: 0, annual: 0, perSeatMonthly: null, billedPer: 'plan' }, limits: limits(1) },
      { code: 'pro', name: 'Pro', price: price(900, 9000), limits: limits(2) },
      { code: 'business', name: 'Business', price: price(1900, 19000), limits: limits(3, { maxDownloads: null }) },
    ],
  }
}

function stub(plans: unknown | number, gate: boolean | 'reject' = false): void {
  inits.length = 0
  vi.stubGlobal('fetch', vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
    if (url.endsWith('/plans')) {
      inits.push(init)
      if (typeof plans === 'number') return Promise.resolve(new Response('{}', { status: plans }))
      return Promise.resolve(new Response(JSON.stringify(plans)))
    }
    if (url.endsWith('/features')) {
      if (gate === 'reject') return Promise.reject(new Error('offline'))
      return Promise.resolve(new Response(JSON.stringify({ 'feature.collect': gate })))
    }
    return new Promise(() => {})
  }))
}

async function mount(onNavigate: (p: string) => void = () => {}): Promise<void> {
  host = document.createElement('div')
  document.body.appendChild(host)
  root = createRoot(host)
  act(() => { root.render(<PlansSection onNavigate={onNavigate} />) })
  for (let i = 0; i < 6; i++) await act(async () => { await Promise.resolve() })
}

beforeEach(() => { resetFeatureGates() })
afterEach(() => {
  act(() => root.unmount())
  host.remove()
  vi.unstubAllGlobals()
  resetFeatureGates()
})

describe('PlansSection (US-062-03)', () => {
  it('AC-062-3.1: shows Free / Pro / Business with server prices and limits, anonymously', async () => {
    stub(catalog())
    await mount()
    const names = [...host.querySelectorAll('thead th[scope=col] .bp-plan-name')].map((n) => n.textContent)
    expect(names).toEqual(['Free', 'Pro', 'Business'])
    expect(host.querySelector('thead')!.textContent).toContain(formatMoney(900, 'USD', 'en'))
    expect(host.textContent).toContain('a month')
    expect(host.textContent).toContain('7,777')
    expect(host.textContent).toContain(i18n.t('billing.compare.unlimited'))
    expect(inits[0]?.credentials).toBeUndefined()
    const annual = [...host.querySelectorAll('button.bp-pill')][1]
    act(() => { annual.dispatchEvent(new MouseEvent('click', { bubbles: true })) })
    expect(host.querySelector('thead')!.textContent).toContain(formatMoney(9000, 'USD', 'en'))
  })

  it('AC-062-3.2: Choose links go to the plan page; plain click navigates in-app, modified click does not', async () => {
    stub(catalog())
    const nav = vi.fn()
    await mount(nav)
    const pro = host.querySelector('a.bp-choose[data-plan="pro"]') as HTMLAnchorElement
    expect(pro.getAttribute('href')).toBe('/account/plan')
    expect(pro.textContent).toBe('Choose Pro')
    expect(host.querySelector('a.bp-choose[data-plan="free"]')).toBeNull()
    const plain = new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 })
    act(() => { pro.dispatchEvent(plain) })
    expect(nav).toHaveBeenCalledWith('/account/plan')
    expect(plain.defaultPrevented).toBe(true)
    nav.mockClear()
    act(() => { pro.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, button: 0, ctrlKey: true })) })
    expect(nav).not.toHaveBeenCalled()
  })

  it('AC-062-3.3: the table scrolls inside its own labelled region', async () => {
    stub(catalog())
    await mount()
    const region = host.querySelector('.bp-compare-scroll[role=region][tabindex="0"]')!
    const h2 = host.querySelector('h2')!
    expect(region.getAttribute('aria-labelledby')).toBe(h2.id)
    expect(region.querySelector('table.bp-table')).not.toBeNull()
    const css = readFileSync('src/index.css', 'utf8')
    expect(/\.bp-compare-scroll \{[^}]*overflow-x: auto/.test(css)).toBe(true)
    expect(/\.bp-table \{[^}]*min-width/.test(css)).toBe(true)
  })

  it('EC-062-3.1: unpriced plans hide amounts and keep limits and links', async () => {
    stub(catalog(false))
    await mount()
    expect([...host.querySelectorAll('.bp-plan-price')].map((n) => n.textContent)).toEqual([i18n.t('landing.plans.freeNote')])
    expect(host.textContent).not.toContain(i18n.t('billing.compare.noPrice'))
    expect(host.textContent).toContain('7,777')
    expect(host.querySelectorAll('a.bp-choose')).toHaveLength(2)
  })

  it('EC-062-3.2: the Collect row follows feature.collect', async () => {
    stub(catalog(), true)
    await mount()
    const row = host.querySelector('tr.lp-plans-collect')!
    expect(row.querySelector('th')!.textContent).toBe(i18n.t('landing.plans.rowCollect'))
    const cell = row.querySelector('td')!
    expect(cell.getAttribute('colspan')).toBe('3')
    expect(cell.textContent).toBe(i18n.t('landing.collect.plans'))
  })

  it('EC-062-3.2: gate off or failing read removes the Collect row', async () => {
    stub(catalog(), false)
    await mount()
    expect(host.querySelector('tr.lp-plans-collect')).toBeNull()
    act(() => root.unmount())
    host.remove()
    resetFeatureGates()
    stub(catalog(), 'reject')
    await mount()
    expect(host.querySelector('tr.lp-plans-collect')).toBeNull()
    expect(host.querySelector('#lp-plans')).not.toBeNull()
  })

  it('matches the mockup rows: free note, storage label, password row, no active transfers, row order', async () => {
    stub(catalog(), true)
    await mount()
    const free = host.querySelector('thead th[scope=col]:nth-child(2)')!
    expect(free.querySelector('.bp-plan-price')!.textContent).toBe(i18n.t('landing.plans.freeNote'))
    expect(host.querySelectorAll('thead .bp-plan-price')).toHaveLength(3)
    const labels = [...host.querySelectorAll('tbody tr')].map((r) => r.querySelector('th')?.textContent ?? '')
    expect(labels).toEqual([
      i18n.t('billing.compare.rowTransferSize'),
      i18n.t('billing.compare.rowRetention'),
      i18n.t('billing.compare.rowDownloads'),
      i18n.t('billing.compare.rowRecipients'),
      i18n.t('landing.plans.rowStorage'),
      i18n.t('landing.plans.rowPassword'),
      i18n.t('landing.plans.rowCollect'),
      '',
    ])
    expect(labels).not.toContain(i18n.t('billing.compare.rowActiveTransfers'))
    const cells = [...host.querySelectorAll('tr.lp-plans-password td')].map((c) => c.textContent)
    expect(cells).toEqual([i18n.t('landing.plans.yes'), i18n.t('landing.plans.yes'), i18n.t('landing.plans.yes')])
  })

  it('a failing or empty catalogue leaves the band absent', async () => {
    stub(500)
    await mount()
    expect(host.querySelector('#lp-plans')).toBeNull()
    act(() => root.unmount())
    host.remove()
    stub({ plans: [] })
    await mount()
    expect(host.querySelector('#lp-plans')).toBeNull()
  })
})
