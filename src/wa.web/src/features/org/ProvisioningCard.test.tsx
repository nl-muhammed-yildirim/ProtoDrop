// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import ProvisioningCard, { hoursLeft } from './ProvisioningCard'
import type { ScimState } from './scimApi'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const ORG = 'a'.repeat(32)
const BASE: ScimState = { active: true, previousExpiresAt: null, baseUrl: 'https://api.test/scim/acme', lastSyncAt: null, lastRejectedAt: null, stale: false, provisionedUsers: 0, provisionedGroups: 0, groups: [] }
const SECRET = 'scim_' + 'a1'.repeat(32)

let calls: { url: string; method: string }[] = []
function stubFetch(status: (url: string, method: string) => number, body?: unknown): void {
  calls = []
  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    const method = init?.method ?? 'GET'
    calls.push({ url, method })
    const s = status(url, method)
    return new Response(s === 204 ? null : JSON.stringify(body ?? {}), { status: s })
  })
}

function render(scim: ScimState | null, onChanged = vi.fn(), onSessionExpired = vi.fn()) {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(ProvisioningCard, { orgId: ORG, scim, onChanged, onSessionExpired })) })
  return { host, onChanged, onSessionExpired, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function flush(): Promise<void> {
  await act(async () => { await new Promise((r) => setTimeout(r, 0)) })
}

async function click(el: Element | null): Promise<void> {
  expect(el).not.toBeNull()
  await act(async () => { el!.dispatchEvent(new MouseEvent('click', { bubbles: true })) })
  await flush()
}

const q = (host: HTMLElement, id: string): Element | null => host.querySelector(`[data-testid="${id}"]`)

afterEach(() => { vi.unstubAllGlobals(); document.body.innerHTML = '' })

describe('hoursLeft', () => {
  it('rounds up and never goes below 1', () => {
    const now = Date.parse('2026-12-31T10:00:00Z')
    expect(hoursLeft('2027-01-01T09:30:00Z', now)).toBe(24)
    expect(hoursLeft('2027-01-01T10:00:00Z', now)).toBe(24)
    expect(hoursLeft('2026-12-31T10:10:00Z', now)).toBe(1)
    expect(hoursLeft('2026-12-31T09:00:00Z', now)).toBe(1)
  })
})

describe('ProvisioningCard', () => {
  it('shows "off" with only the new secret action', () => {
    const { host, cleanup } = render({ ...BASE, active: false })
    expect(q(host, 'og-scim-status')?.textContent).toBe('Provisioning off')
    expect(q(host, 'og-scim-off')).toBeNull()
    expect(q(host, 'og-scim-revoke-old')).toBeNull()
    expect(q(host, 'og-scim-last-sync')).toBeNull()
    cleanup()
  })

  it('shows "1 active" and "Last sync never"', () => {
    const { host, cleanup } = render(BASE)
    expect(q(host, 'og-scim-status')?.textContent).toBe('1 active')
    expect(q(host, 'og-scim-last-sync')?.textContent).toBe('Last sync never')
    cleanup()
  })

  it('shows the rotating state with hours and the Revoke old button', () => {
    const expires = new Date(Date.now() + 5 * 3_600_000 - 60_000).toISOString()
    const { host, cleanup } = render({ ...BASE, previousExpiresAt: expires })
    expect(q(host, 'og-scim-status')?.textContent).toBe('1 active, 1 rotating (expires in 5 h)')
    expect(q(host, 'og-scim-revoke-old')).not.toBeNull()
    cleanup()
  })

  it('lists the provisioned groups read-only, with a plural summary, only when there are some', () => {
    const { host, cleanup } = render({ ...BASE, provisionedGroups: 2, groups: [{ name: 'Engineering', memberCount: 3 }, { name: 'Ops', memberCount: 0 }] })
    expect(q(host, 'og-scim-groups')?.querySelector('summary')?.textContent).toBe('2 provisioned groups')
    const rows = host.querySelectorAll('[data-testid="og-scim-group-row"]')
    expect(rows).toHaveLength(2)
    expect(rows[0].textContent).toBe('Engineering3')
    expect(host.querySelector('[data-testid="og-scim-groups"] button, [data-testid="og-scim-groups"] input')).toBeNull()
    cleanup()
    const one = render({ ...BASE, provisionedGroups: 1, groups: [{ name: 'Engineering', memberCount: 1 }] })
    expect(q(one.host, 'og-scim-groups')?.querySelector('summary')?.textContent).toBe('1 provisioned group')
    one.cleanup()
    const none = render(BASE)
    expect(q(none.host, 'og-scim-groups')).toBeNull()
    none.cleanup()
  })

  it('shows the provisioned user count only when there is one', () => {
    const { host, cleanup } = render({ ...BASE, provisionedUsers: 3 })
    expect(q(host, 'og-scim-users')?.textContent).toBe('3 provisioned users')
    cleanup()
    const one = render({ ...BASE, provisionedUsers: 1 })
    expect(q(one.host, 'og-scim-users')?.textContent).toBe('1 provisioned user')
    one.cleanup()
    const none = render(BASE)
    expect(q(none.host, 'og-scim-users')).toBeNull()
    none.cleanup()
  })

  it('shows the stale chip and the rejected hint only when due', () => {
    const { host, cleanup } = render({ ...BASE, stale: true, lastSyncAt: '2026-12-01T10:00:00Z', lastRejectedAt: '2026-12-30T10:00:00Z' })
    const days = Math.floor((Date.now() - Date.parse('2026-12-01T10:00:00Z')) / 86_400_000)
    expect(q(host, 'og-scim-stale')?.textContent).toBe(`last sync ${days} d ago`)
    expect(q(host, 'og-scim-rejected')).not.toBeNull()
    cleanup()
    const second = render({ ...BASE, lastSyncAt: '2026-12-30T10:00:00Z', lastRejectedAt: '2026-12-01T10:00:00Z' })
    expect(q(second.host, 'og-scim-stale')).toBeNull()
    expect(q(second.host, 'og-scim-rejected')).toBeNull()
    second.cleanup()
  })

  it('copies the base URL', async () => {
    const writeText = vi.fn(async () => undefined)
    vi.stubGlobal('navigator', { clipboard: { writeText } })
    const { host, cleanup } = render(BASE)
    await click(q(host, 'og-scim-copy-url'))
    expect(writeText).toHaveBeenCalledWith(BASE.baseUrl)
    cleanup()
  })

  it('shows the new secret once, and not after Done', async () => {
    stubFetch(() => 200, { secret: SECRET })
    const { host, onChanged, cleanup } = render({ ...BASE, active: false })
    await click(q(host, 'og-scim-new'))
    expect((q(host, 'og-scim-secret') as HTMLInputElement).value).toBe(SECRET)
    expect(host.ownerDocument.body.textContent).toContain('It will not be shown again')
    expect(onChanged).toHaveBeenCalled()
    const done = Array.from(document.querySelectorAll('button')).find((b) => b.textContent === 'Done')
    await click(done ?? null)
    expect(q(host, 'og-scim-secret')).toBeNull()
    expect(document.body.textContent).not.toContain(SECRET)
    cleanup()
  })

  it('a double-click sends one request, for New secret and for Revoke old', async () => {
    const expires = new Date(Date.now() + 3_600_000).toISOString()
    for (const [id, method, status] of [['og-scim-new', 'POST', 200], ['og-scim-revoke-old', 'DELETE', 204]] as const) {
      stubFetch(() => status, { secret: SECRET })
      const { host, cleanup } = render({ ...BASE, previousExpiresAt: expires })
      const button = q(host, id) as HTMLButtonElement
      act(() => {
        button.dispatchEvent(new MouseEvent('click', { bubbles: true }))
        button.dispatchEvent(new MouseEvent('click', { bubbles: true }))
      })
      expect(button.getAttribute('aria-disabled')).toBe('true')
      expect(button.disabled).toBe(true)
      await flush()
      expect(calls.filter((c) => c.method === method)).toHaveLength(1)
      expect(button.disabled).toBe(false)
      cleanup()
    }
  })

  it('disables Turn off while New secret is pending, so no DELETE is sent', async () => {
    calls = []
    let release: (r: Response) => void = () => undefined
    vi.stubGlobal('fetch', (url: string, init?: RequestInit) => {
      calls.push({ url, method: init?.method ?? 'GET' })
      return new Promise<Response>((resolve) => { release = resolve })
    })
    const { host, cleanup } = render(BASE)
    await click(q(host, 'og-scim-new'))
    const off = q(host, 'og-scim-off') as HTMLButtonElement
    expect(off.disabled).toBe(true)
    expect(off.getAttribute('aria-disabled')).toBe('true')
    await click(off)
    expect(document.querySelector('[role="dialog"]')).toBeNull()
    expect(calls.filter((c) => c.method === 'DELETE')).toHaveLength(0)
    await act(async () => { release(new Response(JSON.stringify({ secret: SECRET }), { status: 200 })) })
    await flush()
    expect(off.disabled).toBe(false)
    cleanup()
  })

  it('keeps the secret dialog open on Escape and backdrop click; only Done closes it', async () => {
    stubFetch(() => 200, { secret: SECRET })
    const { host, cleanup } = render(BASE)
    await click(q(host, 'og-scim-new'))
    act(() => { window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' })) })
    await click(document.querySelector('.pf-modal-backdrop'))
    expect(q(host, 'og-scim-secret')).not.toBeNull()
    await click(Array.from(document.querySelectorAll('button')).find((b) => b.textContent === 'Done') ?? null)
    expect(q(host, 'og-scim-secret')).toBeNull()
    cleanup()
  })

  it('Revoke old and Turn off call the API with the right scope', async () => {
    stubFetch(() => 204)
    const expires = new Date(Date.now() + 3_600_000).toISOString()
    const { host, onChanged, cleanup } = render({ ...BASE, previousExpiresAt: expires })
    await click(q(host, 'og-scim-revoke-old'))
    expect(calls.at(-1)).toMatchObject({ method: 'DELETE' })
    expect(calls.at(-1)?.url.endsWith('?scope=previous')).toBe(true)
    await click(q(host, 'og-scim-off'))
    const confirm = Array.from(document.querySelectorAll('button')).find((b) => b.textContent === 'Turn off')
    await click(confirm ?? null)
    expect(calls.at(-1)?.url.endsWith('/scim/secret')).toBe(true)
    expect(onChanged).toHaveBeenCalledTimes(2)
    cleanup()
  })

  it('shows an error when generating fails, and signals an expired session', async () => {
    stubFetch(() => 500)
    const { host, cleanup } = render(BASE)
    await click(q(host, 'og-scim-new'))
    expect(host.textContent).toContain('That did not work')
    cleanup()
    stubFetch(() => 401)
    const second = render(BASE)
    await click(q(second.host, 'og-scim-new'))
    expect(second.onSessionExpired).toHaveBeenCalled()
    second.cleanup()
  })
})
