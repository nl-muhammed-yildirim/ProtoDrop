import { afterEach, describe, expect, it } from 'vitest'

import type { CreatedOrg } from './orgApi'
import { forgetOrgs, knownInvites, knownOrg, rememberInvites, rememberOrg, updateKnownRole } from './orgMemory'

const ORG: CreatedOrg = { id: 'a'.repeat(32), slug: 'acme', name: 'Acme', region: 'westeurope', plan: 'business', role: 'orgAdmin' }

afterEach(() => { forgetOrgs() })

describe('orgMemory (T-040-01-02)', () => {
  it('returns the org for its user and id only', () => {
    expect(knownOrg('u1')).toBeNull()
    rememberOrg('u1', ORG)
    expect(knownOrg('u1')).toBe(ORG)
    expect(knownOrg('u1', ORG.id)).toBe(ORG)
    expect(knownOrg('u1', 'b'.repeat(32))).toBeNull()
  })

  it('gives another user nothing', () => {
    rememberOrg('u1', ORG)
    expect(knownOrg('u2')).toBeNull()
    expect(knownOrg('u2', ORG.id)).toBeNull()
  })

  it('forgetOrgs clears it', () => {
    rememberOrg('u1', ORG)
    forgetOrgs()
    expect(knownOrg('u1')).toBeNull()
  })

  it('keeps invites per user and org', () => {
    const inv = { inviteId: 'i1', email: 'a@x.nl', expiresAt: '2027-01-01T00:00:00Z' }
    expect(knownInvites('u1', ORG.id)).toEqual([])
    rememberInvites('u1', ORG.id, [inv])
    expect(knownInvites('u1', ORG.id)).toEqual([inv])
    expect(knownInvites('u2', ORG.id)).toEqual([])
    expect(knownInvites('u1', 'b'.repeat(32))).toEqual([])
  })

  it('a re-invite of the same address replaces the row', () => {
    rememberInvites('u1', ORG.id, [{ inviteId: 'i1', email: 'a@x.nl', expiresAt: 'e1' }, { inviteId: 'i2', email: 'b@x.nl', expiresAt: 'e1' }])
    rememberInvites('u1', ORG.id, [{ inviteId: 'i3', email: 'A@x.nl', expiresAt: 'e2' }])
    expect(knownInvites('u1', ORG.id).map((i) => i.inviteId)).toEqual(['i2', 'i3'])
  })

  it('forgetOrgs clears the invites', () => {
    rememberInvites('u1', ORG.id, [{ inviteId: 'i1', email: 'a@x.nl', expiresAt: 'e1' }])
    forgetOrgs()
    expect(knownInvites('u1', ORG.id)).toEqual([])
  })

  it('updateKnownRole changes the remembered role for the matching user and org only', () => {
    rememberOrg('u1', ORG)
    updateKnownRole('u2', ORG.id, 'member')
    updateKnownRole('u1', 'b'.repeat(32), 'member')
    expect(knownOrg('u1')?.role).toBe('orgAdmin')
    updateKnownRole('u1', ORG.id, 'member')
    expect(knownOrg('u1')?.role).toBe('member')
  })
})
