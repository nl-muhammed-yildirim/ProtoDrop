import { afterEach, describe, expect, it, vi } from 'vitest'

import { API_BASE } from '../../core/config/apiBase'
import { getPlanLimits } from '../../core/upload/planLimits'
import { DEFAULT_FIELD_SETUP } from './fieldSetup'
import { fetchPublicCollection } from './publicCollection'

function stub(res: Response | Error): ReturnType<typeof vi.fn> {
  const fn = vi.fn(async () => {
    if (res instanceof Error) throw res
    return res
  })
  vi.stubGlobal('fetch', fn)
  return fn
}

afterEach(() => { vi.unstubAllGlobals() })

describe('fetchPublicCollection (US-025-02)', () => {
  it('GETs the public URL with no credentials and a traceparent header', async () => {
    const fn = stub(new Response(JSON.stringify({ title: 'T', description: null }), { status: 200 }))
    await fetchPublicCollection('abcd2345')
    const [url, init] = fn.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toBe(`${API_BASE}/public/collections/abcd2345`)
    expect(init.credentials).toBeUndefined()
    expect((init.headers as Record<string, string>).traceparent).toBeTruthy()
  })

  it('200 -> found, description null kept', async () => {
    stub(new Response(JSON.stringify({ title: 'T', description: null }), { status: 200 }))
    expect(await fetchPublicCollection('abcd2345')).toEqual({ kind: 'found', title: 'T', description: null, fieldSetup: DEFAULT_FIELD_SETUP, limits: getPlanLimits(), pastDueUntil: null, closed: false, full: false, collectorName: null, dueAt: null, graceEndsAt: null })
  })

  it('200 open with a collector name and a due date -> both are carried (US-068-03)', async () => {
    stub(new Response(JSON.stringify({ title: 'T', description: null, status: 'open', collectorName: 'Ana Kaya', dueAt: '2031-01-31T22:59:59.999Z' }), { status: 200 }))
    const outcome = await fetchPublicCollection('abcd2345')
    expect(outcome.kind === 'found' && outcome.collectorName).toBe('Ana Kaya')
    expect(outcome.kind === 'found' && outcome.dueAt).toBe('2031-01-31T22:59:59.999Z')
  })

  it.each([
    [undefined, undefined],
    [null, null],
    [7, 7],
    ['   ', '  '],
    ['', 'soon'],
  ])('200 with collectorName %j and dueAt %j -> both null, still found (US-068-03)', async (collectorName, dueAt) => {
    stub(new Response(JSON.stringify({ title: 'T', description: null, collectorName, dueAt }), { status: 200 }))
    const outcome = await fetchPublicCollection('abcd2345')
    expect(outcome.kind).toBe('found')
    expect(outcome.kind === 'found' && outcome.collectorName).toBeNull()
    expect(outcome.kind === 'found' && outcome.dueAt).toBeNull()
  })

  it('200 with a grace end -> graceEndsAt carries the ISO string (US-068-04)', async () => {
    stub(new Response(JSON.stringify({ title: 'T', description: null, status: 'open', dueAt: '2026-12-05T22:59:59.999Z', graceEndsAt: '2026-12-08T23:59:59.999Z' }), { status: 200 }))
    const outcome = await fetchPublicCollection('abcd2345')
    expect(outcome.kind === 'found' && outcome.graceEndsAt).toBe('2026-12-08T23:59:59.999Z')
  })

  it.each([undefined, null, 7, 'soon'])('200 with graceEndsAt %j -> null, still found (US-068-04)', async (graceEndsAt) => {
    stub(new Response(JSON.stringify({ title: 'T', description: null, graceEndsAt }), { status: 200 }))
    const outcome = await fetchPublicCollection('abcd2345')
    expect(outcome.kind).toBe('found')
    expect(outcome.kind === 'found' && outcome.graceEndsAt).toBeNull()
  })

  it('200 with limits -> the owner plan limits are read (US-026-01, FR-026-4)', async () => {
    stub(new Response(JSON.stringify({ title: 'T', description: null, limits: { maxTransferSize: 10737418240, maxSingleFile: 5368709120 } }), { status: 200 }))
    const outcome = await fetchPublicCollection('abcd2345')
    expect(outcome.kind === 'found' && outcome.limits).toEqual({ maxTransferSize: 10737418240, maxSingleFile: 5368709120, retentionDays: getPlanLimits().retentionDays })
  })

  it.each([undefined, {}, { maxTransferSize: 'x', maxSingleFile: -1 }])('200 with missing or invalid limits %j -> the default limits', async (limits) => {
    stub(new Response(JSON.stringify({ title: 'T', description: null, limits }), { status: 200 }))
    const outcome = await fetchPublicCollection('abcd2345')
    expect(outcome.kind === 'found' && outcome.limits).toEqual(getPlanLimits())
  })

  it('200 with the field setup -> mapped verbatim (US-025-03)', async () => {
    stub(new Response(JSON.stringify({ title: 'T', description: null, requireName: false, requireEmail: true, requireFiles: false }), { status: 200 }))
    expect(await fetchPublicCollection('abcd2345')).toEqual({
      kind: 'found', title: 'T', description: null, fieldSetup: { requireName: false, requireEmail: true, requireFiles: false }, limits: getPlanLimits(), pastDueUntil: null, closed: false, full: false, collectorName: null, dueAt: null, graceEndsAt: null,
    })
  })

  it('200 pastDue with a grace end -> pastDueUntil carries it (US-028-01)', async () => {
    stub(new Response(JSON.stringify({ title: 'T', description: null, status: 'pastDue', graceEndsAt: '2026-12-08T23:59:59.999Z' }), { status: 200 }))
    const outcome = await fetchPublicCollection('abcd2345')
    expect(outcome.kind === 'found' && outcome.pastDueUntil).toBe('2026-12-08T23:59:59.999Z')
  })

  it('200 open (or pastDue without a grace end) -> no pastDueUntil (FR-028-5)', async () => {
    stub(new Response(JSON.stringify({ title: 'T', description: null, status: 'open', graceEndsAt: '2026-12-08T23:59:59.999Z' }), { status: 200 }))
    const open = await fetchPublicCollection('abcd2345')
    expect(open.kind === 'found' && open.pastDueUntil).toBeNull()
    stub(new Response(JSON.stringify({ title: 'T', description: null, status: 'pastDue', graceEndsAt: null }), { status: 200 }))
    const noDue = await fetchPublicCollection('abcd2345')
    expect(noDue.kind === 'found' && noDue.pastDueUntil).toBeNull()
  })

  it('200 closed -> closed true and no pastDueUntil (US-028-03)', async () => {
    stub(new Response(JSON.stringify({ title: 'T', description: null, status: 'closed', graceEndsAt: '2026-12-08T23:59:59.999Z' }), { status: 200 }))
    const outcome = await fetchPublicCollection('abcd2345')
    expect(outcome.kind === 'found' && outcome.closed).toBe(true)
    expect(outcome.kind === 'found' && outcome.pastDueUntil).toBeNull()
  })

  it('200 full true -> full true; absent -> false (D-37)', async () => {
    stub(new Response(JSON.stringify({ title: 'T', description: null, status: 'open', full: true }), { status: 200 }))
    const full = await fetchPublicCollection('abcd2345')
    expect(full.kind === 'found' && full.full).toBe(true)
    stub(new Response(JSON.stringify({ title: 'T', description: null, status: 'open' }), { status: 200 }))
    const open = await fetchPublicCollection('abcd2345')
    expect(open.kind === 'found' && open.full).toBe(false)
  })

  it.each(['NOT_FOUND', 'FEATURE_DISABLED'])('404 %s -> notFound', async (code) => {
    stub(new Response(JSON.stringify({ code, status: 404 }), { status: 404 }))
    expect(await fetchPublicCollection('abcd2345')).toEqual({ kind: 'notFound' })
  })

  it('500 -> error carrying the correlationId', async () => {
    stub(new Response(JSON.stringify({ code: 'INTERNAL', status: 500, correlationId: 'abcd1234' }), { status: 500 }))
    expect(await fetchPublicCollection('abcd2345')).toEqual({ kind: 'error', correlationId: 'abcd1234' })
  })

  it('thrown fetch -> error without correlationId', async () => {
    stub(new Error('offline'))
    expect(await fetchPublicCollection('abcd2345')).toEqual({ kind: 'error' })
  })
})
