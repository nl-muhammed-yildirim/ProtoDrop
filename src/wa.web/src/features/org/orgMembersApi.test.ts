// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest'

import { acceptInvite, inviteMembers, listMembers, removeMember, updateMemberRole } from './orgMembersApi'

const ORG = 'a'.repeat(32)

interface Call { url: string; init: RequestInit }
let calls: Call[] = []

function stub(status: number, body: unknown): void {
  calls = []
  vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
    calls.push({ url, init })
    return new Response(body === undefined ? 'not json' : JSON.stringify(body), { status })
  })
}

afterEach(() => { vi.unstubAllGlobals() })

describe('inviteMembers', () => {
  it('200 -> sent, POSTs the raw string with the cookie', async () => {
    stub(200, { invites: [{ inviteId: 'i1', email: 'a@x.nl', expiresAt: '2027-01-01T00:00:00Z' }], alreadyMembers: ['b@y.nl'] })
    const out = await inviteMembers(ORG, 'a@x.nl, b@y.nl')
    expect(out).toEqual({ kind: 'sent', invites: [{ inviteId: 'i1', email: 'a@x.nl', expiresAt: '2027-01-01T00:00:00Z' }], alreadyMembers: ['b@y.nl'] })
    expect(calls[0].url).toMatch(new RegExp(`/orgs/${ORG}/members/invite$`))
    expect(calls[0].init.method).toBe('POST')
    expect(calls[0].init.credentials).toBe('include')
    expect(JSON.parse(calls[0].init.body as string)).toEqual({ emails: 'a@x.nl, b@y.nl' })
  })

  it.each([
    [400, { code: 'SELF_INVITE' }, 'selfInvite'],
    [400, { code: 'VALIDATION' }, 'invalid'],
    [403, { code: 'FORBIDDEN' }, 'forbidden'],
    [404, { code: 'NOT_FOUND' }, 'forbidden'],
    [401, null, 'sessionExpired'],
    [500, null, 'error'],
  ])('%i %j -> %s', async (status, body, kind) => {
    stub(status, body)
    expect((await inviteMembers(ORG, 'a@x.nl')).kind).toBe(kind)
  })

  it('malformed 200 -> error; network reject -> error', async () => {
    stub(200, { invites: 'x' })
    expect((await inviteMembers(ORG, 'a@x.nl')).kind).toBe('error')
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect((await inviteMembers(ORG, 'a@x.nl')).kind).toBe('error')
  })
})

describe('updateMemberRole', () => {
  it('200 -> changed, PATCH with role body', async () => {
    stub(200, { userId: 'u2', role: 'orgAdmin' })
    expect(await updateMemberRole(ORG, 'u 2', 'orgAdmin')).toEqual({ kind: 'changed', role: 'orgAdmin' })
    expect(calls[0].url).toMatch(/\/members\/u%202$/)
    expect(calls[0].init.method).toBe('PATCH')
    expect(JSON.parse(calls[0].init.body as string)).toEqual({ role: 'orgAdmin' })
  })

  it.each([
    [409, { code: 'ORG_LAST_ADMIN' }, 'lastAdmin'],
    [409, { code: 'OTHER' }, 'error'],
    [404, null, 'notFound'],
    [403, null, 'forbidden'],
    [401, null, 'sessionExpired'],
    [400, { code: 'VALIDATION' }, 'error'],
  ])('%i %j -> %s', async (status, body, kind) => {
    stub(status, body)
    expect((await updateMemberRole(ORG, 'u2', 'member')).kind).toBe(kind)
  })

  it('malformed 200 -> error', async () => {
    stub(200, { role: 'owner' })
    expect((await updateMemberRole(ORG, 'u2', 'member')).kind).toBe('error')
  })
})

