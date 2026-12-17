// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest'

import { postFinalize } from './finalizeRequest'

const stub = (status: number, body: unknown, raw = false): ReturnType<typeof vi.fn> => {
  const fn = vi.fn(async () => new Response(raw ? (body as string) : JSON.stringify(body), { status }))
  vi.stubGlobal('fetch', fn)
  return fn
}

afterEach(() => { vi.unstubAllGlobals() })

describe('T-064-05-02 postFinalize', () => {
  it('posts the stored body with the fixed key finalize-{draftId} and the session cookie', async () => {
    const fn = stub(201, { id: 't1', linkId: 'l1' })
    await postFinalize('d1', '{"files":[]}')
    const [url, init] = fn.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toMatch(/\/transfers\/draft\/d1\/finalize$/)
    expect((init.headers as Record<string, string>)['Idempotency-Key']).toBe('finalize-d1')
    expect(init.credentials).toBe('include')
    expect(init.body).toBe('{"files":[]}')
  })

  it('S-17 a 2xx with id and linkId is made', async () => {
    stub(201, { id: 't1', linkId: 'l1', status: 'Draft' })
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'made', id: 't1', linkId: 'l1' })
  })

  it('S-19 a readable 2xx without linkId is refused', async () => {
    stub(201, { id: 't1' })
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'refused' })
  })

  it('S-18 409 ACTIVE_TRANSFERS_EXCEEDED, 507, 429 and a body-less 4xx keep the draft', async () => {
    stub(409, { code: 'ACTIVE_TRANSFERS_EXCEEDED', status: 409, details: 'You have 20 active transfers (limit 20).' })
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'activeLimit', details: 'You have 20 active transfers (limit 20).' })
    stub(507, { code: 'STORAGE_QUOTA_EXCEEDED', status: 507 })
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'storageLimit' })
    stub(429, { code: 'RATE_LIMITED', status: 429 })
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'rate' })
    stub(403, '<html>blocked</html>', true)
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'rate' })
  })

  it('S-19 any other 4xx problem is refused, with the Problem text when it has one (no code)', async () => {
    stub(422, { code: 'TRANSFER_NOT_FINALIZED', status: 422, details: 'The upload is incomplete.' })
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'refused', details: 'The upload is incomplete.' })
    stub(422, { code: 'TRANSFER_NOT_FINALIZED', status: 422 })
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'refused', details: undefined })
  })

  it('S-20 a 5xx with a Problem body is a server error', async () => {
    stub(500, { code: 'INTERNAL', status: 500, details: 'Something went wrong.' })
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'serverError', details: 'Something went wrong.' })
  })

  it('S-21 lost request, unreadable 2xx and a 5xx/408 without a Problem body are unknown', async () => {
    vi.stubGlobal('fetch', async () => { throw new TypeError('down') })
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'unknown' })
    stub(201, 'not json', true)
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'unknown' })
    stub(502, '<html>bad gateway</html>', true)
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'unknown' })
    stub(408, '', true)
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'unknown' })
  })

  it('5xx without a Problem body after the URL lifetime keeps the draft (#862): unknown, no forgetting exists', async () => {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(Date.now() + 3 * 3_600_000)
    stub(503, '', true)
    expect(await postFinalize('d', '{}')).toEqual({ kind: 'unknown' })
    vi.useRealTimers()
  })
})
