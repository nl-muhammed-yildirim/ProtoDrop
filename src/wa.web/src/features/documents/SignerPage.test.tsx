// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { openPdf } from './pdfDocument'
import SignerPage from './SignerPage'
import { formatSignedAt } from './signedAt'

vi.mock('./pdfDocument', () => ({ openPdf: vi.fn() }))

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const TOKEN = 'a'.repeat(64)

function render(): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(SignerPage, { linkId: 'abcd2345', token: TOKEN })) })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

const body = (over: Record<string, unknown>) => ({ state: 'active', linkId: 'abcd2345', title: 'NDA 2026', waitingFor: null, senderName: null, signedAt: null, ...over })
const stub = (b: unknown, status = 200) => vi.stubGlobal('fetch', async () => new Response(JSON.stringify(b), { status }))

afterEach(() => { vi.unstubAllGlobals(); vi.useRealTimers(); vi.mocked(openPdf).mockReset() })

describe('SignerPage (US-031-04)', () => {
  it('your turn', async () => {
    stub(body({}))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe("It's your turn to sign NDA 2026.")
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    cleanup()
  })

  it('not your turn shows the earlier signer and the note (AC-031-3)', async () => {
    stub(body({ state: 'waiting', waitingFor: 'first' }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe("It's not your turn yet — first signs first.")
    expect(host.textContent).toContain("You'll be notified when it's your time.")
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    cleanup()
  })

  it('already signed shows the date (EC-031-1)', async () => {
    stub(body({ state: 'signed', signedAt: '2026-12-24T09:30:00Z' }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe("You've signed NDA 2026.")
    const at = host.querySelector('.sg-signed-at time')!
    expect(at.getAttribute('datetime')).toBe('2026-12-24T09:30:00Z')
    expect(at.textContent).toBe(`Signed on ${formatSignedAt('2026-12-24T09:30:00Z')}`)
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    cleanup()
  })

  it('declined', async () => {
    stub(body({ state: 'declined' }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe('This document was declined.')
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    cleanup()
  })

  it('voided without senderName keeps the plain heading', async () => {
    stub(body({ state: 'voided', senderName: null }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe('This document was voided.')
    cleanup()
  })

  it('voided names the sender (EC-031-5)', async () => {
    stub(body({ state: 'voided', senderName: 'Doc User' }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe('This document was voided by Doc User.')
    expect(host.textContent).not.toContain('Sent by')
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    cleanup()
  })

  it('404 shows the link-changed screen', async () => {
    stub({ code: 'NOT_FOUND' }, 404)
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe("Your link has changed — ask the sender.")
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    cleanup()
  })

  it('500 then Try again then 200 shows the active screen', async () => {
    let calls = 0
    vi.stubGlobal('fetch', async () => (++calls === 1 ? new Response('{}', { status: 500 }) : new Response(JSON.stringify(body({})), { status: 200 })))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    const retry = [...host.querySelectorAll('button')].find((b) => b.textContent === 'Try again')!
    await act(async () => { retry.click() })
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe("It's your turn to sign NDA 2026.")
    expect(calls).toBe(2)
    cleanup()
  })

  /** Active page whose first POST answers `status`; later GETs answer `then` (a re-read after a 409). */
  function stubSign(status: number, postBody: unknown, then?: unknown): { calls: string[] } {
    const calls: string[] = []
    vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
      calls.push(`${init?.method ?? 'GET'} ${url}`)
      if (init?.method === 'POST') return new Response(JSON.stringify(postBody), { status })
      return new Response(JSON.stringify(calls.filter((c) => c.startsWith('GET')).length > 1 && then ? then : body({})), { status: 200 })
    })
    return { calls }
  }

  async function drawAndSign(host: HTMLElement): Promise<void> {
    const canvas = host.querySelector('canvas')!
    await act(async () => { canvas.dispatchEvent(new MouseEvent('pointerdown', { bubbles: true, clientX: 5, clientY: 5 })) })
    const sign = [...host.querySelectorAll('button')].find((b) => b.textContent === 'Sign')!
    await act(async () => { sign.click() })
    await flush()
  }

  function stubCanvas(): void {
    const ctx = { beginPath: vi.fn(), moveTo: vi.fn(), lineTo: vi.fn(), stroke: vi.fn(), clearRect: vi.fn() }
    vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(ctx as never)
    vi.spyOn(HTMLCanvasElement.prototype, 'toBlob').mockImplementation((cb) => cb(new Blob(['png'], { type: 'image/png' })))
  }

  it('sign 201 shows the signed screen (US-031-01, AC-031-1)', async () => {
    stubCanvas()
    const { calls } = stubSign(201, body({ state: 'signed', signedAt: '2026-12-25T10:00:00Z' }))
    const { host, cleanup } = render()
    await flush()
    await drawAndSign(host)
    expect(calls.some((c) => c.startsWith('POST') && c.endsWith('/signature?method=draw'))).toBe(true)
    expect(host.querySelector('h1')!.textContent).toBe("You've signed NDA 2026.")
    cleanup()
  })

  it("sign 201 shows the server's sign time, not the browser clock (US-031-02 AC 1)", async () => {
    stubCanvas()
    stubSign(201, body({ state: 'signed', signedAt: '2026-12-25T10:00:00Z' }))
    const { host, cleanup } = render()
    await flush()
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date('2001-01-01T00:00:00Z'))
    await drawAndSign(host)
    const at = host.querySelector('.sg-signed-at time')!
    expect(at.getAttribute('datetime')).toBe('2026-12-25T10:00:00Z')
    expect(at.textContent).toBe(`Signed on ${formatSignedAt('2026-12-25T10:00:00Z')}`)
    expect(host.textContent).not.toContain('2001')
    vi.useRealTimers()
    cleanup()
  })

  it('sign 409 re-reads the state and shows the voided screen (EC-031-5)', async () => {
    stubCanvas()
    stubSign(409, { code: 'SIGN_STATE_CHANGED' }, body({ state: 'voided', senderName: 'Doc User' }))
    const { host, cleanup } = render()
    await flush()
    await drawAndSign(host)
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe('This document was voided by Doc User.')
    cleanup()
  })

  it('sign 422 shows the inline too-large error and keeps the pad (EC-031-3)', async () => {
    stubCanvas()
    stubSign(422, { code: 'SIGNATURE_TOO_LARGE' })
    const { host, cleanup } = render()
    await flush()
    await drawAndSign(host)
    expect(host.querySelector('.field-error')!.textContent).toBe('This image is larger than 1 MB. Choose a smaller one.')
    expect(host.querySelector('canvas')).not.toBeNull()
    cleanup()
  })

  /** Active page; POSTs to /decline answer `status`/`postBody`; later GETs answer `then`. */
  function stubDecline(status: number, postBody: unknown, then?: unknown): { posts: { url: string; body: string }[] } {
    const posts: { url: string; body: string }[] = []
    let gets = 0
    vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
      if (init?.method === 'POST') {
        posts.push({ url, body: String(init.body) })
        return new Response(JSON.stringify(postBody), { status })
      }
      gets++
      return new Response(JSON.stringify(gets > 1 && then ? then : body({})), { status: 200 })
    })
    return { posts }
  }

  async function openDecline(host: HTMLElement): Promise<void> {
    const decline = [...host.querySelectorAll('button')].find((b) => b.textContent === 'Decline')!
    await act(async () => { decline.click() })
  }

  async function typeReason(text: string): Promise<void> {
    const area = document.querySelector('#sg-decline-reason') as HTMLTextAreaElement
    const setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!
    await act(async () => {
      setter.call(area, text)
      area.dispatchEvent(new Event('input', { bubbles: true }))
    })
  }

  async function confirmDecline(): Promise<void> {
    const confirm = [...document.querySelectorAll('.pf-modal button')].find((b) => b.textContent === 'Confirm decline') as HTMLButtonElement
    await act(async () => { confirm.click() })
    await flush()
  }

  it('decline: opens dialog, confirms with reason, posts it, shows the declined screen and removes the pad', async () => {
    stubCanvas()
    const { posts } = stubDecline(200, body({ state: 'declined' }))
    const { host, cleanup } = render()
    await flush()
    await openDecline(host)
    expect(document.querySelector('#sg-decline-title')!.textContent).toBe('Decline this document?')
    await typeReason('Wrong name')
    await confirmDecline()
    expect(posts).toHaveLength(1)
    expect(posts[0].url).toMatch(/\/sign\/abcd2345\/sign\/a{64}\/decline$/)
    expect(JSON.parse(posts[0].body)).toEqual({ reason: 'Wrong name' })
    expect(host.querySelector('h1')!.textContent).toBe('This document was declined.')
    expect(host.querySelector('canvas')).toBeNull()
    expect(document.querySelector('.pf-modal')).toBeNull()
    cleanup()
  })

  it('decline: empty reason posts an empty reason and shows declined', async () => {
    stubCanvas()
    const { posts } = stubDecline(200, body({ state: 'declined' }))
    const { host, cleanup } = render()
    await flush()
    await openDecline(host)
    await confirmDecline()
    expect(JSON.parse(posts[0].body)).toEqual({ reason: '' })
    expect(host.querySelector('h1')!.textContent).toContain('declined')
    cleanup()
  })

  it('decline: 409 re-reads the state', async () => {
    stubCanvas()
    stubDecline(409, { code: 'SIGN_STATE_CHANGED' }, body({ state: 'voided', senderName: 'Doc User' }))
    const { host, cleanup } = render()
    await flush()
    await openDecline(host)
    await confirmDecline()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe('This document was voided by Doc User.')
    expect(document.querySelector('.pf-modal')).toBeNull()
    cleanup()
  })

  it('decline: counter shows used of 200', async () => {
    stubCanvas()
    stubDecline(200, body({ state: 'declined' }))
    const { host, cleanup } = render()
    await flush()
    await openDecline(host)
    await typeReason('abcde')
    expect(document.querySelector('#sg-decline-count')!.textContent).toBe('5 of 200 characters')
    expect((document.querySelector('#sg-decline-reason') as HTMLTextAreaElement).maxLength).toBe(200)
    cleanup()
  })
})

describe('audit statement (US-032-03)', () => {
  const EN = 'We log each view and signature with a hashed IP and a timestamp. No raw IP is kept.'

  it('your turn shows the statement above the pad (AC 1)', async () => {
    stub(body({}))
    const { host, cleanup } = render()
    await flush()
    const note = host.querySelector('.es-card .doc-audit-note')!
    expect(note.textContent).toBe(EN)
    expect(note.compareDocumentPosition(host.querySelector('.sign-pad')!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    cleanup()
  })

  it('signed and voided states show the statement', async () => {
    for (const over of [{ state: 'signed', signedAt: '2026-12-24T09:30:00Z' }, { state: 'voided' }]) {
      stub(body(over))
      const { host, cleanup } = render()
      await flush()
      expect(host.querySelector('.doc-audit-note'), over.state).not.toBeNull()
      cleanup()
    }
  })

  it('link-changed screen has no statement', async () => {
    stub({}, 404)
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('.doc-audit-note')).toBeNull()
    cleanup()
  })
})

describe('document pages (T-031-01-02)', () => {
  const URL = 'https://blob.example/d/source.pdf?sig=x'
  const pdf = () => ({ pageCount: 2, renderPage: vi.fn().mockResolvedValue(undefined), close: vi.fn() })

  it('active: the pages come before the pad (AC-A)', async () => {
    vi.mocked(openPdf).mockResolvedValue(pdf())
    stub(body({ documentUrl: URL }))
    const { host, cleanup } = render()
    await flush()
    const doc = host.querySelector('.sg-doc')!
    expect(doc).not.toBeNull()
    expect(doc.compareDocumentPosition(host.querySelector('.sign-pad')!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    cleanup()
  })

  it('failed load: Try again re-reads the state for a fresh link (AC-B)', async () => {
    vi.mocked(openPdf).mockRejectedValueOnce(new Error('expired')).mockResolvedValue(pdf())
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(body({ documentUrl: URL })), { status: 200 }))
    vi.stubGlobal('fetch', fetchMock)
    const { host, cleanup } = render()
    await flush()
    expect(fetchMock).toHaveBeenCalledTimes(1)
    const retry = [...host.querySelectorAll('button')].find((b) => b.textContent === 'Try again')!
    act(() => { retry.click() })
    await flush()
    expect(fetchMock).toHaveBeenCalledTimes(2)
    expect(host.querySelector('.sg-doc')).not.toBeNull()
    cleanup()
  })

  it('waiting: no pages view (AC-C)', async () => {
    stub(body({ state: 'waiting', waitingFor: 'first', documentUrl: null }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('.sg-doc')).toBeNull()
    expect(openPdf).not.toHaveBeenCalled()
    cleanup()
  })
})
