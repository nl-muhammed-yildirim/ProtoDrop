// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import ProfilePage from './ProfilePage'
import type { StoredProfile } from '../../core/auth/session'
import { clearSession } from '../../core/auth/session'
import { resetFeatureGates } from '../../core/features/featureGates'
import { installMatchMediaStub } from '../../test/matchMediaStub'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

function installLocalStorageShim(): void {
  const store = new Map<string, string>()
  const ls: Storage = {
    get length() { return store.size },
    clear: () => store.clear(),
    getItem: (k: string) => (store.has(k) ? store.get(k)! : null),
    key: (i: number) => Array.from(store.keys())[i] ?? null,
    removeItem: (k: string) => { store.delete(k) },
    setItem: (k: string, v: string) => { store.set(k, String(v)) },
  }
  Object.defineProperty(window, 'localStorage', { value: ls, configurable: true })
}

function setNativeValue(el: HTMLInputElement, value: string): void {
  const proto = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value')
  ;(proto?.set as ((v: string) => void) | undefined)?.call(el, value)
  el.dispatchEvent(new Event('input', { bubbles: true }))
}

function setNativeSelectValue(el: HTMLSelectElement, value: string): void {
  const proto = Object.getOwnPropertyDescriptor(window.HTMLSelectElement.prototype, 'value')
  ;(proto?.set as ((v: string) => void) | undefined)?.call(el, value)
  el.dispatchEvent(new Event('change', { bubbles: true }))
}

const PROFILE: StoredProfile = { userId: 'u1', email: 'elif@demir.example', displayName: 'Elif Demir', theme: 'system', planCode: 'pro' }
const LOGO = 'https://blob.test/l.png'

let featuresBody: Record<string, boolean> = {}
let logoResponse: () => Response = () => new Response(null, { status: 404 })
let meResponse: () => Response = () => new Response(null, { status: 404 })
let writeResponse: () => Response = () => new Response(null, { status: 204 })
let writes: { url: string; init?: RequestInit }[] = []

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status })
const logoBody = (branding: boolean) => () => json(200, { logoUrl: LOGO, maxLogoSize: 1000, brandingEnabled: branding })

function stubFetch(): void {
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const url = String(input)
    const method = init?.method ?? 'GET'
    if (url.endsWith('/api/v1/features')) return new Response(JSON.stringify(featuresBody), { status: 200 })
    if (url.endsWith('/billing/plan') || url.endsWith('/api/v1/plans')) return new Response(null, { status: 404 })
    if (method === 'PATCH' || method === 'DELETE') {
      writes.push({ url, init })
      return writeResponse()
    }
    if (url.endsWith('/auth/me/logo')) return logoResponse()
    if (url.endsWith('/auth/me/export')) return new Response(null, { status: 204 })
    if (url.endsWith('/auth/me')) return meResponse()
    return new Response(null, { status: 404 })
  })
}

async function flush(): Promise<void> {
  await act(async () => { for (let i = 0; i < 10; i++) await Promise.resolve() })
}

async function render(): Promise<{ host: HTMLElement; cleanup: () => void }> {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => {
    root.render(createElement(ProfilePage, { profile: PROFILE, onSignedIn: () => {}, onThemeChange: () => {}, onDeleteAccount: () => {} }))
  })
  await flush()
  await flush()
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

const titles = (host: HTMLElement) =>
  Array.from(host.querySelectorAll('section.pf-group > .pf-group-intro > h2')).map((h) => h.textContent)
const headline = (host: HTMLElement) => host.querySelector('.pf-preview-headline')?.textContent

beforeEach(() => {
  installLocalStorageShim()
  installMatchMediaStub(false)
  clearSession()
  featuresBody = {}
  logoResponse = logoBody(true)
  meResponse = () => json(200, { orgName: 'Demir Photography', emailNotifications: true })
  writeResponse = () => new Response(null, { status: 204 })
  writes = []
  resetFeatureGates()
  stubFetch()
})

afterEach(() => {
  resetFeatureGates()
  vi.unstubAllGlobals()
  document.documentElement.removeAttribute('data-theme')
})

