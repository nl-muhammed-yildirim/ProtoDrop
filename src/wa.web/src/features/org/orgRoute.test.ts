import { describe, expect, it } from 'vitest'

import { matchNewOrgPath, matchOrgSettingsPath, orgSettingsPath } from './orgRoute'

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
