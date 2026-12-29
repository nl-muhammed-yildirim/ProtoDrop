// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import type { CreatedOrg } from './orgApi'
import OrgSettingsPage from './OrgSettingsPage'
import { forgetOrgs, rememberOrg } from './orgMemory'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const ID = 'a'.repeat(32)
const ORG: CreatedOrg = { id: ID, slug: 'acme-files', name: 'Acme Files', region: 'westeurope', plan: 'business', role: 'orgAdmin' }

function render(orgId = ID): { host: HTMLElement; onNavigate: ReturnType<typeof vi.fn>; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  const onNavigate = vi.fn()
  act(() => { root.render(createElement(OrgSettingsPage, { userId: 'u1', orgId, onNavigate })) })
  return { host, onNavigate, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

afterEach(() => { forgetOrgs() })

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

  it('AC3: a member sees the chip "Member" and no change controls', () => {
    rememberOrg('u1', { ...ORG, role: 'member' })
    const { host, cleanup } = render()
    try {
      expect(host.querySelector('.og-role')?.textContent).toBe('Member')
      expect(host.querySelectorAll('input, select, textarea, button')).toHaveLength(0)
    } finally { cleanup() }
  })

  it('AC3: the Overview is read-only for an admin too', () => {
    rememberOrg('u1', ORG)
    const { host, cleanup } = render()
    try {
      expect(host.querySelectorAll('input, select, textarea, button')).toHaveLength(0)
    } finally { cleanup() }
  })

  it('an unknown org shows the unavailable panel', () => {
    const { host, cleanup } = render()
    try {
      expect(host.querySelector('.og-unavailable')?.textContent).toContain('cannot be shown here yet')
      expect(host.querySelector('nav')).toBeNull()
    } finally { cleanup() }
  })

  it('another org id shows the unavailable panel', () => {
    rememberOrg('u1', ORG)
    const { host, cleanup } = render('b'.repeat(32))
    try {
      expect(host.querySelector('.og-unavailable')).not.toBeNull()
    } finally { cleanup() }
  })

  it('the nav has four items for an admin (Overview current, Members, Workspaces, Audit log); a plain click navigates in-app', () => {
    rememberOrg('u1', ORG)
    const { host, onNavigate, cleanup } = render()
    try {
      const items = host.querySelectorAll('nav a')
      expect(items).toHaveLength(4)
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
