// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import CreateOrgPage from './CreateOrgPage'
import { forgetOrgs, knownOrg } from './orgMemory'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const ORG_ID = 'a'.repeat(32)
const CREATED = { id: ORG_ID, slug: 'acme-files', name: 'Acme Files', region: 'westeurope', plan: 'business', role: 'orgAdmin', generalWorkspaceId: 'w', createdAt: 'now' }

interface Routes {
  me?: unknown | 'fail'
  post?: () => Response | Promise<Response>
}

interface Post { body: { name: string; slug: string; region?: unknown }; key: string | null }

function stubFetch(routes: Routes): { posts: Post[] } {
  const posts: Post[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const url = typeof input === 'string' ? input : String(input)
    if (url.endsWith('/auth/me')) {
      if (routes.me === 'fail') return new Response('', { status: 500 })
      return new Response(JSON.stringify(routes.me ?? { userId: 'u1', planCode: 'business' }), { status: 200 })
    }
    if (url.endsWith('/orgs') && init?.method === 'POST') {
      posts.push({ body: JSON.parse(String(init.body)), key: (init.headers as Record<string, string>)['Idempotency-Key'] ?? null })
      return routes.post ? await routes.post() : new Response('{}', { status: 500 })
    }
    return new Response('', { status: 404 })
  })
  return { posts }
}

function render(): { host: HTMLElement; onNavigate: ReturnType<typeof vi.fn>; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  const onNavigate = vi.fn()
  act(() => { void root.render(createElement(CreateOrgPage, { userId: 'u1', onNavigate })) })
  return { host, onNavigate, cleanup: () => { root.unmount(); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

function setValue(el: HTMLInputElement, value: string): void {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, value)
  el.dispatchEvent(new Event('input', { bubbles: true }))
}

async function submit(host: HTMLElement): Promise<void> {
  await act(async () => { host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })) })
  await flush()
}

const nameInput = (h: HTMLElement) => h.querySelector('#og-name') as HTMLInputElement
const slugInput = (h: HTMLElement) => h.querySelector('#og-slug') as HTMLInputElement

afterEach(() => { vi.unstubAllGlobals(); forgetOrgs() })

