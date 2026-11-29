// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import type { StoredProfile } from './auth/session'
import i18n from './i18n/init'
import TopBar from './TopBar'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const profile: StoredProfile = { userId: 'u1', email: 'a@b.c', displayName: 'Ada Lovelace', theme: 'system', planCode: 'free' }

let cleanup: (() => void) | null = null

function render(p: StoredProfile | null, pathname: string, onNavigate = vi.fn()): { host: HTMLElement; onNavigate: ReturnType<typeof vi.fn> } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => {
    root.render(createElement(TopBar, { profile: p, pathname, onNavigate, onThemeChange: vi.fn(), onSignOut: vi.fn(), onNavigateAccount: vi.fn() }))
  })
  cleanup = () => { act(() => root.unmount()); host.remove() }
  return { host, onNavigate }
}

function click(el: Element, init: MouseEventInit = {}): MouseEvent {
  const ev = new MouseEvent('click', { bubbles: true, cancelable: true, button: 0, ...init })
  act(() => { el.dispatchEvent(ev) })
  return ev
}

afterEach(async () => {
  cleanup?.()
  cleanup = null
  await i18n.changeLanguage('en')
})

describe('TopBar links (T-060-01-01)', () => {
  it('guest: wordmark home link + Sign in, no My files / nav (AC-060-1.2, AC-060-1.3)', () => {
    const { host } = render(null, '/')
    const wordmark = host.querySelector('a.tb-wordmark')
    expect(wordmark?.getAttribute('href')).toBe('/')
    expect(wordmark?.textContent).toBe('ProtoDrop')
    expect(host.querySelector('a[href="/files"]')).toBeNull()
    expect(host.querySelector('nav')).toBeNull()
    expect(host.querySelector('button.tb-signin')?.textContent).toBe('Sign in')
  })

  it('signed-in on another page: My files + New transfer links, avatar, no Sign in (AC-060-1.1)', () => {
    const { host } = render(profile, '/account/profile')
    const nav = host.querySelector('nav[aria-label="Main"]')
    expect(nav).not.toBeNull()
    const files = nav!.querySelector('a[href="/files"]')
    const fresh = nav!.querySelector('a.tb-new[href="/"]')
    expect(files?.textContent).toBe('My files')
    expect(fresh?.textContent).toBe('New transfer')
    expect(files?.hasAttribute('aria-current')).toBe(false)
    expect(fresh?.hasAttribute('aria-current')).toBe(false)
    expect(host.querySelector('.tb-avatar')).not.toBeNull()
    expect(host.querySelector('.tb-signin')).toBeNull()
  })

  it('marks the current route with aria-current="page" (AC-060-1.4)', () => {
    const onFiles = render(profile, '/files').host
    expect(onFiles.querySelector('a[href="/files"]')?.getAttribute('aria-current')).toBe('page')
    expect(onFiles.querySelector('a.tb-new')?.hasAttribute('aria-current')).toBe(false)
    cleanup?.()
    const onHome = render(profile, '/').host
    expect(onHome.querySelector('a.tb-new')?.getAttribute('aria-current')).toBe('page')
    expect(onHome.querySelector('a[href="/files"]')?.hasAttribute('aria-current')).toBe(false)
    expect(onHome.querySelector('a.tb-wordmark')?.hasAttribute('aria-current')).toBe(false)
  })

  it('plain click on the wordmark and My files navigates in-app and prevents the default (AC-060-1.2, EC-060-1.2)', () => {
    const { host, onNavigate } = render(profile, '/account/profile')
    const ev1 = click(host.querySelector('a.tb-wordmark')!)
    expect(onNavigate).toHaveBeenLastCalledWith('/')
    expect(ev1.defaultPrevented).toBe(true)
    const ev2 = click(host.querySelector('a[href="/files"]')!)
    expect(onNavigate).toHaveBeenLastCalledWith('/files')
    expect(ev2.defaultPrevented).toBe(true)
  })

  it.each([
    ['ctrl', { ctrlKey: true }],
    ['meta', { metaKey: true }],
    ['shift', { shiftKey: true }],
    ['middle button', { button: 1 }],
  ])('%s click is left to the browser (EC-060-1.2)', (_name, init) => {
    const { host, onNavigate } = render(profile, '/')
    const ev = click(host.querySelector('a[href="/files"]')!, init)
    expect(onNavigate).not.toHaveBeenCalled()
    expect(ev.defaultPrevented).toBe(false)
  })

  it('localises the link labels (de)', async () => {
    await i18n.changeLanguage('de')
    const { host } = render(profile, '/')
    expect(host.querySelector('a[href="/files"]')?.textContent).toBe('Meine Dateien')
  })
})
