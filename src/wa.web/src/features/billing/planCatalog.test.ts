import { afterEach, describe, expect, it, vi } from 'vitest'

import { checkoutTargets, fetchPlanCatalog, formatMoney, priceFor } from './planCatalog'
import type { PlanCatalogItemDto } from './planCatalog'

function plan(code: string, monthly: number | null, annual: number | null): PlanCatalogItemDto {
  return {
    code,
    name: code,
    price: { currency: 'USD', monthly, annual, perSeatMonthly: null, billedPer: 'plan' },
    limits: { maxTransferSize: 1, maxSingleFile: 1, storageQuota: 1, retentionDays: 1, maxDownloads: null, maxEmails: 1, activeTransfersMax: null },
    features: { scheduling: false, branding: false, analytics: false, collect: false },
  }
}

describe('priceFor (AC-066-2.2)', () => {
  it('picks the field of the interval', () => {
    const p = plan('pro', 900, 9000)
    expect(priceFor(p, 'monthly')).toBe(900)
    expect(priceFor(p, 'annual')).toBe(9000)
  })
  it('null stays null', () => {
    expect(priceFor(plan('business', null, null), 'monthly')).toBeNull()
    expect(priceFor(plan('business', null, null), 'annual')).toBeNull()
  })
})

describe('formatMoney (D4)', () => {
  it('whole amount drops the cents', () => expect(formatMoney(900, 'USD', 'en')).toBe('$9'))
  it('fractional amount keeps the cents', () => expect(formatMoney(950, 'USD', 'en')).toBe('$9.50'))
  it('zero-exponent currency is not divided by 100', () => {
    expect(formatMoney(500, 'JPY', 'en')).toBe(new Intl.NumberFormat('en', { style: 'currency', currency: 'JPY' }).format(500))
  })
  it('follows the locale', () => {
    const expected = new Intl.NumberFormat('de', { style: 'currency', currency: 'EUR', minimumFractionDigits: 0, maximumFractionDigits: 0 }).format(19)
    expect(formatMoney(1900, 'EUR', 'de')).toBe(expected)
  })
})

describe('checkoutTargets (EC-066-2.1, EC-066-2.2)', () => {
  const plans = [plan('free', 0, 0), plan('pro', 900, 9000), plan('business', 1900, 19000)]
  it('free user: pro and business', () => expect(checkoutTargets('free', plans, 'monthly')).toEqual(['pro', 'business']))
  it('a plan without a price for the interval is skipped', () => {
    const noBusiness = [plan('free', 0, 0), plan('pro', 900, 9000), plan('business', null, 19000)]
    expect(checkoutTargets('free', noBusiness, 'monthly')).toEqual(['pro'])
    expect(checkoutTargets('free', noBusiness, 'annual')).toEqual(['pro', 'business'])
  })
  it('paid users get none', () => {
    expect(checkoutTargets('pro', plans, 'monthly')).toEqual([])
    expect(checkoutTargets('business', plans, 'annual')).toEqual([])
  })
  it('unknown plan gets none', () => expect(checkoutTargets('enterprise', plans, 'monthly')).toEqual([]))
})

describe('fetchPlanCatalog', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('GETs /plans anonymously with a traceparent header', async () => {
    const seen: { url: string; init?: RequestInit }[] = []
    vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
      seen.push({ url, init })
      return new Response(JSON.stringify({ plans: [plan('pro', 900, 9000)] }), { status: 200 })
    })
    const plans = await fetchPlanCatalog()
    expect(plans).toHaveLength(1)
    expect(seen[0].url).toBe('http://localhost:8080/api/v1/plans')
    expect(seen[0].init?.credentials).toBeUndefined()
    expect((seen[0].init?.headers as Record<string, string>).traceparent).toBeTruthy()
  })
  it('a non-ok status rejects', async () => {
    vi.stubGlobal('fetch', async () => new Response(null, { status: 500 }))
    await expect(fetchPlanCatalog()).rejects.toThrow()
  })
  it('a body without a plans array gives []', async () => {
    vi.stubGlobal('fetch', async () => new Response('{}', { status: 200 }))
    expect(await fetchPlanCatalog()).toEqual([])
  })
})
