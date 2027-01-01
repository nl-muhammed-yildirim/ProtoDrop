// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import type { StoredProfile } from '../../core/auth/session'
import type { CreatedOrg } from './orgApi'
import OrgMembersPage from './OrgMembersPage'
import { forgetOrgs, rememberOrg } from './orgMemory'
import WorkspacesPage from './WorkspacesPage'
import type { WorkspaceRow } from './workspacesApi'
import { cachedWorkspaces, forgetWorkspaces, rememberWorkspaces } from './workspacesCache'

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
  { userId: 'u1', inviteId: null, name: 'Ann', email: 'ann@x.nl', role: 'orgAdmin', status: 'active', joinedAt: '2026-11-01T00:00:00Z', leftAt: null, expiresAt: null, workspaceId: null, provisioned: false },
  { userId: 'u2', inviteId: null, name: 'Bea', email: 'bea@x.nl', role: 'member', status: 'active', joinedAt: '2026-12-01T00:00:00Z', leftAt: null, expiresAt: null, workspaceId: null, provisioned: false },
  { userId: null, inviteId: 'i9', name: null, email: 'cid@x.nl', role: null, status: 'invited', joinedAt: null, leftAt: null, expiresAt: '2099-01-01T00:00:00Z', workspaceId: null, provisioned: false },
  { userId: 'u4', inviteId: null, name: 'Dan', email: 'dan@x.nl', role: 'member', status: 'left', joinedAt: '2026-10-01T00:00:00Z', leftAt: '2026-12-02T00:00:00Z', expiresAt: null, workspaceId: null, provisioned: false },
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

afterEach(() => { forgetOrgs(); forgetWorkspaces(); vi.unstubAllGlobals() })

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

const wsItem = (over: Record<string, unknown>) => ({
  id: 'g1', name: 'General', description: null, plan: 'business', status: 'active', memberCount: 0, storageBytes: 0, activeTransfers: 0,
  storageAllowedBytes: null, activeTransfersAllowed: null, sentBytes30d: 0, sentCount30d: 0, createdAt: '2026-01-01T00:00:00Z', limitsOverrides: {}, ...over,
})
const WS = [
  wsItem({ id: 'g1', name: 'General', memberCount: 3 }),
  wsItem({ id: 'd1', name: 'Design' }),
  wsItem({ id: 'm1', name: 'Marketing' }),
  wsItem({ id: 'x1', name: 'Old', status: 'archived' }),
]
const isWsList = (c: Call): boolean => c.method === 'GET' && /\/workspaces$/.test(c.url)
const memberWith = (workspaceId: string | null) => MEMBERS.map((m) => (m.userId === 'u2' ? { ...m, workspaceId } : m))

/** GET /members answers items() (a function, so a later GET can differ), GET /workspaces answers ws, the move answers patch(). */
function wsApi(items: () => unknown[], ws: [number, unknown], patch: () => [number, unknown]): Route {
  return (url, method) => {
    if (method === 'GET' && url.endsWith('/members')) return [200, { items: items() }]
    if (method === 'GET' && url.endsWith('/workspaces')) return ws
    if (method === 'PATCH' && /\/workspaces\/[^/]+\/members\/u2$/.test(url)) return patch()
    return [200, {}]
  }
}

const wsSelect = (host: HTMLElement, email: string): HTMLSelectElement => host.querySelector(`select[aria-label="Workspace of ${email}"]`) as HTMLSelectElement

async function choose(select: HTMLSelectElement, value: string): Promise<void> {
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(select, value)
    select.dispatchEvent(new Event('change', { bubbles: true }))
  })
}

