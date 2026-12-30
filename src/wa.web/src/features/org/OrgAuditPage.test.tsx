// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import type { CreatedOrg } from './orgApi'
import OrgAuditPage from './OrgAuditPage'
import { forgetOrgs, rememberOrg } from './orgMemory'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const ID = 'a'.repeat(32)
const ORG: CreatedOrg = { id: ID, slug: 'acme-files', name: 'Acme Files', region: 'westeurope', plan: 'business', role: 'orgAdmin' }

let calls: string[] = []
type Responder = (url: string) => Response | Promise<Response>

function stubFetch(r: Responder): void {
  calls = []
  vi.stubGlobal('fetch', async (url: string) => { calls.push(url); return r(url) })
}

function row(id: number, action = 'org.member.role_changed', details: string | null = JSON.stringify({ from: 'member', to: 'orgAdmin' })) {
  return {
    id, atUtc: '2026-03-15T09:30:00Z', actorId: 'u1', actorName: 'Ann', actorEmail: 'ann@x.nl', action, entityType: 'org_member',
    entityId: 'e' + id, ipHash: 'abcdef0123456789abcdef', details,
  }
}
const page = (items: unknown[], nextCursor: string | null = null, status = 200): Response => new Response(JSON.stringify({ items, nextCursor }), { status })

function render(opts: { userId?: string; orgId?: string } = {}) {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  const onSessionExpired = vi.fn()
  act(() => { root.render(createElement(OrgAuditPage, { userId: opts.userId ?? 'u1', orgId: opts.orgId ?? ID, onNavigate: vi.fn(), onSessionExpired })) })
  return { host, onSessionExpired, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function flush(): Promise<void> {
  await act(async () => { await new Promise((r) => setTimeout(r, 0)) })
}

async function setValue(el: HTMLInputElement | HTMLSelectElement, value: string): Promise<void> {
  const proto = el instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype
  await act(async () => {
    Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value)
    el.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }))
  })
}

async function apply(host: HTMLElement): Promise<void> {
  await act(async () => { host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })) })
  await flush()
}

const q = (host: HTMLElement, id: string) => host.querySelector(`#${id}`) as HTMLInputElement
const button = (host: HTMLElement, text: string) => Array.from(host.querySelectorAll('button')).find((b) => b.textContent?.startsWith(text)) as HTMLButtonElement | undefined

async function applyRoleFilter(host: HTMLElement): Promise<void> {
  await setValue(q(host, 'og-audit-action'), 'org.member.role_changed')
  await setValue(q(host, 'og-audit-from'), '2026-03-01')
  await setValue(q(host, 'og-audit-to'), '2026-03-31')
  await apply(host)
}

afterEach(() => { forgetOrgs(); vi.unstubAllGlobals(); vi.restoreAllMocks(); document.body.innerHTML = '' })

describe('OrgAuditPage filter and rows (issue AC1)', () => {
  it('first load has no filter params; Apply sends date + action; rows render newest first with readable action and raw code title', async () => {
    rememberOrg('u1', ORG)
    stubFetch((url) => (url.includes('action=') ? page([row(3), row(2), row(1)]) : page([])))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(calls).toHaveLength(1)
      expect(calls[0]).not.toContain('?')
      await applyRoleFilter(host)
      expect(calls).toHaveLength(2)
      expect(new URL(calls[1]!, 'http://x').search).toBe('?action=org.member.role_changed&from=2026-03-01&to=2026-03-31')
      const trs = Array.from(host.querySelectorAll('tbody tr'))
      expect(trs.map((tr) => tr.querySelectorAll('td')[3]!.getAttribute('title'))).toEqual(['e3', 'e2', 'e1'])
      const actionCell = trs[0]!.querySelectorAll('td')[2]!
      expect(actionCell.textContent).toBe('Member role changed — Member → Organization admin')
      expect(actionCell.getAttribute('title')).toBe('org.member.role_changed')
      expect(trs[0]!.querySelectorAll('td')[0]!.textContent).toContain('2026')
      expect(trs[0]!.querySelectorAll('td')[4]!.textContent).toBe('abcdef012345…')
      const orgUpdated = host.querySelector('select option[value="org.updated"]')
      expect(orgUpdated?.textContent).toBe('Organization updated')
    } finally { cleanup() }
  })

  it('Load more appends with the same filter and the cursor; no button without a next cursor', async () => {
    rememberOrg('u1', ORG)
    stubFetch((url) => (url.includes('cursor=c1') ? page([row(4), row(5), row(6)]) : page([row(3), row(2), row(1)], 'c1')))
    const { host, cleanup } = render()
    try {
      await flush()
      await applyRoleFilter(host)
      await act(async () => { button(host, 'Load more')!.click() })
      await flush()
      expect(new URL(calls[calls.length - 1]!, 'http://x').search).toBe('?action=org.member.role_changed&from=2026-03-01&to=2026-03-31&cursor=c1')
      expect(host.querySelectorAll('tbody tr')).toHaveLength(6)
      expect(button(host, 'Load more')).toBeUndefined()
    } finally { cleanup() }
  })

  it('from after to shows the invalid filter alert and sends nothing', async () => {
    rememberOrg('u1', ORG)
    stubFetch(() => page([]))
    const { host, cleanup } = render()
    try {
      await flush()
      await setValue(q(host, 'og-audit-from'), '2026-03-31')
      await setValue(q(host, 'og-audit-to'), '2026-03-01')
      await apply(host)
      expect(calls).toHaveLength(1)
      expect(host.querySelector('[role="alert"]')?.textContent).toContain('Check the filters')
    } finally { cleanup() }
  })

  it('a 400 from the list shows the same alert', async () => {
    rememberOrg('u1', ORG)
    stubFetch(() => new Response('{}', { status: 400 }))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('[role="alert"]')?.textContent).toContain('Check the filters')
    } finally { cleanup() }
  })

  it('empty first page says No activity yet; empty with a filter says no match', async () => {
    rememberOrg('u1', ORG)
    stubFetch(() => page([]))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('No activity yet')
      await setValue(q(host, 'og-audit-actor'), 'nobody')
      await apply(host)
      expect(host.textContent).toContain('No activity matches these filters.')
    } finally { cleanup() }
  })
})

