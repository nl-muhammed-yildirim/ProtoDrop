// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { renderToStaticMarkup } from 'react-dom/server'
import { beforeAll, beforeEach, afterEach, describe, expect, it, vi } from 'vitest'

import App from './App'
import { writeSession, clearSession, readSession } from './core/auth/session'
// T-015-02 (FR-015-4): jsdom has no window.matchMedia — the useSystemTheme effect needs a controllable stub.
import type { MatchMediaStub } from './test/matchMediaStub'
import { installMatchMediaStub } from './test/matchMediaStub'
// T-015-02: mirrors index.html's pre-paint script (jsdom never runs it) to seed each test's initial data-theme.
import { resolveTheme } from './core/theme/resolveTheme'
import { useUploadEngine } from './core/upload/UploadEngine'
import { initialFlow } from './features/landing/sendFlow'
import { resetSendFlowForTests, sendFlow, useSendFlow } from './features/landing/sendFlowStore'
import { resetFeatureGates } from './core/features/featureGates'

// The jsdom environment here has no localStorage. Provide a minimal in-memory shim so the
// client-side session persistence (App's lazy-init readSession / TopBar switch) is testable
// without touching production code. This is a test-only polyfill.
function installLocalStorageShim(): void {
  if (typeof window === 'undefined') return
  const store = new Map<string, string>()
  const ls: Storage = {
    get length() { return store.size },
    clear: () => store.clear(),
    getItem: (k: string) => (store.has(k) ? store.get(k)! : null),
    key: (i: number) => Array.from(store.keys())[i] ?? null,
    removeItem: (k: string) => { store.delete(k); },
    setItem: (k: string, v: string) => { store.set(k, String(v)); },
  }
  Object.defineProperty(window, 'localStorage', { value: ls, configurable: true })
}

// T-015-02 (FR-015-4): jsdom has no window.matchMedia — App's useSystemTheme effect needs a controllable stub.
let mqStub: MatchMediaStub
beforeAll(() => {
  installLocalStorageShim()
  mqStub = installMatchMediaStub(false)   // initial OS preference: light (matches=false).
})

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

// Client mount (not renderToStaticMarkup): the session is read in a useState lazy initializer that
// touches window.localStorage — SSR renders the guest state. The landing assertion below stays
// renderToStaticMarkup per the plan's "must stay green" note; only the signed-in TopBar test needs
// the client mount so writeSession() → App's lazy initializer sees the stored profile (jsdom has window).
function renderClientApp(): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => {
    void root.render(createElement(App))
  })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

beforeEach(() => {
  clearSession()
})

// T-015-02: data-theme lives on the shared jsdom documentElement — start each test clean (jsdom's initial state)
// and leave it clean so other files' tests don't inherit a leftover value.
beforeEach(() => { document.documentElement.removeAttribute('data-theme') })

afterEach(() => { document.documentElement.removeAttribute('data-theme') })

describe('App landing', () => {
  it('renders the drop zone heading and ARIA (F-TRF-001)', () => {
    const html = renderToStaticMarkup(<App />)
    expect(html).toContain('<h1 class="dz-title">Send your files.</h1>')
    expect(html).toContain('aria-label="Upload files"')
  })

  it('guest (no session in localStorage) renders the "Sign in" TopBar button (T-008-03)', () => {
    const html = renderToStaticMarkup(<App />)
    expect(html).toContain('<button type="button" class="tb-signin"')
  })

  it('signed-in (session in localStorage) renders the initial-letter avatar and NO "Sign in" button (T-008-03)', () => {
    writeSession({ userId: 'u1', email: 'a@b.c', displayName: 'Ada Lovelace', theme: 'system', planCode: 'free' })
    const { host, cleanup } = renderClientApp()
    expect(host.innerHTML).toContain('<button type="button" class="tb-avatar"')
    expect(host.innerHTML).not.toContain('class="tb-signin"')
    cleanup()
  })
})

