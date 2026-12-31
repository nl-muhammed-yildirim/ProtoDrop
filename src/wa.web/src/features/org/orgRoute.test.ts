import { describe, expect, it } from 'vitest'

import { SSO_TEST_PATH, matchNewOrgPath, matchOrgSecurityPath, matchSsoTestPath, orgSecurityPath, matchOrgAuditPath, matchOrgInvitePath, matchOrgMembersPath, matchOrgSettingsPath, matchOrgWorkspacesPath, orgAuditPath, orgMembersPath, orgSettingsPath, orgWorkspacesPath } from './orgRoute'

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

describe('orgRoute audit (T-040-03-02)', () => {
  it('matches /org/{id}/audit exactly', () => {
    expect(matchOrgAuditPath(`/org/${ID}/audit`)).toBe(ID)
    expect(orgAuditPath(ID)).toBe(`/org/${ID}/audit`)
  })

  it.each([
    ['new', '/org/new/audit'],
    ['uppercase', `/org/${ID.toUpperCase()}/audit`],
    ['trailing slash', `/org/${ID}/audit/`],
    ['settings path', `/org/${ID}`],
    ['members path', `/org/${ID}/members`],
  ])('%s is not an audit path', (_name, p) => {
    expect(matchOrgAuditPath(p)).toBeNull()
  })

  it('an audit path is neither a settings nor a members path', () => {
    expect(matchOrgSettingsPath(`/org/${ID}/audit`)).toBeNull()
    expect(matchOrgMembersPath(`/org/${ID}/audit`)).toBeNull()
  })
})

describe('orgRoute workspaces (T-043-01-02)', () => {
  it('matches /org/{id}/workspaces exactly', () => {
    expect(matchOrgWorkspacesPath(`/org/${ID}/workspaces`)).toBe(ID)
    expect(orgWorkspacesPath(ID)).toBe(`/org/${ID}/workspaces`)
  })

  it.each([
    ['new', '/org/new/workspaces'],
    ['uppercase', `/org/${ID.toUpperCase()}/workspaces`],
    ['trailing slash', `/org/${ID}/workspaces/`],
    ['settings path', `/org/${ID}`],
    ['audit path', `/org/${ID}/audit`],
  ])('%s is not a workspaces path', (_name, p) => {
    expect(matchOrgWorkspacesPath(p)).toBeNull()
  })

  it('a workspaces path is neither a settings, members nor audit path', () => {
    expect(matchOrgSettingsPath(`/org/${ID}/workspaces`)).toBeNull()
    expect(matchOrgMembersPath(`/org/${ID}/workspaces`)).toBeNull()
    expect(matchOrgAuditPath(`/org/${ID}/workspaces`)).toBeNull()
  })
})

describe('orgRoute security and sso-test (T-038-01)', () => {
  it('matches /org/{id}/security', () => {
    expect(matchOrgSecurityPath(`/org/${ID}/security`)).toBe(ID)
    expect(orgSecurityPath(ID)).toBe(`/org/${ID}/security`)
    expect(matchOrgSecurityPath(`/org/${ID}/security/`)).toBeNull()
    expect(matchOrgSecurityPath(`/org/${ID.toUpperCase()}/security`)).toBeNull()
    expect(matchOrgSettingsPath(`/org/${ID}/security`)).toBeNull()
  })

  it('matches /org/sso-test exactly and it is not a settings path', () => {
    expect(SSO_TEST_PATH).toBe('/org/sso-test')
    expect(matchSsoTestPath('/org/sso-test')).toBe(true)
    expect(matchSsoTestPath('/org/sso-test/')).toBe(false)
    expect(matchOrgSettingsPath('/org/sso-test')).toBeNull()
  })
})
