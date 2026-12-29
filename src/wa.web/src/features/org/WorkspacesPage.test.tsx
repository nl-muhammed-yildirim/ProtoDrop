// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import type { CreatedOrg } from './orgApi'
import { forgetOrgs, rememberOrg } from './orgMemory'
import WorkspacesPage from './WorkspacesPage'
import { forgetWorkspaces, rememberWorkspaces, WORKSPACES_CACHE_MS } from './workspacesCache'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const ID = 'a'.repeat(32)
const GB = 1024 ** 3
const ADMIN: CreatedOrg = { id: ID, slug: 'acme-files', name: 'Acme Files', region: 'westeurope', plan: 'business', role: 'orgAdmin' }
const MEMBER: CreatedOrg = { ...ADMIN, role: 'member' }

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

const ws = (over: Record<string, unknown> = {}) => ({
  id: 'w1', name: 'General', description: null, plan: 'business', status: 'active', memberCount: 3, storageBytes: 5 * GB, activeTransfers: 2,
  storageAllowedBytes: 100 * GB, activeTransfersAllowed: 5, sentBytes30d: 12.4 * GB, sentCount30d: 87, createdAt: '2026-01-01T00:00:00Z', ...over,
})
const list = (items: unknown[]): Response => new Response(JSON.stringify({ items }), { status: 200 })
const me = (workspace: unknown): Response => new Response(JSON.stringify({ userId: 'u1', workspace }), { status: 200 })
const isList = (url: string, method: string) => url.endsWith(`/orgs/${ID}/workspaces`) && method === 'GET'

function render() {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  const onSessionExpired = vi.fn()
  act(() => { root.render(createElement(WorkspacesPage, { userId: 'u1', orgId: ID, onNavigate: vi.fn(), onSessionExpired })) })
  return { host, onSessionExpired, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function flush(): Promise<void> {
  await act(async () => { await new Promise((r) => setTimeout(r, 0)) })
}

async function setValue(el: HTMLInputElement, value: string): Promise<void> {
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, value)
    el.dispatchEvent(new Event('input', { bubbles: true }))
  })
}

/** Flushes until the host shows `n` rows (the member path awaits a lazy import of unknown duration). */
async function flushUntilRows(host: HTMLElement, n: number): Promise<void> {
  for (let i = 0; i < 50 && host.querySelectorAll('[data-testid="og-ws-row"]').length < n; i++) await flush()
}

const button = (host: HTMLElement, text: string) => Array.from(host.querySelectorAll('button')).find((b) => b.textContent?.startsWith(text)) as HTMLButtonElement | undefined
const rows = (host: HTMLElement) => Array.from(host.querySelectorAll('[data-testid="og-ws-row"]'))

async function click(el: Element): Promise<void> {
  await act(async () => { el.dispatchEvent(new MouseEvent('click', { bubbles: true })) })
}

async function submit(host: HTMLElement): Promise<void> {
  await act(async () => { host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })) })
  await flush()
}

afterEach(() => { forgetOrgs(); forgetWorkspaces(); vi.unstubAllGlobals(); vi.restoreAllMocks(); document.body.innerHTML = '' })

describe('WorkspacesPage admin list (issue AC1, AC2)', () => {
  it('AC1: two workspaces, each with both meters and the sent line; one GET', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch(() => list([ws(), ws({ id: 'w2', name: 'Design', sentCount30d: 1, sentBytes30d: GB })]))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(rows(host)).toHaveLength(2)
      for (const r of rows(host)) {
        expect(r.querySelector('[data-testid="og-ws-storage"]')).not.toBeNull()
        expect(r.querySelector('[data-testid="og-ws-active"]')).not.toBeNull()
      }
      expect(rows(host)[0].textContent).toContain('General')
      expect(rows(host)[0].textContent).toContain('Sent 12.4 GB · 87 transfers (30 d)')
      expect(rows(host)[1].textContent).toContain('Sent 1 GB · 1 transfer (30 d)')
      expect(calls.filter((c) => isList(c.url, c.method))).toHaveLength(1)
    } finally { cleanup() }
  })

  it('AC2: storage over its limit carries the danger tone class; a row under limit does not', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch(() => list([ws({ storageBytes: 412 * GB }), ws({ id: 'w2', name: 'Design' })]))
    const { host, cleanup } = render()
    try {
      await flush()
      const [over, ok] = rows(host).map((r) => r.querySelector('[data-testid="og-ws-storage"]') as HTMLElement)
      expect(over.textContent).toContain('412 GB / 100 GB')
      expect(over.className).toContain('og-ws-meter-over')
      expect(over.getAttribute('aria-valuemin')).toBe('0')
      expect(over.getAttribute('aria-valuemax')).toBe(String(100 * GB))
      expect(over.getAttribute('aria-valuenow')).toBe(String(100 * GB))
      expect(over.getAttribute('aria-valuetext')).toBe('412 GB / 100 GB')
      expect(ok.className).not.toContain('og-ws-meter-over')
    } finally { cleanup() }
  })

  it('zero sends reads "No sends yet"', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch(() => list([ws({ sentCount30d: 0, sentBytes30d: 0 })]))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('[data-testid="og-ws-sent"]')!.textContent).toBe('No sends yet')
    } finally { cleanup() }
  })
})

