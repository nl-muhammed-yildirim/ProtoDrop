// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest'

import { DEFAULT_FIELD_SETUP } from './fieldSetup'
import { collectUrl, createCollection, fetchCollectPlan } from './createCollection'

afterEach(() => { vi.unstubAllGlobals() })

function stub(res: Response | Error) {
  const fetchMock = vi.fn(async () => { if (res instanceof Error) throw res; return res })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

describe('createCollection client (US-025-01)', () => {
  it('201 -> created with the mapped collection; request shape is POST /collections with credentials and JSON body', async () => {
    const fetchMock = stub(new Response(JSON.stringify({ id: 'abc', linkId: 'abcd2345', title: 'T', description: null, status: 'open' }), { status: 201 }))

    const outcome = await createCollection('T', null, DEFAULT_FIELD_SETUP)

    expect(outcome).toEqual({ kind: 'created', collection: { id: 'abc', linkId: 'abcd2345', title: 'T', description: null } })
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect(url.endsWith('/collections')).toBe(true)
    expect(init.method).toBe('POST')
    expect(init.credentials).toBe('include')
    expect(JSON.parse(init.body as string)).toEqual({ title: 'T', description: null, requireName: true, requireEmail: false, requireFiles: true })
  })

  it('dueAt given -> sent in body; absent when null', async () => {
    const fetchMock = stub(new Response(JSON.stringify({ id: 'abc', linkId: 'abcd2345', title: 'T', description: null }), { status: 201 }))

    await createCollection('T', null, DEFAULT_FIELD_SETUP, '2026-12-05T22:59:59.999Z')
    await createCollection('T', null, DEFAULT_FIELD_SETUP, null)

    const [first, second] = fetchMock.mock.calls.map((c) => JSON.parse((c as unknown as [string, RequestInit])[1].body as string) as Record<string, unknown>)
    expect(first.dueAt).toBe('2026-12-05T22:59:59.999Z')
    expect('dueAt' in second).toBe(false)
  })

  it('403 -> proRequired', async () => {
    stub(new Response('{}', { status: 403 }))
    expect(await createCollection('T', null, DEFAULT_FIELD_SETUP)).toEqual({ kind: 'proRequired' })
  })

  it('400 -> invalid with the field from errors[0].field', async () => {
    stub(new Response(JSON.stringify({ code: 'VALIDATION', errors: [{ field: 'title', message: 'x' }] }), { status: 400 }))
    expect(await createCollection('T', null, DEFAULT_FIELD_SETUP)).toEqual({ kind: 'invalid', field: 'title' })
  })

  it('400 with an unknown field -> invalid with null field', async () => {
    stub(new Response(JSON.stringify({ errors: [{ field: 'other' }] }), { status: 400 }))
    expect(await createCollection('T', null, DEFAULT_FIELD_SETUP)).toEqual({ kind: 'invalid', field: null })
  })

  it('500 and network failure -> error', async () => {
    stub(new Response('', { status: 500 }))
    expect(await createCollection('T', null, DEFAULT_FIELD_SETUP)).toEqual({ kind: 'error' })
    stub(new Error('offline'))
    expect(await createCollection('T', null, DEFAULT_FIELD_SETUP)).toEqual({ kind: 'error' })
  })

  it('fetchCollectPlan: entitled and collectorName from GET /billing/plan', async () => {
    stub(new Response(JSON.stringify({ features: { collect: true }, collectorName: ' Ana ' }), { status: 200 }))
    expect(await fetchCollectPlan()).toEqual({ entitled: true, collectorName: 'Ana' })
    stub(new Response(JSON.stringify({ features: { collect: false }, collectorName: null }), { status: 200 }))
    expect(await fetchCollectPlan()).toEqual({ entitled: false, collectorName: null })
    stub(new Response(JSON.stringify({ features: { collect: true } }), { status: 200 }))
    expect(await fetchCollectPlan()).toEqual({ entitled: true, collectorName: null })
    stub(new Response('', { status: 500 }))
    expect(await fetchCollectPlan()).toEqual({ entitled: null, collectorName: null })
    stub(new Error('offline'))
    expect(await fetchCollectPlan()).toEqual({ entitled: null, collectorName: null })
  })

  it('collectUrl is origin + /collect/ + linkId', () => {
    expect(collectUrl('abcd2345')).toBe(`${window.location.origin}/collect/abcd2345`)
  })
})
