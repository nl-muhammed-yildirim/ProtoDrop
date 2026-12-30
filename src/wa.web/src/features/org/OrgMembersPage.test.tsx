// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import type { StoredProfile } from '../../core/auth/session'
import type { CreatedOrg } from './orgApi'
import OrgMembersPage from './OrgMembersPage'
import { forgetOrgs, rememberOrg } from './orgMemory'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const ID = 'a'.repeat(32)
const ORG: CreatedOrg = { id: ID, slug: 'acme-files', name: 'Acme Files', region: 'westeurope', plan: 'business', role: 'orgAdmin' }
const PROFILE: StoredProfile = { userId: 'u1', email: 'ann@x.nl', displayName: 'Ann', theme: 'system', planCode: 'business' }

interface Call { url: string; method: string; body: string | undefined }
let calls: Call[] = []

function stub(status: number, body: unknown): void {
  calls = []
  vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
    calls.push({ url, method: init.method ?? 'GET', body: init.body as string | undefined })
    return new Response(JSON.stringify(body), { status })
  })
}

function render(orgId = ID) {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  const onSessionExpired = vi.fn()
  act(() => { root.render(createElement(OrgMembersPage, { profile: PROFILE, orgId, onNavigate: vi.fn(), onSessionExpired })) })
  return { host, root, onSessionExpired, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function flush(): Promise<void> {
  await act(async () => { await new Promise((r) => setTimeout(r, 0)) })
}

async function type(host: HTMLElement, value: string): Promise<void> {
  const input = host.querySelector('#og-invite-emails') as HTMLInputElement
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value)
    input.dispatchEvent(new Event('input', { bubbles: true }))
  })
}

async function submit(host: HTMLElement): Promise<void> {
  await act(async () => { host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })) })
  await flush()
}

const SENT = {
  invites: [
    { inviteId: 'i1', email: 'a@x.nl', expiresAt: '2099-01-01T00:00:00Z' },
    { inviteId: 'i2', email: 'b@y.nl', expiresAt: '2099-01-01T00:00:00Z' },
  ],
  alreadyMembers: [],
}

afterEach(() => { forgetOrgs(); vi.unstubAllGlobals() })

describe('OrgMembersPage (T-040-02-02)', () => {
  it('AC3: an admin sees heading, nav, own row, the list-gap note and can invite', async () => {
    rememberOrg('u1', ORG)
    stub(200, SENT)
    const { host, root, cleanup } = render()
    try {
      expect(host.querySelector('h1')?.textContent).toBe('Acme Files')
      const current = host.querySelector('nav a[aria-current="page"]')
      expect(current?.textContent).toBe('Members')
      const own = host.querySelector('tbody tr')!
      expect(own.textContent).toContain('Ann')
      expect(own.textContent).toContain('ann@x.nl')
      expect(own.querySelector('.chip')?.textContent).toBe('Active')
      expect(own.querySelector('select')).not.toBeNull()
      expect(host.textContent).toContain('full member list is not available')

      await type(host, 'a@x.nl, b@y.nl')
      await submit(host)
      expect(calls).toHaveLength(1)
      expect(calls[0].url).toMatch(/\/members\/invite$/)
      expect(JSON.parse(calls[0].body!)).toEqual({ emails: 'a@x.nl, b@y.nl' })
      const chips = Array.from(host.querySelectorAll('tbody .chip')).map((c) => c.textContent)
      expect(chips).toEqual(['Active', 'Invited', 'Invited'])
      expect(host.textContent).toContain('Invites sent to 2 addresses.')

      // a remount still shows the invites (memory)
      act(() => root.unmount())
      const again = render()
      try {
        expect(Array.from(again.host.querySelectorAll('tbody .chip')).map((c) => c.textContent)).toEqual(['Active', 'Invited', 'Invited'])
      } finally { again.cleanup() }
    } finally { cleanup() }
  })

  it('an expired invite shows the Expired chip', async () => {
    rememberOrg('u1', ORG)
    stub(200, { invites: [{ inviteId: 'i1', email: 'a@x.nl', expiresAt: '2000-01-01T00:00:00Z' }], alreadyMembers: [] })
    const { host, cleanup } = render()
    try {
      await type(host, 'a@x.nl')
      await submit(host)
      expect(Array.from(host.querySelectorAll('tbody .chip')).map((c) => c.textContent)).toEqual(['Active', 'Expired'])
    } finally { cleanup() }
  })

  it('lists addresses that are already members', async () => {
    rememberOrg('u1', ORG)
    stub(200, { invites: [], alreadyMembers: ['bea@x.nl'] })
    const { host, cleanup } = render()
    try {
      await type(host, 'bea@x.nl')
      await submit(host)
      expect(host.textContent).toContain('Already members: bea@x.nl')
    } finally { cleanup() }
  })

  it('SELF_INVITE shows its copy', async () => {
    rememberOrg('u1', ORG)
    stub(400, { code: 'SELF_INVITE' })
    const { host, cleanup } = render()
    try {
      await type(host, 'ann@x.nl')
      await submit(host)
      expect(host.querySelector('form [role="alert"]')?.textContent).toBe('You are already in this organization.')
    } finally { cleanup() }
  })

  it('a double submit sends one POST', async () => {
    rememberOrg('u1', ORG)
    stub(200, SENT)
    const { host, cleanup } = render()
    try {
      await type(host, 'a@x.nl')
      await act(async () => {
        const form = host.querySelector('form')!
        form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))
        form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))
      })
      await flush()
      expect(calls).toHaveLength(1)
    } finally { cleanup() }
  })

  it('401 on invite calls onSessionExpired', async () => {
    rememberOrg('u1', ORG)
    stub(401, null)
    const { host, onSessionExpired, cleanup } = render()
    try {
      await type(host, 'a@x.nl')
      await submit(host)
      expect(onSessionExpired).toHaveBeenCalledTimes(1)
    } finally { cleanup() }
  })

  it('AC4: a member sees the no-access copy, no controls, no request, and no Members nav entry', () => {
    rememberOrg('u1', { ...ORG, role: 'member' })
    stub(200, {})
    const { host, cleanup } = render()
    try {
      expect(host.textContent).toContain('Only organization admins can see and manage members.')
      expect(host.querySelectorAll('input, select, textarea, button')).toHaveLength(0)
      expect(Array.from(host.querySelectorAll('nav a')).map((a) => a.textContent)).toEqual(['Overview', 'Workspaces'])
      expect(calls).toHaveLength(0)
    } finally { cleanup() }
  })

  it('an unknown org shows the unavailable panel', async () => {
    stub(200, { items: [] })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.og-unavailable')).not.toBeNull()
    } finally { cleanup() }
  })

  it('an invited member (empty cache) gets the org from GET /orgs', async () => {
    stub(200, { items: [{ ...ORG, role: 'member' }] })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('Only organization admins can see and manage members.')
      expect(calls.some((c) => c.method === 'GET' && c.url.endsWith('/orgs'))).toBe(true)
    } finally { cleanup() }
  })
})
