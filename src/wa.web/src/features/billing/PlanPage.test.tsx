// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import PlanPage from './PlanPage'
import App from '../../App'
import { clearSession, writeSession } from '../../core/auth/session'
import i18n from '../../core/i18n/init'
import type { StoredProfile } from '../../core/auth/session'
import { installMatchMediaStub } from '../../test/matchMediaStub'
import { formatMoney } from './planCatalog'
import type { PlanCatalogItemDto } from './planCatalog'
import type { PlanUsageDto } from './planUsage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const GB = 1024 * 1024 * 1024

function installLocalStorageShim(): void {
  const store = new Map<string, string>()
  const ls: Storage = {
    get length() { return store.size },
    clear: () => store.clear(),
    getItem: (k: string) => (store.has(k) ? store.get(k)! : null),
    key: (i: number) => Array.from(store.keys())[i] ?? null,
    removeItem: (k: string) => { store.delete(k) },
    setItem: (k: string, v: string) => { store.set(k, String(v)) },
  }
  Object.defineProperty(window, 'localStorage', { value: ls, configurable: true })
}

interface Call { url: string; init?: RequestInit }

function stubFetch(responder: (call: Call) => Response): Call[] {
  const calls: Call[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const call = { url: typeof input === 'string' ? input : String(input), init }
    calls.push(call)
    return responder(call)
  })
  return calls
}

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status })
}

function usage(partial: Partial<PlanUsageDto> = {}): PlanUsageDto {
  return {
    planCode: 'free',
    storage: { usedBytes: 1 * GB, allowedBytes: 5 * GB },
    activeTransfers: { used: 3, allowed: 20 },
    ...partial,
  }
}

