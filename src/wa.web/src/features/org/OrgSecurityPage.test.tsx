// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import OrgSecurityPage from './OrgSecurityPage'
import { ORG_SECTIONS } from './OrgSettingsShell'
import type { CreatedOrg } from './orgApi'
import { forgetOrgs, rememberOrg } from './orgMemory'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const ID = 'a'.repeat(32)
const ADMIN: CreatedOrg = { id: ID, slug: 'acme-files', name: 'Acme Files', region: 'westeurope', plan: 'business', role: 'orgAdmin' }
const MEMBER: CreatedOrg = { ...ADMIN, role: 'member' }
const CLIENT = 'abcdef01-2345-6789-abcd-ef0123456789'
const ITEM = { provider: 0, tenantId: 'contoso.com', clientId: CLIENT, enforced: false, requiredGroup: null, createdAt: '2026-12-31T10:00:00Z' }
const REDIRECT = 'https://api.test/api/v1/auth/sso/oidc/acme-files/callback'

let calls: { url: string; method: string; body?: string }[] = []
type Responder = (url: string, method: string) => Response | Promise<Response>

function stubFetch(r: Responder): void {
  calls = []
  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    const method = init?.method ?? 'GET'
    calls.push({ url, method, body: init?.body as string | undefined })
    return r(url, method)
  })
}

const getBody = (items: unknown[], unlinkedMembers = 0): Response => new Response(JSON.stringify({ items, redirectUri: REDIRECT, unlinkedMembers }), { status: 200 })

function render() {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(OrgSecurityPage, { userId: 'u1', orgId: ID, onNavigate: vi.fn(), onSessionExpired: vi.fn() })) })
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function flush(): Promise<void> {
  await act(async () => { await new Promise((r) => setTimeout(r, 0)) })
}

async function click(el: Element): Promise<void> {
  await act(async () => { el.dispatchEvent(new MouseEvent('click', { bubbles: true })) })
  await flush()
}

async function setValue(el: HTMLInputElement, value: string): Promise<void> {
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, value)
    el.dispatchEvent(new Event('input', { bubbles: true }))
  })
}

const button = (root: ParentNode, text: string) => Array.from(root.querySelectorAll('button')).find((b) => b.textContent?.startsWith(text)) as HTMLButtonElement
const status = (host: HTMLElement) => host.querySelector('[data-testid="og-idp-status"]')?.textContent

afterEach(() => { forgetOrgs(); vi.unstubAllGlobals(); vi.restoreAllMocks(); document.body.innerHTML = '' })

