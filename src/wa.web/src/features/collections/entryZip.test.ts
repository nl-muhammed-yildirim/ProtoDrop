// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { entryZipUrl, pollEntryZip } from './entryZip'

const ID = '0123456789abcdef0123456789abcdef'
const EID = 'fedcba9876543210fedcba9876543210'

const json = (status: number, body: unknown): Response => new Response(JSON.stringify(body), { status })

function stub(handlers: (() => Response)[]): { calls: { url: string; init?: RequestInit }[] } {
  const calls: { url: string; init?: RequestInit }[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    calls.push({ url: String(input), init })
    const h = handlers.length > 1 ? handlers.shift()! : handlers[0]
    return h()
  })
  return { calls }
}

beforeEach(() => { vi.useFakeTimers() })
afterEach(() => {
  vi.useRealTimers()
  vi.unstubAllGlobals()
})

describe('pollEntryZip (US-027-02)', () => {
  it('requests the endpoint 33 URL with credentials and a traceparent', async () => {
    const { calls } = stub([() => json(200, { url: 'https://a.blob.core.windows.net/x' })])

    await pollEntryZip(ID, EID, { signal: new AbortController().signal, onPreparing: () => {} })

    expect(entryZipUrl(ID, EID)).toMatch(new RegExp(`/collections/${ID}/entries/${EID}/download-all-url$`))
    expect(calls[0].url).toBe(entryZipUrl(ID, EID))
    expect(calls[0].init?.credentials).toBe('include')
    expect((calls[0].init?.headers as Record<string, string>).traceparent).toMatch(/^00-/)
  })

  it('200 is ready with the url', async () => {
    stub([() => json(200, { url: 'https://a.blob.core.windows.net/x' })])
    const onPreparing = vi.fn()

    const outcome = await pollEntryZip(ID, EID, { signal: new AbortController().signal, onPreparing })

    expect(outcome).toEqual({ kind: 'ready', url: 'https://a.blob.core.windows.net/x' })
    expect(onPreparing).not.toHaveBeenCalled()
  })

  it('202 then 200: onPreparing once, then ready after pollAfterSec', async () => {
    const { calls } = stub([() => json(202, { pollAfterSec: 3 }), () => json(200, { url: 'https://a.blob.core.windows.net/x' })])
    const onPreparing = vi.fn()

    const done = pollEntryZip(ID, EID, { signal: new AbortController().signal, onPreparing })
    await vi.advanceTimersByTimeAsync(2999)
    expect(calls).toHaveLength(1)
    await vi.advanceTimersByTimeAsync(1)
    const outcome = await done

    expect(calls).toHaveLength(2)
    expect(onPreparing).toHaveBeenCalledTimes(1)
    expect(outcome.kind).toBe('ready')
  })

  it('a 202 without a body falls back to 2 s', async () => {
    const { calls } = stub([() => new Response(null, { status: 202 }), () => json(200, { url: 'https://a.blob.core.windows.net/x' })])

    const done = pollEntryZip(ID, EID, { signal: new AbortController().signal, onPreparing: () => {} })
    await vi.advanceTimersByTimeAsync(1999)
    expect(calls).toHaveLength(1)
    await vi.advanceTimersByTimeAsync(1)
    await done

    expect(calls).toHaveLength(2)
  })

  it('422 TRANSFER_SIZE_EXCEEDED is tooLarge', async () => {
    stub([() => json(422, { code: 'TRANSFER_SIZE_EXCEEDED', title: 'x', status: 422 })])

    const outcome = await pollEntryZip(ID, EID, { signal: new AbortController().signal, onPreparing: () => {} })

    expect(outcome).toEqual({ kind: 'tooLarge' })
  })

  it.each([404, 500])('%i is an error', async (status) => {
    stub([() => json(status, { code: status === 404 ? 'NOT_FOUND' : 'INTERNAL', title: 'x', status })])

    const outcome = await pollEntryZip(ID, EID, { signal: new AbortController().signal, onPreparing: () => {} })

    expect(outcome).toEqual({ kind: 'error' })
  })

  it('a network failure is an error', async () => {
    vi.stubGlobal('fetch', async () => { throw new TypeError('offline') })

    const outcome = await pollEntryZip(ID, EID, { signal: new AbortController().signal, onPreparing: () => {} })

    expect(outcome).toEqual({ kind: 'error' })
  })

  it('gives up with an error after 180 s of 202s', async () => {
    const { calls } = stub([() => json(202, { pollAfterSec: 2 })])

    const done = pollEntryZip(ID, EID, { signal: new AbortController().signal, onPreparing: () => {} })
    await vi.advanceTimersByTimeAsync(181_000)
    const outcome = await done

    expect(outcome).toEqual({ kind: 'error' })
    expect(calls.length).toBeGreaterThan(80)
    expect(calls.length).toBeLessThan(95)
  })

  it('an abort mid-wait is aborted and makes no further request', async () => {
    const { calls } = stub([() => json(202, { pollAfterSec: 2 })])
    const controller = new AbortController()

    const done = pollEntryZip(ID, EID, { signal: controller.signal, onPreparing: () => {} })
    await vi.advanceTimersByTimeAsync(1000)
    controller.abort()
    const outcome = await done
    await vi.advanceTimersByTimeAsync(10_000)

    expect(outcome).toEqual({ kind: 'aborted' })
    expect(calls).toHaveLength(1)
  })
})
