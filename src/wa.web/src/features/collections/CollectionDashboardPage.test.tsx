// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import CollectionDashboardPage from './CollectionDashboardPage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const ID = '0123456789abcdef0123456789abcdef'

type Item = { id: string; senderName: string | null; senderEmail: string | null; fileCount: number; sizeBytes: number; status: string; submittedAt: string }

function item(n: number, over: Partial<Item> = {}): Item {
  return { id: `e${n}`, senderName: `Sender ${n}`, senderEmail: `s${n}@x.com`, fileCount: 2, sizeBytes: 2048, status: 'received', submittedAt: '2026-11-01T10:00:00Z', ...over }
}

function page(items: Item[], extra: { total?: number; nextCursor?: string | null; status?: string } = {}): Response {
  return new Response(JSON.stringify({
    collection: { id: ID, title: 'Client onboarding', linkId: 'abcd2345', status: extra.status ?? 'open', dueAt: null },
    total: extra.total ?? items.length,
    items,
    nextCursor: extra.nextCursor ?? null,
  }), { status: 200 })
}

function stubFetch(handlers: (() => Response)[]): { urls: string[] } {
  const urls: string[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL): Promise<Response> => {
    urls.push(String(input))
    const h = handlers.length > 1 ? handlers.shift()! : handlers[0]
    return h()
  })
  return { urls }
}

function render(): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(CollectionDashboardPage, { collectionId: ID })) })
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

afterEach(() => { vi.unstubAllGlobals() })

describe('CollectionDashboardPage (US-027-01)', () => {
  it('AC-027-1: lists entries in order with count, Anonymous row, size and chips', async () => {
    stubFetch([() => page([
      item(1, { senderName: 'Maria', senderEmail: 'maria@x.com', status: 'received' }),
      item(2, { senderName: null, senderEmail: null, status: 'accepted', sizeBytes: 1048576 }),
      item(3, { senderName: 'Joe', status: 'declined' }),
    ])])
    const { host, cleanup } = render()
    try {
      await flush()
      const rows = host.querySelectorAll('tbody tr')
      expect(rows).toHaveLength(3)
      expect(host.textContent).toContain('3 submissions')
      expect(host.textContent).toContain('Client onboarding')
      expect(rows[0].textContent).toContain('Maria')
      expect(rows[0].textContent).toContain('maria@x.com')
      expect(rows[1].textContent).toContain('Anonymous')
      expect(rows[1].querySelectorAll('td')[1].textContent).toBe('')
      expect(rows[1].textContent).toContain('1.00 MB')
      expect(rows[0].textContent).toContain('Received')
      expect(rows[1].textContent).toContain('Accepted')
      expect(rows[2].textContent).toContain('Declined')
    } finally { cleanup() }
  })

  it('one entry reads "1 submission"', async () => {
    stubFetch([() => page([item(1)])])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('1 submission')
      expect(host.textContent).not.toContain('1 submissions')
    } finally { cleanup() }
  })

  it('empty state shows the text and Copy link copies the collect URL', async () => {
    stubFetch([() => page([])])
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true, configurable: true })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('No submissions yet.')
      expect(host.querySelector('table')).toBeNull()
      const btn = host.querySelector('.cd-copy') as HTMLButtonElement
      expect(btn.textContent).toBe('Copy link')
      await act(async () => { btn.click() })
      expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/collect/abcd2345`)
      expect(btn.textContent).toBe('Copied')
    } finally { cleanup() }
  })

  it('a closed collection shows the Closed chip and still renders its rows', async () => {
    stubFetch([() => page([item(1)], { status: 'closed' })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.cd-closed')?.textContent).toBe('Closed')
      expect(host.querySelectorAll('tbody tr')).toHaveLength(1)
    } finally { cleanup() }
  })

  it('pages with Prev/Next using the returned cursor', async () => {
    const { urls } = stubFetch([
      () => page([item(1), item(2)], { total: 3, nextCursor: 'CUR1' }),
      () => page([item(3)], { total: 3, nextCursor: null }),
      () => page([item(1), item(2)], { total: 3, nextCursor: 'CUR1' }),
    ])
    const { host, cleanup } = render()
    try {
      await flush()
      const prev = host.querySelector('.cd-prev') as HTMLButtonElement
      const next = host.querySelector('.cd-next') as HTMLButtonElement
      expect(prev.disabled).toBe(true)
      expect(next.disabled).toBe(false)

      await act(async () => { next.click() })
      await flush()
      expect(urls[1]).toContain('cursor=CUR1')
      expect(host.querySelectorAll('tbody tr')).toHaveLength(1)
      expect((host.querySelector('.cd-next') as HTMLButtonElement).disabled).toBe(true)

      await act(async () => { (host.querySelector('.cd-prev') as HTMLButtonElement).click() })
      await flush()
      expect(urls[2]).not.toContain('cursor=')
      expect(host.querySelectorAll('tbody tr')).toHaveLength(2)
      expect((host.querySelector('.cd-prev') as HTMLButtonElement).disabled).toBe(true)
    } finally { cleanup() }
  })

  it('announces a page load through a polite status region and aria-busy', async () => {
    let release: (r: Response) => void = () => {}
    const pending = new Promise<Response>((resolve) => { release = resolve })
    const calls: number[] = []
    vi.stubGlobal('fetch', async (): Promise<Response> => {
      calls.push(1)
      return calls.length === 1 ? page([item(1)], { total: 2, nextCursor: 'CUR1' }) : pending
    })
    const { host, cleanup } = render()
    try {
      await flush()
      const status = host.querySelector('.cd-loading') as HTMLElement
      expect(status.getAttribute('role')).toBe('status')
      expect(status.textContent).toBe('')
      await act(async () => { (host.querySelector('.cd-next') as HTMLButtonElement).click() })
      expect(status.textContent).toBe('Loading submissions…')
      expect(host.querySelector('table')?.getAttribute('aria-busy')).toBe('true')
      await act(async () => { release(page([item(2)], { total: 2 })) })
      await flush()
      expect(status.textContent).toBe('')
      expect(host.querySelector('table')?.getAttribute('aria-busy')).toBe('false')
    } finally { cleanup() }
  })

  it('404 shows the not-found screen', async () => {
    stubFetch([() => new Response('{}', { status: 404 })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('table')).toBeNull()
      expect(host.querySelector('button')).not.toBeNull()
      expect(host.textContent).not.toContain('Client onboarding')
    } finally { cleanup() }
  })

  it('500 shows the error screen with the Ref', async () => {
    stubFetch([() => new Response(JSON.stringify({ code: 'INTERNAL', title: 'x', status: 500, correlationId: 'abcd1234' }), { status: 500 })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('abcd1234')
    } finally { cleanup() }
  })
})