describe('WorkspacesPage member (issue AC3)', () => {
  it('a member sees only their own workspace, no meters, no create button, no list request', async () => {
    rememberOrg('u1', MEMBER)
    stubFetch(() => me({ id: 'w9', name: 'Sales', planCode: 'business', limits: null }))
    const { host, cleanup } = render()
    try {
      await flushUntilRows(host, 1)
      expect(rows(host)).toHaveLength(1)
      expect(rows(host)[0].textContent).toContain('Sales')
      expect(host.querySelector('[role="meter"]')).toBeNull()
      expect(button(host, 'New workspace')).toBeUndefined()
      expect(calls.some((c) => c.url.endsWith('/workspaces'))).toBe(false)
    } finally { cleanup() }
  })

  it('a member with no remembered org still sees their own row (invited member path)', async () => {
    stubFetch(() => me({ id: 'w9', name: 'Sales', planCode: 'business', limits: null }))
    const { host, cleanup } = render()
    try {
      await flushUntilRows(host, 1)
      expect(rows(host)).toHaveLength(1)
      expect(rows(host)[0].textContent).toContain('Sales')
    } finally { cleanup() }
  })

  it('a workspace is not shown when the user is remembered as a member of another org', async () => {
    rememberOrg('u1', { ...MEMBER, id: 'b'.repeat(32) })
    stubFetch(() => me({ id: 'w9', name: 'Sales', planCode: 'business', limits: null }))
    const { host, cleanup } = render()
    try {
      for (let i = 0; i < 5; i++) await flush()
      expect(rows(host)).toHaveLength(0)
      expect(host.textContent).not.toContain('Sales')
    } finally { cleanup() }
  })

  it('an admin answered 403 falls back to the same single-row view', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch((url) => (url.endsWith('/workspaces') ? new Response('{}', { status: 403 }) : me({ id: 'w9', name: 'Sales', planCode: 'free', limits: null })))
    const { host, cleanup } = render()
    try {
      await flushUntilRows(host, 1)
      expect(rows(host)).toHaveLength(1)
      expect(rows(host)[0].textContent).toContain('Sales')
      expect(button(host, 'New workspace')).toBeUndefined()
    } finally { cleanup() }
  })
})

describe('WorkspacesPage cache (30 s)', () => {
  it('a re-render within 30 s reads the cache; after 30 s it fetches again', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch(() => list([ws()]))
    const first = render()
    await flush()
    first.cleanup()
    expect(calls).toHaveLength(1)
    const second = render()
    await flush()
    expect(calls).toHaveLength(1)
    expect(rows(second.host)).toHaveLength(1)
    second.cleanup()
    // age the entry past the TTL
    rememberWorkspaces('u1', ID, [], () => Date.now() - WORKSPACES_CACHE_MS - 1)
    const third = render()
    await flush()
    expect(calls).toHaveLength(2)
    third.cleanup()
  })
})

describe('WorkspacesPage empty state and create form', () => {
  it('empty list: text and exactly one button, which opens the form', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch(() => list([]))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('No workspaces yet.')
      expect(host.querySelectorAll('button')).toHaveLength(1)
      await click(host.querySelector('button')!)
      expect(host.querySelector('#og-ws-name')).not.toBeNull()
    } finally { cleanup() }
  })

  it('create posts { name }, shows the status line and re-fetches the list', async () => {
    rememberOrg('u1', ADMIN)
    let created = false
    stubFetch((_url, method) => {
      if (method === 'POST') { created = true; return new Response(JSON.stringify(ws({ id: 'w2', name: 'Design' })), { status: 201 }) }
      return list(created ? [ws(), ws({ id: 'w2', name: 'Design' })] : [ws()])
    })
    const { host, cleanup } = render()
    try {
      await flush()
      await click(button(host, 'New workspace')!)
      await setValue(host.querySelector('#og-ws-name') as HTMLInputElement, 'Design')
      await submit(host)
      const post = calls.find((c) => c.method === 'POST')!
      expect(post.body).toBe('{"name":"Design"}')
      expect(host.querySelector('[role="status"]')!.textContent).toContain('Design')
      expect(calls.filter((c) => isList(c.url, c.method))).toHaveLength(2)
      expect(rows(host)).toHaveLength(2)
    } finally { cleanup() }
  })

  it('409 shows the name-taken alert with the server name', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch((_url, method) => (method === 'POST'
      ? new Response(JSON.stringify({ code: 'WORKSPACE_NAME_TAKEN', errors: [{ field: 'name', message: 'design' }] }), { status: 409 })
      : list([ws()])))
    const { host, cleanup } = render()
    try {
      await flush()
      await click(button(host, 'New workspace')!)
      await setValue(host.querySelector('#og-ws-name') as HTMLInputElement, 'Design')
      await submit(host)
      expect(host.querySelector('[role="alert"]')!.textContent).toBe('A workspace named design already exists.')
    } finally { cleanup() }
  })

  it('401 on create calls onSessionExpired', async () => {
    rememberOrg('u1', ADMIN)
    stubFetch((_url, method) => (method === 'POST' ? new Response('{}', { status: 401 }) : list([ws()])))
    const { host, onSessionExpired, cleanup } = render()
    try {
      await flush()
      await click(button(host, 'New workspace')!)
      await setValue(host.querySelector('#og-ws-name') as HTMLInputElement, 'Design')
      await submit(host)
      expect(onSessionExpired).toHaveBeenCalledTimes(1)
    } finally { cleanup() }
  })
})
