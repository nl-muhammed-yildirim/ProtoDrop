import { describe, expect, it } from 'vitest'

import { dueDateToIso, pastDueUntil, readDueAt, todayInputValue } from './dueDate'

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

describe('pastDueUntil (US-028-01, FR-028-1/5)', () => {
  it('pastDue with a grace end -> that instant', () => {
    expect(pastDueUntil('pastDue', '2026-12-08T23:59:59.999Z')).toBe('2026-12-08T23:59:59.999Z')
  })

  it.each([
    ['open', '2026-12-08T23:59:59.999Z'],
    ['closed', '2026-12-08T23:59:59.999Z'],
    ['pastDue', null],
    ['pastDue', undefined],
    ['pastDue', ''],
    [undefined, '2026-12-08T23:59:59.999Z'],
  ])('%j with grace %j -> no banner', (status, grace) => {
    expect(pastDueUntil(status, grace)).toBeNull()
  })
})

describe('todayInputValue (US-028-03)', () => {
  it('is the local date as YYYY-MM-DD, also late in the evening', () => {
    expect(todayInputValue(new Date(2026, 0, 5, 23, 30))).toBe('2026-01-05')
  })
})

describe('readDueAt (US-068-03, EC-068-3.2)', () => {
  it('returns a valid ISO instant unchanged', () => {
    expect(readDueAt('2031-01-31T22:59:59.999Z')).toBe('2031-01-31T22:59:59.999Z')
  })

  it.each([undefined, null, 5, '', '  ', 'soon'])('returns null for %j', (value) => {
    expect(readDueAt(value)).toBeNull()
  })
})
