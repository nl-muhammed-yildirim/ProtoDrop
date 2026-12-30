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
const isList = (c: Call): boolean => c.method === 'GET' && /\/members$/.test(c.url)
const listCalls = (): Call[] => calls.filter(isList)

type Route = (url: string, method: string) => [number, unknown]

function stub(route: Route): void {
  calls = []
  vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET'
    calls.push({ url, method, body: init.body as string | undefined })
    const [status, body] = route(url, method)
    return new Response(JSON.stringify(body), { status })
  })
}

const MEMBERS = [
  { userId: 'u1', inviteId: null, name: 'Ann', email: 'ann@x.nl', role: 'orgAdmin', status: 'active', joinedAt: '2026-11-01T00:00:00Z', leftAt: null, expiresAt: null, workspaceId: null },
  { userId: 'u2', inviteId: null, name: 'Bea', email: 'bea@x.nl', role: 'member', status: 'active', joinedAt: '2026-12-01T00:00:00Z', leftAt: null, expiresAt: null, workspaceId: null },
  { userId: null, inviteId: 'i9', name: null, email: 'cid@x.nl', role: null, status: 'invited', joinedAt: null, leftAt: null, expiresAt: '2099-01-01T00:00:00Z', workspaceId: null },
  { userId: 'u4', inviteId: null, name: 'Dan', email: 'dan@x.nl', role: 'member', status: 'left', joinedAt: '2026-10-01T00:00:00Z', leftAt: '2026-12-02T00:00:00Z', expiresAt: null, workspaceId: null },
]

