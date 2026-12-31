// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import type { CreatedOrg } from './orgApi'
import OrgSettingsPage from './OrgSettingsPage'
import { forgetOrgs, knownOrg, rememberOrg } from './orgMemory'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const ID = 'a'.repeat(32)
const ORG: CreatedOrg = { id: ID, slug: 'acme-files', name: 'Acme Files', region: 'westeurope', plan: 'business', role: 'orgAdmin' }

const json = (body: unknown, status = 200): Response => new Response(JSON.stringify(body), { status })

function stubOrgs(r: () => Response | Promise<Response>): void {
  vi.stubGlobal('fetch', async () => r())
}

async function flush(): Promise<void> {
  await act(async () => { await new Promise((res) => setTimeout(res, 0)) })
}

function render(orgId = ID, onSessionExpired?: () => void): { host: HTMLElement; onNavigate: ReturnType<typeof vi.fn>; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  const onNavigate = vi.fn()
  act(() => { root.render(createElement(OrgSettingsPage, { userId: 'u1', orgId, onNavigate, onSessionExpired })) })
  return { host, onNavigate, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

afterEach(() => { forgetOrgs(); vi.unstubAllGlobals() })

describe('OrgSettingsPage (T-040-01-02)', () => {
  it('AC1: shows the org as Organization admin with name, link name, plan and region', () => {
    rememberOrg('u1', ORG)
    const { host, cleanup } = render()
    try {
      expect(host.querySelector('h1')?.textContent).toBe('Acme Files')
      expect(host.querySelector('.og-role')?.textContent).toBe('Organization admin')
      const text = host.querySelector('dl')!.textContent!
      expect(text).toContain('acme-files')
      expect(text).toContain('Business')
      expect(text).toContain('West Europe (EU)')
    } finally { cleanup() }
  })

  it('AC2 (T-040-01-04): a member sees the chip "Member" and no change controls', () => {
    rememberOrg('u1', { ...ORG, role: 'member' })
    const { host, cleanup } = render()
    try {
      expect(host.querySelector('.og-role')?.textContent).toBe('Member')
      expect(host.querySelectorAll('input, select, textarea, button')).toHaveLength(0)
    } finally { cleanup() }
  })

  it('AC2: an admin sees exactly one Edit name button and no input', () => {
    rememberOrg('u1', ORG)
    const { host, cleanup } = render()
    try {
      const buttons = host.querySelectorAll('button')
      expect(buttons).toHaveLength(1)
      expect(buttons[0]!.textContent).toBe('Edit name')
      expect(host.querySelectorAll('input, select, textarea')).toHaveLength(0)
    } finally { cleanup() }
  })

  describe('rename (T-040-01-04)', () => {
    function setValue(input: HTMLInputElement, value: string): void {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
      act(() => {
        setter.call(input, value)
        input.dispatchEvent(new Event('input', { bubbles: true }))
      })
    }

    async function rename(host: HTMLElement, value: string): Promise<void> {
      act(() => { host.querySelector<HTMLButtonElement>('button.btn-secondary')!.click() })
      setValue(host.querySelector<HTMLInputElement>('#og-org-name')!, value)
      act(() => { host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })) })
      await flush()
    }

    function spyFetch(r: () => Response): ReturnType<typeof vi.fn> {
      const f = vi.fn(async () => r())
      vi.stubGlobal('fetch', f)
      return f
    }

    it('AC1: an admin renames; the header and Overview show the new name and the cache holds it', async () => {
      rememberOrg('u1', ORG)
      const f = spyFetch(() => json({ ...ORG, name: 'Acme Labs' }))
      const { host, cleanup } = render()
      try {
        await rename(host, 'Acme Labs')
        const [, init] = f.mock.calls[0] as unknown as [string, RequestInit]
        expect(init.method).toBe('PATCH')
        expect(init.body).toBe('{"name":"Acme Labs"}')
        expect(host.querySelector('h1')?.textContent).toBe('Acme Labs')
        expect(host.querySelector('dd')?.textContent).toBe('Acme Labs')
        expect(knownOrg('u1', ID)?.name).toBe('Acme Labs')
        expect(host.querySelector('[role="status"]')?.textContent).toBe('Name saved.')
        expect(host.querySelector('input')).toBeNull()
      } finally { cleanup() }
    })

    it('AC1: after the rename a fresh mount of the page shows the new name without a GET', async () => {
      rememberOrg('u1', ORG)
      const f = spyFetch(() => json({ ...ORG, name: 'Acme Labs' }))
      const first = render()
      try { await rename(first.host, 'Acme Labs') } finally { first.cleanup() }
      const second = render()
      try {
        expect(second.host.querySelector('h1')?.textContent).toBe('Acme Labs')
        expect(f).toHaveBeenCalledTimes(1)
      } finally { second.cleanup() }
    })

    it('an empty name shows Enter a name. and sends nothing', async () => {
      rememberOrg('u1', ORG)
      const f = spyFetch(() => json(ORG))
      const { host, cleanup } = render()
      try {
        await rename(host, '   ')
        expect(f).not.toHaveBeenCalled()
        expect(host.querySelector('[role="alert"]')?.textContent).toBe('Enter a name.')
      } finally { cleanup() }
    })

    it('a 403 shows the admin-only message and keeps the old name in the cache', async () => {
      rememberOrg('u1', ORG)
      spyFetch(() => json({}, 403))
      const { host, cleanup } = render()
      try {
        await rename(host, 'Acme Labs')
        expect(host.querySelector('[role="alert"]')?.textContent).toBe('Only organization admins can change the name.')
        expect(knownOrg('u1', ID)?.name).toBe('Acme Files')
      } finally { cleanup() }
    })

    it('a 500 keeps the editor open with the failed message; the name is unchanged', async () => {
      rememberOrg('u1', ORG)
      spyFetch(() => json({}, 500))
      const { host, cleanup } = render()
      try {
        await rename(host, 'Acme Labs')
        expect(host.querySelector('#og-org-name')).not.toBeNull()
        expect(host.querySelector('[role="alert"]')?.textContent).toBe('The name could not be saved. Try again.')
        expect(knownOrg('u1', ID)?.name).toBe('Acme Files')
      } finally { cleanup() }
    })

    it('a 401 calls onSessionExpired', async () => {
      rememberOrg('u1', ORG)
      spyFetch(() => json({}, 401))
      const onSessionExpired = vi.fn()
      const { host, cleanup } = render(ID, onSessionExpired)
      try {
        await rename(host, 'Acme Labs')
        expect(onSessionExpired).toHaveBeenCalledTimes(1)
      } finally { cleanup() }
    })
  })

  it('an unknown org shows the unavailable panel', async () => {
    stubOrgs(() => json({ items: [] }))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.og-unavailable')?.textContent).toContain('not available to you')
      expect(host.querySelector('nav')).toBeNull()
    } finally { cleanup() }
  })

  it('another org id shows the unavailable panel', async () => {
    rememberOrg('u1', ORG)
    stubOrgs(() => json({ items: [ORG] }))
    const { host, cleanup } = render('b'.repeat(32))
    try {
      await flush()
      expect(host.querySelector('.og-unavailable')).not.toBeNull()
    } finally { cleanup() }
  })

  it('AC1: after a reload (empty cache) the page loads GET /orgs and shows the org', async () => {
    stubOrgs(() => json({ items: [ORG] }))
    const { host, cleanup } = render()
    try {
      expect(host.querySelector('.og-loading')).not.toBeNull()
      await flush()
      expect(host.querySelector('h1')?.textContent).toBe('Acme Files')
    } finally { cleanup() }
  })

  it('a failed list shows the load-failed card', async () => {
    stubOrgs(() => json({}, 500))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.og-unavailable [role="alert"]')?.textContent).toContain('could not be loaded')
    } finally { cleanup() }
  })

  it('a 401 calls onSessionExpired', async () => {
    stubOrgs(() => json({}, 401))
    const onSessionExpired = vi.fn()
    const { cleanup } = render(ID, onSessionExpired)
    try {
      await flush()
      expect(onSessionExpired).toHaveBeenCalledTimes(1)
    } finally { cleanup() }
  })

  it('the nav has five items for an admin (Overview current, Members, Workspaces, Audit log, Security); a plain click navigates in-app', () => {
    rememberOrg('u1', ORG)
    const { host, onNavigate, cleanup } = render()
    try {
      const items = host.querySelectorAll('nav a')
      expect(items).toHaveLength(5)
      expect(items[0]!.getAttribute('aria-current')).toBe('page')
      expect(items[0]!.textContent).toBe('Overview')
      expect(items[1]!.textContent).toBe('Members')
      expect(items[1]!.getAttribute('href')).toBe(`/org/${ID}/members`)
      expect(items[1]!.getAttribute('aria-current')).toBeNull()
      expect(items[2]!.textContent).toBe('Workspaces')
      expect(items[2]!.getAttribute('href')).toBe(`/org/${ID}/workspaces`)
      expect(items[3]!.textContent).toBe('Audit log')
      expect(items[3]!.getAttribute('href')).toBe(`/org/${ID}/audit`)
      expect(items[3]!.getAttribute('aria-current')).toBeNull()
      expect(items[4]!.textContent).toBe('Security')
      expect(items[4]!.getAttribute('href')).toBe(`/org/${ID}/security`)
      act(() => { items[0]!.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 })) })
      expect(onNavigate).toHaveBeenCalledWith(`/org/${ID}`)
    } finally { cleanup() }
  })

  it('a member sees Overview and Workspaces in the nav', () => {
    rememberOrg('u1', { ...ORG, role: 'member' })
    const { host, cleanup } = render()
    try {
      const items = host.querySelectorAll('nav a')
      expect(items).toHaveLength(2)
      expect(items[0]!.textContent).toBe('Overview')
      expect(items[1]!.textContent).toBe('Workspaces')
    } finally { cleanup() }
  })
})
