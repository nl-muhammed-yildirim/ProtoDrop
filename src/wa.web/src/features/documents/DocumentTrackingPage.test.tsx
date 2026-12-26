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

  it('shows the audit statement under the timeline (US-032-03)', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ ...base, activity }), { status: 200 }))
    const { host, cleanup } = render()
    await flush()
    const note = host.querySelector('.doc-audit-note')!
    expect(note.textContent).toBe('We log each view and signature with a hashed IP and a timestamp. No raw IP is kept.')
    expect(host.querySelector('.doc-activity')!.compareDocumentPosition(note) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    cleanup()
  })

  it('keeps the audit statement without activity (capability, not per-row)', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify(base), { status: 200 }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('.doc-audit-note')).not.toBeNull()
    expect(host.querySelector('.doc-activity-toggle')).toBeNull()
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

  describe('void (US-030-04)', () => {
    const doc = (status: string, signers: Array<[string, string]>) => ({
      id: 'i', linkId: 'abcd2345', title: 'NDA', status, createdAt: 'x',
      signers: signers.map(([st, turn], idx) => ({ order: idx + 1, email: `s${idx + 1}@example.com`, status: st, turn, signedAt: null })),
    })
    const PENDING: Array<[string, string]> = [['signed', 'signed'], ['pending', 'active']]
    const buttonByText = (root: ParentNode, text: string) => [...root.querySelectorAll('button')].find((b) => b.textContent === text) as HTMLButtonElement | undefined

    /** GET tracking answers `reads` in turn (the last repeats); POST /void answers `post`. */
    function stubVoid(reads: unknown[], post: Response | Error): { posts: string[] } {
      const posts: string[] = []
      let n = 0
      vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
        if (init?.method === 'POST') {
          posts.push(url)
          if (post instanceof Error) throw post
          return post.clone()
        }
        return new Response(JSON.stringify(reads[Math.min(n++, reads.length - 1)]), { status: 200 })
      })
      return { posts }
    }

    async function openAndConfirm(): Promise<void> {
      await act(async () => { buttonByText(document, 'Void')!.click() })
      await act(async () => { buttonByText(document.querySelector('.pf-modal')!, 'Void document')!.click() })
      await flush()
    }

    it('shows Void while a signer is pending and voids on confirm', async () => {
      const { posts } = stubVoid([doc('signed', PENDING), doc('voided', PENDING)], new Response(JSON.stringify({ status: 'voided' }), { status: 200 }))
      const { host, cleanup } = render()
      await flush()
      expect(buttonByText(host, 'Void')).toBeDefined()
      await act(async () => { buttonByText(host, 'Void')!.click() })
      expect(document.querySelector('#sg-void-title')!.textContent).toBe('Void this document?')
      await act(async () => { buttonByText(document.querySelector('.pf-modal')!, 'Void document')!.click() })
      await flush()
      expect(posts).toHaveLength(1)
      expect(posts[0]).toMatch(/\/documents\/i\/void$/)
      expect(host.textContent).toContain('Document status: Voided')
      expect(buttonByText(host, 'Void')).toBeUndefined()
      expect(document.querySelector('.pf-modal')).toBeNull()
      cleanup()
    })

    it('hides Void when completed, voided or declined', async () => {
      for (const body of [
        doc('completed', [['signed', 'signed'], ['signed', 'signed']]),
        doc('voided', PENDING),
        doc('sending', [['declined', 'declined'], ['pending', 'stopped']]),
      ]) {
        stubVoid([body], new Response('{}', { status: 200 }))
        const { host, cleanup } = render()
        await flush()
        expect(buttonByText(host, 'Void'), body.status).toBeUndefined()
        cleanup()
      }
    })

    it('void 409 on a completed document shows the already-completed toast', async () => {
      stubVoid([doc('signed', PENDING), doc('completed', [['signed', 'signed'], ['signed', 'signed']])], new Response(JSON.stringify({ code: 'SIGN_STATE_CHANGED' }), { status: 409 }))
      const { host, cleanup } = render()
      await flush()
      await openAndConfirm()
      const toast = host.querySelector('.dz-toast')!
      expect(toast.textContent).toBe('This document is already completed.')
      expect(toast.getAttribute('role')).toBe('alert')
      expect(document.querySelector('.pf-modal')).toBeNull()
      expect(buttonByText(host, 'Void')).toBeUndefined()
      cleanup()
    })

    it('void failure shows the inline error and keeps the dialog', async () => {
      stubVoid([doc('signed', PENDING)], new Response('{}', { status: 500 }))
      const { host, cleanup } = render()
      await flush()
      await openAndConfirm()
      expect(document.querySelector('.pf-modal')!.textContent).toContain("Couldn't void — try again.")
      expect(host.querySelector('.dz-toast')).toBeNull()
      cleanup()
    })
  })
})

