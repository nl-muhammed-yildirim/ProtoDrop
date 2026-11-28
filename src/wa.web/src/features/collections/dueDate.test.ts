import { describe, expect, it } from 'vitest'

import { dueDateToIso } from './dueDate'

describe('dueDateToIso (US-025-04, D-24)', () => {
  it('empty -> null', () => {
    expect(dueDateToIso('')).toBeNull()
  })

  it('malformed or impossible date -> null', () => {
    expect(dueDateToIso('abc')).toBeNull()
    expect(dueDateToIso('2026-02-30')).toBeNull()
    expect(dueDateToIso('2026-13-01')).toBeNull()
  })

  it('picked date -> ISO instant of the local end of that day', () => {
    expect(dueDateToIso('2026-12-05')).toBe(new Date(2026, 11, 5, 23, 59, 59, 999).toISOString())
  })

  it('parsed back it is the same local date at 23:59:59.999', () => {
    const back = new Date(dueDateToIso('2026-12-05')!)
    expect([back.getFullYear(), back.getMonth(), back.getDate()]).toEqual([2026, 11, 5])
    expect([back.getHours(), back.getMinutes(), back.getSeconds(), back.getMilliseconds()]).toEqual([23, 59, 59, 999])
  })
})
