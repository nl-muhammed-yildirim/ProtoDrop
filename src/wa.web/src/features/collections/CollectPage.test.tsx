// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import CollectPage from './CollectPage'
import type { FieldSetup } from './fieldSetup'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

type Handler = () => Response

function stubFetch(byId: Record<string, Handler | Handler[]>): { urls: string[]; inits: (RequestInit | undefined)[] } {
  const urls: string[] = []
  const inits: (RequestInit | undefined)[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const url = String(input)
    urls.push(url)
    inits.push(init)
    const id = url.split('/').pop()!
    const h = byId[id]
    const handler = Array.isArray(h) ? (h.length > 1 ? h.shift()! : h[0]) : h
    return handler ? handler() : new Response('', { status: 404 })
  })
  return { urls, inits }
}

function render(linkId: string): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(CollectPage, { linkId })) })
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

const ok = (title: string, description: string | null, setup?: Partial<FieldSetup>): Handler => () => new Response(JSON.stringify({ title, description, ...setup }), { status: 200 })

afterEach(() => { vi.unstubAllGlobals() })

describe('CollectPage (US-025-02)', () => {
  it('200 -> "Files for {title}" + description, no credentials sent (AC-025-2)', async () => {
    const { inits } = stubFetch({ abcd2345: ok('Client onboarding', 'Send your ID.') })
    const { host, cleanup } = render('abcd2345')
    try {
      expect(host.querySelector('[role="status"]')).not.toBeNull()
      await flush()
      expect(host.querySelector('h1')!.textContent).toBe('Files for Client onboarding')
      expect(host.querySelector('.cp-description')!.textContent).toBe('Send your ID.')
      expect(inits[0]?.credentials).toBeUndefined()
      expect(document.activeElement).toBe(host.querySelector('section.cp'))
    } finally { cleanup() }
  })

  it('defaults: name required, email optional, files required (US-025-03)', async () => {
    stubFetch({ abcd2345: ok('T', null) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect((host.querySelector('#cp-name') as HTMLInputElement).required).toBe(true)
      expect((host.querySelector('#cp-email') as HTMLInputElement).required).toBe(false)
      expect(host.querySelector('label[for="cp-email"]')!.textContent).toContain('Optional')
      expect(host.querySelector('#cp-files')!.textContent).toContain('Required')
    } finally { cleanup() }
  })

  it('email required -> the email field is shown and marked required (US-025-03 AC 1)', async () => {
    stubFetch({ abcd2345: ok('T', null, { requireEmail: true }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      const email = host.querySelector('#cp-email') as HTMLInputElement
      expect(email.required).toBe(true)
      expect(email.getAttribute('aria-required')).toBe('true')
      expect(host.querySelector('label[for="cp-email"]')!.textContent).toContain('Required')
    } finally { cleanup() }
  })

  it('email optional -> shown, not required, nothing blocks an empty email (US-025-03 AC 2, client half)', async () => {
    stubFetch({ abcd2345: ok('T', null, { requireEmail: false }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      const email = host.querySelector('#cp-email') as HTMLInputElement
      expect(email.required).toBe(false)
      expect(email.getAttribute('aria-required')).toBe('false')
    } finally { cleanup() }
  })

  it('name and files off -> both marked Optional', async () => {
    stubFetch({ abcd2345: ok('T', null, { requireName: false, requireFiles: false }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect((host.querySelector('#cp-name') as HTMLInputElement).required).toBe(false)
      expect(host.querySelector('label[for="cp-name"]')!.textContent).toContain('Optional')
      expect(host.querySelector('#cp-files')!.textContent).toContain('Optional')
    } finally { cleanup() }
  })

  it('two links show their own titles (AC-025-3)', async () => {
    const { urls } = stubFetch({ abcd2345: ok('Alpha', null), wxyz6789: ok('Beta', null) })
    const a = render('abcd2345')
    await flush()
    expect(a.host.querySelector('h1')!.textContent).toBe('Files for Alpha')
    a.cleanup()
    const b = render('wxyz6789')
    await flush()
    expect(b.host.querySelector('h1')!.textContent).toBe('Files for Beta')
    b.cleanup()
    expect(urls[0]).toContain('/public/collections/abcd2345')
    expect(urls[1]).toContain('/public/collections/wxyz6789')
  })

  it('description null -> no description paragraph', async () => {
    stubFetch({ abcd2345: ok('T', null) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.querySelector('.cp-description')).toBeNull()
    } finally { cleanup() }
  })

  it.each(['NOT_FOUND', 'FEATURE_DISABLED'])('404 %s -> not-found screen, Go to home navigates to /', async (code) => {
    stubFetch({ abcd2345: () => new Response(JSON.stringify({ code, status: 404 }), { status: 404 }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.textContent).toContain('Oops — this page moved.')
      window.history.pushState('', '', '/collect/abcd2345')
      const btn = Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Go to home')!
      await act(async () => { btn.click() })
      expect(window.location.pathname).toBe('/')
    } finally { cleanup() }
  })

  it('500 -> error screen with Ref; Try again re-fetches', async () => {
    const { urls } = stubFetch({
      abcd2345: [
        () => new Response(JSON.stringify({ code: 'INTERNAL', status: 500, correlationId: 'abcd1234' }), { status: 500 }),
        ok('Recovered', null),
      ],
    })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.textContent).toContain('Something went wrong.')
      expect(host.textContent).toContain('abcd1234')
      const btn = Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Try again')!
      await act(async () => { btn.click() })
      await flush()
      expect(urls).toHaveLength(2)
      expect(host.querySelector('h1')!.textContent).toBe('Files for Recovered')
    } finally { cleanup() }
  })
})
