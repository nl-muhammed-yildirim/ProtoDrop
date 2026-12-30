// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import MyAlbumsSection from './MyAlbumsSection'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const row = (over: Record<string, unknown> = {}) => ({ id: 'a1', linkId: 'abcd2345', title: 'Summer', itemCount: 3, sizeBytes: 2048, maxSizeBytes: null, status: 'active', createdAt: '2026-12-01T00:00:00Z', coverThumbUrl: null, ...over })

function render(): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(MyAlbumsSection)) })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

afterEach(() => { vi.unstubAllGlobals() })

describe('MyAlbumsSection (US-034-01)', () => {
  it('rows show title, item count, size and status; header has the New album button', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ items: [row(), row({ id: 'a2', title: 'Old', itemCount: 1, status: 'closed' })], nextCursor: null }), { status: 200 }))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('h2#ma-heading')!.textContent).toBe('My albums')
      const rows = host.querySelectorAll('.ma-row')
      expect(rows).toHaveLength(2)
      expect(rows[0].textContent).toContain('Summer')
      expect(rows[0].textContent).toContain('3 items')
      expect(rows[0].textContent).toContain('2.00 KB')
      expect(rows[0].textContent).toContain('Active')
      expect(rows[1].textContent).toContain('1 item')
      expect(rows[1].textContent).toContain('Closed')
      const button = host.querySelector('button.btn-secondary') as HTMLButtonElement
      expect(button.textContent).toBe('New album')
      await act(async () => { button.click() })
      expect(window.location.pathname).toBe('/albums/new')
    } finally { cleanup() }
  })

  it('a capped row shows used of cap; an uncapped row shows the size only (US-034-03)', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ items: [row({ sizeBytes: 1024, maxSizeBytes: 2048 }), row({ id: 'a2' })], nextCursor: null }), { status: 200 }))
    const { host, cleanup } = render()
    try {
      await flush()
      const rows = host.querySelectorAll('.ma-row')
      expect(rows[0].querySelector('.ma-meta')!.textContent).toContain('1.00 KB of 2.00 KB')
      expect(rows[1].querySelector('.ma-meta')!.textContent).toContain('2.00 KB')
      expect(rows[1].querySelector('.ma-meta')!.textContent).not.toContain(' of ')
    } finally { cleanup() }
  })

  it('the title links to the album page (US-036-01)', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ items: [row({ id: '01234567-89ab-cdef-0123-456789abcdef' })], nextCursor: null }), { status: 200 }))
    const { host, cleanup } = render()
    try {
      await flush()
      const link = host.querySelector('.ma-title a') as HTMLAnchorElement
      expect(link.getAttribute('href')).toBe('/albums/0123456789abcdef0123456789abcdef')
      await act(async () => { link.click() })
      expect(window.location.pathname).toBe('/albums/0123456789abcdef0123456789abcdef')
    } finally { cleanup() }
  })

  it('a row with a cover URL shows it at the thumb slot (T-034-01-02)', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ items: [row({ coverThumbUrl: 'https://blob.example/a1' })], nextCursor: null }), { status: 200 }))
    const { host, cleanup } = render()
    try {
      await flush()
      const img = host.querySelector('.ma-row img.ma-thumb') as HTMLImageElement
      expect(img.getAttribute('src')).toBe('https://blob.example/a1')
      expect(img.getAttribute('alt')).toBe('')
    } finally { cleanup() }
  })

  it('a row without a cover URL shows the placeholder', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ items: [row()], nextCursor: null }), { status: 200 }))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.ma-row span.ma-thumb')).not.toBeNull()
      expect(host.querySelector('.ma-row img')).toBeNull()
    } finally { cleanup() }
  })

  it('a picture that fails to load falls back to the placeholder, not a broken image', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ items: [row({ coverThumbUrl: 'https://blob.example/a1' })], nextCursor: null }), { status: 200 }))
    const { host, cleanup } = render()
    try {
      await flush()
      const img = host.querySelector('.ma-row img.ma-thumb') as HTMLImageElement
      await act(async () => { img.dispatchEvent(new Event('error')) })
      expect(host.querySelector('.ma-row img')).toBeNull()
      expect(host.querySelector('.ma-row span.ma-thumb')).not.toBeNull()
    } finally { cleanup() }
  })

  it('empty list -> tagline only', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ items: [], nextCursor: null }), { status: 200 }))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.ma-row')).toBeNull()
      expect(host.textContent).toContain('Create an album.')
    } finally { cleanup() }
  })

  it('load failure -> inline retry that reloads', async () => {
    let ok = false
    vi.stubGlobal('fetch', async () => (ok ? new Response(JSON.stringify({ items: [row()], nextCursor: null }), { status: 200 }) : new Response('', { status: 500 })))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.ma-error')!.textContent).toContain('Could not load your albums.')
      ok = true
      await act(async () => { (host.querySelector('.ma-error button') as HTMLButtonElement).click() })
      await flush()
      expect(host.querySelectorAll('.ma-row')).toHaveLength(1)
    } finally { cleanup() }
  })
})
