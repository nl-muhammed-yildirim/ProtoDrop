// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { resetFeatureGates } from '../../core/features/featureGates'
import CreateCollectionPage from './CreateCollectionPage'
import { dueDateToIso } from './dueDate'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

interface Routes {
  gateOn?: boolean
  collect?: boolean | 'fail'
  post?: () => Response | Promise<Response>
}

function stubFetch(routes: Routes): { posts: { body: string }[] } {
  const posts: { body: string }[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const url = typeof input === 'string' ? input : String(input)
    if (url.endsWith('/features')) return new Response(JSON.stringify({ 'feature.collect': routes.gateOn ?? true }), { status: 200 })
    if (url.endsWith('/billing/plan')) {
      if (routes.collect === 'fail') return new Response('', { status: 500 })
      return new Response(JSON.stringify({ features: { collect: routes.collect ?? true } }), { status: 200 })
    }
    if (url.endsWith('/collections') && init?.method === 'POST') {
      posts.push({ body: String(init.body) })
      return routes.post ? await routes.post() : new Response('{}', { status: 500 })
    }
    return new Response('', { status: 404 })
  })
  return { posts }
}

function render(): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(CreateCollectionPage)) })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

function setValue(el: HTMLInputElement | HTMLTextAreaElement, value: string): void {
  const proto = el instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value)
  el.dispatchEvent(new Event('input', { bubbles: true }))
}

async function submit(host: HTMLElement): Promise<void> {
  await act(async () => { host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })) })
  await flush()
}

beforeEach(() => { resetFeatureGates() })
afterEach(() => { vi.unstubAllGlobals(); resetFeatureGates() })

