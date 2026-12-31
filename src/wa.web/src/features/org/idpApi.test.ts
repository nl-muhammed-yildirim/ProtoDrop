import { afterEach, describe, expect, it, vi } from 'vitest'

import { loadIdp, removeIdp, saveIdp } from './idpApi'

afterEach(() => { vi.unstubAllGlobals() })

const ORG = 'a'.repeat(32)
const ITEM = { provider: 0, tenantId: 'contoso.com', clientId: 'abcdef01-2345-6789-abcd-ef0123456789', enforced: false, createdAt: '2026-12-31T10:00:00Z' }

function stub(status: number, body: unknown): ReturnType<typeof vi.fn> {
  const f = vi.fn(async () => new Response(status === 204 ? null : typeof body === 'string' ? body : JSON.stringify(body), { status }))
  vi.stubGlobal('fetch', f)
  return f
}

describe('idpApi (T-038-01)', () => {
  it('loadIdp: GET /orgs/<id>/idp with credentials; returns the Entra item and the redirect URI', async () => {
    const f = stub(200, { items: [ITEM], redirectUri: 'https://api.test/cb' })
    const out = await loadIdp(ORG)
    const [url, init] = f.mock.calls[0] as unknown as [string, RequestInit]
    expect(url.endsWith(`/orgs/${ORG}/idp`)).toBe(true)
    expect(init.credentials).toBe('include')
    expect(out).toEqual({ kind: 'ok', entra: ITEM, redirectUri: 'https://api.test/cb' })
  })

  it('loadIdp: no item means entra null', async () => {
    stub(200, { items: [], redirectUri: 'https://api.test/cb' })
    expect(await loadIdp(ORG)).toEqual({ kind: 'ok', entra: null, redirectUri: 'https://api.test/cb' })
  })

  it('loadIdp: a broken body is failed', async () => {
    stub(200, { items: 'x' })
    expect(await loadIdp(ORG)).toEqual({ kind: 'failed' })
  })

  it.each([[401, 'sessionExpired'], [403, 'forbidden'], [404, 'notFound'], [500, 'failed']])('loadIdp: %i maps to %s', async (status, kind) => {
    stub(status, {})
    expect(await loadIdp(ORG)).toEqual({ kind })
  })

  it('saveIdp: POST /idp/0 with exactly { tenantId, clientId }', async () => {
    const f = stub(200, ITEM)
    const out = await saveIdp(ORG, 'contoso.com', ITEM.clientId)
    const [url, init] = f.mock.calls[0] as unknown as [string, RequestInit]
    expect(url.endsWith(`/orgs/${ORG}/idp/0`)).toBe(true)
    expect(init.method).toBe('POST')
    expect(init.body).toBe(JSON.stringify({ tenantId: 'contoso.com', clientId: ITEM.clientId }))
    expect(out).toEqual({ kind: 'ok', config: ITEM })
  })

  it('saveIdp: 400 carries the field of the first error', async () => {
    stub(400, { code: 'VALIDATION', errors: [{ field: 'tenantId' }] })
    expect(await saveIdp(ORG, 'common', 'x')).toEqual({ kind: 'validation', field: 'tenantId' })
  })

  it('saveIdp: 400 with an unknown field is validation with null', async () => {
    stub(400, { errors: [{ field: 'other' }] })
    expect(await saveIdp(ORG, 'x', 'y')).toEqual({ kind: 'validation', field: null })
  })

  it('saveIdp: 200 with a broken body is failed', async () => {
    stub(200, { provider: 'x' })
    expect(await saveIdp(ORG, 'x', 'y')).toEqual({ kind: 'failed' })
  })

  it('removeIdp: DELETE /idp/0, 204 is ok, 404 is notFound', async () => {
    const f = stub(204, null)
    expect(await removeIdp(ORG)).toEqual({ kind: 'ok' })
    const [url, init] = f.mock.calls[0] as unknown as [string, RequestInit]
    expect(url.endsWith(`/orgs/${ORG}/idp/0`)).toBe(true)
    expect(init.method).toBe('DELETE')
    stub(404, {})
    expect(await removeIdp(ORG)).toEqual({ kind: 'notFound' })
  })

  it('a thrown fetch is failed', async () => {
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect(await loadIdp(ORG)).toEqual({ kind: 'failed' })
    expect(await saveIdp(ORG, 'x', 'y')).toEqual({ kind: 'failed' })
    expect(await removeIdp(ORG)).toEqual({ kind: 'failed' })
  })
})