describe('OrgAuditPage export (issue AC2, AC3)', () => {
  const restoreUrl: Array<() => void> = []
  afterEach(() => { while (restoreUrl.length) restoreUrl.pop()!() })

  function stubObjectUrl(): Blob[] {
    const blobs: Blob[] = []
    const create = (b: Blob) => { blobs.push(b); return 'blob:x' }
    // jsdom has no createObjectURL; define it (configurable) and put the original back after the test.
    for (const [key, fn] of [['createObjectURL', create], ['revokeObjectURL', () => undefined]] as const) {
      const original = Object.getOwnPropertyDescriptor(URL, key)
      Object.defineProperty(URL, key, { value: fn, configurable: true, writable: true })
      restoreUrl.push(() => { if (original) Object.defineProperty(URL, key, original); else delete (URL as unknown as Record<string, unknown>)[key] })
    }
    return blobs
  }

  it('exports with the applied filter (not the draft), shows progress, the row count and downloads once', async () => {
    rememberOrg('u1', ORG)
    const blobs = stubObjectUrl()
    const names: string[] = []
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) { names.push(this.download) })
    let release: () => void = () => undefined
    const gate = new Promise<void>((r) => { release = r })
    stubFetch(async (url) => {
      if (!url.includes('export.csv')) return page([row(1)])
      await gate
      return new Response('\uFEFFid\r\n1\r\n2\r\n3\r\n', { status: 200, headers: { 'Content-Disposition': 'attachment; filename="audit-acme-files-2026-03-01_2026-03-31.csv"' } })
    })
    const { host, cleanup } = render()
    try {
      await flush()
      await applyRoleFilter(host)
      await setValue(q(host, 'og-audit-action'), 'org.created') // draft only, not applied
      await act(async () => { button(host, 'Export CSV')!.click() })
      await act(async () => { button(host, 'Exporting')!.click() }) // second click while busy
      expect(host.textContent).toContain('Exporting…')
      expect(calls.filter((u) => u.includes('export.csv'))).toHaveLength(1)
      await act(async () => { release(); await new Promise((r) => setTimeout(r, 0)) })
      await flush()
      const exportUrl = calls.find((u) => u.includes('export.csv'))!
      expect(new URL(exportUrl, 'http://x').search).toBe('?action=org.member.role_changed&from=2026-03-01&to=2026-03-31')
      expect(host.querySelector('[role="status"]')?.textContent).toContain('3 rows exported')
      expect(blobs).toHaveLength(1)
      expect(names).toEqual(['audit-acme-files-2026-03-01_2026-03-31.csv'])
    } finally { cleanup() }
  })

  it('over the limit shows the row count, the limit and the advice; no download', async () => {
    rememberOrg('u1', ORG)
    const blobs = stubObjectUrl()
    stubFetch((url) => (url.includes('export.csv')
      ? new Response(JSON.stringify({ code: 'AUDIT_EXPORT_TOO_LARGE', errors: [{ field: 'rows', message: '10001' }] }), { status: 406 })
      : page([row(1)])))
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { button(host, 'Export CSV')!.click() })
      await flush()
      const alert = host.querySelector('[role="alert"]')!
      expect(alert.textContent).toContain('10,001')
      expect(alert.textContent).toContain('10,000')
      expect(alert.textContent).toContain('Narrow the date range')
      expect(blobs).toHaveLength(0)
    } finally { cleanup() }
  })

  it('an export failure shows the export error', async () => {
    rememberOrg('u1', ORG)
    stubFetch((url) => (url.includes('export.csv') ? new Response('{}', { status: 500 }) : page([])))
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { button(host, 'Export CSV')!.click() })
      await flush()
      expect(host.querySelector('[role="alert"]')?.textContent).toContain('The export did not work')
    } finally { cleanup() }
  })
})

describe('OrgAuditPage access', () => {
  it('a member sees the no-access copy, no controls, no request', async () => {
    rememberOrg('u1', { ...ORG, role: 'member' })
    stubFetch(() => page([]))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('Only organization admins can see the audit log.')
      expect(host.querySelector('input, select')).toBeNull()
      expect(host.querySelector('.og-content button')).toBeNull()
      expect(calls).toHaveLength(0)
    } finally { cleanup() }
  })

  it('an unknown org shows the unavailable panel', async () => {
    stubFetch((url) => (url.endsWith('/orgs') ? new Response(JSON.stringify({ items: [] }), { status: 200 }) : page([])))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.og-unavailable')).not.toBeNull()
      expect(calls.filter((c) => c.includes('/audit'))).toHaveLength(0)
    } finally { cleanup() }
  })

  it('a 401 calls onSessionExpired', async () => {
    rememberOrg('u1', ORG)
    stubFetch(() => new Response('{}', { status: 401 }))
    const { onSessionExpired, cleanup } = render()
    try {
      await flush()
      expect(onSessionExpired).toHaveBeenCalledTimes(1)
    } finally { cleanup() }
  })

  it('a 403 shows the no-access copy', async () => {
    rememberOrg('u1', ORG)
    stubFetch(() => new Response('{}', { status: 403 }))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('Only organization admins can see the audit log.')
    } finally { cleanup() }
  })
})
