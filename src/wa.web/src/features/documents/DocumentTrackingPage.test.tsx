// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import DocumentTrackingPage from './DocumentTrackingPage'
import { formatSignedAt } from './signedAt'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

function render(): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(DocumentTrackingPage, { linkId: 'abcd2345' })) })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

afterEach(() => { vi.unstubAllGlobals() })

describe('DocumentTrackingPage (US-030-01)', () => {
  it('shows the title, the status and the signers in order', async () => {
    const body = { id: 'i', linkId: 'abcd2345', title: 'NDA', status: 'sending', createdAt: 'x', signers: [
      { order: 1, email: 'a@example.com', status: 'pending', turn: 'active', signedAt: null },
      { order: 2, email: 'b@example.com', status: 'pending', turn: 'waiting', signedAt: null },
    ] }
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify(body), { status: 200 }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe('NDA')
    const rows = [...host.querySelectorAll('.cd-tracking-row')].map((r) => r.textContent ?? '')
    expect(rows).toHaveLength(2)
    expect(rows[0]).toContain('a@example.com')
    expect(rows[1]).toContain('b@example.com')
    expect(rows[0]).toContain('1.')
    expect(rows[0]).toContain('Their turn')
    expect(rows[1]).toContain('2.')
    expect(rows[1]).toContain('Waiting')
    expect(host.textContent).toContain('Document status: Sending')
    expect(host.querySelector('.cd-tracking-at')).toBeNull()
    cleanup()
  })

  it('a decline stops the chain', async () => {
    const body = { id: 'i', linkId: 'abcd2345', title: 'NDA', status: 'sending', createdAt: 'x', signers: [
      { order: 1, email: 'a@example.com', status: 'declined', turn: 'declined', signedAt: null },
      { order: 2, email: 'b@example.com', status: 'pending', turn: 'stopped', signedAt: null },
    ] }
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify(body), { status: 200 }))
    const { host, cleanup } = render()
    await flush()
    const rows = [...host.querySelectorAll('.cd-tracking-row')].map((r) => r.textContent ?? '')
    expect(rows[0]).toContain('Declined')
    expect(rows[1]).toContain('Not asked')
    cleanup()
  })

  it('has no reorder controls after send', async () => {
    const body = { id: 'i', linkId: 'abcd2345', title: 'NDA', status: 'sending', createdAt: 'x', signers: [
      { order: 1, email: 'a@example.com', status: 'pending', turn: 'active', signedAt: null },
      { order: 2, email: 'b@example.com', status: 'pending', turn: 'waiting', signedAt: null },
    ] }
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify(body), { status: 200 }))
    const { host, cleanup } = render()
    await flush()
    const labels = [...host.querySelectorAll('button')].map((b) => b.textContent ?? '')
    expect(labels.some((l) => l.includes('↑') || l.includes('↓'))).toBe(false)
    cleanup()
  })

  it('a 404 shows the not-found screen', async () => {
    vi.stubGlobal('fetch', async () => new Response('{}', { status: 404 }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('.es')).not.toBeNull()
    expect(host.querySelector('.cd-tracking')).toBeNull()
    cleanup()
  })
})

describe('activity (US-032-01)', () => {
  const base = { id: 'i', linkId: 'abcd2345', title: 'NDA', status: 'voided', createdAt: 'x', signers: [
    { order: 1, email: 'a@example.com', status: 'signed', turn: 'signed', signedAt: '2026-12-25T10:01:00Z' },
  ] }
  const activity = [
    { type: 'viewed', actor: 'a@example.com', at: '2026-12-25T10:00:00Z', ipHash: 'deadbeefcafe' },
    { type: 'viewed', actor: null, at: '2026-12-25T10:00:30Z', ipHash: 'deadbeefcafe' },
    { type: 'signed', actor: 'a@example.com', at: '2026-12-25T10:01:00Z', ipHash: 'deadbeefcafe' },
    { type: 'voided', actor: 'owner@example.com', at: '2026-12-25T10:02:00Z', ipHash: 'deadbeefcafe' },
  ]

  it('lists entries in order with actor and time, never the hash', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ ...base, activity }), { status: 200 }))
    const { host, cleanup } = render()
    await flush()
    const rows = [...host.querySelectorAll('.doc-activity-row')]
    expect(rows).toHaveLength(4)
    expect(rows[0].textContent).toContain('Viewed')
    expect(rows[0].textContent).toContain('a@example.com')
    expect(rows[1].textContent).toContain('Anonymous view')
    expect(rows[2].textContent).toContain('Signed')
    expect(rows[3].textContent).toContain('Voided')
    expect(rows[3].textContent).toContain('owner@example.com')
    for (const r of rows) expect(r.querySelector('time[datetime]')).not.toBeNull()
    expect(host.textContent).not.toContain('deadbeefcafe')
    cleanup()
  })

  it('the toggle collapses the list', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ ...base, activity }), { status: 200 }))
    const { host, cleanup } = render()
    await flush()
    const toggle = host.querySelector('.doc-activity-toggle') as HTMLButtonElement
    expect(toggle.getAttribute('aria-expanded')).toBe('true')
    act(() => { toggle.click() })
    expect(toggle.getAttribute('aria-expanded')).toBe('false')
    expect(host.querySelector('.doc-activity')).toBeNull()
    cleanup()
  })

  it('the signed signer row shows the localized sign time (US-031-02)', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify(base), { status: 200 }))
    const { host, cleanup } = render()
    await flush()
    const at = host.querySelector('.cd-tracking-row .cd-tracking-at')!
    expect(at.getAttribute('datetime')).toBe('2026-12-25T10:01:00Z')
    expect(at.textContent).toBe(`Signed on ${formatSignedAt('2026-12-25T10:01:00Z')}`)
    cleanup()
  })

  it('renders nothing without activity', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify(base), { status: 200 }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('.doc-activity-toggle')).toBeNull()
    cleanup()
  })
})

describe('DocumentTrackingPage decline (US-031-03)', () => {
  const doc = (reason: string | null) => ({ id: 'i', linkId: 'abcd2345', title: 'NDA', status: 'sending', createdAt: 'x', signers: [
    { order: 1, email: 'a@example.com', status: 'declined', turn: 'declined', signedAt: null, declineReason: reason },
    { order: 2, email: 'b@example.com', status: 'pending', turn: 'stopped', signedAt: null, declineReason: null },
  ] })

  it('declined signer shows the chip and the reason', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify(doc('Wrong name')), { status: 200 }))
    const { host, cleanup } = render()
    await flush()
    const row = host.querySelectorAll('.cd-tracking-row')[0]
    expect(row.querySelector('.cd-tracking-status')!.classList.contains('chip-bad')).toBe(true)
    expect(row.textContent).toContain('Reason: Wrong name')
    expect(host.querySelectorAll('.cd-tracking-row')[1].querySelector('.chip-bad')).toBeNull()
    cleanup()
  })

  it('declined signer without reason shows the dash', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify(doc(null)), { status: 200 }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelectorAll('.cd-tracking-row')[0].textContent).toContain('Reason: —')
    cleanup()
  })
})