describe('OrgSecurityPage (T-038-01)', () => {
  it('not connected: Connect saves and the row shows Connected', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch((_u, m) => (m === 'POST' ? new Response(JSON.stringify(ITEM), { status: 200 }) : getBody([])))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(status(host)).toBe('Not connected')
      await click(button(host, 'Connect'))
      expect((document.getElementById('og-idp-redirect') as HTMLInputElement).value).toBe(REDIRECT)
      await setValue(document.getElementById('og-idp-tenant') as HTMLInputElement, ' contoso.com ')
      await setValue(document.getElementById('og-idp-client') as HTMLInputElement, CLIENT)
      await click(button(document.body, 'Save'))
      expect(JSON.parse(calls.find((c) => c.method === 'POST')!.body!)).toEqual({ tenantId: 'contoso.com', clientId: CLIENT })
      expect(status(host)).toContain('Connected')
      expect(host.textContent).toContain('contoso.com')
      expect(document.querySelector('[role="dialog"]')).toBeNull()
    } finally { cleanup() }
  })

  it('a 400 on tenantId shows the error under that field and keeps the dialog open', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch((_u, m) => (m === 'POST' ? new Response(JSON.stringify({ code: 'VALIDATION', errors: [{ field: 'tenantId' }] }), { status: 400 }) : getBody([])))
    const { host, cleanup } = render()
    try {
      await flush()
      await click(button(host, 'Connect'))
      await setValue(document.getElementById('og-idp-tenant') as HTMLInputElement, 'common')
      await click(button(document.body, 'Save'))
      expect(document.getElementById('og-idp-tenant-err')?.textContent).toContain('tenant ID')
      expect(document.getElementById('og-idp-client-err')).toBeNull()
      expect(document.querySelector('[role="dialog"]')).not.toBeNull()
    } finally { cleanup() }
  })

  it('Test opens the popup on the start URL in test mode', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch(() => getBody([ITEM]))
    const open = vi.spyOn(window, 'open').mockReturnValue({} as Window)
    const { host, cleanup } = render()
    try {
      await flush()
      await click(button(host, 'Test sign-in'))
      expect(open).toHaveBeenCalledTimes(1)
      expect(String(open.mock.calls[0][0]).endsWith('/auth/sso/oidc/acme-files/start?mode=test')).toBe(true)
    } finally { cleanup() }
  })

  it('a blocked popup shows advice', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch(() => getBody([ITEM]))
    vi.spyOn(window, 'open').mockReturnValue(null)
    const { host, cleanup } = render()
    try {
      await flush()
      await click(button(host, 'Test sign-in'))
      expect(host.textContent).toContain('blocked the sign-in window')
    } finally { cleanup() }
  })

  async function post(host: HTMLElement, origin: string, data: unknown): Promise<void> {
    await act(async () => { window.dispatchEvent(new MessageEvent('message', { origin, data })) })
    await flush()
    void host
  }

  it('ignores a message from a foreign origin', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch(() => getBody([ITEM]))
    const { host, cleanup } = render()
    try {
      await flush()
      await post(host, 'https://evil.example', { type: 'wa.sso.test', outcome: 'ok' })
      expect(host.querySelector('[data-testid="og-idp-outcome"]')).toBeNull()
    } finally { cleanup() }
  })

  it.each([['ok', 'worked'], ['bad_token', 'not accepted']])('a %s message from our origin shows friendly copy', async (outcome, text) => {
    rememberOrg('u1', ADMIN)
    stubFetch(() => getBody([ITEM]))
    const { host, cleanup } = render()
    try {
      await flush()
      await post(host, window.location.origin, { type: 'wa.sso.test', outcome })
      const el = host.querySelector('[data-testid="og-idp-outcome"]')!
      expect(el.textContent).toContain(text)
      expect(el.textContent).not.toContain(outcome === 'bad_token' ? 'bad_token' : '$$')
    } finally { cleanup() }
  })

  it('Remove asks first, then DELETEs and shows Not connected', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch((_u, m) => (m === 'DELETE' ? new Response(null, { status: 204 }) : getBody([ITEM])))
    const { host, cleanup } = render()
    try {
      await flush()
      await click(button(host, 'Remove'))
      expect(calls.some((c) => c.method === 'DELETE')).toBe(false)
      await click(button(document.querySelector('[role="dialog"]')!, 'Remove'))
      expect(calls.some((c) => c.method === 'DELETE' && c.url.endsWith(`/orgs/${ID}/idp/0`))).toBe(true)
      expect(status(host)).toBe('Not connected')
    } finally { cleanup() }
  })

  it('enforce: chip shows the unlinked count, the dialog confirms, then POSTs { enforced: true } and shows Enforced (US-038-04)', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch((_u, m) => (m === 'POST' ? new Response(JSON.stringify({ ...ITEM, enforced: true }), { status: 200 }) : getBody([ITEM], 2)))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('[data-testid="og-idp-unlinked"]')?.textContent).toBe('2 members have not signed in with their organization account yet')
      await click(button(host, 'Require organization sign-in'))
      expect(calls.some((c) => c.method === 'POST')).toBe(false)
      expect(document.querySelector('[role="dialog"]')?.textContent).toContain('no longer be able to sign in with their password')
      await click(button(document.querySelector('[role="dialog"]')!, 'Require'))
      expect(JSON.parse(calls.find((c) => c.method === 'POST')!.body!)).toEqual({ enforced: true })
      expect(host.querySelector('[data-testid="og-idp-enforced"]')?.textContent).toBe('Enforced')
      expect(host.querySelector('[data-testid="og-idp-unlinked"]')).toBeNull()
    } finally { cleanup() }
  })

  it('enforce: a 400 on enforced shows the sign-in-first message and keeps the dialog open (US-038-04)', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch((_u, m) => (m === 'POST' ? new Response(JSON.stringify({ code: 'VALIDATION', errors: [{ field: 'enforced' }] }), { status: 400 }) : getBody([ITEM], 1)))
    const { host, cleanup } = render()
    try {
      await flush()
      await click(button(host, 'Require organization sign-in'))
      await click(button(document.querySelector('[role="dialog"]')!, 'Require'))
      expect(document.querySelector('[role="dialog"]')?.textContent).toContain('Sign in once with your organization account')
    } finally { cleanup() }
  })

  it('unenforce: no confirm, POSTs { enforced: false } (US-038-04)', async () => {
    rememberOrg('u1', ADMIN)
    const on = { ...ITEM, enforced: true }
    stubFetch((_u, m) => (m === 'POST' ? new Response(JSON.stringify(ITEM), { status: 200 }) : getBody([on])))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('[data-testid="og-idp-enforced"]')).not.toBeNull()
      await click(button(host, 'Stop requiring'))
      expect(JSON.parse(calls.find((c) => c.method === 'POST')!.body!)).toEqual({ enforced: false })
      expect(host.querySelector('[data-testid="og-idp-enforced"]')).toBeNull()
    } finally { cleanup() }
  })

  it('group: saving a group POSTs { requiredGroup } and shows the state line (US-038-05)', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch((_u, m) => (m === 'POST' ? new Response(JSON.stringify({ ...ITEM, requiredGroup: 'ProtoDrop-Users' }), { status: 200 }) : getBody([ITEM])))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('[data-testid="og-idp-group-state"]')).toBeNull()
      await setValue(host.querySelector('#og-idp-group-input') as HTMLInputElement, ' ProtoDrop-Users ')
      await click(host.querySelector('[data-testid="og-idp-group-save"]')!)
      expect(JSON.parse(calls.find((c) => c.method === 'POST')!.body!)).toEqual({ requiredGroup: 'ProtoDrop-Users' })
      const state = host.querySelector('[data-testid="og-idp-group-state"]')!
      expect(state.textContent).toBe('Only group ProtoDrop-Users can sign in')
      expect(state.querySelector('strong')?.textContent).toBe('ProtoDrop-Users')
    } finally { cleanup() }
  })

  it('group: clearing POSTs an empty group and shows the tenant-open banner (US-038-05)', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch((_u, m) => (m === 'POST' ? new Response(JSON.stringify(ITEM), { status: 200 }) : getBody([{ ...ITEM, requiredGroup: 'g' }])))
    const { host, cleanup } = render()
    try {
      await flush()
      const input = host.querySelector('#og-idp-group-input') as HTMLInputElement
      expect(input.value).toBe('g')
      await setValue(input, '')
      await click(host.querySelector('[data-testid="og-idp-group-save"]')!)
      expect(JSON.parse(calls.find((c) => c.method === 'POST')!.body!)).toEqual({ requiredGroup: '' })
      expect(host.textContent).toContain('Every account in your tenant can sign in again.')
      expect(host.querySelector('[data-testid="og-idp-group-state"]')).toBeNull()
    } finally { cleanup() }
  })

  it('group: a 400 on requiredGroup shows the inline error (US-038-05)', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch((_u, m) => (m === 'POST' ? new Response(JSON.stringify({ code: 'VALIDATION', errors: [{ field: 'requiredGroup' }] }), { status: 400 }) : getBody([ITEM])))
    const { host, cleanup } = render()
    try {
      await flush()
      await setValue(host.querySelector('#og-idp-group-input') as HTMLInputElement, 'Gruppé')
      await click(host.querySelector('[data-testid="og-idp-group-save"]')!)
      expect(host.querySelector('#og-idp-group-err')?.textContent).toContain('128 plain characters')
      expect(host.querySelector('#og-idp-group-input')?.getAttribute('aria-invalid')).toBe('true')
    } finally { cleanup() }
  })

  it('a 403 on the read shows the admin-only note and no actions', async () => {
    rememberOrg('u1', MEMBER)
    stubFetch(() => new Response('{}', { status: 403 }))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('Only organization admins')
      expect(button(host, 'Connect')).toBeUndefined()
    } finally { cleanup() }
  })

  it('the Security nav entry is admin-only', () => {
    expect(ORG_SECTIONS.find((s) => s.section === 'security')?.adminOnly).toBe(true)
  })
})
