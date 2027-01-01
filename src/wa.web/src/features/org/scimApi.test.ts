import { afterEach, describe, expect, it, vi } from 'vitest'

import { readScim, revokeScimSecret, rotateScimSecret } from './scimApi'

const ORG = 'a'.repeat(32)
const SCIM = { active: true, previousExpiresAt: '2027-01-01T10:00:00Z', baseUrl: 'https://api.test/scim/acme', lastSyncAt: null, lastRejectedAt: '2026-12-31T09:00:00Z', stale: false, provisionedUsers: 0, provisionedGroups: 0, groups: [] }

afterEach(() => { vi.unstubAllGlobals() })

function stub(status: number, body?: unknown): { calls: { url: string; method: string }[] } {
  const calls: { url: string; method: string }[] = []
  vi.stubGlobal('fetch', async (url: string, init?: RequestInit) => {
    calls.push({ url, method: init?.method ?? 'GET' })
    return new Response(body === undefined ? null : JSON.stringify(body), { status })
  })
  return { calls }
}

describe('readScim', () => {
  it('reads a full object', () => {
    expect(readScim(SCIM)).toEqual(SCIM)
  })

  it('returns null for a missing or malformed object', () => {
    expect(readScim(undefined)).toBeNull()
    expect(readScim({ active: 'yes', baseUrl: 'x' })).toBeNull()
    expect(readScim({ active: true })).toBeNull()
  })

  it('reads provisionedGroups and keeps only well-formed group rows', () => {
    const raw = { ...SCIM, provisionedGroups: 2, groups: [{ name: 'Eng', memberCount: 3 }, { name: 5, memberCount: 1 }, { name: 'Bad', memberCount: -1 }, null, { name: 'Ops', memberCount: 0 }] }
    expect(readScim(raw)?.provisionedGroups).toBe(2)
    expect(readScim(raw)?.groups).toEqual([{ name: 'Eng', memberCount: 3 }, { name: 'Ops', memberCount: 0 }])
    expect(readScim({ ...SCIM, provisionedGroups: -1, groups: 'x' })).toMatchObject({ provisionedGroups: 0, groups: [] })
  })

  it('reads provisionedUsers and ignores a negative or non-integer value', () => {
    expect(readScim({ ...SCIM, provisionedUsers: 12 })?.provisionedUsers).toBe(12)
    expect(readScim({ ...SCIM, provisionedUsers: -1 })?.provisionedUsers).toBe(0)
    expect(readScim({ ...SCIM, provisionedUsers: 1.5 })?.provisionedUsers).toBe(0)
  })

  it('treats absent optional fields as null and stale as false', () => {
    expect(readScim({ active: false, baseUrl: 'u' })).toEqual({ active: false, previousExpiresAt: null, baseUrl: 'u', lastSyncAt: null, lastRejectedAt: null, stale: false, provisionedUsers: 0, provisionedGroups: 0, groups: [] })
  })
})

describe('rotateScimSecret', () => {
  it('POSTs and returns the secret once', async () => {
    const { calls } = stub(200, { secret: 'scim_x', scim: SCIM })
    expect(await rotateScimSecret(ORG)).toEqual({ kind: 'ok', secret: 'scim_x' })
    expect(calls[0].method).toBe('POST')
    expect(calls[0].url).toContain(`/orgs/${ORG}/scim/secret`)
  })

  it.each([[401, 'sessionExpired'], [403, 'forbidden'], [404, 'notFound'], [500, 'failed']])('maps %i to %s', async (status, kind) => {
    stub(status)
    expect(await rotateScimSecret(ORG)).toEqual({ kind })
  })

  it('fails on a body without a secret', async () => {
    stub(200, {})
    expect(await rotateScimSecret(ORG)).toEqual({ kind: 'failed' })
  })
})

describe('revokeScimSecret', () => {
  it('DELETEs with and without scope', async () => {
    const { calls } = stub(204)
    expect(await revokeScimSecret(ORG, false)).toEqual({ kind: 'ok' })
    expect(await revokeScimSecret(ORG, true)).toEqual({ kind: 'ok' })
    expect(calls.map((c) => c.method)).toEqual(['DELETE', 'DELETE'])
    expect(calls[0].url.endsWith('/scim/secret')).toBe(true)
    expect(calls[1].url.endsWith('/scim/secret?scope=previous')).toBe(true)
  })

  it('maps a network error to failed', async () => {
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect(await revokeScimSecret(ORG, false)).toEqual({ kind: 'failed' })
  })
})