describe('removeMember', () => {
  it('200 -> removed, DELETE without body', async () => {
    stub(200, { userId: 'u2', reHomedTransfers: 3 })
    expect(await removeMember(ORG, 'u2')).toEqual({ kind: 'removed', reHomedTransfers: 3 })
    expect(calls[0].init.method).toBe('DELETE')
    expect(calls[0].init.body).toBeUndefined()
  })

  it.each([
    [409, { code: 'ORG_LAST_ADMIN' }, 'lastAdmin'],
    [404, null, 'notFound'],
    [403, null, 'forbidden'],
    [401, null, 'sessionExpired'],
    [500, null, 'error'],
  ])('%i %j -> %s', async (status, body, kind) => {
    stub(status, body)
    expect((await removeMember(ORG, 'u2')).kind).toBe(kind)
  })
})

describe('acceptInvite', () => {
  it('200 -> joined, POSTs the token', async () => {
    stub(200, { orgId: ORG, role: 'member' })
    expect(await acceptInvite('ab+c=')).toEqual({ kind: 'joined', orgId: ORG })
    expect(calls[0].url).toMatch(/\/orgs\/invites\/accept$/)
    expect(calls[0].init.method).toBe('POST')
    expect(calls[0].init.credentials).toBe('include')
    expect(JSON.parse(calls[0].init.body as string)).toEqual({ token: 'ab+c=' })
  })

  it.each([
    [410, { code: 'LINK_EXPIRED' }, 'expired'],
    [400, { code: 'VALIDATION' }, 'expired'],
    [409, { code: 'INVITE_REDEEMED' }, 'used'],
    [409, { code: 'OTHER' }, 'error'],
    [403, { code: 'FORBIDDEN' }, 'wrongAccount'],
    [401, null, 'sessionExpired'],
    [500, null, 'error'],
  ])('%i %j -> %s', async (status, body, kind) => {
    stub(status, body)
    expect((await acceptInvite('t')).kind).toBe(kind)
  })

  it('network reject and non-JSON body -> error', async () => {
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect((await acceptInvite('t')).kind).toBe('error')
    stub(200, undefined)
    expect((await acceptInvite('t')).kind).toBe('error')
  })
})

describe('listMembers (GET /members)', () => {
  const member = { userId: 'u1', inviteId: null, name: 'Ann', email: 'ann@x.nl', role: 'orgAdmin', status: 'active', joinedAt: '2026-11-01T00:00:00Z', leftAt: null, expiresAt: null, workspaceId: null, provisioned: true }
  const invite = { userId: null, inviteId: 'i1', name: null, email: 'cid@x.nl', role: null, status: 'invited', joinedAt: null, leftAt: null, expiresAt: '2099-01-01T00:00:00Z', workspaceId: null, provisioned: false }

  it('200 maps a member and an invite; GET with the cookie and traceparent', async () => {
    stub(200, { items: [member, invite] })
    const out = await listMembers(ORG)
    expect(out).toEqual({ kind: 'ok', items: [member, invite] })
    expect(calls[0].url).toMatch(new RegExp(`/orgs/${ORG}/members$`))
    expect(calls[0].init.method).toBe('GET')
    expect(calls[0].init.credentials).toBe('include')
    expect((calls[0].init.headers as Record<string, string>).traceparent).toBeTruthy()
  })

  it('drops an invalid item', async () => {
    stub(200, { items: [member, { ...invite, status: 'weird' }, { ...invite, userId: null, inviteId: null }, { email: 3 }, null] })
    const out = await listMembers(ORG)
    expect(out).toEqual({ kind: 'ok', items: [member] })
  })

  it('200 without an items array -> error', async () => {
    stub(200, {})
    expect(await listMembers(ORG)).toEqual({ kind: 'error' })
  })

  it('401, 403, 404 map to their outcome', async () => {
    stub(401, {})
    expect(await listMembers(ORG)).toEqual({ kind: 'sessionExpired' })
    stub(403, {})
    expect(await listMembers(ORG)).toEqual({ kind: 'forbidden' })
    stub(404, {})
    expect(await listMembers(ORG)).toEqual({ kind: 'notFound' })
  })

  it('500 and a rejected fetch -> error', async () => {
    stub(500, {})
    expect(await listMembers(ORG)).toEqual({ kind: 'error' })
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect(await listMembers(ORG)).toEqual({ kind: 'error' })
  })
})
