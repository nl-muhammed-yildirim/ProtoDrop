// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { resetFeatureGates } from '../../core/features/featureGates'
import CreateAlbumPage from './CreateAlbumPage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

interface Routes {
  gateOn?: boolean
  albums?: boolean | 'fail'
  allowedBytes?: number
  post?: () => Response | Promise<Response>
}

function stubFetch(routes: Routes): { posts: { body: string }[] } {
  const posts: { body: string }[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const url = typeof input === 'string' ? input : String(input)
    if (url.endsWith('/features')) return new Response(JSON.stringify({ 'feature.albums': routes.gateOn ?? true }), { status: 200 })
    if (url.endsWith('/billing/plan')) {
      if (routes.albums === 'fail') return new Response('', { status: 500 })
      return new Response(JSON.stringify({ features: { albums: routes.albums ?? true }, storage: { allowedBytes: routes.allowedBytes ?? 10 * 1024 ** 3 } }), { status: 200 })
    }
    if (url.endsWith('/albums') && init?.method === 'POST') {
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
  act(() => { void root.render(createElement(CreateAlbumPage)) })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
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

const created = (): Response => new Response(JSON.stringify({ id: 'x', linkId: 'abcd2345', title: 'Trip' }), { status: 201 })

beforeEach(() => { resetFeatureGates() })
afterEach(() => { vi.unstubAllGlobals(); resetFeatureGates() })

describe('CreateAlbumPage (US-034-01)', () => {
  it('gate off -> not-found screen, no form', async () => {
    stubFetch({ gateOn: false })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('#ca-title')).toBeNull()
      expect(host.textContent).not.toContain('Albums require Pro.')
    } finally { cleanup() }
  })

  it('Free (albums false) -> gate panel with plan link and no title input', async () => {
    stubFetch({ albums: false })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('Albums require Pro.')
      expect((host.querySelector('a.pf-plan-link') as HTMLAnchorElement).getAttribute('href')).toBe('/account/plan')
      expect(host.querySelector('#ca-title')).toBeNull()
    } finally { cleanup() }
  })

  it('Pro -> form with the title cap and the quota hint; entitlement failure still shows the form', async () => {
    stubFetch({ albums: true, allowedBytes: 5 * 1024 ** 3 })
    const first = render()
    try {
      await flush()
      expect((first.host.querySelector('#ca-title') as HTMLInputElement).maxLength).toBe(80)
      expect(first.host.textContent).toContain('Up to 5.00 GB on your plan.')
    } finally { first.cleanup() }
    stubFetch({ albums: 'fail' })
    const second = render()
    try {
      await flush()
      expect(second.host.querySelector('#ca-title')).not.toBeNull()
    } finally { second.cleanup() }
  })

  it('empty title -> "Add a title." and no POST', async () => {
    const { posts } = stubFetch({})
    const { host, cleanup } = render()
    try {
      await flush()
      setValue(host.querySelector('#ca-title') as HTMLInputElement, '  ')
      await submit(host)
      expect(host.textContent).toContain('Add a title.')
      expect(posts).toHaveLength(0)
    } finally { cleanup() }
  })

  it('size above the plan quota -> client error and no POST; zero is invalid', async () => {
    const { posts } = stubFetch({ allowedBytes: 2 * 1024 ** 3 })
    const { host, cleanup } = render()
    try {
      await flush()
      setValue(host.querySelector('#ca-title') as HTMLInputElement, 'T')
      setValue(host.querySelector('#ca-max-size') as HTMLInputElement, '3')
      await submit(host)
      expect(host.querySelector('#ca-max-size-error')!.textContent).toContain('2.00 GB')
      setValue(host.querySelector('#ca-max-size') as HTMLInputElement, '0')
      await submit(host)
      expect(host.querySelector('#ca-max-size-error')!.textContent).toBe('Enter a size above 0.')
      expect(posts).toHaveLength(0)
    } finally { cleanup() }
  })

  it('201 -> POST body has title, password and size in bytes; created view shows origin + /album/ + linkId', async () => {
    const { posts } = stubFetch({ post: created })
    const { host, cleanup } = render()
    try {
      await flush()
      setValue(host.querySelector('#ca-title') as HTMLInputElement, '  Trip  ')
      setValue(host.querySelector('#ca-password') as HTMLInputElement, 'secret')
      setValue(host.querySelector('#ca-max-size') as HTMLInputElement, '1.5')
      await submit(host)
      expect(JSON.parse(posts[0].body)).toEqual({ title: 'Trip', password: 'secret', maxSizeBytes: 1.5 * 1024 ** 3 })
      expect(host.textContent).toContain('Album created')
      expect(host.textContent).toContain(`${window.location.origin}/album/abcd2345`)
    } finally { cleanup() }
  })

  it('blank password and size are omitted from the POST', async () => {
    const { posts } = stubFetch({ post: created })
    const { host, cleanup } = render()
    try {
      await flush()
      setValue(host.querySelector('#ca-title') as HTMLInputElement, 'Trip')
      await submit(host)
      expect(JSON.parse(posts[0].body)).toEqual({ title: 'Trip' })
    } finally { cleanup() }
  })

  it('403 -> gate panel; 400 title -> title error; 500 -> generic error', async () => {
    stubFetch({ post: () => new Response('{}', { status: 403 }) })
    const a = render()
    try {
      await flush()
      setValue(a.host.querySelector('#ca-title') as HTMLInputElement, 'T')
      await submit(a.host)
      expect(a.host.textContent).toContain('Albums require Pro.')
    } finally { a.cleanup() }

    stubFetch({ post: () => new Response(JSON.stringify({ errors: [{ field: 'title' }] }), { status: 400 }) })
    const b = render()
    try {
      await flush()
      setValue(b.host.querySelector('#ca-title') as HTMLInputElement, 'T')
      await submit(b.host)
      expect(b.host.querySelector('#ca-title-error')!.textContent).toBe('Use at most 80 characters.')
    } finally { b.cleanup() }

    stubFetch({ post: () => new Response('{}', { status: 500 }) })
    const c = render()
    try {
      await flush()
      setValue(c.host.querySelector('#ca-title') as HTMLInputElement, 'T')
      await submit(c.host)
      expect(c.host.textContent).toContain('Something went wrong. Try again.')
    } finally { c.cleanup() }
  })

  it('server 400 on maxSizeBytes -> plan-quota message when plan known, neutral when not', async () => {
    const bad = (): Response => new Response(JSON.stringify({ errors: [{ field: 'maxSizeBytes' }] }), { status: 400 })
    stubFetch({ allowedBytes: 2 * 1024 ** 3, post: bad })
    const a = render()
    try {
      await flush()
      setValue(a.host.querySelector('#ca-title') as HTMLInputElement, 'T')
      setValue(a.host.querySelector('#ca-max-size') as HTMLInputElement, '1')
      await submit(a.host)
      expect(a.host.querySelector('#ca-max-size-error')!.textContent).toContain('2.00 GB')
    } finally { a.cleanup() }

    stubFetch({ albums: 'fail', post: bad })
    const b = render()
    try {
      await flush()
      setValue(b.host.querySelector('#ca-title') as HTMLInputElement, 'T')
      setValue(b.host.querySelector('#ca-max-size') as HTMLInputElement, '1')
      await submit(b.host)
      expect(b.host.querySelector('#ca-max-size-error')!.textContent).toBe('That size is not allowed.')
    } finally { b.cleanup() }
  })

  it('password toggle switches the input type', async () => {
    stubFetch({})
    const { host, cleanup } = render()
    try {
      await flush()
      const input = host.querySelector('#ca-password') as HTMLInputElement
      expect(input.type).toBe('password')
      act(() => { (host.querySelector('.ls-password-toggle') as HTMLButtonElement).click() })
      expect(input.type).toBe('text')
    } finally { cleanup() }
  })
})
