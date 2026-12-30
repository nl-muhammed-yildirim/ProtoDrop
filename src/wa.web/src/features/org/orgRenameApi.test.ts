import { afterEach, describe, expect, it, vi } from 'vitest'

import { renameOrganization } from './orgRenameApi'

afterEach(() => { vi.unstubAllGlobals() })

const ORG = { id: 'a'.repeat(32), slug: 'acme', name: 'Acme Labs', region: 'westeurope', plan: 'business', role: 'orgAdmin' }

function stub(status: number, body: unknown): ReturnType<typeof vi.fn> {
  const f = vi.fn(async () => new Response(typeof body === 'string' ? body : JSON.stringify(body), { status }))
  vi.stubGlobal('fetch', f)
  return f
}

describe('renameOrganization (T-040-01-04)', () => {
  it('sends PATCH /orgs/<id> with credentials and exactly { name } (no region key)', async () => {
    const f = stub(200, ORG)
    await renameOrganization(ORG.id, 'Acme Labs')
    const [url, init] = f.mock.calls[0] as unknown as [string, RequestInit]
    expect(url.endsWith(`/orgs/${ORG.id}`)).toBe(true)
    expect(init.method).toBe('PATCH')
    expect(init.credentials).toBe('include')
    expect(init.body).toBe('{"name":"Acme Labs"}')
  })

  it('200 returns the parsed org', async () => {
    stub(200, ORG)
    expect(await renameOrganization(ORG.id, 'Acme Labs')).toEqual({ kind: 'saved', org: ORG })
  })

  it('200 with a broken body is an error', async () => {
    stub(200, '{"id":1}')
    expect(await renameOrganization(ORG.id, 'x')).toEqual({ kind: 'error' })
  })

  it.each([
    [400, 'invalid'],
    [401, 'sessionExpired'],
    [403, 'forbidden'],
    [404, 'notFound'],
    [409, 'error'],
    [500, 'error'],
  ])('%i maps to %s', async (status, kind) => {
    stub(status, {})
    expect(await renameOrganization(ORG.id, 'x')).toEqual({ kind })
  })

  it('a thrown fetch is an error', async () => {
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect(await renameOrganization(ORG.id, 'x')).toEqual({ kind: 'error' })
  })
})
