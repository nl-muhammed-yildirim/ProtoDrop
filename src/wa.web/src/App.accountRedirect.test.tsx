// @vitest-environment jsdom
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { renderToStaticMarkup } from 'react-dom/server'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'

import App from './App'
import i18n from './core/i18n/init'
import { clearSession, readSession, writeSession } from './core/auth/session'
import { installMatchMediaStub } from './test/matchMediaStub'
import { useRecipientStore } from './features/recipient/RecipientStore'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

// jsdom here has no localStorage (same test-only shim as App.title.test.tsx).
beforeAll(() => {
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
  installMatchMediaStub(false)
})

const roots: Array<ReturnType<typeof createRoot>> = []
const hosts: HTMLElement[] = []

function mountApp(): HTMLElement {
  const host = document.createElement('div')
  document.body.appendChild(host)
  hosts.push(host)
  const root = createRoot(host)
  roots.push(root)
  act(() => { root.render(createElement(App)) })
  return host
}

function navigateTo(path: string): void {
  act(() => {
    window.history.pushState('', '', path)
    window.dispatchEvent(new PopStateEvent('popstate'))
  })
}

// Same shape as MagicLinkRedeemPage.test.tsx's helper, plus the problem+json content-type the API sends.
const problem = (status: number, code: string, details: string) =>
  new Response(JSON.stringify({ code, status, title: details, details }), {
    status,
    headers: { 'content-type': 'application/problem+json' },
  })

function signIn(): void {
  writeSession({ userId: 'u1', email: 'a@b.c', displayName: 'Ada Lovelace', theme: 'system', planCode: 'free' })
}

beforeEach(() => {
  clearSession()
  document.title = ''
  vi.stubGlobal('fetch', () => new Promise<never>(() => {}))
})

afterEach(async () => {
  for (const root of roots.splice(0)) act(() => { root.unmount() })
  for (const host of hosts.splice(0)) host.remove()
  vi.restoreAllMocks()
  useRecipientStore.getState().reset()
  window.history.replaceState(null, '', '/')
  vi.unstubAllGlobals()
  await act(async () => { await i18n.changeLanguage('en') })
})