describe('App SPA 404 (T-013-02, AC-013-4)', () => {
  it('wordmark link from a 404 page lands on the home screen (T-060-01-01, AC-060-1.2)', () => {
    window.history.pushState('', '', '/no-such-page')
    const { host, cleanup } = renderClientApp()
    expect(host.innerHTML).toContain('Oops')
    act(() => {
      host.querySelector('.tb-wordmark')!.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 }))
    })
    expect(window.location.pathname).toBe('/')
    expect(host.innerHTML).toContain('class="dz-title"')
    cleanup()
    window.history.pushState('', '', '/')
  })

  it('unknown route renders the 404 screen copy + one action, no stack trace or raw code visible', () => {
    // Set pathname to an unknown route before rendering.
    window.history.pushState('', '', '/nonexistent-route')
    const html = renderToStaticMarkup(<App />)
    expect(html).toContain('Oops — this page moved.')
    expect(html).toContain('Go to home')
    // No stack trace or raw code visible.
    expect(html).not.toContain('ErrorBoundary')
    expect(html).not.toContain('componentDidCatch')
    // Reset pathname for other tests.
    window.history.pushState('', '', '/')
  })

  it("'/' still renders landing (regression guard)", () => {
    const html = renderToStaticMarkup(<App />)
    expect(html).toContain('<h1 class="dz-title">Send your files.</h1>')
  })
})

