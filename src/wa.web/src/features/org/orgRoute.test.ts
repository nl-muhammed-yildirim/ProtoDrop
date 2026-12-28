import { describe, expect, it } from 'vitest'

import { matchNewOrgPath, matchOrgInvitePath, matchOrgMembersPath, matchOrgSettingsPath, orgMembersPath, orgSettingsPath } from './orgRoute'

const ID = '0a1b2c3d0a1b0a1b0a1b0a1b2c3d4e5f'

describe('orgRoute (T-040-01-02)', () => {
  it('matches /org/new exactly', () => {
    expect(matchNewOrgPath('/org/new')).toBe(true)
    expect(matchNewOrgPath('/org/new/')).toBe(false)
    expect(matchNewOrgPath('/org')).toBe(false)
  })

  it('matches /org/{32 lowercase hex}', () => {
    expect(matchOrgSettingsPath(`/org/${ID}`)).toBe(ID)
    expect(orgSettingsPath(ID)).toBe(`/org/${ID}`)
  })

  it.each([
    ['uppercase', `/org/${ID.toUpperCase()}`],
    ['31 hex', `/org/${ID.slice(1)}`],
    ['trailing slash', `/org/${ID}/`],
    ['new', '/org/new'],
    ['sub path', `/org/${ID}/members`],
  ])('%s is not a settings path', (_name, p) => {
    expect(matchOrgSettingsPath(p)).toBeNull()
  })
})

describe('orgRoute members and invite (T-040-02-02)', () => {
  it('matches /org/{id}/members exactly', () => {
    expect(matchOrgMembersPath(`/org/${ID}/members`)).toBe(ID)
    expect(orgMembersPath(ID)).toBe(`/org/${ID}/members`)
  })

  it.each([
    ['new', '/org/new/members'],
    ['uppercase', `/org/${ID.toUpperCase()}/members`],
    ['trailing slash', `/org/${ID}/members/`],
    ['settings path', `/org/${ID}`],
  ])('%s is not a members path', (_name, p) => {
    expect(matchOrgMembersPath(p)).toBeNull()
  })

  it('a members path is not a settings path', () => {
    expect(matchOrgSettingsPath(`/org/${ID}/members`)).toBeNull()
  })

  it('matches /orgs/invite exactly', () => {
    expect(matchOrgInvitePath('/orgs/invite')).toBe(true)
    expect(matchOrgInvitePath('/orgs/invite/x')).toBe(false)
    expect(matchOrgInvitePath('/orgs/invite/')).toBe(false)
    expect(matchOrgInvitePath('/org/invite')).toBe(false)
  })
})
