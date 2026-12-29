import { afterEach, describe, expect, it, vi } from 'vitest'

import { EMPTY_FILTER } from './auditLog'
import { exportAudit, fetchAuditPage } from './orgAuditApi'

const ID = 'a'.repeat(32)
interface Call { url: string; init: RequestInit }
let calls: Call[] = []

function stub(respond: () => Response): void {
  calls = []
  vi.stubGlobal('fetch', async (url: string, init: RequestInit) => { calls.push({ url, init }); return respond() })
}

const ROW = { id: 5, atUtc: '2026-03-02T10:00:00Z', actorId: 'u1', actorName: 'Ann', actorEmail: 'ann@x.nl', action: 'org.created', entityType: 'organization', entityId: ID, ipHash: 'abcdef', details: null }
const jsonRes = (status: number, body: unknown, headers?: Record<string, string>): Response => new Response(JSON.stringify(body), { status, headers })

afterEach(() => { vi.unstubAllGlobals() })

describe('fetchAuditPage', () => {
  it('GETs the list URL with the filter and cursor, with credentials', async () => {
    stub(() => jsonRes(200, { items: [ROW], nextCursor: 'c2' }))
    const out = await fetchAuditPage(ID, { ...EMPTY_FILTER, action: 'org.created', from: '2026-03-01' }, 'c1')
    expect(out).toEqual({ kind: 'page', rows: [ROW], nextCursor: 'c2' })
    expect(calls[0]!.url).toMatch(new RegExp(`/orgs/${ID}/audit\\?action=org.created&from=2026-03-01&cursor=c1$`))
    expect(calls[0]!.init.method).toBe('GET')
    expect(calls[0]!.init.credentials).toBe('include')
  })

  it('no filter means no query string; null nextCursor', async () => {
    stub(() => jsonRes(200, { items: [], nextCursor: null }))
    expect(await fetchAuditPage(ID, EMPTY_FILTER, null)).toEqual({ kind: 'page', rows: [], nextCursor: null })
    expect(calls[0]!.url).toMatch(new RegExp(`/orgs/${ID}/audit$`))
  })

  it.each([
    [400, 'invalid'], [401, 'sessionExpired'], [403, 'forbidden'], [404, 'forbidden'], [500, 'error'],
  ])('status %i is %s', async (status, kind) => {
    stub(() => jsonRes(status, { code: 'X' }))
    expect((await fetchAuditPage(ID, EMPTY_FILTER, null)).kind).toBe(kind)
  })

  it('a malformed 200 is an error', async () => {
    stub(() => jsonRes(200, { items: [{ ...ROW, id: 'x' }], nextCursor: null }))
    expect((await fetchAuditPage(ID, EMPTY_FILTER, null)).kind).toBe('error')
    stub(() => new Response('nope', { status: 200 }))
    expect((await fetchAuditPage(ID, EMPTY_FILTER, null)).kind).toBe('error')
  })

  it('a network failure is an error', async () => {
    vi.stubGlobal('fetch', async () => { throw new TypeError('offline') })
    expect((await fetchAuditPage(ID, EMPTY_FILTER, null)).kind).toBe('error')
  })
})

describe('exportAudit', () => {
  const csv = '\uFEFFid,details\r\n1,a\r\n2,"x\ny"\r\n3,c\r\n'

  it('streams the body, counts rows, keeps the bytes, reads the file name', async () => {
    stub(() => new Response(csv, { status: 200, headers: { 'Content-Disposition': 'attachment; filename="audit-acme-start_2026-04-05.csv"' } }))
    const progress: number[] = []
    const out = await exportAudit(ID, { ...EMPTY_FILTER, from: '2026-03-01' }, (n) => progress.push(n))
    expect(calls[0]!.url).toMatch(new RegExp(`/orgs/${ID}/audit/export.csv\\?from=2026-03-01$`))
    expect(calls[0]!.url).not.toContain('cursor')
    expect(calls[0]!.init.credentials).toBe('include')
    if (out.kind !== 'exported') throw new Error(out.kind)
    expect(out.rows).toBe(3)
    expect(progress[progress.length - 1]).toBe(3)
    expect(out.blob.size).toBe(new TextEncoder().encode(csv).length)
    expect(out.fileName).toBe('audit-acme-start_2026-04-05.csv')
  })

  it('no Content-Disposition gives a null file name', async () => {
    stub(() => new Response(csv, { status: 200 }))
    const out = await exportAudit(ID, EMPTY_FILTER, () => undefined)
    if (out.kind !== 'exported') throw new Error(out.kind)
    expect(out.fileName).toBeNull()
  })

  it('406 with the row count is tooLarge with that count', async () => {
    stub(() => jsonRes(406, { code: 'AUDIT_EXPORT_TOO_LARGE', errors: [{ field: 'rows', message: '10001' }] }))
    expect(await exportAudit(ID, EMPTY_FILTER, () => undefined)).toEqual({ kind: 'tooLarge', rows: 10001 })
  })

  it('406 without errors is tooLarge with a null count', async () => {
    stub(() => jsonRes(406, { code: 'AUDIT_EXPORT_TOO_LARGE' }))
    expect(await exportAudit(ID, EMPTY_FILTER, () => undefined)).toEqual({ kind: 'tooLarge', rows: null })
  })

  it.each([
    [400, 'invalid'], [401, 'sessionExpired'], [403, 'forbidden'], [404, 'forbidden'], [500, 'error'],
  ])('status %i is %s', async (status, kind) => {
    stub(() => jsonRes(status, { code: 'X' }))
    expect((await exportAudit(ID, EMPTY_FILTER, () => undefined)).kind).toBe(kind)
  })

  it('a network failure is an error', async () => {
    vi.stubGlobal('fetch', async () => { throw new TypeError('offline') })
    expect((await exportAudit(ID, EMPTY_FILTER, () => undefined)).kind).toBe('error')
  })
})