describe('App live OS theme tracking (T-015-02, FR-015-4 / AC-015-3)', () => {
  // jsdom never runs index.html's pre-paint script — mirror it here so each test starts from the same
  // state a real browser load would produce (explicit attribute before React mounts).
  function simulatePrePaintBootstrap(stored: 'system' | 'light' | 'dark' | undefined): void {
    document.documentElement.setAttribute('data-theme', resolveTheme(stored, mqStub.matches))
  }

  it("guest + OS dark → data-theme=\"dark\" live without reload (AC-015-3)", async () => {
    mqStub.flipMatches(false)   // initial OS preference: light.
    simulatePrePaintBootstrap(undefined)   // guest — index.html resolves the OS preference pre-paint.
    const { cleanup } = renderClientApp()

    expect(document.documentElement.getAttribute('data-theme')).toBe('light')   // bootstrap state before any change.

    mqStub.flipMatches(true)  // user switches their OS to dark with the tab open…
    await act(async () => { mqStub.fireChange() })

    expect(document.documentElement.getAttribute('data-theme')).toBe('dark')   // …the listener did it live, no reload (AC-015-3).
    cleanup()
  })

  it("explicit light does NOT follow an OS change to dark (EC-015-1)", async () => {
    mqStub.flipMatches(false)  // initial OS preference: light.
    writeSession({ userId: 'u1', email: 'a@b.c', displayName: 'Ada Lovelace', theme: 'light', planCode: 'free' })
    simulatePrePaintBootstrap('light')   // index.html honors the stored explicit choice pre-paint.
    const { cleanup } = renderClientApp()

    expect(document.documentElement.getAttribute('data-theme')).toBe('light')   // bootstrap state before any change.

    mqStub.flipMatches(true)                  // OS flips to dark while in explicit mode…
    await act(async () => { mqStub.fireChange() })

    expect(document.documentElement.getAttribute('data-theme')).toBe('light')  // …and the app stays light (EC-015-1).
    cleanup()
  })

  it("explicit dark does NOT follow an OS change to light (EC-015-1)", async () => {
    mqStub.flipMatches(true)   // initial OS preference: dark.
    writeSession({ userId: 'u1', email: 'a@b.c', displayName: 'Ada Lovelace', theme: 'dark', planCode: 'free' })
    simulatePrePaintBootstrap('dark')   // index.html honors the stored explicit choice pre-paint.
    const { cleanup } = renderClientApp()

    expect(document.documentElement.getAttribute('data-theme')).toBe('dark')   // bootstrap state before any change.

    mqStub.flipMatches(false)                // OS flips to light while in explicit mode…
    await act(async () => { mqStub.fireChange() })

    expect(document.documentElement.getAttribute('data-theme')).toBe('dark')   // …and the app stays dark (EC-015-1).
    cleanup()
  })

  it("TopBar-initiated theme change persists to the session mirror so the next paint's bootstrap reads it (AC-015-1 client half)", async () => {
    vi.stubGlobal('fetch', vi.fn(() => Promise.reject(new Error('offline'))))   // opening the menu starts the lazy role lookup; keep it off the network.
    writeSession({ userId: 'u1', email: 'a@b.c', displayName: 'Ada Lovelace', theme: 'system', planCode: 'free' })
    const { host, cleanup } = renderClientApp()

    const avatar = host.querySelector('.tb-avatar') as HTMLButtonElement
    await act(async () => { avatar.dispatchEvent(new MouseEvent('click', { bubbles: true })) })
    const dark = Array.from(host.querySelectorAll('.tb-theme-option')).find((b) => b.textContent === 'Dark') as HTMLButtonElement
    await act(async () => {
      dark.dispatchEvent(new MouseEvent('click', { bubbles: true }))   // the toggle fires only onThemeChange — App persists the mirror.
    })

    expect(readSession()?.theme).toBe('dark')   // index.html's pre-paint bootstrap will resolve dark before first paint next load (AC-015-1).
    expect(document.documentElement.getAttribute('data-theme')).toBe('dark')
    cleanup()
    vi.unstubAllGlobals()
  })

  it('account menu: Plan and billing navigates in-app to /account/plan and closes the panel (T-060-02-01, AC-060-2.1)', async () => {
    vi.stubGlobal('fetch', vi.fn(() => Promise.reject(new Error('offline'))))
    writeSession({ userId: 'u1', email: 'a@b.c', displayName: 'Ada Lovelace', theme: 'system', planCode: 'free' })
    const { host, cleanup } = renderClientApp()

    await act(async () => { (host.querySelector('.tb-avatar') as HTMLButtonElement).dispatchEvent(new MouseEvent('click', { bubbles: true })) })
    const plan = host.querySelector('.tb-dropdown a[href="/account/plan"]') as HTMLAnchorElement
    expect(plan.textContent).toBe('Plan and billing')
    await act(async () => { plan.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 })) })

    expect(window.location.pathname).toBe('/account/plan')
    expect(host.querySelector('.tb-dropdown')).toBeNull()
    cleanup()
    window.history.pushState('', '', '/')
    vi.unstubAllGlobals()
  })
})

describe('App landing sections (US-062-02)', () => {
  it('EC-062-2.1: the bands show on the empty landing and unmount once a file is staged', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/')
    const { host, cleanup } = renderClientApp()
    expect(host.querySelector('.lp-lifecycle')).not.toBeNull()
    expect(host.querySelector('.lp-preview')).not.toBeNull()
    act(() => { sendFlow.addFiles([{ name: 'a.txt', size: 1, file: new File(['a'], 'a.txt') }]) })
    expect(host.querySelector('.lp-lifecycle')).toBeNull()
    expect(host.querySelector('.lp-preview')).toBeNull()
    expect(host.querySelector('.sl')).not.toBeNull()
    act(() => { useUploadEngine.getState().reset(); resetSendFlowForTests() })
    cleanup()
    vi.unstubAllGlobals()
  })

  it('AC-062-5.1: the FAQ is the last landing band and unmounts once a file is staged', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/')
    const { host, cleanup } = renderClientApp()
    expect(host.querySelector('#lp-faq')).not.toBeNull()
    expect([...host.querySelectorAll('.lp-band')].at(-1)?.id).toBe('lp-faq')
    act(() => { sendFlow.addFiles([{ name: 'a.txt', size: 1, file: new File(['a'], 'a.txt') }]) })
    expect(host.querySelector('#lp-faq')).toBeNull()
    act(() => { useUploadEngine.getState().reset(); resetSendFlowForTests() })
    cleanup()
    vi.unstubAllGlobals()
  })
})

