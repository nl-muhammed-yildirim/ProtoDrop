import { afterEach, describe, expect, it, vi } from 'vitest'

import { fetchFinalDocument, partyFinalDocumentUrl, pollFinalDocument } from './finalDocument'

afterEach(() => { vi.unstubAllGlobals(); vi.useRealTimers() })

const json = (status: number, body: unknown): Response => new Response(JSON.stringify(body), { status })

describe('fetchFinalDocument (US-033-01)', () => {
  it('200 with a url is ready', async () => {
    vi.stubGlobal('fetch', async () => json(200, { url: 'https://blob/final.pdf?sp=r' }))
    expect(await fetchFinalDocument('d1')).toEqual({ kind: 'ready', url: 'https://blob/final.pdf?sp=r' })
  })

  it('202 is preparing with the server interval, default 2 s', async () => {
    vi.stubGlobal('fetch', async () => json(202, { pollAfterSec: 5 }))
    expect(await fetchFinalDocument('d1')).toEqual({ kind: 'preparing', pollAfterSec: 5 })
    vi.stubGlobal('fetch', async () => json(202, {}))
    expect(await fetchFinalDocument('d1')).toEqual({ kind: 'preparing', pollAfterSec: 2 })
  })

  it('410 is expired', async () => {
    vi.stubGlobal('fetch', async () => json(410, {}))
    expect(await fetchFinalDocument('d1')).toEqual({ kind: 'expired' })
  })

  it('404 is expired (US-033-02: deleted, or a bad personal link)', async () => {
    vi.stubGlobal('fetch', async () => json(404, {}))
    expect(await fetchFinalDocument('d1')).toEqual({ kind: 'expired' })
  })

  it('reads the endpoint it is given', async () => {
    const token = 'a'.repeat(64)
    const fetchMock = vi.fn(async () => json(200, { url: 'u' }))
    vi.stubGlobal('fetch', fetchMock)
    await fetchFinalDocument('x', undefined, partyFinalDocumentUrl('abcd2345', token))
    expect(String((fetchMock.mock.calls[0] as unknown[])[0])).toMatch(new RegExp(`/sign/abcd2345/final/${token}$`))
  })

  it('500, a missing url and a throw are errors', async () => {
    vi.stubGlobal('fetch', async () => json(500, {}))
    expect(await fetchFinalDocument('d1')).toEqual({ kind: 'error' })
    vi.stubGlobal('fetch', async () => json(200, {}))
    expect(await fetchFinalDocument('d1')).toEqual({ kind: 'error' })
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect(await fetchFinalDocument('d1')).toEqual({ kind: 'error' })
  })
})

describe('pollFinalDocument', () => {
  it('polls through 202s until 200', async () => {
    vi.useFakeTimers()
    const answers = [json(202, { pollAfterSec: 1 }), json(202, { pollAfterSec: 1 }), json(200, { url: 'u' })]
    let n = 0
    vi.stubGlobal('fetch', async () => answers[n++])
    const onPreparing = vi.fn()
    const p = pollFinalDocument('d1', { signal: new AbortController().signal, onPreparing })
    await vi.advanceTimersByTimeAsync(3000)
    expect(await p).toEqual({ kind: 'ready', url: 'u' })
    expect(onPreparing).toHaveBeenCalledTimes(1)
    expect(n).toBe(3)
  })

  it('abort stops the poll', async () => {
    vi.useFakeTimers()
    vi.stubGlobal('fetch', async () => json(202, { pollAfterSec: 1 }))
    const controller = new AbortController()
    const p = pollFinalDocument('d1', { signal: controller.signal })
    await vi.advanceTimersByTimeAsync(10)
    controller.abort()
    expect(await p).toEqual({ kind: 'aborted' })
  })
})