describe('ProfilePage groups (US-067-02)', () => {
  it('shows five groups in order (AC-067-2.1)', async () => {
    featuresBody = { 'feature.emailSettings': true, 'feature.dataExport': true }
    const { host, cleanup } = await render()
    expect(titles(host)).toEqual(['What recipients see', 'Language and appearance', 'Email', 'Your data', 'Delete account'])
    cleanup()
  })

  it('renders no empty group when the gates are off (EC-067-2.1)', async () => {
    const { host, cleanup } = await render()
    expect(titles(host)).toEqual(['What recipients see', 'Language and appearance', 'Delete account'])
    for (const g of Array.from(host.querySelectorAll('section.pf-group'))) {
      expect(g.querySelector('.pf-group-fields')!.childElementCount).toBeGreaterThan(0)
    }
    cleanup()
  })

  it('renders no Email heading when its read fails (EC-067-2.1)', async () => {
    featuresBody = { 'feature.emailSettings': true }
    meResponse = () => new Response(null, { status: 404 })
    const { host, cleanup } = await render()
    expect(titles(host)).not.toContain('Email')
    expect(host.querySelector('#pf-group-email')).toBeNull()
    cleanup()
  })

  it('previews the sender with logo, org and live draft values (AC-067-2.2)', async () => {
    const { host, cleanup } = await render()
    expect(host.querySelector('img.pf-preview-logo')?.getAttribute('src')).toBe(LOGO)
    expect(host.querySelector('.pf-preview-org')?.textContent).toBe('Demir Photography')
    expect(headline(host)).toBe('Elif Demir sent you 3 files')
    expect(host.querySelector('.pf-lock')).toBeNull()

    act(() => { setNativeValue(host.querySelector('#pf-name') as HTMLInputElement, 'Ada') })
    expect(headline(host)).toBe('Ada sent you 3 files')
    act(() => { setNativeValue(host.querySelector('#pf-org-name') as HTMLInputElement, 'Ada Studio') })
    expect(host.querySelector('.pf-preview-org')?.textContent).toBe('Ada Studio')

    logoResponse = logoBody(true)
    await act(async () => { (host.querySelector('.pf-logo .au-ghost-btn') as HTMLButtonElement).click() })
    await flush()
    expect(host.querySelector('img.pf-preview-logo')).toBeNull()
    cleanup()
  })

  it('shows one lock and a name-only preview without Branding (AC-067-2.3)', async () => {
    logoResponse = logoBody(false)
    meResponse = () => json(200, { orgName: 'Old Org', emailNotifications: true })
    const { host, cleanup } = await render()
    const locks = host.querySelectorAll('.pf-lock')
    expect(locks).toHaveLength(1)
    expect(locks[0].textContent).toContain('Organization name and logo are part of the Pro plan. Recipients now see only your name.')
    const link = locks[0].querySelector('a')!
    expect(link.getAttribute('href')).toBe('/account/plan')
    expect(link.textContent).toBe('See plans')
    expect(host.querySelector('.pf-preview img')).toBeNull()
    expect(host.querySelector('.pf-preview-org')).toBeNull()
    expect(headline(host)).toBe('Elif Demir sent you 3 files')
    expect((host.querySelector('#pf-org-name') as HTMLInputElement).disabled).toBe(true)
    cleanup()
  })

  it('shows no lock while Branding is unknown', async () => {
    logoResponse = () => new Response(null, { status: 404 })
    const { host, cleanup } = await render()
    expect(host.querySelector('.pf-lock')).toBeNull()
    expect(headline(host)).toBe('Elif Demir sent you 3 files')
    cleanup()
  })

  it('keeps the delete confirm dialog and GDPR copy (EC-067-2.2)', async () => {
    const { host, cleanup } = await render()
    const btn = host.querySelector('#pf-group-delete .pf-delete-btn') as HTMLButtonElement
    expect(btn).not.toBeNull()
    act(() => { btn.click() })
    const text = document.body.textContent ?? ''
    expect(text).toContain("Your account and profile are deleted. Your active transfers keep working and show 'From: Elif Demir' without your email.")
    expect(text).toContain('Your telemetry data is anonymized within 24 hours of deletion.')
    cleanup()
  })

  it('keeps the save requests unchanged and shows errors in their group', async () => {
    writeResponse = () => new Response(null, { status: 500 })
    const { host, cleanup } = await render()
    act(() => { setNativeValue(host.querySelector('#pf-name') as HTMLInputElement, 'Ada') })
    await act(async () => { (host.querySelector('.pf-save-btn') as HTMLButtonElement).click() })
    await flush()
    expect(writes.at(-1)!.init?.body).toBe(JSON.stringify({ displayName: 'Ada' }))
    expect(writes.at(-1)!.init?.credentials).toBe('include')
    expect(host.querySelector('#pf-group-recipients [role="alert"]')).not.toBeNull()

    act(() => { setNativeSelectValue(host.querySelector('#pf-theme') as HTMLSelectElement, 'dark') })
    await flush()
    expect(writes.at(-1)!.init?.body).toBe(JSON.stringify({ theme: 'dark' }))
    expect(host.querySelector('#pf-group-appearance [role="alert"]')).not.toBeNull()
    cleanup()
  })
})