describe('App site footer (US-062-05)', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
    useUploadEngine.getState().reset()
    window.history.pushState('', '', '/')
  })

  it('guest at / gets the footer as the last child inside main with a picker, and it stays once a file is staged', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/')
    const { host, cleanup } = renderClientApp()
    const footer = host.querySelector('main > footer.sf:last-child')
    expect(footer).not.toBeNull()
    expect(host.querySelector('main + footer.sf')).toBeNull()
    expect(footer!.querySelector('select')).not.toBeNull()
    act(() => { sendFlow.addFiles([{ name: 'a.txt', size: 1, file: new File(['a'], 'a.txt') }]) })
    expect(host.querySelector('footer.sf')).not.toBeNull()
    act(() => { useUploadEngine.getState().reset(); resetSendFlowForTests() })
    cleanup()
  })

  it('guest on the public 404 page still gets the footer', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/no-such-page')
    const { host, cleanup } = renderClientApp()
    expect(host.querySelector('footer.sf')).not.toBeNull()
    cleanup()
  })

  it('signed-in user gets no footer (language lives in Profile)', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    writeSession({ userId: 'u1', email: 'a@b.c', displayName: 'Ada Lovelace', theme: 'system', planCode: 'free' })
    window.history.pushState('', '', '/')
    const { host, cleanup } = renderClientApp()
    expect(host.querySelector('footer.sf')).toBeNull()
    cleanup()
    clearSession()
  })
})