describe('workspace select (T-043-01-03)', () => {
  it('offers General first and the active workspaces only, on active rows', async () => {
    rememberOrg('u1', ORG)
    stub(wsApi(() => MEMBERS, [200, { items: WS }], () => [200, {}]))
    const { host, cleanup } = render()
    try {
      await flush()
      const select = wsSelect(host, 'bea@x.nl')
      expect(Array.from(select.options).map((o) => o.textContent)).toEqual(['General', 'Design', 'Marketing'])
      expect(select.value).toBe('g1')
      expect(wsSelect(host, 'cid@x.nl')).toBeNull()
      expect(wsSelect(host, 'dan@x.nl')).toBeNull()
      expect(calls.filter(isWsList)).toHaveLength(1)
    } finally { cleanup() }
  })

  it('AC1: selecting Marketing moves the member and the Workspaces page shows the new counts', async () => {
    rememberOrg('u1', ORG)
    let moved = false
    stub(wsApi(() => (moved ? memberWith('m1') : MEMBERS), [200, { items: WS }], () => { moved = true; return [200, { userId: 'u2', workspaceId: 'm1', workspaceName: 'Marketing' }] }))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(cachedWorkspaces('u1', ID)).not.toBeNull()
      await choose(wsSelect(host, 'bea@x.nl'), 'm1')
      await flush()
      const patches = calls.filter((c) => c.method === 'PATCH')
      expect(patches).toHaveLength(1)
      expect(patches[0].url.endsWith('/workspaces/m1/members/u2')).toBe(true)
      expect(patches[0].body).toBeUndefined()
      expect(wsSelect(host, 'bea@x.nl').value).toBe('m1')
      expect(rowOf(host, 'bea@x.nl').querySelectorAll('select[aria-label^="Workspace of"]')).toHaveLength(1)
      expect(listCalls()).toHaveLength(2)
      expect(cachedWorkspaces('u1', ID)).toBeNull()
    } finally { cleanup() }

    const counted = [wsItem({ id: 'g1', name: 'General', memberCount: 2 }), wsItem({ id: 'm1', name: 'Marketing', memberCount: 1 })]
    stub((url, method) => (method === 'GET' && url.endsWith('/workspaces') ? [200, { items: counted }] : [200, {}]))
    const host2 = document.createElement('div')
    document.body.appendChild(host2)
    const root2 = createRoot(host2)
    try {
      act(() => { root2.render(createElement(WorkspacesPage, { userId: 'u1', orgId: ID, onNavigate: vi.fn(), onSessionExpired: vi.fn() })) })
      for (let i = 0; i < 50 && host2.querySelectorAll('[data-testid="og-ws-row"]').length < 2; i++) await flush()
      expect(calls.some(isWsList)).toBe(true)
      const marketing = Array.from(host2.querySelectorAll('[data-testid="og-ws-row"]')).find((r) => r.textContent?.includes('Marketing'))
      expect(marketing?.textContent).toContain('1 member')
    } finally { act(() => root2.unmount()); host2.remove() }
  })

  it('AC2: selecting General moves the member back', async () => {
    rememberOrg('u1', ORG)
    let moved = false
    stub(wsApi(() => (moved ? memberWith(null) : memberWith('m1')), [200, { items: WS }], () => { moved = true; return [200, { userId: 'u2', workspaceId: 'g1', workspaceName: 'General' }] }))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(wsSelect(host, 'bea@x.nl').value).toBe('m1')
      await choose(wsSelect(host, 'bea@x.nl'), 'g1')
      await flush()
      const patches = calls.filter((c) => c.method === 'PATCH')
      expect(patches).toHaveLength(1)
      expect(patches[0].url.endsWith('/workspaces/g1/members/u2')).toBe(true)
      expect(wsSelect(host, 'bea@x.nl').value).toBe('g1')
      expect(cachedWorkspaces('u1', ID)).toBeNull()
    } finally { cleanup() }
  })

  it.each([
    [500, 'That did not work. Try again.'],
    [400, 'That workspace is archived. Reload the page to see the current workspaces.'],
    [404, 'This person is no longer in the organization.'],
    [403, 'Only organization admins can see and manage members.'],
  ])('AC3: a failed move (%i) keeps the old workspace and shows the error', async (status, copy) => {
    rememberOrg('u1', ORG)
    stub(wsApi(() => MEMBERS, [200, { items: WS }], () => [status, {}]))
    const { host, cleanup } = render()
    try {
      await flush()
      await choose(wsSelect(host, 'bea@x.nl'), 'm1')
      await flush()
      const select = wsSelect(host, 'bea@x.nl')
      expect(select.value).toBe('g1')
      expect(select.disabled).toBe(false)
      expect(rowOf(host, 'bea@x.nl').querySelector('.og-row-error[role="alert"]')?.textContent).toBe(copy)
      expect(listCalls()).toHaveLength(1)
    } finally { cleanup() }
  })

  it('401 on the move calls onSessionExpired', async () => {
    rememberOrg('u1', ORG)
    stub(wsApi(() => MEMBERS, [200, { items: WS }], () => [401, {}]))
    const { host, cleanup, onSessionExpired } = render()
    try {
      await flush()
      await choose(wsSelect(host, 'bea@x.nl'), 'm1')
      await flush()
      expect(onSessionExpired).toHaveBeenCalled()
    } finally { cleanup() }
  })

  it('a failed workspace list leaves the rows without a workspace select', async () => {
    rememberOrg('u1', ORG)
    stub(wsApi(() => MEMBERS, [500, {}], () => [200, {}]))
    const { host, cleanup } = render()
    try {
      await flush()
      const row = rowOf(host, 'bea@x.nl')
      expect(row.querySelectorAll('select')).toHaveLength(1)
      expect(row.querySelectorAll('td')[6].textContent).toBe('\u2014')
      expect(chips(host)).toHaveLength(4)
    } finally { cleanup() }
  })

  it('a cached workspace list is used without a GET', async () => {
    rememberOrg('u1', ORG)
    rememberWorkspaces('u1', ID, WS as unknown as WorkspaceRow[])
    stub(wsApi(() => MEMBERS, [500, {}], () => [200, {}]))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(wsSelect(host, 'bea@x.nl')).not.toBeNull()
      expect(calls.filter(isWsList)).toHaveLength(0)
    } finally { cleanup() }
  })
})