describe('DocumentTrackingPage final document (US-033-01)', () => {
  const doc = (status: string) => ({
    id: 'i', linkId: 'abcd2345', title: 'NDA', status, createdAt: 'x',
    signers: [{ order: 1, email: 's1@example.com', status: 'signed', turn: 'signed', signedAt: null }],
  })
  const buttons = (root: ParentNode) => [...root.querySelectorAll('button.btn-primary')] as HTMLButtonElement[]

  /** URL-aware stub: the final URL answers `finals` in turn (the last repeats); everything else is the tracking body. */
  function stubFinal(tracking: unknown, finals: Response[]): { finalCalls: string[] } {
    const finalCalls: string[] = []
    let n = 0
    vi.stubGlobal('fetch', async (url: string) => {
      if (String(url).endsWith('/final')) {
        finalCalls.push(url)
        return finals[Math.min(n++, finals.length - 1)].clone()
      }
      return new Response(JSON.stringify(tracking), { status: 200 })
    })
    return { finalCalls }
  }

  it('completed shows the green chip and ONE Preparing button with spinner and note', async () => {
    stubFinal(doc('completed'), [new Response(JSON.stringify({ pollAfterSec: 60 }), { status: 202 })])
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('.chip-ok')!.textContent).toBe('Document status: Completed')
    const b = buttons(host)
    expect(b).toHaveLength(1)
    expect(b[0].textContent).toBe('Preparing…')
    expect(b[0].disabled).toBe(true)
    expect(b[0].getAttribute('aria-busy')).toBe('true')
    expect(b[0].querySelector('.cd-spinner')).not.toBeNull()
    expect(host.textContent).toContain("Your final document is being prepared — we'll email it.")
    cleanup()
  })

  it('202 then 200 shows Download final; a click re-fetches and navigates to the new url', async () => {
    vi.useFakeTimers()
    const assign = vi.fn()
    vi.stubGlobal('location', { ...window.location, assign })
    const { finalCalls } = stubFinal(doc('completed'), [
      new Response(JSON.stringify({ pollAfterSec: 1 }), { status: 202 }),
      new Response(JSON.stringify({ url: 'https://blob/first' }), { status: 200 }),
      new Response(JSON.stringify({ url: 'https://blob/second' }), { status: 200 }),
    ])
    const { host, cleanup } = render()
    await flush()
    await act(async () => { await vi.advanceTimersByTimeAsync(1500) })
    await flush()
    const b = buttons(host)
    expect(b).toHaveLength(1)
    expect(b[0].textContent).toBe('Download final')
    expect(b[0].disabled).toBe(false)
    await act(async () => { b[0].click() })
    await flush()
    expect(finalCalls).toHaveLength(3)
    expect(assign).toHaveBeenCalledWith('https://blob/second')
    cleanup()
    vi.useRealTimers()
  })

  it('410 shows a disabled Expired button and the note', async () => {
    stubFinal(doc('completed'), [new Response('{}', { status: 410 })])
    const { host, cleanup } = render()
    await flush()
    const b = buttons(host)
    expect(b).toHaveLength(1)
    expect(b[0].textContent).toBe('Expired')
    expect(b[0].disabled).toBe(true)
    expect(host.textContent).toContain('The final document has expired.')
    cleanup()
  })

  const doc2 = (m1: string | undefined, m2: string | undefined) => ({
    id: 'i', linkId: 'abcd2345', title: 'NDA', status: 'completed', createdAt: 'x',
    signers: [
      { order: 1, email: 's1@example.com', status: 'signed', turn: 'signed', signedAt: '2026-12-25T10:00:00Z', method: m1 },
      { order: 2, email: 's2@example.com', status: 'signed', turn: 'signed', signedAt: '2026-12-26T11:30:00Z', method: m2 },
    ],
  })

  it('completed lists each signer with date and method, no verified badge (US-033-03)', async () => {
    stubFinal(doc2('draw', 'upload'), [new Response(JSON.stringify({ pollAfterSec: 60 }), { status: 202 })])
    const { host, cleanup } = render()
    await flush()
    const rows = host.querySelectorAll('.cd-tracking-row')
    expect(rows[0].textContent).toContain('Drawn signature')
    expect(rows[0].textContent).toContain('Signed on')
    expect(rows[1].textContent).toContain('Uploaded signature')
    expect(host.textContent).not.toMatch(/verif/i)
    cleanup()
  })

  it('an unknown or missing method shows no method label', async () => {
    stubFinal(doc2('unknown', undefined), [new Response(JSON.stringify({ pollAfterSec: 60 }), { status: 202 })])
    const { host, cleanup } = render()
    await flush()
    const rows = host.querySelectorAll('.cd-tracking-row')
    expect(rows[0].textContent).not.toMatch(/signature/i)
    expect(rows[1].textContent).not.toMatch(/signature/i)
    cleanup()
  })

  it('voided shows no final button and makes no final request (EC-033-4)', async () => {
    const { finalCalls } = stubFinal(doc('voided'), [new Response('{}', { status: 200 })])
    const { host, cleanup } = render()
    await flush()
    expect(finalCalls).toHaveLength(0)
    expect(buttons(host)).toHaveLength(0)
    cleanup()
  })

  it('sending shows no final button and makes no final request', async () => {
    const { finalCalls } = stubFinal(doc('sending'), [new Response('{}', { status: 200 })])
    const { host, cleanup } = render()
    await flush()
    expect(buttons(host)).toHaveLength(0)
    expect(host.querySelector('.chip-ok')).toBeNull()
    expect(finalCalls).toHaveLength(0)
    cleanup()
  })
})
