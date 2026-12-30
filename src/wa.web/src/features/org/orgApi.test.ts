import { afterEach, describe, expect, it, vi } from 'vitest'

import { createOrganization, isValidSlug, listMyOrgs, normalizeSlug, slugFromName } from './orgApi'

afterEach(() => { vi.unstubAllGlobals() })

const CREATED = { id: 'a'.repeat(32), slug: 'acme', name: 'Acme', region: 'westeurope', plan: 'business', role: 'orgAdmin', generalWorkspaceId: 'x', createdAt: 'now' }

function stub(status: number, body: unknown): ReturnType<typeof vi.fn> {
  const f = vi.fn(async () => new Response(typeof body === 'string' ? body : JSON.stringify(body), { status }))
  vi.stubGlobal('fetch', f)
  return f
}

describe('slug rules (port of OrgSlug)', () => {
  it('derives a slug from a name', () => {
    expect(slugFromName('Acme Files')).toBe('acme-files')
    expect(slugFromName('  Acme!!  & Co. 🚀 ')).toBe('acme-co')
    expect(slugFromName('')).toBe('')
  })

  it('cuts to 32 chars with no trailing hyphen', () => {
    const s = slugFromName('a'.repeat(31) + ' bbbbbbbbbb')
    expect(s.length).toBeLessThanOrEqual(32)
    expect(s.endsWith('-')).toBe(false)
    expect(slugFromName('x'.repeat(40))).toBe('x'.repeat(32))
  })

  it('normalizes and validates', () => {
    expect(normalizeSlug('  My  Org--Name ')).toBe('my-org-name')
    expect(isValidSlug('abc')).toBe(true)
    expect(isValidSlug('ab')).toBe(false)
    expect(isValidSlug('a'.repeat(33))).toBe(false)
    expect(isValidSlug('Abc')).toBe(false)
    expect(isValidSlug('a_c')).toBe(false)
  })
})

describe('createOrganization (POST /orgs)', () => {
  it('201 -> created, sends the key, credentials and no region', async () => {
    const f = stub(201, CREATED)
    const out = await createOrganization('Acme', 'acme', 'key-1')
    expect(out).toEqual({ kind: 'created', org: { id: CREATED.id, slug: 'acme', name: 'Acme', region: 'westeurope', plan: 'business', role: 'orgAdmin' } })
    const init = (f.mock.calls[0] as unknown as [string, RequestInit])[1]
    expect(init.method).toBe('POST')
    expect(init.credentials).toBe('include')
    expect((init.headers as Record<string, string>)['Idempotency-Key']).toBe('key-1')
    expect(JSON.parse(String(init.body))).toEqual({ name: 'Acme', slug: 'acme' })
  })

  it('409 with three suggestions -> slugTaken in server order (AC2)', async () => {
    stub(409, { code: 'ORG_SLUG_TAKEN', errors: [
      { field: 'slug', message: 'acme-files' }, { field: 'slug', message: 'acme-1' }, { field: 'slug', message: 'acme-eu' }, { field: 'slug', message: 'acme-2' },
    ] })
    expect(await createOrganization('Acme', 'acme', 'k')).toEqual({ kind: 'slugTaken', suggestions: ['acme-files', 'acme-1', 'acme-eu'] })
  })

  it('400 maps the field', async () => {
    stub(400, { code: 'VALIDATION', errors: [{ field: 'slug', message: 'x' }] })
    expect(await createOrganization('Acme', 'a', 'k')).toEqual({ kind: 'invalid', field: 'slug' })
    stub(400, { code: 'VALIDATION', errors: [{ field: 'region', message: 'x' }] })
    expect(await createOrganization('Acme', 'abc', 'k')).toEqual({ kind: 'invalid', field: null })
  })

  it('403 -> forbidden; 500, bad JSON on 201 and a rejected fetch -> error', async () => {
    stub(403, { code: 'FORBIDDEN' })
    expect(await createOrganization('A', 'abc', 'k')).toEqual({ kind: 'forbidden' })
    stub(500, {})
    expect(await createOrganization('A', 'abc', 'k')).toEqual({ kind: 'error' })
    stub(201, '{not json')
    expect(await createOrganization('A', 'abc', 'k')).toEqual({ kind: 'error' })
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect(await createOrganization('A', 'abc', 'k')).toEqual({ kind: 'error' })
  })
})

describe('listMyOrgs (GET /orgs)', () => {
  const ITEM = { id: 'a'.repeat(32), slug: 'acme', name: 'Acme', region: 'westeurope', plan: 'business', role: 'orgAdmin' }

  it('200 maps the items and sends GET, credentials and a traceparent', async () => {
    const f = stub(200, { items: [ITEM, { ...ITEM, id: 'b'.repeat(32), role: 'member' }] })
    const out = await listMyOrgs()
    expect(out).toEqual({ kind: 'ok', orgs: [ITEM, { ...ITEM, id: 'b'.repeat(32), role: 'member' }] })
    const init = (f.mock.calls[0] as unknown as [string, RequestInit])[1]
    expect(init.method).toBe('GET')
    expect(init.credentials).toBe('include')
    expect((init.headers as Record<string, string>).traceparent).toBeTruthy()
  })

  it('drops an invalid item', async () => {
    stub(200, { items: [ITEM, { id: 1 }, null] })
    expect(await listMyOrgs()).toEqual({ kind: 'ok', orgs: [ITEM] })
  })

  it('200 without an array -> error; 401 -> sessionExpired; 500 and a rejected fetch -> error', async () => {
    stub(200, { items: 'x' })
    expect(await listMyOrgs()).toEqual({ kind: 'error' })
    stub(401, {})
    expect(await listMyOrgs()).toEqual({ kind: 'sessionExpired' })
    stub(500, {})
    expect(await listMyOrgs()).toEqual({ kind: 'error' })
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect(await listMyOrgs()).toEqual({ kind: 'error' })
  })
})
