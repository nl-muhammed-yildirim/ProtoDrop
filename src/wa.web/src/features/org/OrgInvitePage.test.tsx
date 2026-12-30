// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import type { Root } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import type { StoredProfile } from '../../core/auth/session'
import { clearInviteToken, heldInviteToken } from './inviteToken'
import OrgInvitePage from './OrgInvitePage'
import { forgetOrgs, knownOrg } from './orgMemory'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const TOKEN = 'tok+en/1234567890=='
const PROFILE: StoredProfile = { userId: 'u9', email: 'new@x.nl', displayName: 'New', theme: 'system', planCode: 'free' }

interface Call { url: string; method: string; body: string | undefined }
let calls: Call[] = []

function stub(status: number, body: unknown): void {
  calls = []
  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    calls.push({ url, method: init?.method ?? 'GET', body: init?.body as string | undefined })
    return new Response(JSON.stringify(body), { status })
  })
}

const onNavigateMock = vi.fn()

function mount(session: StoredProfile | null, withToken = true) {
  window.history.replaceState(null, '', withToken ? `/orgs/invite?token=${encodeURIComponent(TOKEN)}` : '/orgs/invite')
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root: Root = createRoot(host)
  const onSessionExpired = vi.fn()
  const onSignedIn = vi.fn()
  const show = (s: StoredProfile | null) => { act(() => { root.render(createElement(OrgInvitePage, { session: s, onSignedIn, onSessionExpired, onNavigate: onNavigateMock })) }) }
  show(session)
  return { host, show, onSessionExpired, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function flush(): Promise<void> {
  await act(async () => { await new Promise((r) => setTimeout(r, 0)) })
}

function accept(host: HTMLElement): HTMLButtonElement | undefined {
  return Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Accept invite')
}

async function clickAccept(host: HTMLElement): Promise<void> {
  await act(async () => { accept(host)!.click() })
  await flush()
}

afterEach(() => { forgetOrgs(); onNavigateMock.mockReset(); clearInviteToken(); window.history.replaceState(null, '', '/'); vi.unstubAllGlobals() })

describe('OrgInvitePage (T-040-02-02)', () => {
  it('AC1: a guest sees sign-in, then Accept after sign-in POSTs the held token once and joins', async () => {
    stub(200, { orgId: 'a'.repeat(32), role: 'member' })
    const { host, show, cleanup } = mount(null)
    try {
      expect(window.location.href).not.toContain('token=')
      expect(host.querySelector('form')).not.toBeNull()
      expect(accept(host)).toBeUndefined()
      show(PROFILE)
      expect(host.textContent).toContain('Signed in as new@x.nl.')
      await act(async () => { accept(host)!.click(); accept(host)?.click() })
      await flush()
      const posts = calls.filter((c) => c.url.endsWith('/orgs/invites/accept'))
      expect(posts).toHaveLength(1)
      expect(posts[0].method).toBe('POST')
      expect(JSON.parse(posts[0].body!)).toEqual({ token: TOKEN })
      expect(host.textContent).toContain('You are now a member of the organization.')
      expect(heldInviteToken()).toBeNull()
    } finally { cleanup() }
  })

  it('G3: the joined panel links to the organization page and loads GET /orgs', async () => {
    const ID = 'a'.repeat(32)
    const org = { id: ID, slug: 'acme', name: 'Acme', region: 'westeurope', plan: 'business', role: 'member' }
    calls = []
    vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
      calls.push({ url, method: init?.method ?? 'GET', body: init?.body as string | undefined })
      return new Response(JSON.stringify(url.endsWith('/orgs') ? { items: [org] } : { orgId: ID, role: 'member' }), { status: 200 })
    })
    const { host, cleanup } = mount(PROFILE)
    try {
      await clickAccept(host)
      const link = Array.from(host.querySelectorAll('a')).find((a) => a.textContent === 'Open the organization')!
      expect(link.getAttribute('href')).toBe(`/org/${ID}`)
      act(() => { link.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 })) })
      expect(onNavigateMock).toHaveBeenCalledWith(`/org/${ID}`)
      expect(calls.filter((c) => c.method === 'GET' && c.url.endsWith('/orgs'))).toHaveLength(1)
      expect(knownOrg(PROFILE.userId)).toEqual(org)
    } finally { cleanup() }
  })

  it.each([
    [410, { code: 'LINK_EXPIRED' }, 'This invite has expired'],
    [400, { code: 'VALIDATION' }, 'This invite has expired'],
    [409, { code: 'INVITE_REDEEMED' }, 'This invite has already been used.'],
  ])('AC2: %i -> message, no joined copy, token cleared', async (status, body, text) => {
    stub(status, body)
    const { host, cleanup } = mount(PROFILE)
    try {
      await clickAccept(host)
      expect(host.textContent).toContain(text)
      expect(host.textContent).not.toContain('You are now a member')
      expect(heldInviteToken()).toBeNull()
    } finally { cleanup() }
  })

  it('wrong account (403) keeps the token and says to sign in with the invited address', async () => {
    stub(403, { code: 'FORBIDDEN' })
    const { host, cleanup } = mount(PROFILE)
    try {
      await clickAccept(host)
      expect(host.textContent).toContain('sent to another address')
      expect(heldInviteToken()).toBe(TOKEN)
    } finally { cleanup() }
  })

  it('401 calls onSessionExpired and keeps the token', async () => {
    stub(401, null)
    const { host, onSessionExpired, cleanup } = mount(PROFILE)
    try {
      await clickAccept(host)
      expect(onSessionExpired).toHaveBeenCalledTimes(1)
      expect(heldInviteToken()).toBe(TOKEN)
    } finally { cleanup() }
  })

  it('no held token shows the missing copy and no Accept button', () => {
    stub(200, {})
    const { host, cleanup } = mount(PROFILE, false)
    try {
      expect(host.textContent).toContain('Open the invite link from your email again.')
      expect(accept(host)).toBeUndefined()
    } finally { cleanup() }
  })

  it('never renders the token and removes it from the address', () => {
    stub(200, {})
    const { host, cleanup } = mount(PROFILE)
    try {
      expect(host.innerHTML).not.toContain(TOKEN)
      expect(host.innerHTML).not.toContain(encodeURIComponent(TOKEN))
      expect(window.location.href).not.toContain('token=')
    } finally { cleanup() }
  })
})