describe('CreateCollectionPage (US-025-01)', () => {
  it('Free (collect false) -> gate panel with plan link and no title input (AC-025-4)', async () => {
    stubFetch({ collect: false })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('Collect requires Pro.')
      expect((host.querySelector('a.pf-plan-link') as HTMLAnchorElement).getAttribute('href')).toBe('/account/plan')
      expect(host.querySelector('#cc-title')).toBeNull()
    } finally { cleanup() }
  })

  it('Pro -> form with maxlength caps', async () => {
    stubFetch({ collect: true })
    const { host, cleanup } = render()
    try {
      await flush()
      expect((host.querySelector('#cc-title') as HTMLInputElement).maxLength).toBe(80)
      expect((host.querySelector('#cc-description') as HTMLTextAreaElement).maxLength).toBe(500)
    } finally { cleanup() }
  })

  it('entitlement read failure -> form (the server decides)', async () => {
    stubFetch({ collect: 'fail' })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('#cc-title')).not.toBeNull()
    } finally { cleanup() }
  })

  it('empty title -> "Add a title." and no POST', async () => {
    const { posts } = stubFetch({})
    const { host, cleanup } = render()
    try {
      await flush()
      setValue(host.querySelector('#cc-title') as HTMLInputElement, '  ')
      await submit(host)
      expect(host.textContent).toContain('Add a title.')
      expect(posts).toHaveLength(0)
    } finally { cleanup() }
  })

  it('field setup defaults name on / email off / files on; toggles reach the POST (US-025-03)', async () => {
    const { posts } = stubFetch({ post: () => new Response(JSON.stringify({ id: 'x', linkId: 'abcd2345', title: 'T', description: null }), { status: 201 }) })
    const { host, cleanup } = render()
    try {
      await flush()
      const sw = (id: string): HTMLInputElement => host.querySelector(id) as HTMLInputElement
      expect(sw('#cc-require-name').checked).toBe(true)
      expect(sw('#cc-require-email').checked).toBe(false)
      expect(sw('#cc-require-files').checked).toBe(true)
      expect(host.textContent).toContain('Contributors will fill in only what you require.')
      act(() => { sw('#cc-require-email').click() })
      act(() => { sw('#cc-require-name').click() })
      setValue(host.querySelector('#cc-title') as HTMLInputElement, 'T')
      await submit(host)
      expect(JSON.parse(posts[0].body)).toEqual({ title: 'T', description: null, requireName: false, requireEmail: true, requireFiles: true })
    } finally { cleanup() }
  })

  it('due date input is optional with the grace helper (US-025-04)', async () => {
    stubFetch({})
    const { host, cleanup } = render()
    try {
      await flush()
      const due = host.querySelector('#cc-due') as HTMLInputElement
      expect(due.type).toBe('date')
      expect(due.required).toBe(false)
      const helper = host.querySelector(`#${due.getAttribute('aria-describedby')}`)
      expect(helper?.textContent).toBe('Contributors can still submit during the grace window after this date.')
    } finally { cleanup() }
  })

  it('picked due date reaches the POST as end of local day; empty sends no dueAt (US-025-04, D-24)', async () => {
    const created = () => new Response(JSON.stringify({ id: 'x', linkId: 'abcd2345', title: 'T', description: null }), { status: 201 })
    const withDate = stubFetch({ post: created })
    const first = render()
    try {
      await flush()
      setValue(first.host.querySelector('#cc-title') as HTMLInputElement, 'T')
      setValue(first.host.querySelector('#cc-due') as HTMLInputElement, '2026-12-05')
      await submit(first.host)
      expect((JSON.parse(withDate.posts[0].body) as { dueAt?: string }).dueAt).toBe(dueDateToIso('2026-12-05'))
    } finally { first.cleanup() }

    const without = stubFetch({ post: created })
    const second = render()
    try {
      await flush()
      setValue(second.host.querySelector('#cc-title') as HTMLInputElement, 'T')
      await submit(second.host)
      expect('dueAt' in (JSON.parse(without.posts[0].body) as object)).toBe(false)
    } finally { second.cleanup() }
  })

  it('201 -> created view shows the title and origin + /collect/ + linkId', async () => {
    const { posts } = stubFetch({ post: () => new Response(JSON.stringify({ id: 'x', linkId: 'abcd2345', title: 'Client onboarding', description: null }), { status: 201 }) })
    const { host, cleanup } = render()
    try {
      await flush()
      setValue(host.querySelector('#cc-title') as HTMLInputElement, '  Client onboarding  ')
      await submit(host)
      expect(JSON.parse(posts[0].body)).toEqual({ title: 'Client onboarding', description: null, requireName: true, requireEmail: false, requireFiles: true })
      expect(host.textContent).toContain('Collection created')
      expect(host.textContent).toContain(`${window.location.origin}/collect/abcd2345`)
      const copyBtn = host.querySelector('.ls-copy-btn') as HTMLButtonElement
      expect(copyBtn).not.toBeNull()
      expect(document.activeElement).toBe(copyBtn)
      const writeText = vi.fn().mockResolvedValue(undefined)
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true, configurable: true })
      await act(async () => { copyBtn.click() })
      expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/collect/abcd2345`)
    } finally { cleanup() }
  })

  it('created view -> View submissions navigates to /collections/{id}', async () => {
    const id = '0123456789abcdef0123456789abcdef'
    stubFetch({ post: () => new Response(JSON.stringify({ id, linkId: 'abcd2345', title: 'T', description: null }), { status: 201 }) })
    const { host, cleanup } = render()
    try {
      await flush()
      setValue(host.querySelector('#cc-title') as HTMLInputElement, 'T')
      await submit(host)
      const btn = Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'View submissions') as HTMLButtonElement
      expect(btn).toBeDefined()
      await act(async () => { btn.click() })
      expect(window.location.pathname).toBe(`/collections/${id}`)
    } finally { cleanup() }
  })

  it('POST 403 -> gate panel', async () => {
    stubFetch({ post: () => new Response('{}', { status: 403 }) })
    const { host, cleanup } = render()
    try {
      await flush()
      setValue(host.querySelector('#cc-title') as HTMLInputElement, 'T')
      await submit(host)
      expect(host.textContent).toContain('Collect requires Pro.')
    } finally { cleanup() }
  })

  it('POST 400 on title -> inline title error', async () => {
    stubFetch({ post: () => new Response(JSON.stringify({ errors: [{ field: 'title', message: 'x' }] }), { status: 400 }) })
    const { host, cleanup } = render()
    try {
      await flush()
      setValue(host.querySelector('#cc-title') as HTMLInputElement, 'T')
      await submit(host)
      expect(host.querySelector('#cc-title-error')!.textContent).toBe('Use at most 80 characters.')
      expect(host.querySelector('#cc-title')!.getAttribute('aria-describedby')).toBe('cc-title-error')
    } finally { cleanup() }
  })

  it('gate off -> not-found screen', async () => {
    stubFetch({ gateOn: false })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('#cc-title')).toBeNull()
      expect(host.textContent).toContain('Oops')
    } finally { cleanup() }
  })

  it('Create is disabled while the POST is pending', async () => {
    let release: (r: Response) => void = () => {}
    const pending = new Promise<Response>((resolve) => { release = resolve })
    const { posts } = stubFetch({ post: () => pending })
    const { host, cleanup } = render()
    try {
      await flush()
      setValue(host.querySelector('#cc-title') as HTMLInputElement, 'T')
      await submit(host)
      expect((host.querySelector('button[type="submit"]') as HTMLButtonElement).disabled).toBe(true)
      await submit(host) // second submit while pending is ignored
      expect(posts).toHaveLength(1)
      release(new Response('{}', { status: 500 }))
      await flush()
      expect((host.querySelector('button[type="submit"]') as HTMLButtonElement).disabled).toBe(false)
      expect(host.textContent).toContain('Something went wrong. Try again.')
    } finally { cleanup() }
  })
})
