// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import SsoSignInPanel from './SsoSignInPanel'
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
