// @vitest-environment jsdom
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'

import App from './App'
import i18n from './core/i18n/init'
import { clearSession } from './core/auth/session'
import { installMatchMediaStub } from './test/matchMediaStub'
import { useRecipientStore } from './features/recipient/RecipientStore'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

// jsdom here has no localStorage (same test-only shim as App.test.tsx).
beforeAll(() => {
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
  installMatchMediaStub(false)
})

const roots: Array<ReturnType<typeof createRoot>> = []
const hosts: HTMLElement[] = []

function mountApp(): void {
  const host = document.createElement('div')
  document.body.appendChild(host)
  hosts.push(host)
  const root = createRoot(host)
  roots.push(root)
  act(() => { root.render(createElement(App)) })
}

function navigateTo(path: string): void {
  act(() => {
    window.history.pushState('', '', path)
    window.dispatchEvent(new PopStateEvent('popstate'))
  })
}

beforeEach(() => {
  clearSession()
  document.title = ''
  vi.stubGlobal('fetch', () => new Promise<never>(() => {}))
})

afterEach(async () => {
  for (const root of roots.splice(0)) act(() => { root.unmount() })
  for (const host of hosts.splice(0)) host.remove()
  useRecipientStore.getState().reset()
  window.history.replaceState(null, '', '/')
  vi.unstubAllGlobals()
  await act(async () => { await i18n.changeLanguage('en') })
})

describe('App document title (T-060-03-01)', () => {
  it('sets the landing title, then changes on navigation to a 404 (AC-060-3.1, AC-060-3.2, EC-060-3.2)', () => {
    window.history.pushState('', '', '/')
    mountApp()
    expect(document.title).toBe('New transfer - ProtoDrop')
    navigateTo('/no-such-page')
    expect(document.title).toBe('Page not found - ProtoDrop')
  })

  it('names the two album upload pages (US-036-01)', () => {
    window.history.pushState('', '', `/album/abcd2345/contribute/${'a'.repeat(64)}`)
    mountApp()
    expect(document.title).toBe('Add to an album - ProtoDrop')
    navigateTo(`/albums/${'0'.repeat(32)}`) // signed out: the sign-in card
    expect(document.title).toBe('Sign in - ProtoDrop')
  })

  it('follows a language switch without reload (EC-060-3.1)', async () => {
    window.history.pushState('', '', '/')
    mountApp()
    await act(async () => { await i18n.changeLanguage('de') })
    expect(document.title).toBe('Neuer Transfer - ProtoDrop')
  })

  it('recipient page title carries no file name, sender, email or link id (AC-060-3.3)', async () => {
    window.history.pushState('', '', '/t/ab3def5g')
    vi.stubGlobal('fetch', async () =>
      new Response(
        JSON.stringify({
          from: 'Alice Example alice@example.com',
          note: null,
          files: [{ fileId: 'f1', name: 'secret-plan.pdf', sizeBytes: 1024 }],
          hasDownloadAll: false,
          downloadsLeft: 9,
          passwordRequired: false,
        }),
        { status: 200, headers: { 'Content-Type': 'application/json' } },
      ),
    )
    const host = document.createElement('div')
    document.body.appendChild(host)
    hosts.push(host)
    const root = createRoot(host)
    roots.push(root)
    await act(async () => {
      void root.render(createElement(App))
      for (let i = 0; i < 400 && !host.textContent?.includes('secret-plan.pdf'); i++) await Promise.resolve()
    })
    expect(host.textContent).toContain('secret-plan.pdf')
    expect(document.title).toBe('Download files - ProtoDrop')
    for (const leak of ['secret-plan', 'Alice', '@', 'ab3def5g']) expect(document.title).not.toContain(leak)
  })
})
