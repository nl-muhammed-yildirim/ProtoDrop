import { describe, expect, it } from 'vitest'

import { isAdminRole } from './useAdminRole'

// T-060-02-01 (EC-060-2.2): only the two server roles open the Admin link; everything else is false.
describe('isAdminRole', () => {
  it.each(['superadmin', 'operator'])('%s is an admin role', (role) => {
    expect(isAdminRole(role)).toBe(true)
  })

  it.each([
    ['SuperAdmin', 'SuperAdmin'],
    ['OPERATOR', 'OPERATOR'],
    ['leading space', ' operator'],
    ['admin', 'admin'],
    ['empty string', ''],
    ['undefined', undefined],
    ['null', null],
    ['true', true],
    ['1', 1],
    ['object', {}],
    ['array', ['superadmin']],
  ])('%s is not an admin role', (_name, role) => {
    expect(isAdminRole(role)).toBe(false)
  })
})
