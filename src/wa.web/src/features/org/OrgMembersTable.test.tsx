// @vitest-environment jsdom
import { createElement, useState } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import OrgMembersTable from './OrgMembersTable'
import type { MemberRow } from './OrgMembersTable'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const ORG = 'a'.repeat(32)
const ROWS: MemberRow[] = [
  { key: 'self', userId: 'u1', self: true, name: 'Ann', email: 'ann@x.nl', role: 'orgAdmin', status: 'active', joinedAt: null, lastActiveAt: null, expiresAt: null, workspaceId: null, provisioned: false },
  { key: 'u2', userId: 'u2', self: false, name: 'Bea', email: 'bea@x.nl', role: 'member', status: 'active', joinedAt: '2026-12-01T00:00:00Z', lastActiveAt: null, expiresAt: null, workspaceId: null, provisioned: true },
  { key: 'i1', userId: null, self: false, name: null, email: 'cy@x.nl', role: null, status: 'invited', joinedAt: null, lastActiveAt: null, expiresAt: '2027-01-05T00:00:00Z', workspaceId: null, provisioned: false },
  { key: 'i2', userId: null, self: false, name: null, email: 'di@x.nl', role: null, status: 'expired', joinedAt: null, lastActiveAt: null, expiresAt: '2026-12-01T00:00:00Z', workspaceId: null, provisioned: false },
]

interface Call { url: string; method: string; body: string | undefined }
let calls: Call[] = []

function stub(responder: (c: Call) => { status: number; body: unknown }): void {
  calls = []
  vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
    const call = { url, method: init.method ?? 'GET', body: init.body as string | undefined }
    calls.push(call)
    const r = responder(call)
    return new Response(JSON.stringify(r.body), { status: r.status })
  })
}

function Harness(props: { onSessionExpired: () => void; onOwnRoleChange: (r: string) => void }) {
  const [rows, setRows] = useState(ROWS)
  return createElement(OrgMembersTable, { orgId: ORG, rows, onRowsChange: setRows, onSessionExpired: props.onSessionExpired, onOwnRoleChange: props.onOwnRoleChange, workspaces: null })
}

