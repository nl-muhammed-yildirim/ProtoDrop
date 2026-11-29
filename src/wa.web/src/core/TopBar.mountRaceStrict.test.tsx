// @vitest-environment jsdom
import { createElement, StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import type { StoredProfile } from './auth/session'
import TopBar from './TopBar'

// T-060-02-01 (F-4/F-5): an activation that lands after the DOM commit but BEFORE the first passive effects must not be undone.
// This file holds exactly ONE render so React's scheduling is pristine (after any earlier render the race no longer reproduces and
// the assertions would pass vacuously). Never add a second render or test here.

const profile: StoredProfile = { userId: 'u1', email: 'a@b.c', displayName: 'Ada Lovelace', theme: 'system', planCode: 'free' }
const flagHost = globalThis as unknown as Record<string, boolean>

/** Renders WITHOUT act; a MutationObserver clicks the avatar right after the commit, before the passive effects run. */
async function renderAndClickBeforeEffects(strict: boolean): Promise<{ host: HTMLElement; cleanup: () => void }> {
  flagHost.IS_REACT_ACT_ENVIRONMENT = false
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  let mo: MutationObserver | null = null
  try {
    const clicked = new Promise<void>((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error('avatar never rendered')), 2000)
      mo = new MutationObserver(() => {
        const a = host.querySelector('.tb-avatar')
        if (!a) return
        mo?.disconnect()
        clearTimeout(timer)
        a.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 }))
        resolve()
      })
      mo.observe(host, { childList: true, subtree: true })
    })
    const bar = createElement(TopBar, { profile, pathname: '/', onNavigate: vi.fn(), onThemeChange: vi.fn(), onSignOut: vi.fn(), onNavigateAccount: vi.fn() })
    root.render(strict ? createElement(StrictMode, null, bar) : bar)
    await clicked
    await new Promise((r) => setTimeout(r, 100))
  } finally {
    ;(mo as MutationObserver | null)?.disconnect()
    flagHost.IS_REACT_ACT_ENVIRONMENT = true
  }
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

let cleanup: (() => void) | null = null
afterEach(() => { cleanup?.(); vi.unstubAllGlobals() })

describe('Account menu mount race under StrictMode (T-060-02-01, F-4/F-7)', () => {
  it('stays open, and the lookup the replay aborted is re-issued so Admin appears without reopening', async () => {
    const fetchMock = vi.fn(() => Promise.resolve(new Response(JSON.stringify({ userId: 'u1', role: 'superadmin' }), { status: 200 })))
    vi.stubGlobal('fetch', fetchMock)
    const r = await renderAndClickBeforeEffects(true)
    cleanup = r.cleanup
    expect(r.host.querySelector('.tb-avatar')?.getAttribute('aria-expanded')).toBe('true')
    expect(r.host.querySelector('.tb-dropdown')).not.toBeNull()
    expect(r.host.querySelector('.tb-dropdown a[href="/admin/overview"]')).not.toBeNull()
    const signals = (fetchMock.mock.calls as unknown as Array<[string, RequestInit]>).map((c) => c[1].signal?.aborted)
    expect(signals).toEqual([true, false])   // the replay aborted the first lookup; the resume issued exactly one more.
  })
})