async function render(onRedirect?: (url: string) => void, userId?: string): Promise<{ host: HTMLElement; cleanup: () => void }> {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  await act(async () => {
    void root.render(createElement(PlanPage, { onRedirect, userId }))
    await Promise.resolve()
  })
  await act(async () => { await Promise.resolve() })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

beforeEach(() => {
  installLocalStorageShim()
  installMatchMediaStub(false)
  clearSession()
})

afterEach(() => {
  vi.unstubAllGlobals()
  window.history.pushState('', '', '/')
})

async function click(el: Element): Promise<void> {
  await act(async () => {
    el.dispatchEvent(new MouseEvent('click', { bubbles: true }))
    await Promise.resolve()
    await Promise.resolve()
  })
}

function catalog(overrides: { businessMonthly?: number | null } = {}): { plans: PlanCatalogItemDto[] } {
  const limits = (n: number, extra: Partial<PlanCatalogItemDto['limits']> = {}): PlanCatalogItemDto['limits'] => ({
    maxTransferSize: 5 * n * GB, maxSingleFile: 5 * n * GB, storageQuota: 7 * n * GB, retentionDays: 7 * n, maxDownloads: 7777, maxEmails: 11 * n, activeTransfersMax: 20 * n, ...extra,
  })
  return {
    plans: [
      { code: 'free', name: 'Free', price: { currency: 'USD', monthly: 0, annual: 0, perSeatMonthly: null, billedPer: 'plan' }, limits: limits(1) },
      { code: 'pro', name: 'Pro', price: { currency: 'USD', monthly: 900, annual: 9000, perSeatMonthly: null, billedPer: 'plan' }, limits: limits(2) },
      {
        code: 'business',
        name: 'Business',
        price: { currency: 'USD', monthly: overrides.businessMonthly === undefined ? 1900 : overrides.businessMonthly, annual: 19000, perSeatMonthly: 1900, billedPer: 'seat' },
        limits: limits(3, { maxDownloads: null, activeTransfersMax: null }),
      },
    ],
  }
}

interface Rig { usage?: PlanUsageDto; plans?: unknown; plansStatus?: number; checkout?: () => Response; portal?: () => Response; me?: () => Response }

function route(rig: Rig): Call[] {
  return stubFetch((c) => {
    if (c.url.endsWith('/billing/plan')) return json(rig.usage ?? usage())
    if (c.url.endsWith('/plans')) return rig.plansStatus ? new Response(null, { status: rig.plansStatus }) : json(rig.plans ?? catalog())
    if (c.url.endsWith('/billing/checkout')) return rig.checkout ? rig.checkout() : json({ url: 'https://checkout.stripe.test/s1', sessionId: 's1' })
    if (c.url.endsWith('/billing/portal')) return rig.portal ? rig.portal() : json({ url: 'https://billing.stripe.test/p/1' })
    if (c.url.endsWith('/auth/me')) return rig.me ? rig.me() : new Response(null, { status: 404 })
    return new Response(null, { status: 404 })
  })
}

function headerOf(host: HTMLElement, code: string): HTMLElement {
  const names: Record<string, string> = { free: 'Free', pro: 'Pro', business: 'Business' }
  const th = Array.from(host.querySelectorAll<HTMLElement>('thead th[scope="col"]')).find((h) => h.querySelector('.bp-plan-name')?.textContent === names[code])
  if (!th) throw new Error(`no header for ${code}`)
  return th
}

function pill(host: HTMLElement, label: 'Monthly' | 'Annual'): HTMLElement {
  return Array.from(host.querySelectorAll<HTMLElement>('.bp-pill')).find((b) => b.textContent === label)!
}

describe('PlanPage (US-020-03, US-066-02)', () => {
  it('Free 3/20 and 1 GB of 5 GB: plan name, two meters; GET carries credentials (AC-020-3)', async () => {
    const calls = route({})
    const { host, cleanup } = await render()

    const usageCall = calls.find((c) => c.url.endsWith('/billing/plan'))!
    expect(usageCall.url).toBe('http://localhost:8080/api/v1/billing/plan')
    expect(usageCall.init?.credentials).toBe('include')
    expect(host.textContent).toContain('Current plan: Free')
    const meters = host.querySelectorAll('[role="meter"]')
    expect(meters).toHaveLength(2)
    expect(meters[0].getAttribute('aria-valuetext')).toBe('1.00 GB of 5.00 GB')
    expect(meters[1].getAttribute('aria-valuetext')).toBe('3 of 20')
    expect(meters[1].getAttribute('aria-valuenow')).toBe('3')
    expect(meters[1].getAttribute('aria-valuemax')).toBe('20')
    expect(host.querySelector('.bp-upgrade-highlight')).toBeNull()
    cleanup()
  })

  it('Business with unlimited active transfers: shows the infinity sign, no checkout button', async () => {
    route({ usage: usage({ planCode: 'business', storage: { usedBytes: 0, allowedBytes: 1024 * GB }, activeTransfers: { used: 500, allowed: null } }) })
    const { host, cleanup } = await render()

    expect(host.textContent).toContain('Current plan: Business')
    const active = host.querySelector('[data-testid="bp-meter-active"]')!
    expect(active.getAttribute('aria-valuetext')).toBe('500 of ∞')
    expect(active.hasAttribute('aria-valuemax')).toBe(false)
    expect(host.querySelector('.bp-choose')).toBeNull()
    cleanup()
  })

  it('Free at 20/20: active meter full, choose buttons highlighted, at-limit status line shown', async () => {
    route({ usage: usage({ activeTransfers: { used: 20, allowed: 20 } }) })
    const { host, cleanup } = await render()

    expect(host.querySelector('[data-testid="bp-meter-active"]')!.classList.contains('bp-meter-full')).toBe(true)
    const choose = host.querySelectorAll('.bp-choose')
    expect(choose.length).toBeGreaterThan(0)
    choose.forEach((b) => expect(b.classList.contains('bp-upgrade-highlight')).toBe(true))
    expect(host.querySelector('[role="status"]')!.textContent).toContain('plan limit')
    cleanup()
  })

  it('over quota 100/20: active meter carries bp-meter-over', async () => {
    route({ usage: usage({ activeTransfers: { used: 100, allowed: 20 } }) })
    const { host, cleanup } = await render()

    const active = host.querySelector('[data-testid="bp-meter-active"]')!
    expect(active.classList.contains('bp-meter-over')).toBe(true)
    expect(active.getAttribute('aria-valuenow')).toBe('20')
    cleanup()
  })

  it('AC-066-2.1: Free sees usage and the comparison with its own column marked; limits come from the catalogue', async () => {
    route({})
    const { host, cleanup } = await render()

    expect(host.querySelectorAll('[role="meter"]')).toHaveLength(2)
    const free = headerOf(host, 'free')
    expect(free.classList.contains('bp-col-current')).toBe(true)
    expect(free.textContent).toContain('Your plan')
    expect(headerOf(host, 'pro').classList.contains('bp-col-current')).toBe(false)
    expect(free.getAttribute('aria-describedby')).toBe('bp-current-free')
    expect(host.querySelector('#bp-current-free')!.textContent).toBe('Your plan')
    const table = host.querySelector('table')!
    expect(table.textContent).toContain(new Intl.NumberFormat('en').format(7777))
    expect(table.textContent).toContain('Unlimited')
    expect(table.textContent).toContain('10 GB')
    expect(host.querySelector('[role="region"]')!.getAttribute('aria-labelledby')).toBe('bp-compare-heading')
    cleanup()
  })

  it('AC-066-2.2: the Annual pill switches every price; Monthly pill switches back', async () => {
    route({})
    const { host, cleanup } = await render()

    const monthly = (code: string, minor: number) => expect(headerOf(host, code).textContent).toContain(`${formatMoney(minor, 'USD', 'en')} a month`)
    expect(headerOf(host, 'free').textContent).not.toMatch(/a month|a year|\$/)
    monthly('pro', 900)
    monthly('business', 1900)
    expect(pill(host, 'Monthly').getAttribute('aria-pressed')).toBe('true')

    await click(pill(host, 'Annual'))
    const yearly = (code: string, minor: number) => expect(headerOf(host, code).textContent).toContain(`${formatMoney(minor, 'USD', 'en')} a year`)
    expect(headerOf(host, 'free').textContent).not.toMatch(/a month|a year|\$/)
    yearly('pro', 9000)
    yearly('business', 19000)
    expect(pill(host, 'Annual').getAttribute('aria-pressed')).toBe('true')
    expect(pill(host, 'Monthly').getAttribute('aria-pressed')).toBe('false')

    await click(pill(host, 'Monthly'))
    expect(headerOf(host, 'pro').textContent).toContain('a month')
    cleanup()
  })

  it('AC-066-2.2: prices follow the active language', async () => {
    route({})
    await i18n.changeLanguage('de')
    try {
      const { host, cleanup } = await render()
      expect(host.querySelector('thead')!.textContent).toContain(formatMoney(900, 'USD', 'de'))
      cleanup()
    } finally {
      await i18n.changeLanguage('en')
    }
  })

  it('shows the per-seat line for a seat-billed plan', async () => {
    route({})
    const { host, cleanup } = await render()
    expect(headerOf(host, 'business').textContent).toContain(`${formatMoney(1900, 'USD', 'en')} per seat a month`)
    expect(headerOf(host, 'pro').textContent).not.toContain('per seat')
    cleanup()
  })

  it.each([['pro', 'monthly'], ['pro', 'annual'], ['business', 'monthly'], ['business', 'annual']] as const)(
    'AC-066-2.3: choose %s on %s posts exactly that plan and interval, then onRedirect(url)',
    async (code, interval) => {
      const calls = route({})
      const onRedirect = vi.fn()
      const { host, cleanup } = await render(onRedirect)

      if (interval === 'annual') await click(pill(host, 'Annual'))
      await click(host.querySelector(`button[data-plan="${code}"]`)!)

      const post = calls.find((c) => c.url.endsWith('/billing/checkout'))!
      expect(post.init?.method).toBe('POST')
      expect(post.init?.credentials).toBe('include')
      expect(post.init?.body).toBe(JSON.stringify({ planCode: code, interval }))
      expect(onRedirect).toHaveBeenCalledWith('https://checkout.stripe.test/s1')
      cleanup()
    },
  )

  it('EC-066-2.1: a Free user is offered Pro and Business; a plan without a price for the interval gets no button', async () => {
    route({ plans: catalog({ businessMonthly: null }) })
    const { host, cleanup } = await render()

    expect(host.querySelector('button[data-plan="pro"]')).not.toBeNull()
    expect(host.querySelector('button[data-plan="business"]')).toBeNull()
    expect(host.querySelector('button[data-plan="free"]')).toBeNull()
    expect(headerOf(host, 'business').textContent).toContain('No price set')
    await click(pill(host, 'Annual'))
    expect(host.querySelector('button[data-plan="business"]')).not.toBeNull()
    cleanup()
  })

  it('EC-066-2.1: with both prices set a Free user sees two choose buttons', async () => {
    route({})
    const { host, cleanup } = await render()
    expect(host.querySelectorAll('.bp-choose')).toHaveLength(2)
    cleanup()
  })

  it.each(['pro', 'business'])('EC-066-2.2: %s user gets Manage billing and no checkout button; null url shows the failed alert', async (planCode) => {
    let portalUrl: string | null = 'https://billing.stripe.test/p/1'
    const calls = route({ usage: usage({ planCode }), portal: () => json({ url: portalUrl, fallback: portalUrl ? null : 'upgrade' }) })
    const onRedirect = vi.fn()
    const { host, cleanup } = await render(onRedirect)

    expect(host.querySelector('.bp-choose')).toBeNull()
    const manage = host.querySelector('.bp-manage')!
    expect(manage.textContent).toBe('Manage billing')
    await click(manage)
    expect(calls.some((c) => c.url.endsWith('/billing/portal'))).toBe(true)
    expect(onRedirect).toHaveBeenCalledWith('https://billing.stripe.test/p/1')

    portalUrl = null
    onRedirect.mockClear()
    await click(host.querySelector('.bp-manage')!)
    expect(onRedirect).not.toHaveBeenCalled()
    expect(host.querySelector('[role="alert"]')!.textContent).toContain('Could not start the upgrade')
    cleanup()
  })

  it('EC-066-2.3: a failed checkout keeps plan and interval, re-enables the buttons and a retry sends the same body', async () => {
    let fail = true
    const calls = route({ checkout: () => (fail ? new Response(null, { status: 503 }) : json({ url: 'https://checkout.stripe.test/s2', sessionId: 's2' })) })
    const onRedirect = vi.fn()
    const { host, cleanup } = await render(onRedirect)

    await click(pill(host, 'Annual'))
    await click(host.querySelector('button[data-plan="pro"]')!)

    expect(onRedirect).not.toHaveBeenCalled()
    expect(host.querySelector('[role="alert"]')!.textContent).toContain('Pro')
    expect(pill(host, 'Annual').getAttribute('aria-pressed')).toBe('true')
    expect(headerOf(host, 'pro').classList.contains('bp-col-selected')).toBe(true)
    host.querySelectorAll<HTMLButtonElement>('.bp-choose').forEach((b) => expect(b.disabled).toBe(false))

    fail = false
    await click(host.querySelector('button[data-plan="pro"]')!)
    const posts = calls.filter((c) => c.url.endsWith('/billing/checkout'))
    expect(posts).toHaveLength(2)
    expect(posts[1].init?.body).toBe(posts[0].init?.body)
    expect(posts[1].init?.body).toBe('{"planCode":"pro","interval":"annual"}')
    expect(onRedirect).toHaveBeenCalledWith('https://checkout.stripe.test/s2')
    cleanup()
  })

  it('catalogue 500: meters still render, load-failed alert, no table and no choose button', async () => {
    route({ plansStatus: 500 })
    const { host, cleanup } = await render()

    expect(host.querySelectorAll('[role="meter"]')).toHaveLength(2)
    expect(host.querySelector('[role="alert"]')!.textContent).toContain('Could not load the plan comparison')
    expect(host.querySelector('table')).toBeNull()
    expect(host.querySelector('.bp-choose')).toBeNull()
    cleanup()
  })

  it('GET 500 shows the load-failed alert', async () => {
    stubFetch(() => new Response(null, { status: 500 }))
    const { host, cleanup } = await render()

    expect(host.querySelector('[role="alert"]')!.textContent).toContain('Could not load your plan')
    expect(host.querySelector('[role="meter"]')).toBeNull()
    cleanup()
  })

  describe('T-040-04-02 organization plan', () => {
    const ORG_ME = () => json({
      userId: 'u1',
      workspace: { id: 'w1', name: 'General', planCode: 'business', limits: { maxTransferSize: 100 * GB, maxSingleFile: 100 * GB, retentionDays: 90, maxEmails: 200, storageQuota: 1024 * GB, activeTransfersMax: null } },
    })

    it('org member: two blocks, org plan name and limits shown', async () => {
      route({ me: ORG_ME })
      const { host, cleanup } = await render(undefined, 'u1')
      const headings = Array.from(host.querySelectorAll('.bp-block-heading')).map((h) => h.textContent)
      expect(headings).toEqual(['Your personal plan', 'Your organization plan (applies to work transfers)'])
      const org = host.querySelector('.bp-org')!.textContent!
      expect(org).toContain('Business')
      expect(org).toContain('Work transfers sent from General use this plan.')
      expect(org).toContain('Largest transfer: 100.0 GB')
      expect(org).toContain('Active transfers: ∞')
      expect(org).toContain('Files kept for 90 days')
      cleanup()
    })

    it('no workspace: one block, no personal heading', async () => {
      route({ me: () => json({ userId: 'u1' }) })
      const { host, cleanup } = await render(undefined, 'u1')
      expect(host.querySelector('.bp-block-heading')).toBeNull()
      expect(host.querySelector('.bp-org')).toBeNull()
      cleanup()
    })

    it('me fails: page as today', async () => {
      route({ me: () => new Response(null, { status: 500 }) })
      const { host, cleanup } = await render(undefined, 'u1')
      expect(host.querySelector('.bp-org')).toBeNull()
      expect(host.querySelector('[role="meter"]')).not.toBeNull()
      cleanup()
    })

    it('without userId no /auth/me call', async () => {
      const calls = route({ me: ORG_ME })
      const { host, cleanup } = await render()
      expect(calls.some((c) => c.url.endsWith('/auth/me'))).toBe(false)
      expect(host.querySelector('.bp-org')).toBeNull()
      cleanup()
    })
  })

  it('full App: signed-in session at /account/plan renders PlanPage, not AuthPage', async () => {
    route({})
    const profile: StoredProfile = { userId: 'u1', email: 'a@b.c', displayName: 'A', theme: 'system', planCode: 'free' }
    writeSession(profile)
    window.history.pushState('', '', '/account/plan')

    const host = document.createElement('div')
    document.body.appendChild(host)
    const root = createRoot(host)
    await act(async () => {
      void root.render(createElement(App))
      await Promise.resolve()
    })
    await act(async () => { await Promise.resolve() })

    await vi.waitFor(() => expect(host.querySelector('.bp')).not.toBeNull()) // the page is lazy (T-040-04-02)
    await vi.waitFor(() => expect(host.querySelector('[role="meter"]')).not.toBeNull())
    root.unmount()
    host.remove()
  })
})
