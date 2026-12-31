// @vitest-environment jsdom
import { createElement, StrictMode, type ReactElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import type { StoredProfile } from './auth/session'
import i18n from './i18n/init'
import TopBar from './TopBar'
import { forgetOrgs, rememberOrg } from '../features/org/orgMemory'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const profile: StoredProfile = { userId: 'u1', email: 'a@b.c', displayName: 'Ada Lovelace', theme: 'system', planCode: 'free' }

let cleanup: (() => void) | null = null

interface Rendered {
  host: HTMLElement
  onNavigate: ReturnType<typeof vi.fn>
  onThemeChange: ReturnType<typeof vi.fn>
  onSignOut: ReturnType<typeof vi.fn>
  rerender: (p: StoredProfile | null, pathname: string) => void
}

function render(p: StoredProfile | null, pathname: string, onNavigate = vi.fn(), strict = false, collectLink = false): Rendered {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  const onThemeChange = vi.fn()
  const onSignOut = vi.fn()
  const element = (prof: StoredProfile | null, path: string): ReactElement => {
    const bar = createElement(TopBar, { profile: prof, pathname: path, onNavigate, onThemeChange, onSignOut, onNavigateAccount: vi.fn(), collectLink })
    return strict ? createElement(StrictMode, null, bar) : bar
  }
  const rerender = (prof: StoredProfile | null, path: string) => { act(() => { root.render(element(prof, path)) }) }
  rerender(p, pathname)
  cleanup = () => { act(() => root.unmount()); host.remove() }
  return { host, onNavigate, onThemeChange, onSignOut, rerender }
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

// ---------------------------------------------------------------------------------------------------------------------
// T-060-02-01 (FR-060-2): account panel - content, keyboard/focus contract, lazy Admin lookup.
// ---------------------------------------------------------------------------------------------------------------------

const ME_URL_END = '/auth/me'
const fetchMock = vi.fn()

function answer(body: unknown, status = 200): Response {
  return new Response(typeof body === 'string' ? body : JSON.stringify(body), { status })
}

/** Lets every pending fetch / res.json() / state update settle: two macrotasks inside act. */
async function flush(): Promise<void> {
  for (let i = 0; i < 2; i++) {
    await act(async () => { await new Promise((r) => setTimeout(r, 0)) })
  }
}

function avatarOf(host: HTMLElement): HTMLButtonElement {
  return host.querySelector('.tb-avatar') as HTMLButtonElement
}
function panelOf(host: HTMLElement): HTMLElement | null {
  return host.querySelector('.tb-dropdown')
}
function rowByText(host: HTMLElement, text: string): HTMLElement {
  const el = Array.from(host.querySelectorAll<HTMLElement>('.tb-dropdown a, .tb-dropdown button')).find((e) => e.textContent === text)
  if (!el) throw new Error(`panel control not found: ${text}`)
  return el
}
async function openMenu(host: HTMLElement): Promise<void> {
  click(avatarOf(host))
  await flush()
}
function focusEl(el: HTMLElement): void {
  act(() => { el.focus() })
}
function key(target: Element, init: KeyboardEventInit): KeyboardEvent {
  const ev = new KeyboardEvent('keydown', { bubbles: true, cancelable: true, ...init })
  act(() => { target.dispatchEvent(ev) })
  return ev
}
function adminLink(host: HTMLElement): Element | null {
  return host.querySelector('.tb-dropdown a[href="/admin/overview"]')
}
function stubMe(body: unknown, status = 200): void {
  fetchMock.mockImplementation(() => Promise.resolve(answer(body, status)))
}

describe('Account menu (T-060-02-01)', () => {
  const outside: HTMLElement[] = []

  function addOutsideButton(): HTMLButtonElement {
    const b = document.createElement('button')
    b.textContent = 'elsewhere'
    document.body.appendChild(b)
    outside.push(b)
    return b
  }

  const setup = () => {
    fetchMock.mockReset()
    stubMe({ userId: 'u1' })
    vi.stubGlobal('fetch', fetchMock)
  }

  afterEach(() => {
    vi.unstubAllGlobals()
    vi.restoreAllMocks()
    while (outside.length) outside.pop()!.remove()
    ;(document.activeElement as HTMLElement | null)?.blur()
  })

  describe('content and behaviour (AC-060-2.1)', () => {
    it('opens in DOM order: name, Profile, Plan and billing, theme System/Light/Dark, Sign out; closed means no panel', async () => {
      setup()
      const { host } = render(profile, '/')
      expect(panelOf(host)).toBeNull()
      await openMenu(host)
      const panel = panelOf(host)!
      expect(panel).not.toBeNull()
      const texts = Array.from(panel.querySelectorAll('p, a, button')).map((e) => e.textContent)
      expect(texts).toEqual(['Ada Lovelace', 'Profile', 'Plan and billing', 'System', 'Light', 'Dark', 'Sign out'])
      expect(rowByText(host, 'Profile').getAttribute('href')).toBe('/account/profile')
      expect(rowByText(host, 'Plan and billing').getAttribute('href')).toBe('/account/plan')
    })

    it('shows the email when the display name is blank, and the avatar letter follows it', async () => {
      setup()
      const { host } = render({ ...profile, displayName: '   ' }, '/')
      expect(avatarOf(host).textContent).toBe('a')
      expect(avatarOf(host).getAttribute('aria-label')).toBe('Account menu: a@b.c')
      await openMenu(host)
      expect(host.querySelector('.tb-menu-name')?.textContent).toBe('a@b.c')
    })

    it('plain click on a panel link navigates in-app, closes the panel and focuses the avatar', async () => {
      setup()
      const { host, onNavigate } = render(profile, '/')
      await openMenu(host)
      const link = rowByText(host, 'Plan and billing')
      focusEl(link)
      const ev = click(link)
      expect(onNavigate).toHaveBeenCalledTimes(1)
      expect(onNavigate).toHaveBeenCalledWith('/account/plan')
      expect(ev.defaultPrevented).toBe(true)
      expect(panelOf(host)).toBeNull()
      expect(document.activeElement).toBe(avatarOf(host))
    })

    it('ctrl click on a panel link is left to the browser and keeps the panel open', async () => {
      setup()
      const { host, onNavigate } = render(profile, '/')
      await openMenu(host)
      const ev = click(rowByText(host, 'Profile'), { ctrlKey: true })
      expect(onNavigate).not.toHaveBeenCalled()
      expect(ev.defaultPrevented).toBe(false)
      expect(panelOf(host)).not.toBeNull()
    })

    it('theme button: calls onThemeChange, keeps the panel open and focus on the button', async () => {
      setup()
      const { host, onThemeChange } = render(profile, '/')
      await openMenu(host)
      const dark = rowByText(host, 'Dark')
      expect(document.activeElement).not.toBe(dark)   // Safari does not focus a clicked button: the handler must.
      click(dark)
      expect(onThemeChange).toHaveBeenCalledTimes(1)
      expect(onThemeChange).toHaveBeenCalledWith('dark')
      expect(panelOf(host)).not.toBeNull()
      expect(document.activeElement).toBe(dark)
    })

    it.each(['system', 'light', 'dark'] as const)('aria-pressed is true only on the profile theme (%s)', async (theme) => {
      setup()
      const { host } = render({ ...profile, theme }, '/')
      await openMenu(host)
      const pressed = Array.from(host.querySelectorAll('.tb-theme-option')).map((b) => b.getAttribute('aria-pressed'))
      const expected = (['system', 'light', 'dark'] as const).map((t) => String(t === theme))
      expect(pressed).toEqual(expected)
    })

    it('Sign out calls onSignOut once', async () => {
      setup()
      const { host, onSignOut } = render(profile, '/')
      await openMenu(host)
      click(rowByText(host, 'Sign out'))
      expect(onSignOut).toHaveBeenCalledTimes(1)
    })

    it('marks the link of the current route with aria-current="page"', async () => {
      setup()
      const { host } = render(profile, '/account/profile')
      await openMenu(host)
      expect(rowByText(host, 'Profile').getAttribute('aria-current')).toBe('page')
      expect(rowByText(host, 'Plan and billing').hasAttribute('aria-current')).toBe(false)
    })
  })

  describe('semantics (EC-060-2.1)', () => {
    it('is a disclosure: no select, no menu roles, no aria-haspopup, wired aria-expanded/aria-controls', async () => {
      setup()
      const { host } = render(profile, '/')
      const avatar = avatarOf(host)
      expect(avatar.hasAttribute('aria-haspopup')).toBe(false)
      expect(avatar.getAttribute('aria-label')).toBe('Account menu: Ada Lovelace')
      expect(avatar.querySelector('span')?.getAttribute('aria-hidden')).toBe('true')
      expect(avatar.textContent).toBe('A')
      expect(avatar.getAttribute('aria-expanded')).toBe('false')
      expect(avatar.hasAttribute('aria-controls')).toBe(false)
      await openMenu(host)
      const panel = panelOf(host)!
      expect(avatar.getAttribute('aria-expanded')).toBe('true')
      expect(avatar.getAttribute('aria-controls')).toBe(panel.id)
      expect(panel.id).not.toBe('')
      expect(host.querySelector('select')).toBeNull()
      expect(host.querySelector('[role^="menu"]')).toBeNull()
      expect(avatar.hasAttribute('aria-haspopup')).toBe(false)
      click(avatar)
      expect(avatar.getAttribute('aria-expanded')).toBe('false')
      expect(avatar.hasAttribute('aria-controls')).toBe(false)
    })

    it('the theme group is labelled "Theme" and every link/button has a text name', async () => {
      setup()
      const { host } = render(profile, '/')
      await openMenu(host)
      const group = host.querySelector('.tb-theme')!
      expect(group.getAttribute('role')).toBe('group')
      const labelId = group.getAttribute('aria-labelledby')!
      expect(host.querySelector(`#${labelId}`)?.textContent).toBe('Theme')
      const controls = Array.from(host.querySelectorAll('.tb-dropdown a, .tb-dropdown button'))
      expect(controls.length).toBe(6)
      for (const c of controls) expect((c.textContent ?? '').trim()).not.toBe('')
    })
  })

  describe('keyboard and focus (AC-060-2.2)', () => {
    it('opening focuses the avatar; a second click closes it and the avatar keeps focus', async () => {
      setup()
      const { host } = render(profile, '/')
      await openMenu(host)
      expect(document.activeElement).toBe(avatarOf(host))
      click(avatarOf(host))
      expect(panelOf(host)).toBeNull()
      expect(document.activeElement).toBe(avatarOf(host))
    })

    it.each([
      ['the avatar', (host: HTMLElement) => avatarOf(host)],
      ['a panel link', (host: HTMLElement) => rowByText(host, 'Profile')],
      ['a theme button', (host: HTMLElement) => rowByText(host, 'Light')],
      ['the body', () => document.body],
    ])('Escape from %s closes the panel and focuses the avatar', async (_name, from) => {
      setup()
      const { host } = render(profile, '/')
      await openMenu(host)
      const target = from(host)
      if (target !== document.body) focusEl(target)
      else (document.activeElement as HTMLElement).blur()
      key(target, { key: 'Escape' })
      expect(panelOf(host)).toBeNull()
      expect(document.activeElement).toBe(avatarOf(host))
    })

    it('an Escape that was already handled (defaultPrevented) or is part of IME composition leaves the panel open', async () => {
      setup()
      const { host } = render(profile, '/')
      await openMenu(host)
      const handled = (e: Event) => e.preventDefault()
      document.body.addEventListener('keydown', handled)
      key(rowByText(host, 'Profile'), { key: 'Escape' })
      document.body.removeEventListener('keydown', handled)
      expect(panelOf(host)).not.toBeNull()
      key(rowByText(host, 'Profile'), { key: 'Escape', isComposing: true })
      expect(panelOf(host)).not.toBeNull()
      key(rowByText(host, 'Profile'), { key: 'Enter' })
      expect(panelOf(host)).not.toBeNull()
    })

    it('after the panel closed, Escape does not move focus', async () => {
      setup()
      const { host } = render(profile, '/')
      await openMenu(host)
      key(document.body, { key: 'Escape' })
      const other = addOutsideButton()
      focusEl(other)
      key(other, { key: 'Escape' })
      expect(document.activeElement).toBe(other)
    })

    it('a click on the backdrop closes the panel and focuses the avatar; the backdrop only exists while open', async () => {
      setup()
      const { host } = render(profile, '/')
      expect(host.querySelector('.tb-menu-backdrop')).toBeNull()
      await openMenu(host)
      const backdrop = host.querySelector('.tb-menu-backdrop')!
      expect(backdrop.getAttribute('aria-hidden')).toBe('true')
      click(backdrop)
      expect(panelOf(host)).toBeNull()
      expect(host.querySelector('.tb-menu-backdrop')).toBeNull()
      expect(document.activeElement).toBe(avatarOf(host))
    })

    it('Tab leaving the panel (focus moving outside) closes it and focus stays where it went', async () => {
      setup()
      const { host } = render(profile, '/')
      await openMenu(host)
      focusEl(rowByText(host, 'Sign out'))
      const other = addOutsideButton()
      focusEl(other)
      expect(panelOf(host)).toBeNull()
      expect(document.activeElement).toBe(other)
    })

    it('Shift+Tab from the avatar to a nav link closes the panel and the link keeps focus', async () => {
      setup()
      const { host } = render(profile, '/')
      await openMenu(host)
      expect(document.activeElement).toBe(avatarOf(host))
      const link = host.querySelector('nav a[href="/files"]') as HTMLElement
      focusEl(link)
      expect(panelOf(host)).toBeNull()
      expect(document.activeElement).toBe(link)
    })

    it('Shift+Tab from the first link back to the avatar keeps the panel open', async () => {
      setup()
      const { host } = render(profile, '/')
      await openMenu(host)
      focusEl(rowByText(host, 'Profile'))
      focusEl(avatarOf(host))
      expect(panelOf(host)).not.toBeNull()
      expect(document.activeElement).toBe(avatarOf(host))
    })

    it('focus leaving to nothing (relatedTarget null: window blur) keeps the panel open', async () => {
      setup()
      const { host } = render(profile, '/')
      await openMenu(host)
      const sign = rowByText(host, 'Sign out')
      focusEl(sign)
      act(() => { sign.dispatchEvent(new FocusEvent('focusout', { bubbles: true, relatedTarget: null })) })
      expect(panelOf(host)).not.toBeNull()
    })

    it('a route change while open closes the panel and rescues focus to the avatar only when it was inside', async () => {
      setup()
      const a = render(profile, '/')
      await openMenu(a.host)
      focusEl(rowByText(a.host, 'Sign out'))
      a.rerender(profile, '/files')
      expect(panelOf(a.host)).toBeNull()
      expect(document.activeElement).toBe(avatarOf(a.host))
      cleanup?.()

      const b = render(profile, '/')
      await openMenu(b.host)
      ;(document.activeElement as HTMLElement).blur()
      expect(document.activeElement).toBe(document.body)
      b.rerender(profile, '/files')
      expect(panelOf(b.host)).toBeNull()
      expect(document.activeElement).toBe(document.body)
    })
  })

  it('a re-render with the same pathname does not close the open panel (F-4)', async () => {
    setup()
    const r = render(profile, '/')
    await openMenu(r.host)
    r.rerender({ ...profile }, '/')
    expect(panelOf(r.host)).not.toBeNull()
  })

  describe('Organization row (T-040-01-02)', () => {
    afterEach(() => { forgetOrgs() })
    const hasRow = (host: HTMLElement, text: string) => Array.from(host.querySelectorAll('.tb-dropdown a')).some((e) => e.textContent === text)

    it('Business without a workspace shows Create organization after Plan and billing; click navigates', async () => {
      setup()
      stubMe({ userId: 'u1', planCode: 'business' })
      const { host, onNavigate } = render(profile, '/')
      await openMenu(host)
      const row = rowByText(host, 'Create organization')
      expect(row.previousElementSibling?.textContent).toBe('Plan and billing')
      click(row)
      expect(onNavigate).toHaveBeenCalledWith('/org/new')
    })

    const ME_MEMBER = { userId: 'u1', planCode: 'business', workspace: { id: 'w', name: 'W' } }
    const ORG = { id: 'c'.repeat(32), slug: 'acme', name: 'Acme', region: 'westeurope', plan: 'business', role: 'member' }
    function stubMeAndOrgs(me: unknown, orgsBody: unknown, orgsStatus = 200): void {
      fetchMock.mockImplementation((url: string) => Promise.resolve(String(url).endsWith('/orgs') ? answer(orgsBody, orgsStatus) : answer(me, 200)))
    }

    it('AC2: a member (workspace key) gets Organization from GET /orgs after a reload', async () => {
      setup()
      stubMeAndOrgs(ME_MEMBER, { items: [ORG] })
      const { host, onNavigate } = render(profile, '/')
      await openMenu(host)
      const row = rowByText(host, 'Organization')
      expect(row.getAttribute('href')).toBe(`/org/${ORG.id}`)
      expect(hasRow(host, 'Create organization')).toBe(false)
      click(row)
      expect(onNavigate).toHaveBeenCalledWith(`/org/${ORG.id}`)
    })

    it('a member whose list fails shows neither row', async () => {
      setup()
      stubMeAndOrgs(ME_MEMBER, {}, 500)
      const { host } = render(profile, '/')
      await openMenu(host)
      expect(hasRow(host, 'Create organization')).toBe(false)
      expect(hasRow(host, 'Organization')).toBe(false)
    })

    it('a non-member makes no GET /orgs', async () => {
      setup()
      stubMe({ userId: 'u1', planCode: 'business' })
      const { host } = render(profile, '/')
      await openMenu(host)
      expect(fetchMock.mock.calls.map((c) => String(c[0])).filter((u) => u.endsWith('/orgs'))).toHaveLength(0)
    })

    it('Pro shows no organization row', async () => {
      setup()
      stubMe({ userId: 'u1', planCode: 'pro' })
      const { host } = render(profile, '/')
      await openMenu(host)
      expect(hasRow(host, 'Create organization')).toBe(false)
    })

    it('a remembered organization shows Organization linking to its settings', async () => {
      setup()
      const id = 'a'.repeat(32)
      rememberOrg('u1', { id, slug: 'acme', name: 'Acme', region: 'westeurope', plan: 'business', role: 'orgAdmin' })
      const { host, onNavigate } = render(profile, '/')
      await openMenu(host)
      const row = rowByText(host, 'Organization')
      expect(row.getAttribute('href')).toBe(`/org/${id}`)
      expect(hasRow(host, 'Create organization')).toBe(false)
      click(row)
      expect(onNavigate).toHaveBeenCalledWith(`/org/${id}`)
    })

    const signOutBtn = (host: HTMLElement) => rowByText(host, 'Sign out')

    it('US-038-06: an org member sees the help line right after Sign out, and Sign out is described by it', async () => {
      setup()
      rememberOrg('u1', { id: 'a'.repeat(32), slug: 'acme', name: 'Acme', region: 'westeurope', plan: 'business', role: 'orgAdmin' })
      const { host } = render(profile, '/')
      await openMenu(host)
      const btn = signOutBtn(host)
      const help = btn.nextElementSibling as HTMLElement
      expect(help.tagName).toBe('P')
      expect(help.id).toBe('tb-signout-help')
      expect(help.textContent).toBe("Signing out here doesn't sign you out of your work account.")
      expect(btn.getAttribute('aria-describedby')).toBe('tb-signout-help')
    })

    it('US-038-06: no organization means no help line', async () => {
      setup()
      stubMeAndOrgs({ userId: 'u1' }, { items: [] })
      const { host } = render(profile, '/')
      await openMenu(host)
      expect(host.querySelector('#tb-signout-help')).toBeNull()
      expect(signOutBtn(host).hasAttribute('aria-describedby')).toBe(false)
    })

    it('US-038-06: the help line is localised (de)', async () => {
      await i18n.changeLanguage('de')
      setup()
      rememberOrg('u1', { id: 'a'.repeat(32), slug: 'acme', name: 'Acme', region: 'westeurope', plan: 'business', role: 'orgAdmin' })
      const { host } = render(profile, '/')
      await openMenu(host)
      expect(host.querySelector('#tb-signout-help')?.textContent).toBe('Wenn du dich hier abmeldest, bleibst du bei deinem Arbeitskonto angemeldet.')
    })
  })

  describe('Admin link (AC-060-2.3, EC-060-2.2)', () => {
    it.each(['superadmin', 'operator'])('role %s for the same user shows Admin between Plan and billing and the theme group', async (role) => {
      setup()
      stubMe({ userId: 'u1', role })
      const { host } = render(profile, '/')
      await openMenu(host)
      const link = adminLink(host)!
      expect(link).not.toBeNull()
      expect(link.textContent).toBe('Admin')
      expect(link.previousElementSibling?.textContent).toBe('Plan and billing')
      expect(link.nextElementSibling?.classList.contains('tb-theme')).toBe(true)
    })

    it('plain click on Admin navigates in-app', async () => {
      setup()
      stubMe({ userId: 'u1', role: 'operator' })
      const { host, onNavigate } = render(profile, '/')
      await openMenu(host)
      click(adminLink(host)!)
      expect(onNavigate).toHaveBeenCalledWith('/admin/overview')
    })

    const negatives: Array<[string, () => void, StoredProfile?]> = [
      ['role absent', () => stubMe({ userId: 'u1' })],
      ['role SuperAdmin', () => stubMe({ userId: 'u1', role: 'SuperAdmin' })],
      ['role admin', () => stubMe({ userId: 'u1', role: 'admin' })],
      ['role null', () => stubMe({ userId: 'u1', role: null })],
      ['role array', () => stubMe({ userId: 'u1', role: ['superadmin'] })],
      ['valid role, different user', () => stubMe({ userId: 'u2', role: 'superadmin' })],
      ['valid role, no userId', () => stubMe({ role: 'superadmin' })],
      ['401 carrying a role', () => stubMe({ userId: 'u1', role: 'superadmin' }, 401)],
      ['403 carrying a role', () => stubMe({ userId: 'u1', role: 'superadmin' }, 403)],
      ['404 carrying a role', () => stubMe({ userId: 'u1', role: 'superadmin' }, 404)],
      ['429 carrying a role', () => stubMe({ userId: 'u1', role: 'superadmin' }, 429)],
      ['500 carrying a role', () => stubMe({ userId: 'u1', role: 'superadmin' }, 500)],
      ['invalid JSON', () => stubMe('{not json')],
      ['null body', () => stubMe('null')],
      ['rejected fetch', () => { fetchMock.mockImplementation(() => Promise.reject(new Error('offline'))) }],
      ['synchronous throw', () => { fetchMock.mockImplementation(() => { throw new Error('boom') }) }],
      ['never resolving fetch', () => { fetchMock.mockImplementation(() => new Promise(() => {})) }],
      ['mirror carries a role but the answer has none', () => stubMe({ userId: 'u1' }), { ...profile, role: 'superadmin' } as StoredProfile],
    ]
    it.each(negatives)('no Admin link: %s', async (_name, arrange, p) => {
      setup()
      arrange()
      const { host } = render(p ?? profile, '/')
      await openMenu(host)
      await flush()
      expect(fetchMock).toHaveBeenCalledTimes(1)   // the lookup ran and had every chance to settle - and still no link.
      expect(panelOf(host)).not.toBeNull()
      expect(adminLink(host)).toBeNull()
      expect(panelOf(host)?.textContent).not.toContain('Admin')
    })

    it('control: the same flow with a valid answer does show the link (the negatives are not vacuous)', async () => {
      setup()
      stubMe({ userId: 'u1', role: 'superadmin' })
      const { host } = render(profile, '/')
      await openMenu(host)
      await flush()
      expect(fetchMock).toHaveBeenCalledTimes(1)
      expect(adminLink(host)).not.toBeNull()
    })
  })

  describe('lookup requests (EC-060-2.2)', () => {
    it('makes no request on render and exactly one GET /auth/me with credentials on first open', async () => {
      setup()
      const { host } = render(profile, '/')
      await flush()
      expect(fetchMock).not.toHaveBeenCalled()
      await openMenu(host)
      expect(fetchMock).toHaveBeenCalledTimes(1)
      const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit]
      expect(url.endsWith(ME_URL_END)).toBe(true)
      expect(init.credentials).toBe('include')
      expect(init.method).toBeUndefined()
    })

    it('reopening after a 2xx answer does not fetch again', async () => {
      setup()
      const { host } = render(profile, '/')
      await openMenu(host)
      click(avatarOf(host))
      await openMenu(host)
      expect(fetchMock).toHaveBeenCalledTimes(1)
    })

    it('open / close / open while the first request is pending is still one request', async () => {
      setup()
      fetchMock.mockImplementation(() => new Promise(() => {}))
      const { host } = render(profile, '/')
      click(avatarOf(host))
      click(avatarOf(host))
      click(avatarOf(host))
      await flush()
      expect(fetchMock).toHaveBeenCalledTimes(1)
    })

    it('under StrictMode a first open is still one request', async () => {
      setup()
      const { host } = render(profile, '/', vi.fn(), true)
      await openMenu(host)
      expect(fetchMock).toHaveBeenCalledTimes(1)
    })

    it('after a failure an immediate reopen does not refetch; a reopen 60 s later does (and logs nothing)', async () => {
      setup()
      const errorSpy = vi.spyOn(console, 'error').mockImplementation(() => {})
      const warnSpy = vi.spyOn(console, 'warn').mockImplementation(() => {})
      const logSpy = vi.spyOn(console, 'log').mockImplementation(() => {})
      let now = 1_000_000
      const nowSpy = vi.spyOn(Date, 'now').mockImplementation(() => now)
      fetchMock.mockImplementation(() => Promise.reject(new Error('offline')))
      const { host } = render(profile, '/')
      await openMenu(host)
      expect(fetchMock).toHaveBeenCalledTimes(1)
      click(avatarOf(host))
      await openMenu(host)
      expect(fetchMock).toHaveBeenCalledTimes(1)
      click(avatarOf(host))
      now += 59_000
      await openMenu(host)
      expect(fetchMock).toHaveBeenCalledTimes(1)
      click(avatarOf(host))
      now += 1_000
      stubMe({ userId: 'u1', role: 'operator' })
      await openMenu(host)
      expect(fetchMock).toHaveBeenCalledTimes(2)
      expect(adminLink(host)).not.toBeNull()
      nowSpy.mockRestore()
      expect(errorSpy).not.toHaveBeenCalled()
      expect(warnSpy).not.toHaveBeenCalled()
      expect(logSpy).not.toHaveBeenCalled()
    })
  })

  describe('identity (EC-060-2.2)', () => {
    const other: StoredProfile = { ...profile, userId: 'u2', email: 'x@y.z', displayName: 'Grace' }

    it('(a) a user switch remounts the menu: closed, fetches again, the old role does not leak', async () => {
      setup()
      stubMe({ userId: 'u1', role: 'superadmin' })
      const r = render(profile, '/')
      await openMenu(r.host)
      expect(adminLink(r.host)).not.toBeNull()
      stubMe({ userId: 'u2' })
      r.rerender(other, '/')
      expect(panelOf(r.host)).toBeNull()
      await openMenu(r.host)
      expect(fetchMock).toHaveBeenCalledTimes(2)
      expect(r.host.querySelector('.tb-menu-name')?.textContent).toBe('Grace')
      expect(adminLink(r.host)).toBeNull()
    })

    it('(b) a pending answer for the previous user is aborted and never grants the next user an Admin link', async () => {
      setup()
      let resolveFirst: (r: Response) => void = () => {}
      fetchMock.mockImplementationOnce(() => new Promise<Response>((res) => { resolveFirst = res }))
      const r = render(profile, '/')
      click(avatarOf(r.host))
      await flush()
      const firstSignal = (fetchMock.mock.calls[0][1] as RequestInit).signal as AbortSignal
      expect(firstSignal.aborted).toBe(false)
      stubMe({ userId: 'u2' })
      r.rerender(other, '/')
      expect(firstSignal.aborted).toBe(true)
      await openMenu(r.host)
      resolveFirst(answer({ userId: 'u1', role: 'superadmin' }))
      await flush()
      expect(fetchMock).toHaveBeenCalledTimes(2)
      expect(adminLink(r.host)).toBeNull()
    })

    it('(c) sign out then the same user signing in again re-reads the role (a failure there shows no Admin)', async () => {
      setup()
      stubMe({ userId: 'u1', role: 'superadmin' })
      const r = render(profile, '/')
      await openMenu(r.host)
      expect(adminLink(r.host)).not.toBeNull()
      r.rerender(null, '/')
      expect(r.host.querySelector('.tb-avatar')).toBeNull()
      fetchMock.mockImplementation(() => Promise.reject(new Error('offline')))
      r.rerender(profile, '/')
      expect(panelOf(r.host)).toBeNull()
      await openMenu(r.host)
      expect(fetchMock).toHaveBeenCalledTimes(2)
      expect(adminLink(r.host)).toBeNull()
    })
  })

  describe('localisation (FR-014)', () => {
    it.each([
      ['en', 'Account menu', 'Plan and billing', 'Admin'],
      ['de', 'Kontomenü', 'Tarif und Abrechnung', 'Administration'],
      ['es', 'Menú de la cuenta', 'Plan y facturación', 'Administración'],
      ['fr', 'Menu du compte', 'Forfait et facturation', 'Administration'],
      ['it', "Menu dell'account", 'Piano e fatturazione', 'Amministrazione'],
      ['nl', 'Accountmenu', 'Abonnement en facturering', 'Beheer'],
      ['pt', 'Menu da conta', 'Plano e faturação', 'Administração'],
      ['tr', 'Hesap menüsü', 'Plan ve faturalandırma', 'Yönetim'],
    ])('%s: avatar label, Plan and billing and Admin', async (lng, label, plan, admin) => {
      setup()
      stubMe({ userId: 'u1', role: 'superadmin' })
      await i18n.changeLanguage(lng)
      const { host } = render(profile, '/')
      expect(avatarOf(host).getAttribute('aria-label')).toBe(`${label}: Ada Lovelace`)
      expect(avatarOf(host).querySelector('span')?.getAttribute('aria-hidden')).toBe('true')
      expect(avatarOf(host).textContent).toBe('A')
      await openMenu(host)
      expect(panelOf(host)!.getAttribute('aria-label')).toBe(label)
      expect(host.querySelector('.tb-dropdown a[href="/account/plan"]')?.textContent).toBe(plan)
      expect(adminLink(host)?.textContent).toBe(admin)
    })
  })
})

describe('TopBar Collect link (US-062-04)', () => {
  it('guest: the anchor sits before Sign in (AC-062-4.1)', () => {
    const { host } = render(null, '/', vi.fn(), false, true)
    const link = host.querySelector('a.tb-collect')
    expect(link?.getAttribute('href')).toBe('#lp-collect')
    expect(link?.textContent).toBe('Collect files')
    const signIn = host.querySelector('.tb-signin')!
    expect(link!.compareDocumentPosition(signIn) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  })

  it('signed-in: the anchor sits before the avatar (AC-062-4.1)', () => {
    const { host } = render(profile, '/', vi.fn(), false, true)
    const link = host.querySelector('a.tb-collect')
    expect(link?.getAttribute('href')).toBe('#lp-collect')
    const avatar = host.querySelector('.tb-avatar-wrap')!
    expect(link!.compareDocumentPosition(avatar) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  })

  it('absent without the prop (AC-062-4.2)', () => {
    expect(render(null, '/').host.querySelector('.tb-collect')).toBeNull()
    cleanup?.()
    expect(render(profile, '/').host.querySelector('.tb-collect')).toBeNull()
  })
})