function render() {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  const onSessionExpired = vi.fn()
  const onOwnRoleChange = vi.fn()
  act(() => { root.render(createElement(Harness, { onSessionExpired, onOwnRoleChange })) })
  return { host, onSessionExpired, onOwnRoleChange, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function flush(): Promise<void> {
  await act(async () => { await new Promise((r) => setTimeout(r, 0)) })
}

function select(host: HTMLElement, email: string): HTMLSelectElement {
  return host.querySelector(`select[aria-label="Role of ${email}"]`) as HTMLSelectElement
}

async function choose(el: HTMLSelectElement, value: string): Promise<void> {
  await act(async () => {
    el.value = value
    el.dispatchEvent(new Event('change', { bubbles: true }))
  })
  await flush()
}

function row(host: HTMLElement, email: string): HTMLElement {
  return Array.from(host.querySelectorAll('tbody tr')).find((r) => r.textContent!.includes(email)) as HTMLElement
}

function button(root: ParentNode, text: string): HTMLButtonElement {
  return Array.from(root.querySelectorAll('button')).find((b) => b.textContent === text) as HTMLButtonElement
}

afterEach(() => { vi.unstubAllGlobals() })

describe('OrgMembersTable (T-040-02-02)', () => {
  it('AC3: changes a role with PATCH and shows it', async () => {
    stub(() => ({ status: 200, body: { userId: 'u2', role: 'orgAdmin' } }))
    const { host, cleanup } = render()
    try {
      await choose(select(host, 'bea@x.nl'), 'orgAdmin')
      expect(calls).toHaveLength(1)
      expect(calls[0].method).toBe('PATCH')
      expect(calls[0].url).toMatch(/\/members\/u2$/)
      expect(JSON.parse(calls[0].body!)).toEqual({ role: 'orgAdmin' })
      expect(select(host, 'bea@x.nl').value).toBe('orgAdmin')
    } finally { cleanup() }
  })

  it('AC3: a 409 ORG_LAST_ADMIN on self shows the hint and keeps the old role', async () => {
    stub(() => ({ status: 409, body: { code: 'ORG_LAST_ADMIN' } }))
    const { host, onOwnRoleChange, cleanup } = render()
    try {
      await choose(select(host, 'ann@x.nl'), 'member')
      expect(host.querySelector('[role="alert"]')?.textContent).toBe('Make someone else an admin first.')
      expect(select(host, 'ann@x.nl').value).toBe('orgAdmin')
      expect(onOwnRoleChange).not.toHaveBeenCalled()
    } finally { cleanup() }
  })

  it('a successful change of the own row reports the new role', async () => {
    stub(() => ({ status: 200, body: { userId: 'u1', role: 'member' } }))
    const { host, onOwnRoleChange, cleanup } = render()
    try {
      await choose(select(host, 'ann@x.nl'), 'member')
      expect(onOwnRoleChange).toHaveBeenCalledWith('member')
    } finally { cleanup() }
  })

  it('AC3: Remove opens a dialog naming the consequences; Confirm DELETEs and marks the row Left', async () => {
    stub(() => ({ status: 200, body: { userId: 'u2', reHomedTransfers: 4 } }))
    const { host, cleanup } = render()
    try {
      act(() => { button(row(host, 'bea@x.nl'), 'Remove').click() })
      const dialog = document.querySelector('[role="dialog"]')!
      expect(dialog.textContent).toContain('Remove Bea?')
      expect(dialog.textContent).toContain('organization transfers become anonymous')
      expect(dialog.textContent).toContain('personal transfers stay')
      await act(async () => { button(dialog as HTMLElement, 'Remove').click() })
      await flush()
      expect(calls).toHaveLength(1)
      expect(calls[0].method).toBe('DELETE')
      expect(calls[0].url).toMatch(/\/members\/u2$/)
      expect(row(host, 'bea@x.nl').querySelector('.chip')?.textContent).toBe('Left')
      expect(host.querySelector('[role="status"]')?.textContent).toContain('4 organization transfers became anonymous')
      expect(document.querySelector('[role="dialog"]')).toBeNull()
      expect(row(host, 'bea@x.nl').querySelector('button')).toBeNull()
    } finally { cleanup() }
  })

  it('a failed remove shows the error inside the dialog and keeps the row', async () => {
    stub(() => ({ status: 409, body: { code: 'ORG_LAST_ADMIN' } }))
    const { host, cleanup } = render()
    try {
      act(() => { button(row(host, 'bea@x.nl'), 'Remove').click() })
      const dialog = document.querySelector('[role="dialog"]') as HTMLElement
      await act(async () => { button(dialog, 'Remove').click() })
      await flush()
      expect(dialog.querySelector('[role="alert"]')?.textContent).toBe('Make someone else an admin first.')
      expect(row(host, 'bea@x.nl').querySelector('.chip')?.textContent).toBe('Active')
    } finally { cleanup() }
  })

  it('a SCIM-provisioned member shows the provisioned chip; others do not', () => {
    const { host, cleanup } = render()
    try {
      expect(row(host, 'bea@x.nl').querySelector('[data-testid="og-member-provisioned"]')?.textContent).toBe('Provisioned')
      expect(row(host, 'ann@x.nl').querySelector('[data-testid="og-member-provisioned"]')).toBeNull()
    } finally { cleanup() }
  })

  it('invited and expired rows have chips and no select or Remove button', () => {
    const { host, cleanup } = render()
    try {
      const invited = row(host, 'cy@x.nl')
      const expired = row(host, 'di@x.nl')
      expect(invited.querySelector('.chip')?.textContent).toBe('Invited')
      expect(expired.querySelector('.chip')?.textContent).toBe('Expired')
      for (const r of [invited, expired]) expect(r.querySelectorAll('select, button')).toHaveLength(0)
    } finally { cleanup() }
  })

  it('401 calls onSessionExpired', async () => {
    stub(() => ({ status: 401, body: null }))
    const { host, onSessionExpired, cleanup } = render()
    try {
      await choose(select(host, 'bea@x.nl'), 'orgAdmin')
      expect(onSessionExpired).toHaveBeenCalledTimes(1)
    } finally { cleanup() }
  })
})