describe('App gated Collect section (US-062-04)', () => {
  const urls: string[] = []

  function stubApi(gateOn: boolean | 'reject'): void {
    urls.length = 0
    vi.stubGlobal('fetch', vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
      urls.push(url)
      if (url.endsWith('/features')) {
        if (gateOn === 'reject') return Promise.reject(new Error('offline'))
        return Promise.resolve(new Response(JSON.stringify({ 'feature.collect': gateOn })))
      }
      if (url.endsWith('/billing/plan')) return Promise.resolve(new Response(JSON.stringify({ features: { collect: false } })))
      if (url.endsWith('/auth/login') && init?.method === 'POST') {
        return Promise.resolve(new Response(JSON.stringify({ userId: 'u1', email: 'a@b.c', displayName: 'A', theme: 'system', planCode: 'free' })))
      }
      return new Promise(() => {})
    }))
  }

  async function flush(): Promise<void> {
    for (let i = 0; i < 6; i++) await act(async () => { await Promise.resolve() })
  }

  function setNativeValue(el: HTMLInputElement, value: string): void {
    const proto = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value')
    ;(proto?.set as ((v: string) => void) | undefined)?.call(el, value)
    el.dispatchEvent(new Event('input', { bubbles: true }))
  }

  beforeEach(() => {
    resetFeatureGates()
    useUploadEngine.getState().reset()
    window.history.pushState('', '', '/')
  })
  afterEach(() => {
    vi.unstubAllGlobals()
    resetFeatureGates()
    useUploadEngine.getState().reset()
    window.history.pushState('', '', '/')
  })

  it('AC-062-4.1 / EC-062-4.1: gate on shows the band, CTA and header link from the anonymous features read', async () => {
    stubApi(true)
    const { host, cleanup } = renderClientApp()
    await flush()
    expect(host.querySelector('#lp-collect')).not.toBeNull()
    expect(host.querySelector('a.lp-cta')).not.toBeNull()
    expect(host.querySelector('a.tb-collect')).not.toBeNull()
    expect(urls.some((u) => u.endsWith('/features'))).toBe(true)
    cleanup()
  })

  it('AC-062-4.2: gate off removes the band and the header link', async () => {
    stubApi(false)
    const { host, cleanup } = renderClientApp()
    await flush()
    expect(host.querySelector('#lp-collect')).toBeNull()
    expect(host.querySelector('.tb-collect')).toBeNull()
    cleanup()
  })

  it('AC-062-4.2: a failing features read fails closed', async () => {
    stubApi('reject')
    const { host, cleanup } = renderClientApp()
    await flush()
    expect(host.querySelector('#lp-collect')).toBeNull()
    expect(host.querySelector('.tb-collect')).toBeNull()
    cleanup()
  })

  it('the header link leaves with the band once a file is staged', async () => {
    stubApi(true)
    const { host, cleanup } = renderClientApp()
    await flush()
    expect(host.querySelector('.tb-collect')).not.toBeNull()
    act(() => { sendFlow.addFiles([{ name: 'a.txt', size: 1, file: new File(['a'], 'a.txt') }]) })
    expect(host.querySelector('#lp-collect')).toBeNull()
    expect(host.querySelector('.tb-collect')).toBeNull()
    cleanup()
  })

  it('AC-062-4.3: a guest signs in first, stays on /collections/new and a Free user sees the plan requirement', async () => {
    stubApi(true)
    const { host, cleanup } = renderClientApp()
    await flush()
    act(() => { host.querySelector('a.lp-cta')!.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 })) })
    await flush()
    expect(window.location.pathname).toBe('/collections/new')
    const email = host.querySelector('#auth-email') as HTMLInputElement
    expect(email).not.toBeNull()
    setNativeValue(email, 'a@b.c')
    setNativeValue(host.querySelector('#auth-password') as HTMLInputElement, 'password123')
    await act(async () => {
      host.querySelector('.au-continue-btn')!.dispatchEvent(new MouseEvent('click', { bubbles: true }))
      await Promise.resolve()
    })
    await flush()
    expect(window.location.pathname).toBe('/collections/new')
    expect(host.textContent).toContain('Collect requires Pro.')
    expect(host.querySelector('a.pf-plan-link')?.getAttribute('href')).toBe('/account/plan')
    cleanup()
  })

  it('regression: signing in from /account still goes home', async () => {
    stubApi(false)
    window.history.pushState('', '', '/account')
    const { host, cleanup } = renderClientApp()
    await flush()
    setNativeValue(host.querySelector('#auth-email') as HTMLInputElement, 'a@b.c')
    setNativeValue(host.querySelector('#auth-password') as HTMLInputElement, 'password123')
    await act(async () => {
      host.querySelector('.au-continue-btn')!.dispatchEvent(new MouseEvent('click', { bubbles: true }))
      await Promise.resolve()
    })
    await flush()
    expect(window.location.pathname).toBe('/')
    cleanup()
  })
})

