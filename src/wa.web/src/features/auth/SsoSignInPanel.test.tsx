// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import SsoSignInPanel, { SsoLinkNotice } from './SsoSignInPanel'
import { SSO_LINK_FAILURES, ssoLinkFailure } from './ssoLinkResult'
import { SSO_SIGN_IN_STRINGS } from './ssoSignInStrings'
import i18n from '../../core/i18n/init'
import type { StoredProfile } from '../../core/auth/session'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const PROFILE: StoredProfile = { userId: 'u1', email: 'ada@contoso.com', displayName: 'Ada', theme: 'system', planCode: 'business' }

function mount(search: string, onSsoSignedIn?: (p: StoredProfile) => void): { host: HTMLElement; cleanup: () => void } {
  window.history.replaceState({}, '', `/account${search}`)
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(SsoSignInPanel, { onSsoSignedIn })) })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

const flush = async (): Promise<void> => { await act(async () => { await Promise.resolve() }) }

describe('SsoSignInPanel (US-038-02)', () => {
  let store: Record<string, string>
  beforeEach(() => {
    store = {}
    vi.stubGlobal('localStorage', {
      getItem: (k: string) => store[k] ?? null,
      setItem: (k: string, v: string) => { store[k] = v },
      removeItem: (k: string) => { delete store[k] },
    })
    void i18n.changeLanguage('en')
  })
  afterEach(() => { vi.unstubAllGlobals(); document.body.innerHTML = '' })

  it('shows the button only with ?org=', () => {
    const none = mount('')
    expect(none.host.querySelector('button')).toBeNull()
    none.cleanup()
    const withOrg = mount('?org=acme')
    expect(withOrg.host.querySelector('button')?.textContent).toBe('Sign in with your organization account')
    withOrg.cleanup()
  })

  it('click disables the button and navigates to the start route', () => {
    const assign = vi.fn()
    vi.stubGlobal('location', { ...window.location, search: '?org=acme', assign })
    const { host, cleanup } = mount('?org=acme')
    const button = host.querySelector('button') as HTMLButtonElement
    act(() => { button.click() })
    expect(assign).toHaveBeenCalledTimes(1)
    expect(String(assign.mock.calls[0][0])).toMatch(/\/auth\/sso\/oidc\/acme\/start$/)
    expect(button.disabled).toBe(true)
    cleanup()
  })

  it.each([
    ['link_conflict', 'already connected'],
    ['not_entitled', 'cannot sign in here'],
    ['not_in_group', 'enabled access'],
    ['bad_token', 'did not accept'],
    ['state_mismatch', 'too long'],
    ['upstream', 'could not be reached'],
    ['unavailable', 'not available'],
  ])('%s shows an alert and a retry button', (outcome, text) => {
    const { host, cleanup } = mount(`?org=acme&sso=${outcome}`)
    const alert = host.querySelector('[role="alert"]')
    expect(alert?.className).toContain('au-error')
    expect(alert?.textContent).toContain(text)
    expect(host.querySelector('button')?.textContent).toBe('Try again')
    cleanup()
  })

  it('enforcedOrg shows the reason and the button for that org, ignoring ?org= (US-038-04)', () => {
    window.history.replaceState({}, '', '/auth')
    const host = document.createElement('div')
    document.body.appendChild(host)
    const root = createRoot(host)
    act(() => { void root.render(createElement(SsoSignInPanel, { enforcedOrg: 'acme-files' })) })
    expect(host.querySelector('[role="status"]')?.textContent).toContain('requires you to sign in with your organization account')
    expect(host.querySelector('button')?.textContent).toBe('Sign in with your organization account')
    root.unmount()
    host.remove()
  })

  it('link_required shows a status panel and no button', () => {
    const { host, cleanup } = mount('?org=acme&sso=link_required')
    expect(host.querySelector('[role="status"]')?.textContent).toContain('in this browser')
    expect(host.querySelector('[role="alert"]')).toBeNull()
    expect(host.querySelector('button')).toBeNull()
    cleanup()
  })

  it('signed_in loads /auth/me, stores the session and calls onSsoSignedIn', async () => {
    const calls: Array<{ url: string; credentials?: RequestCredentials }> = []
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
      calls.push({ url: String(input), credentials: init?.credentials })
      return new Response(JSON.stringify({ ...PROFILE, orgName: null, emailNotifications: true }), { status: 200 })
    })
    const onSignedIn = vi.fn()
    const { host, cleanup } = mount('?org=acme&sso=signed_in', onSignedIn)
    expect(host.querySelector('[role="status"]')?.textContent).toBe('Signing in…')
    await flush()
    expect(calls[0].url).toMatch(/\/auth\/me$/)
    expect(calls[0].credentials).toBe('include')
    expect(onSignedIn).toHaveBeenCalledWith(PROFILE)
    expect(store['protoDrop.session']).toContain('ada@contoso.com')
    cleanup()
  })

  it('signed_in with a failing /auth/me falls back to the state_mismatch panel', async () => {
    vi.stubGlobal('fetch', async () => new Response(null, { status: 401 }))
    const onSignedIn = vi.fn()
    const { host, cleanup } = mount('?org=acme&sso=signed_in', onSignedIn)
    await flush()
    await flush()
    expect(onSignedIn).not.toHaveBeenCalled()
    expect(host.querySelector('[role="alert"]')?.textContent).toContain('too long')
    cleanup()
  })
})

