// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import UnsubscribePage from './UnsubscribePage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

async function flush(): Promise<void> {
  await act(async () => { await new Promise((r) => setTimeout(r, 0)) })
}

async function mount(token: string) {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(UnsubscribePage, { token })) })
  await flush()
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

afterEach(() => {
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('UnsubscribePage (T-006-03, T-067-03-01)', () => {
  it('shows a neutral status while the request runs', async () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise<Response>(() => {})))
    const { host, cleanup } = await mount('pending.token')
    expect(host.querySelector('[role="status"]')?.textContent).toBe('Unsubscribing…')
    expect(host.querySelector('h1')).toBeNull()
    cleanup()
  })

  it('AC-067-3.3: says what will no longer arrive after GET /unsubscribe/{token}', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 200 })
    vi.stubGlobal('fetch', fetchMock)
    const { host, cleanup } = await mount('abc.def')
    expect(fetchMock).toHaveBeenCalledTimes(1)
    expect(fetchMock.mock.calls[0][0]).toBe('/unsubscribe/abc.def')
    expect(host.querySelector('h1')?.textContent).toBe('You are unsubscribed')
    expect(host.textContent).toContain('We will not email this address about transfers from this sender again.')
    cleanup()
  })

  it('404 shows the same card and no error detail (no leak)', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, status: 404 }))
    const { host, cleanup } = await mount('garbage.token.here')
    expect(host.querySelector('h1')?.textContent).toBe('You are unsubscribed')
    const text = host.textContent ?? ''
    expect(text).not.toContain('invalid')
    expect(text).not.toContain('error')
    expect(text).not.toContain('404')
    cleanup()
  })

  it('EC-067-3.1: replaces the token entry on mount (no push)', async () => {
    window.history.replaceState(null, '', '/unsubscribe/tok.secret')
    const replaceSpy = vi.spyOn(window.history, 'replaceState')
    const pushSpy = vi.spyOn(window.history, 'pushState')
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, status: 200 }))
    const { cleanup } = await mount('tok.secret')
    expect(replaceSpy).toHaveBeenCalledWith(null, '', '/')
    expect(pushSpy).not.toHaveBeenCalled()
    expect(window.location.href).not.toContain('tok.secret')
    cleanup()
  })

  it('Go to home navigates to / and fires popstate', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, status: 200 }))
    const onPop = vi.fn()
    window.addEventListener('popstate', onPop)
    const { host, cleanup } = await mount('go.home')
    const btn = host.querySelector('button')
    expect(btn?.textContent).toBe('Go to home')
    expect(btn?.className).toContain('btn-secondary')
    act(() => { btn?.click() })
    expect(window.location.pathname).toBe('/')
    expect(onPop).toHaveBeenCalledTimes(1)
    window.removeEventListener('popstate', onPop)
    cleanup()
  })
})
