// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import AuthPage from './AuthPage'
import { ssoEnforcedOrg } from './ssoLinkResult'
import i18n from '../../core/i18n/init'
import { clearSession } from '../../core/auth/session'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

function setNativeValue(el: HTMLInputElement, value: string): void {
  Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value')!.set!.call(el, value)
  el.dispatchEvent(new Event('input', { bubbles: true }))
}

async function signIn(status: number, body: unknown): Promise<{ host: HTMLElement; cleanup: () => void }> {
  vi.stubGlobal('fetch', async () => new Response(JSON.stringify(body), { status }))
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(AuthPage, { onSignedIn: () => {} })) })
  setNativeValue(host.querySelector('#auth-email') as HTMLInputElement, 'a@b.c')
  setNativeValue(host.querySelector('#auth-password') as HTMLInputElement, 'password123')
  await act(async () => {
    host.querySelector('.au-continue-btn')!.dispatchEvent(new MouseEvent('click', { bubbles: true }))
    await new Promise((r) => setTimeout(r, 20))
  })
  await act(async () => { await new Promise((r) => setTimeout(r, 300)) }) // lazy SsoSignInPanel chunk
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

beforeEach(() => { clearSession(); void i18n.changeLanguage('en') })
afterEach(() => { vi.unstubAllGlobals(); document.body.innerHTML = '' })

describe('AuthPage SSO enforced (US-038-04)', () => {
  it('a 403 SSO_ENFORCED hides the password form and shows the organization button', async () => {
    const { host, cleanup } = await signIn(403, { code: 'SSO_ENFORCED', errors: [{ field: 'orgSlug', message: 'acme-files' }] })
    try {
      expect(host.querySelector('#auth-password')).toBeNull()
      expect(host.textContent).toContain('requires you to sign in with your organization account')
      expect(host.querySelector('button')?.textContent).toBe('Sign in with your organization account')
    } finally { cleanup() }
  })

  it('a 401 still shows the server details and the password form', async () => {
    const { host, cleanup } = await signIn(401, { code: 'WRONG_PASSWORD', details: 'Wrong password' })
    try {
      expect(host.querySelector('#auth-password')).not.toBeNull()
      expect(host.textContent).toContain('Wrong password')
    } finally { cleanup() }
  })

  it.each([
    [{ code: 'SSO_ENFORCED', errors: [{ field: 'orgSlug', message: 'acme' }] }, 'acme'],
    [{ code: 'SSO_ENFORCED', errors: [{ field: 'orgSlug', message: '' }] }, null],
    [{ code: 'SSO_ENFORCED', errors: [{ field: 'x', message: 'acme' }] }, null],
    [{ code: 'FORBIDDEN', errors: [{ field: 'orgSlug', message: 'acme' }] }, null],
    [null, null],
  ])('ssoEnforcedOrg %j -> %s', (body, expected) => {
    expect(ssoEnforcedOrg(body)).toBe(expected)
  })
})