describe('App landing plans (US-062-03)', () => {
  const GB = 1024 * 1024 * 1024
  const limits = { maxTransferSize: 5 * GB, maxSingleFile: 5 * GB, storageQuota: 7 * GB, retentionDays: 7, maxDownloads: 7777, maxEmails: 11, activeTransfersMax: 20 }
  const plans = {
    plans: [
      { code: 'free', name: 'Free', price: { currency: 'USD', monthly: 0, annual: 0, perSeatMonthly: null, billedPer: 'plan' }, limits },
      { code: 'pro', name: 'Pro', price: { currency: 'USD', monthly: 900, annual: 9000, perSeatMonthly: null, billedPer: 'plan' }, limits },
      { code: 'business', name: 'Business', price: { currency: 'USD', monthly: 1900, annual: 19000, perSeatMonthly: null, billedPer: 'plan' }, limits },
    ],
  }

  function stubApi(): void {
    vi.stubGlobal('fetch', vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
      if (url.endsWith('/plans')) return Promise.resolve(new Response(JSON.stringify(plans)))
      if (url.endsWith('/features')) return Promise.resolve(new Response(JSON.stringify({ 'feature.collect': false })))
      if (url.endsWith('/billing/plan')) {
        return Promise.resolve(new Response(JSON.stringify({ planCode: 'free', storage: { usedBytes: 0, allowedBytes: GB }, activeTransfers: { used: 0, allowed: 3 } })))
      }
      if (url.endsWith('/auth/login') && init?.method === 'POST') {
        return Promise.resolve(new Response(JSON.stringify({ userId: 'u1', email: 'a@b.c', displayName: 'A', theme: 'system', planCode: 'free' })))
      }
      return new Promise(() => {})
    }))
  }

  async function flush(): Promise<void> {
    for (let i = 0; i < 6; i++) await act(async () => { await Promise.resolve() })
  }

  function setNativeValue(el: HTMLInputElement, value: string): void {
    const proto = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value')
    ;(proto?.set as ((v: string) => void) | undefined)?.call(el, value)
    el.dispatchEvent(new Event('input', { bubbles: true }))
  }

  beforeEach(() => {
    resetFeatureGates()
    useUploadEngine.getState().reset()
    window.history.pushState('', '', '/')
  })
  afterEach(() => {
    vi.unstubAllGlobals()
    resetFeatureGates()
    useUploadEngine.getState().reset()
    window.history.pushState('', '', '/')
  })

  it('AC-062-3.2: a guest chooses Pro, signs in and lands on the plan page', async () => {
    stubApi()
    const { host, cleanup } = renderClientApp()
    await flush()
    const band = host.querySelector('#lp-plans')!
    const faq = host.querySelector('#lp-faq')!
    expect(band).not.toBeNull()
    expect(band.compareDocumentPosition(faq) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    act(() => { host.querySelector('a.bp-choose[data-plan="pro"]')!.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 })) })
    await flush()
    expect(window.location.pathname).toBe('/account/plan')
    setNativeValue(host.querySelector('#auth-email') as HTMLInputElement, 'a@b.c')
    setNativeValue(host.querySelector('#auth-password') as HTMLInputElement, 'password123')
    await act(async () => {
      host.querySelector('.au-continue-btn')!.dispatchEvent(new MouseEvent('click', { bubbles: true }))
      await Promise.resolve()
    })
    await flush()
    expect(window.location.pathname).toBe('/account/plan')
    expect(host.querySelector('.bp-card')).not.toBeNull()
    expect(host.querySelector('h1.pf-heading')?.textContent).toBe('Your plan')
    cleanup()
  })
})