describe('CreateOrgPage (T-040-01-02)', () => {
  it('AC1: Business, no workspace -> form; name fills the slug; 201 navigates to settings and remembers an orgAdmin org', async () => {
    const { posts } = stubFetch({ post: () => new Response(JSON.stringify(CREATED), { status: 201 }) })
    const { host, onNavigate, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('West Europe (EU)')
      expect(host.querySelector('select')).toBeNull()
      act(() => { setValue(nameInput(host), 'Acme Files') })
      expect(slugInput(host).value).toBe('acme-files')
      await submit(host)
      expect(posts).toHaveLength(1)
      expect(posts[0]!.body).toEqual({ name: 'Acme Files', slug: 'acme-files' })
      expect(posts[0]!.key).toMatch(/\S{8,}/)
      expect(onNavigate).toHaveBeenCalledWith(`/org/${ORG_ID}`)
      expect(knownOrg('u1', ORG_ID)?.role).toBe('orgAdmin')
    } finally { cleanup() }
  })

  it('AC2: 409 -> three suggestion buttons; picking one fills the slug; a resubmit keeps the Idempotency-Key', async () => {
    let n = 0
    const { posts } = stubFetch({
      post: () => (n++ === 0
        ? new Response(JSON.stringify({ code: 'ORG_SLUG_TAKEN', errors: [{ field: 'slug', message: 'acme-files' }, { field: 'slug', message: 'acme-1' }, { field: 'slug', message: 'acme-eu' }] }), { status: 409 })
        : new Response(JSON.stringify({ ...CREATED, slug: 'acme-1' }), { status: 201 })),
    })
    const { host, onNavigate, cleanup } = render()
    try {
      await flush()
      act(() => { setValue(nameInput(host), 'Acme') })
      await submit(host)
      const buttons = Array.from(host.querySelectorAll('.og-suggestions button'))
      expect(buttons.map((b) => b.textContent)).toEqual(['acme-files', 'acme-1', 'acme-eu'])
      expect(host.textContent).toContain('This link name is taken')
      act(() => { (buttons[1] as HTMLButtonElement).click() })
      expect(slugInput(host).value).toBe('acme-1')
      expect(document.activeElement).toBe(slugInput(host))
      await submit(host)
      expect(posts).toHaveLength(2)
      expect(posts[1]!.body.slug).toBe('acme-1')
      expect(posts[1]!.key).toBe(posts[0]!.key)
      expect(onNavigate).toHaveBeenCalledWith(`/org/${ORG_ID}`)
    } finally { cleanup() }
  })

  it('Pro -> gated panel with the plan link and no form', async () => {
    stubFetch({ me: { userId: 'u1', planCode: 'pro' } })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('Organizations need the Business plan.')
      expect((host.querySelector('a.pf-plan-link') as HTMLAnchorElement).getAttribute('href')).toBe('/account/plan')
      expect(host.querySelector('form')).toBeNull()
    } finally { cleanup() }
  })

  it('workspace present -> already-a-member copy, no form', async () => {
    stubFetch({ me: { userId: 'u1', planCode: 'business', workspace: { id: 'w', name: 'W' } } })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('You already belong to an organization.')
      expect(host.querySelector('form')).toBeNull()
    } finally { cleanup() }
  })

  it('a failed /auth/me read still shows the form (the server decides)', async () => {
    stubFetch({ me: 'fail' })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('form')).not.toBeNull()
    } finally { cleanup() }
  })

  it('400 slug -> slug field error', async () => {
    stubFetch({ post: () => new Response(JSON.stringify({ code: 'VALIDATION', errors: [{ field: 'slug', message: 'x' }] }), { status: 400 }) })
    const { host, cleanup } = render()
    try {
      await flush()
      act(() => { setValue(nameInput(host), 'Acme') })
      await submit(host)
      expect(host.querySelector('#og-slug-error')?.textContent).toContain('3 to 32 characters')
      expect(slugInput(host).getAttribute('aria-invalid')).toBe('true')
    } finally { cleanup() }
  })

  it('403 -> forbidden message; 500 -> failed message', async () => {
    let status = 403
    stubFetch({ post: () => new Response('{}', { status }) })
    const { host, cleanup } = render()
    try {
      await flush()
      act(() => { setValue(nameInput(host), 'Acme') })
      await submit(host)
      expect(host.textContent).toContain('an account can belong to one organization')
      status = 500
      await submit(host)
      expect(host.textContent).toContain('could not be created')
    } finally { cleanup() }
  })

  it('an empty name -> client error and no request; a too-short slug -> slug error and no request', async () => {
    const { posts } = stubFetch({})
    const { host, cleanup } = render()
    try {
      await flush()
      await submit(host)
      expect(host.querySelector('#og-name-error')?.textContent).toBe('Enter a name.')
      act(() => { setValue(nameInput(host), 'A') })
      await submit(host)
      expect(host.querySelector('#og-slug-error')).not.toBeNull()
      expect(posts).toHaveLength(0)
    } finally { cleanup() }
  })

  it('a double submit sends one POST', async () => {
    let release: (r: Response) => void = () => {}
    const { posts } = stubFetch({ post: () => new Promise<Response>((r) => { release = r }) })
    const { host, cleanup } = render()
    try {
      await flush()
      act(() => { setValue(nameInput(host), 'Acme') })
      await act(async () => {
        const form = host.querySelector('form')!
        form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))
        form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))
      })
      expect(posts).toHaveLength(1)
      await act(async () => { release(new Response('{}', { status: 500 })); await Promise.resolve() })
      await flush()
    } finally { cleanup() }
  })
})
