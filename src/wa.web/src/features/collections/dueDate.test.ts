import { readFileSync } from 'node:fs'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { formatDate } from '../../core/i18n/format'
import { DUE_GRACE_DAYS, dueDateToIso, graceEndsAtIso, hasPassed, pastDueUntil, readDueAt, todayInputValue } from './dueDate'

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

describe('graceEndsAtIso (US-068-01, AC-068-1.2)', () => {
  afterEach(() => { vi.unstubAllEnvs() })

  it('DUE_GRACE_DAYS mirrors CollectionLifecycle.DueGraceDays', () => {
    const cs = readFileSync(new URL('../../../../wa.domain/Collections/CollectionLifecycle.cs', import.meta.url), 'utf8')
    expect(Number(/DueGraceDays = (\d+);/.exec(cs)?.[1])).toBe(DUE_GRACE_DAYS)
  })

  it('is the due instant plus the grace in fixed 24 h days, like the server', () => {
    const due = dueDateToIso('2026-12-05')!
    expect(Date.parse(graceEndsAtIso(due)) - Date.parse(due)).toBe(DUE_GRACE_DAYS * 24 * 60 * 60 * 1000)
  })

  it("spring DST: states the day the server's grace end falls on", () => {
    vi.stubEnv('TZ', 'Europe/Amsterdam')
    const grace = graceEndsAtIso(dueDateToIso('2027-03-27')!)
    expect(grace).toBe('2027-04-03T22:59:59.999Z')
    expect(formatDate(grace, { month: 'long' })).toBe('April 4, 2027')
  })

  it('autumn DST: states the day the server\'s grace end falls on', () => {
    vi.stubEnv('TZ', 'Europe/Amsterdam')
    const grace = graceEndsAtIso(dueDateToIso('2027-10-30')!)
    expect(grace).toBe('2027-11-06T21:59:59.999Z')
    expect(formatDate(grace, { month: 'long' })).toBe('November 6, 2027')
  })

  it('hasPassed: an instant after now has not passed; now exactly has', () => {
    const now = Date.parse('2026-12-13T12:00:00.000Z')
    expect(hasPassed('2026-12-13T12:00:00.001Z', now)).toBe(false)
    expect(hasPassed('2026-12-13T12:00:00.000Z', now)).toBe(true)
  })
})