/** Routes GET /members to `items`, the rest to `other`. */
function api(items: unknown[], other: Route = () => [200, {}]): Route {
  return (url, method) => (method === 'GET' && url.endsWith('/members') ? [200, { items }] : other(url, method))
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

function chips(host: HTMLElement): (string | null)[] {
  return Array.from(host.querySelectorAll('tbody .chip')).map((c) => c.textContent)
}

function rowOf(host: HTMLElement, email: string): HTMLElement {
  return Array.from(host.querySelectorAll('tbody tr')).find((r) => r.textContent?.includes(email)) as HTMLElement
}

function buttonIn(root: HTMLElement, label: string): HTMLButtonElement {
  return Array.from(root.querySelectorAll('button')).find((b) => b.textContent === label) as HTMLButtonElement
}

describe('OrgMembersPage (T-040-02-02, T-040-02-03)', () => {
  it('AC1: an admin sees every row from GET /members with role, joined date and status', async () => {
    rememberOrg('u1', ORG)
    stub(api(MEMBERS))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('h1')?.textContent).toBe('Acme Files')
      expect(host.querySelector('nav a[aria-current="page"]')?.textContent).toBe('Members')
      expect(chips(host)).toEqual(['Active', 'Active', 'Invited', 'Left'])
      const cls = Array.from(host.querySelectorAll('tbody .chip')).map((c) => c.className)
      expect(cls[0]).toContain('chip-ok')
      expect(cls[2]).toContain('chip-warn')
      expect(cls[3]).toContain('chip-off')
      expect(rowOf(host, 'cid@x.nl').textContent).toContain('Expires')
      expect(rowOf(host, 'bea@x.nl').querySelectorAll('td')[4].textContent).not.toBe('—')
      expect(rowOf(host, 'bea@x.nl').querySelector('select')).not.toBeNull()
      expect(host.textContent).not.toContain('full member list')
      expect(listCalls()).toHaveLength(1)
    } finally { cleanup() }
  })

  it('AC2: an invite sent from another browser shows', async () => {
    rememberOrg('u1', ORG)
    stub(api(MEMBERS))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(calls.some((c) => c.method === 'POST')).toBe(false)
      expect(rowOf(host, 'cid@x.nl').querySelector('.chip')?.textContent).toBe('Invited')
    } finally { cleanup() }
  })

  it('an invite refreshes the list', async () => {
    rememberOrg('u1', ORG)
    let gets = 0
    stub((url, method) => {
      if (method === 'GET' && url.endsWith('/members')) {
        gets += 1
        return [200, { items: gets === 1 ? MEMBERS.slice(0, 2) : [...MEMBERS.slice(0, 2), { ...MEMBERS[2], inviteId: 'i10', email: 'new@x.nl' }] }]
      }
      return [200, SENT]
    })
    const { host, cleanup } = render()
    try {
      await flush()
      await type(host, 'new@x.nl')
      await submit(host)
      expect(listCalls()).toHaveLength(2)
      expect(rowOf(host, 'new@x.nl').querySelector('.chip')?.textContent).toBe('Invited')
      expect(host.textContent).toContain('Invites sent to 2 addresses.')
    } finally { cleanup() }
  })

  it('a role change refreshes the list', async () => {
    rememberOrg('u1', ORG)
    stub(api(MEMBERS, () => [200, { userId: 'u2', role: 'orgAdmin' }]))
    const { host, cleanup } = render()
    try {
      await flush()
      const select = rowOf(host, 'bea@x.nl').querySelector('select') as HTMLSelectElement
      await act(async () => {
        Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(select, 'orgAdmin')
        select.dispatchEvent(new Event('change', { bubbles: true }))
      })
      await flush()
      expect(calls.some((c) => c.method === 'PATCH' && /\/members\/u2$/.test(c.url))).toBe(true)
      expect(listCalls()).toHaveLength(2)
    } finally { cleanup() }
  })

  it('a remove refreshes the list', async () => {
    rememberOrg('u1', ORG)
    stub(api(MEMBERS, () => [200, { userId: 'u2', reHomedTransfers: 0 }]))
    const { host, cleanup } = render()
    try {
      await flush()
      act(() => { buttonIn(rowOf(host, 'bea@x.nl'), 'Remove').click() })
      const dialog = document.querySelector('[role="dialog"]') as HTMLElement
      await act(async () => { buttonIn(dialog, 'Remove').click() })
      await flush()
      expect(calls.some((c) => c.method === 'DELETE' && /\/members\/u2$/.test(c.url))).toBe(true)
      expect(listCalls()).toHaveLength(2)
    } finally { cleanup() }
  })

  it('a failed list shows the alert', async () => {
    rememberOrg('u1', ORG)
    stub(() => [500, {}])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('[role="alert"]')?.textContent).toBe('The member list could not be loaded. Reload the page to try again.')
      expect(host.querySelector('tbody')).toBeNull()
    } finally { cleanup() }
  })

  it('401 on the list calls onSessionExpired', async () => {
    rememberOrg('u1', ORG)
    stub(() => [401, {}])
    const { onSessionExpired, cleanup } = render()
    try {
      await flush()
      expect(onSessionExpired).toHaveBeenCalledTimes(1)
    } finally { cleanup() }
  })

  it('403 on the list shows the no-access copy', async () => {
    rememberOrg('u1', ORG)
    stub(() => [403, {}])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('Only organization admins can see and manage members.')
      expect(host.querySelector('tbody')).toBeNull()
    } finally { cleanup() }
  })

  it('an expired invite shows the Expired chip', async () => {
    rememberOrg('u1', ORG)
    stub(api([MEMBERS[0], { ...MEMBERS[2], expiresAt: '2000-01-01T00:00:00Z' }]))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(chips(host)).toEqual(['Active', 'Expired'])
    } finally { cleanup() }
  })

  it('lists addresses that are already members', async () => {
    rememberOrg('u1', ORG)
    stub(api(MEMBERS, () => [200, { invites: [], alreadyMembers: ['bea@x.nl'] }]))
    const { host, cleanup } = render()
    try {
      await flush()
      await type(host, 'bea@x.nl')
      await submit(host)
      expect(host.textContent).toContain('Already members: bea@x.nl')
    } finally { cleanup() }
  })

  it('SELF_INVITE shows its copy', async () => {
    rememberOrg('u1', ORG)
    stub(api(MEMBERS, () => [400, { code: 'SELF_INVITE' }]))
    const { host, cleanup } = render()
    try {
      await flush()
      await type(host, 'ann@x.nl')
      await submit(host)
      expect(host.querySelector('form [role="alert"]')?.textContent).toBe('You are already in this organization.')
    } finally { cleanup() }
  })

  it('a double submit sends one POST', async () => {
    rememberOrg('u1', ORG)
    stub(api(MEMBERS, () => [200, SENT]))
    const { host, cleanup } = render()
    try {
      await flush()
      await type(host, 'a@x.nl')
      await act(async () => {
        const form = host.querySelector('form')!
        form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))
        form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))
      })
      await flush()
      expect(calls.filter((c) => c.method === 'POST')).toHaveLength(1)
    } finally { cleanup() }
  })

  it('401 on invite calls onSessionExpired', async () => {
    rememberOrg('u1', ORG)
    stub(api(MEMBERS, () => [401, null]))
    const { host, onSessionExpired, cleanup } = render()
    try {
      await flush()
      await type(host, 'a@x.nl')
      await submit(host)
      expect(onSessionExpired).toHaveBeenCalledTimes(1)
    } finally { cleanup() }
  })

  it('AC4: a member sees the no-access copy, no controls, no request, and no Members nav entry', () => {
    rememberOrg('u1', { ...ORG, role: 'member' })
    stub(() => [200, {}])
    const { host, cleanup } = render()
    try {
      expect(host.textContent).toContain('Only organization admins can see and manage members.')
      expect(host.querySelectorAll('input, select, textarea, button')).toHaveLength(0)
      expect(Array.from(host.querySelectorAll('nav a')).map((a) => a.textContent)).toEqual(['Overview', 'Workspaces'])
      expect(calls).toHaveLength(0)
    } finally { cleanup() }
  })

  it('an unknown org shows the unavailable panel', async () => {
    stub(() => [200, { items: [] }])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.og-unavailable')).not.toBeNull()
    } finally { cleanup() }
  })

  it('an invited member (empty cache) gets the org from GET /orgs', async () => {
    stub(() => [200, { items: [{ ...ORG, role: 'member' }] }])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('Only organization admins can see and manage members.')
      expect(calls.some((c) => c.method === 'GET' && c.url.endsWith('/orgs'))).toBe(true)
      expect(listCalls()).toHaveLength(0)
    } finally { cleanup() }
  })
})
