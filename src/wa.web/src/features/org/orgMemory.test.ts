import { afterEach, describe, expect, it } from 'vitest'

import type { CreatedOrg } from './orgApi'
import { forgetOrgs, knownOrg, rememberOrg } from './orgMemory'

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
})