describe('SsoLinkNotice (T-038-02 D-44 ssoLink)', () => {
  beforeEach(() => { void i18n.changeLanguage('en') })
  afterEach(() => { document.body.innerHTML = '' })

  const mountNotice = (result: (typeof SSO_LINK_FAILURES)[number], onContinue = vi.fn()) => {
    const host = document.createElement('div')
    document.body.appendChild(host)
    const root = createRoot(host)
    act(() => { void root.render(createElement(SsoLinkNotice, { result, onContinue })) })
    return { host, onContinue, cleanup: () => { root.unmount(); host.remove() } }
  }

  for (const value of SSO_LINK_FAILURES) {
    it(`${value}: shows one au-error role=alert message and a continue button`, () => {
      const { host, onContinue, cleanup } = mountNotice(value)
      const alert = host.querySelector('p.au-error[role="alert"]')
      expect(alert?.textContent?.length).toBeGreaterThan(10)
      host.querySelector('button')?.dispatchEvent(new MouseEvent('click', { bubbles: true }))
      expect(onContinue).toHaveBeenCalledTimes(1)
      cleanup()
    })
  }

  it('focuses the continue button on mount', () => {
    const { host, cleanup } = mountNotice('conflict')
    expect(document.activeElement).toBe(host.querySelector('button'))
    cleanup()
  })

  it('ssoLinkFailure: failure values map, linked/absent/unknown give null (no error panel)', () => {
    for (const v of SSO_LINK_FAILURES) expect(ssoLinkFailure({ ssoLink: v })).toBe(v)
    expect(ssoLinkFailure({ ssoLink: 'linked' })).toBeNull()
    expect(ssoLinkFailure({})).toBeNull()
    expect(ssoLinkFailure({ ssoLink: 'x' })).toBeNull()
    expect(ssoLinkFailure(null)).toBeNull()
  })

  it('messages in every locale carry no email, domain or another-account wording', () => {
    for (const [lng, bundle] of Object.entries(SSO_SIGN_IN_STRINGS)) {
      for (const key of ['auth.sso.fixOther', 'auth.sso.fixUnconfirmed', 'auth.sso.fixConflict', 'auth.sso.fixExpired']) {
        const v = bundle[key]
        expect(v, `${lng}: ${key}`).toBeTruthy()
        expect(v, `${lng}: ${key}`).not.toMatch(/@|\{\{|contoso|microsoft|entra|\.com|\.nl/i)
      }
    }
  })
})