describe('App leave warning (T-064-05-02, spec 5.5)', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
    useUploadEngine.getState().reset()
    resetSendFlowForTests()
    window.history.pushState('', '', '/')
  })
  const stage = (): void => { act(() => { sendFlow.addFiles([{ name: 'a.txt', size: 1, file: new File(['a'], 'a.txt') }]) }) }
  const beforeUnload = (): boolean => {
    const ev = new Event('beforeunload', { cancelable: true })
    window.dispatchEvent(ev)
    return ev.defaultPrevented
  }

  const MADE = { kind: 'made', id: 't1', linkId: 'lnk1' } as const
  const flowIn = (patch: Partial<typeof initialFlow>): void => { act(() => { useSendFlow.setState({ flow: { ...initialFlow, ...patch } }) }) }

  it('L-1: the browser warning stands only while a file is on the landing', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/')
    const { cleanup } = renderClientApp()
    expect(beforeUnload()).toBe(false)
    stage()
    expect(beforeUnload()).toBe(true)
    act(() => { useUploadEngine.getState().reset() })
    expect(beforeUnload()).toBe(false)
    cleanup()
  })

  it('L-1 per state: Editing with files, Waiting, Finalizing, Sending and Unconfirmed warn; Empty and Sent do not', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/')
    const { cleanup } = renderClientApp()
    expect(beforeUnload()).toBe(false) // Empty
    stage()
    expect(beforeUnload()).toBe(true) // Editing with files
    flowIn({ s: 'Waiting', intent: 'linkOnly' })
    expect(beforeUnload()).toBe(true)
    flowIn({ s: 'Finalizing', intent: 'linkOnly' })
    expect(beforeUnload()).toBe(true)
    flowIn({ s: 'Sending', intent: 'linkOnly', transfer: MADE })
    expect(beforeUnload()).toBe(true)
    flowIn({ s: 'Unconfirmed', intent: 'linkOnly', transfer: MADE, unknownSend: true, unconfirmed: { wait: false } })
    expect(beforeUnload()).toBe(true)
    flowIn({ s: 'Sent', intent: 'linkOnly', transfer: MADE, sent: { recipientCount: 0, scheduledSendAt: null, sentAtMs: Date.now(), expiresAt: '2030-01-01T00:00:00Z' } })
    expect(beforeUnload()).toBe(false) // Sent, although a row is still staged
    cleanup()
  })

  it('L-1: Finalizing, Sending and Unconfirmed warn also when no row is left, and the listener is removed when not needed', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/')
    const { cleanup } = renderClientApp()
    for (const s of ['Finalizing', 'Sending', 'Unconfirmed'] as const) {
      flowIn({ s, transfer: MADE })
      expect(beforeUnload()).toBe(true)
    }
    flowIn({})
    expect(beforeUnload()).toBe(false)
    cleanup()
  })

  it('L-2: an in-app page change asks nothing and keeps the rows and the typed details', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/')
    const { host, cleanup } = renderClientApp()
    stage()
    act(() => { useSendFlow.getState().setDetails({ fromName: 'Ann', note: 'Hello', recipientsRaw: 'a@example.com' }) })
    act(() => { window.history.pushState('', '', '/pricing'); window.dispatchEvent(new PopStateEvent('popstate')) })
    expect(host.querySelector('.pf-modal')).toBeNull()
    expect(window.location.pathname).toBe('/pricing')
    act(() => { window.history.pushState('', '', '/'); window.dispatchEvent(new PopStateEvent('popstate')) })
    expect(host.querySelectorAll('li.sl-row')).toHaveLength(1)
    expect(useSendFlow.getState().details).toMatchObject({ fromName: 'Ann', note: 'Hello', recipientsRaw: 'a@example.com' })
    expect((host.querySelector('#from-name') as HTMLInputElement).value).toBe('Ann')
    expect((host.querySelector('#note-textarea') as HTMLTextAreaElement).value).toBe('Hello')
    expect((host.querySelector('#recipients-textarea') as HTMLTextAreaElement).value).toBe('a@example.com')
    cleanup()
  })

  it('L-3: Back to a contributor page asks first; Stay keeps the page, Leave drops the transfer and goes there', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/')
    const { host, cleanup } = renderClientApp()
    stage()
    act(() => { window.history.pushState('', '', '/collect/abcdefgh'); window.dispatchEvent(new PopStateEvent('popstate')) })
    expect(host.querySelector('.pf-modal')).not.toBeNull()
    expect(host.querySelector('.pf-modal h2, .pf-modal [id="lf-leave-title"]')?.textContent).toBe('Leave this transfer?')
    expect(host.querySelector('.pf-modal-copy')?.textContent).toBe('The upload stops and your files and details are lost.')
    expect(host.querySelector('.pf-modal-cancel')?.textContent).toBe('Stay')
    expect(host.querySelector('.pf-modal-confirm')?.textContent).toBe('Leave')
    expect(window.location.pathname).toBe('/') // the shown page was put back
    expect(host.querySelectorAll('li.sl-row')).toHaveLength(1)
    act(() => { (host.querySelector('.pf-modal-cancel') as HTMLButtonElement).click() })
    expect(host.querySelector('.pf-modal')).toBeNull()
    expect(window.location.pathname).toBe('/')
    expect(host.querySelectorAll('li.sl-row')).toHaveLength(1)
    act(() => { window.history.pushState('', '', '/collect/abcdefgh'); window.dispatchEvent(new PopStateEvent('popstate')) })
    act(() => { (host.querySelector('.pf-modal-confirm') as HTMLButtonElement).click() })
    expect(window.location.pathname).toBe('/collect/abcdefgh')
    expect(useSendFlow.getState().flow.s).toBe('Editing')
    expect(useUploadEngine.getState().files).toHaveLength(0)
    cleanup()
  })

  it.each([`/album/abcd2345/contribute/${'a'.repeat(64)}`, `/albums/${'0'.repeat(32)}`])('L-3: Back to %s asks first, since the page empties the upload store (US-036-01)', (path) => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/')
    const { host, cleanup } = renderClientApp()
    stage()
    act(() => { window.history.pushState('', '', path); window.dispatchEvent(new PopStateEvent('popstate')) })
    expect(host.querySelector('.pf-modal')).not.toBeNull()
    expect(window.location.pathname).toBe('/')
    expect(useUploadEngine.getState().files).toHaveLength(1)
    cleanup()
  })

  it('L-3: while a transfer is being made the dialog says it may still be sent', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/')
    const { host, cleanup } = renderClientApp()
    stage()
    for (const s of ['Finalizing', 'Sending', 'Unconfirmed'] as const) {
      flowIn({ s, intent: 'linkOnly', transfer: MADE })
      act(() => { window.history.pushState('', '', '/collect/abcdefgh'); window.dispatchEvent(new PopStateEvent('popstate')) })
      expect(host.querySelector('.pf-modal-copy')?.textContent).toBe('It may still be sent, but you will not see the result here.')
      expect(host.querySelector('.pf-modal-cancel')?.textContent).toBe('Stay')
      expect(host.querySelector('.pf-modal-confirm')?.textContent).toBe('Leave')
      act(() => { (host.querySelector('.pf-modal-cancel') as HTMLButtonElement).click() })
      expect(host.querySelector('.pf-modal')).toBeNull()
    }
    cleanup()
  })

  it('L-3: Stay, coming from /files, keeps /files', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/')
    const { host, cleanup } = renderClientApp()
    stage()
    act(() => { window.history.pushState('', '', '/files'); window.dispatchEvent(new PopStateEvent('popstate')) })
    expect(window.location.pathname).toBe('/files')
    act(() => { window.history.pushState('', '', '/collect/abcdefgh'); window.dispatchEvent(new PopStateEvent('popstate')) })
    expect(host.querySelector('.pf-modal')).not.toBeNull()
    expect(window.location.pathname).toBe('/files') // the shown page, not the landing, was put back
    act(() => { (host.querySelector('.pf-modal-cancel') as HTMLButtonElement).click() })
    expect(host.querySelector('.pf-modal')).toBeNull()
    expect(window.location.pathname).toBe('/files')
    expect(useUploadEngine.getState().files).toHaveLength(1)
    cleanup()
  })

  it('S-29: leaving / after the sent screen starts the next transfer empty', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise(() => {})))
    window.history.pushState('', '', '/')
    const { host, cleanup } = renderClientApp()
    stage()
    act(() => {
      useSendFlow.setState({ flow: { ...initialFlow, s: 'Sent', intent: 'linkOnly', transfer: { kind: 'made', id: 't1', linkId: 'lnk1' }, sent: { recipientCount: 0, scheduledSendAt: null, sentAtMs: Date.now(), expiresAt: '2030-01-01T00:00:00Z' } } })
    })
    expect(host.querySelector('.ls-url')).not.toBeNull()
    act(() => { window.history.pushState('', '', '/pricing'); window.dispatchEvent(new PopStateEvent('popstate')) })
    expect(useSendFlow.getState().flow.s).toBe('Editing')
    expect(useUploadEngine.getState().files).toHaveLength(0)
    cleanup()
  })
})
