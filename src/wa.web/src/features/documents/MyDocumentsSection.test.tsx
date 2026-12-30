// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import MyDocumentsSection from './MyDocumentsSection'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const row = (over: Record<string, unknown> = {}) => ({ id: 'd1', linkId: 'abcd2345', title: 'NDA', status: 'sending', signedCount: 1, signerCount: 2, createdAt: '2026-12-01T00:00:00Z', ...over })
const page = (items: unknown[], nextCursor: string | null = null) => new Response(JSON.stringify({ items, nextCursor }), { status: 200 })

function render(): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(MyDocumentsSection)) })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

afterEach(() => { vi.unstubAllGlobals() })

describe('MyDocumentsSection (T-030-01-02)', () => {
  it('rows keep the served order and show title, progress and status chip', async () => {
    vi.stubGlobal('fetch', async () => page([row({ id: 'd2', title: 'Lease', status: 'completed', signedCount: 2, signerCount: 2 }), row()]))
    const { host, cleanup } = render()
    try {
      await flush()
      const rows = host.querySelectorAll('.md-row')
      expect(rows).toHaveLength(2)
      expect(rows[0].querySelector('.ma-title')!.textContent).toBe('Lease')
      expect(rows[0].querySelector('.ma-meta')!.textContent).toContain('2 of 2 signed')
      expect(rows[0].querySelector('.mf-chip')!.textContent).toBe('Completed')
      expect(rows[0].querySelector('.mf-chip-green')).not.toBeNull()
      expect(rows[1].querySelector('.ma-title')!.textContent).toBe('NDA')
      expect(rows[1].querySelector('.ma-meta')!.textContent).toContain('1 of 2 signed')
      expect(rows[1].querySelector('.mf-chip-amber')).not.toBeNull()
    } finally { cleanup() }
  })

  it('the title links to the tracking page', async () => {
    vi.stubGlobal('fetch', async () => page([row()]))
    const { host, cleanup } = render()
    try {
      await flush()
      const link = host.querySelector('.ma-title a') as HTMLAnchorElement
      expect(link.getAttribute('href')).toBe('/sign/abcd2345')
      await act(async () => { link.click() })
      expect(window.location.pathname).toBe('/sign/abcd2345')
    } finally { cleanup() }
  })

  it('empty list shows the tagline only', async () => {
    vi.stubGlobal('fetch', async () => page([]))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.md-row')).toBeNull()
      expect(host.textContent).toContain('Documents you send for signature appear here.')
      expect(host.querySelector('.md-more')).toBeNull()
    } finally { cleanup() }
  })

  it('load failure shows an inline retry that reloads', async () => {
    let ok = false
    vi.stubGlobal('fetch', async () => (ok ? page([row()]) : new Response('', { status: 500 })))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.ma-error')!.textContent).toContain("We couldn't load your documents.")
      ok = true
      await act(async () => { (host.querySelector('.ma-error button') as HTMLButtonElement).click() })
      await flush()
      expect(host.querySelectorAll('.md-row')).toHaveLength(1)
    } finally { cleanup() }
  })

  it('Show more fetches the next cursor page and appends; the last page hides the button', async () => {
    const urls: string[] = []
    vi.stubGlobal('fetch', async (input: RequestInfo | URL) => {
      const url = String(input)
      urls.push(url)
      return url.includes('cursor=') ? page([row({ id: 'd2', title: 'Older' })]) : page([row()], 'next/1=')
    })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelectorAll('.md-row')).toHaveLength(1)
      const more = host.querySelector('.md-more') as HTMLButtonElement
      expect(more.textContent).toBe('Show more')
      await act(async () => { more.click() })
      await flush()
      expect(urls[1]).toContain('cursor=' + encodeURIComponent('next/1='))
      expect(host.querySelectorAll('.md-row')).toHaveLength(2)
      expect(host.querySelector('.md-more')).toBeNull()
    } finally { cleanup() }
  })

  it('a failed Show more keeps the rows and offers a retry', async () => {
    let fail = true
    vi.stubGlobal('fetch', async (input: RequestInfo | URL) => {
      if (!String(input).includes('cursor=')) return page([row()], 'c1')
      return fail ? new Response('', { status: 500 }) : page([row({ id: 'd2', title: 'Older' })])
    })
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { (host.querySelector('.md-more') as HTMLButtonElement).click() })
      await flush()
      expect(host.querySelectorAll('.md-row')).toHaveLength(1)
      expect(host.querySelector('.ma-error')).not.toBeNull()
      fail = false
      await act(async () => { (host.querySelector('.ma-error button') as HTMLButtonElement).click() })
      await flush()
      expect(host.querySelectorAll('.md-row')).toHaveLength(2)
      expect(host.querySelector('.ma-error')).toBeNull()
    } finally { cleanup() }
  })

  it('New document navigates to /documents/new', async () => {
    vi.stubGlobal('fetch', async () => page([]))
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { (host.querySelector('button.mf-collections-new') as HTMLButtonElement).click() })
      expect(window.location.pathname).toBe('/documents/new')
    } finally { cleanup() }
  })
})