describe('signed-in /account redirect (T-060-04-01)', () => {
  it('replaces /account with /account/profile in place — no extra history entry (AC-060-4.1, EC-060-4.2)', () => {
    signIn()
    window.history.pushState('', '', '/')
    const host = mountApp()
    const replaceSpy = vi.spyOn(window.history, 'replaceState')
    const pushSpy = vi.spyOn(window.history, 'pushState')

    navigateTo('/account')
    const lengthAfterPush = window.history.length

    expect(window.location.pathname).toBe('/account/profile')
    expect(replaceSpy).toHaveBeenCalledWith(expect.anything(), '', '/account/profile')
    expect(pushSpy).toHaveBeenCalledTimes(1) // the test's own navigation only
    expect(window.history.length).toBe(lengthAfterPush)
    expect(host.querySelector('.pf')).not.toBeNull()
    expect(host.querySelector('section.au')).toBeNull()
    expect(document.title).toBe('Profile - ProtoDrop')
  })

  it('direct load renders the profile on the first render, never the sign-in card (AC-060-4.1)', () => {
    signIn()
    window.history.pushState('', '', '/account')
    const html = renderToStaticMarkup(createElement(App))
    expect(html).toContain('class="pf"')
    expect(html).not.toContain('class="au"')

    const host = mountApp()
    expect(window.location.pathname).toBe('/account/profile')
    expect(host.querySelector('.pf')).not.toBeNull()
    expect(document.title).toBe('Profile - ProtoDrop')
  })

  it('treats the trailing-slash root the same', () => {
    signIn()
    window.history.pushState('', '', '/account/')
    mountApp()
    expect(window.location.pathname).toBe('/account/profile')
    expect(document.title).toBe('Profile - ProtoDrop')
  })

  it('keeps the sign-in page for a guest on /account (AC-060-4.2)', () => {
    window.history.pushState('', '', '/account')
    const replaceSpy = vi.spyOn(window.history, 'replaceState')
    const host = mountApp()
    expect(host.querySelector('section.au')).not.toBeNull()
    expect(host.querySelector('.pf')).toBeNull()
    expect(window.location.pathname).toBe('/account')
    expect(replaceSpy).not.toHaveBeenCalledWith(expect.anything(), '', '/account/profile')
    expect(document.title).toBe('Sign in - ProtoDrop')
  })

  it('Back never bounces between /account and /account/profile (EC-060-4.2)', async () => {
    signIn()
    window.history.pushState('', '', '/start')
    window.history.pushState('', '', '/account')
    window.history.pushState('', '', '/')
    mountApp()

    const back = async () => {
      await act(async () => {
        const popped = new Promise((r) => window.addEventListener('popstate', r, { once: true }))
        window.history.back()
        await popped
      })
    }
    const length = window.history.length

    await back() // onto the stale /account entry → replaced in place
    expect(window.location.pathname).toBe('/account/profile')
    expect(window.history.length).toBe(length)

    await back() // the entry before /account
    expect(window.location.pathname).toBe('/start')
    await act(async () => {})
    expect(window.location.pathname).toBe('/start')
  })

  it('keeps redeeming /auth?ml= for a signed-in user (EC-060-4.1)', () => {
    signIn()
    window.history.pushState('', '', '/auth?ml=tok')
    const replaceSpy = vi.spyOn(window.history, 'replaceState')
    const host = mountApp()
    expect(host.querySelector('section.au[aria-busy="true"]')).not.toBeNull()
    expect(host.querySelector('.pf')).toBeNull()
    expect(window.location.pathname).toBe('/auth')
    expect(replaceSpy).not.toHaveBeenCalledWith(expect.anything(), '', '/account/profile')
  })

  it('expired admin session reaches the sign-in form, not the profile (r1 finding)', async () => {
    signIn()
    vi.stubGlobal('fetch', (input: RequestInfo | URL) =>
      String(input).includes('/auth/me')
        ? Promise.resolve(new Response(JSON.stringify({ code: 'UNAUTHENTICATED' }), { status: 401 }))
        : new Promise<never>(() => {}))
    window.history.pushState('', '', '/admin/overview')
    const replaceSpy = vi.spyOn(window.history, 'replaceState')
    const host = mountApp()
    await act(async () => { await Promise.resolve() })
    await act(async () => { await Promise.resolve() })
    act(() => { (host.querySelector('.au-ghost-btn') as HTMLButtonElement).click() })
    expect(window.location.pathname).toBe('/account')
    expect(host.querySelector('section.au')).not.toBeNull()
    expect(host.querySelector('section.au[aria-busy="true"]')).toBeNull()
    expect(host.querySelector('.pf')).toBeNull()
    expect(readSession()).toBeNull()
    expect(document.title).toBe('Sign in - ProtoDrop')
    expect(replaceSpy).not.toHaveBeenCalledWith(expect.anything(), '', '/account/profile')
  })

  it('redeem-failure button with a live session lands on the profile on purpose (D-6)', async () => {
    signIn()
    vi.stubGlobal('fetch', () =>
      Promise.resolve(problem(410, 'LINK_EXPIRED', 'This link has expired')))
    window.history.pushState('', '', '/auth?ml=tok-expired')
    const replaceSpy = vi.spyOn(window.history, 'replaceState')
    const host = mountApp()
    await act(async () => { await new Promise((r) => setTimeout(r, 0)) })
    act(() => { (host.querySelector('.au-state-action') as HTMLButtonElement).click() })
    expect(window.location.pathname).toBe('/account/profile')
    expect(replaceSpy).toHaveBeenCalledWith(expect.anything(), '', '/account/profile')
    expect(readSession()).not.toBeNull()
  })
})
