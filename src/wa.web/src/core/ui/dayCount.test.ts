import { describe, expect, it } from 'vitest'
import { countDays, MAX_DAY_CELLS } from './dayCount'

const TZ = 'Europe/Amsterdam'
const d = (s: string) => new Date(s)
const count = (cells: ReturnType<typeof countDays>['cells'], kind: string) => cells.filter((c) => c === kind).length

describe('countDays', () => {
  it('AC-061-4.1: mockup case, 7-day plan with 5 days left', () => {
    const r = countDays(d('2026-11-29T10:00:00Z'), d('2026-12-06T10:00:00Z'), d('2026-12-01T09:00:00Z'), TZ)
    expect(r.cells).toEqual(['past', 'past', 'remaining', 'remaining', 'remaining', 'remaining', 'last'])
    expect(r.daysLeft).toBe(5)
    expect(r.expired).toBe(false)
  })

  it('fresh link: 6 remaining + last', () => {
    const start = d('2026-11-29T10:00:00Z')
    const r = countDays(start, d('2026-12-06T10:00:00Z'), start, TZ)
    expect(r.cells).toEqual(['remaining', 'remaining', 'remaining', 'remaining', 'remaining', 'remaining', 'last'])
    expect(r.daysLeft).toBe(7)
  })

  it('EC-061-4.2: under one day left shows only the last cell', () => {
    const start = d('2026-11-29T10:00:00Z')
    const end = d('2026-12-06T10:00:00Z')
    const sameDay = countDays(start, end, d('2026-12-06T06:00:00Z'), TZ)
    expect(sameDay.cells).toEqual(['past', 'past', 'past', 'past', 'past', 'past', 'last'])
    expect(sameDay.daysLeft).toBe(0)
    expect(sameDay.expired).toBe(false)
    const dayBefore = countDays(start, end, d('2026-12-05T10:00:00Z'), TZ)
    expect(count(dayBefore.cells, 'past')).toBe(6)
    expect(dayBefore.daysLeft).toBe(1)
  })

  it('EC-061-4.1: expired link is all past', () => {
    const start = d('2026-11-29T10:00:00Z')
    const end = d('2026-12-06T10:00:00Z')
    for (const now of [end, d('2026-12-09T10:00:00Z')]) {
      const r = countDays(start, end, now, TZ)
      expect(r.cells).toEqual(Array(7).fill('past'))
      expect(r.daysLeft).toBe(0)
      expect(r.expired).toBe(true)
      expect(r.nextChange).toBeNull()
    }
  })

  it('EC-061-4.3: DST changes do not alter day counts', () => {
    const spring = countDays(d('2026-03-26T11:00:00Z'), d('2026-04-02T10:00:00Z'), d('2026-03-30T10:00:00Z'), TZ)
    expect(spring.cells).toHaveLength(7)
    expect(spring.daysLeft).toBe(3)
    const fall = countDays(d('2026-10-22T10:00:00Z'), d('2026-10-29T11:00:00Z'), d('2026-10-22T10:00:00Z'), TZ)
    expect(fall.cells).toHaveLength(7)
    expect(fall.daysLeft).toBe(7)
  })

  it('EC-061-4.3: the viewer zone decides the calendar day', () => {
    const start = d('2026-11-28T12:00:00Z')
    const end = d('2026-12-10T12:00:00Z')
    const now = d('2026-12-01T23:30:00Z')
    const ams = countDays(start, end, now, TZ)
    const ny = countDays(start, end, now, 'America/New_York')
    expect(ams.daysLeft).toBe(8)
    expect(ny.daysLeft).toBe(9)
  })

  describe('AC-061-4.2: long plans', () => {
    const start = d('2026-01-01T12:00:00Z')
    const at = (days: number) => new Date(start.getTime() + days * 86_400_000)

    it('30-day plan caps at 14 cells with a last cell', () => {
      const r = countDays(start, at(30), start, TZ)
      expect(r.cells).toHaveLength(MAX_DAY_CELLS)
      expect(r.cells[r.cells.length - 1]).toBe('last')
      expect(count(r.cells, 'past')).toBe(0)
    })

    it('90-day plan halfway has 7 past cells', () => {
      const r = countDays(start, at(90), at(45), TZ)
      expect(r.cells).toHaveLength(14)
      expect(count(r.cells, 'past')).toBe(7)
    })

    it('90-day plan with under one day left has 13 past + last', () => {
      const r = countDays(start, at(90), new Date(at(90).getTime() - 3_600_000), TZ)
      expect(count(r.cells, 'past')).toBe(13)
      expect(r.cells[13]).toBe('last')
    })

    it('exactly 14 days is one cell per day; 15 days is capped at 14', () => {
      expect(countDays(start, at(14), start, TZ).cells).toHaveLength(14)
      expect(countDays(start, at(15), start, TZ).cells).toHaveLength(14)
    })
  })

  describe('EC-061-4.4: nextChange', () => {
    const start = d('2026-11-20T12:00:00Z')

    it('is the next local midnight', () => {
      const r = countDays(start, d('2026-12-20T12:00:00Z'), d('2026-12-01T09:00:00Z'), TZ)
      expect(r.nextChange?.toISOString()).toBe('2026-12-01T23:00:00.000Z')
    })

    it('handles the spring-forward and fall-back days', () => {
      const spring = countDays(d('2026-03-01T12:00:00Z'), d('2026-05-01T12:00:00Z'), d('2026-03-29T00:00:00Z'), TZ)
      expect(spring.nextChange?.toISOString()).toBe('2026-03-29T22:00:00.000Z')
      const fall = countDays(d('2026-10-01T12:00:00Z'), d('2026-12-01T12:00:00Z'), d('2026-10-24T23:00:00Z'), TZ)
      expect(fall.nextChange?.toISOString()).toBe('2026-10-25T23:00:00.000Z')
    })

    it('is the expiry when it comes before midnight', () => {
      const end = d('2026-12-01T15:00:00Z')
      const r = countDays(d('2026-11-24T15:00:00Z'), end, d('2026-12-01T09:00:00Z'), TZ)
      expect(r.nextChange?.getTime()).toBe(end.getTime())
    })
  })

  describe('EC-061-4.4: DST starting at local midnight', () => {
    const dayOf = (i: Date, tz: string) => new Intl.DateTimeFormat('en-CA', { timeZone: tz }).format(i)
    const cases: [string, string][] = [
      ['America/Santiago', '2026-09-05T16:00:00Z'],
      ['America/Santiago', '2026-09-06T03:30:00Z'],
      ['America/Havana', '2026-03-08T04:30:00Z'],
      ['America/Havana', '2026-03-07T20:00:00Z'],
    ]
    it.each(cases)('%s now=%s: nextChange is after now and on a later local day', (tz, nowIso) => {
      const now = d(nowIso)
      const end = d('2027-01-01T12:00:00Z')
      const r = countDays(d('2026-01-01T12:00:00Z'), end, now, tz)
      expect(r.nextChange).not.toBeNull()
      const next = r.nextChange as Date
      expect(next.getTime()).toBeGreaterThan(now.getTime())
      expect(dayOf(next, tz) > dayOf(now, tz)).toBe(true)
    })

    it('falls on the expiry when it comes first', () => {
      const now = d('2026-09-06T03:30:00Z')
      const end = d('2026-09-06T03:45:00Z')
      const r = countDays(d('2026-09-01T12:00:00Z'), end, now, 'America/Santiago')
      expect(r.nextChange?.getTime()).toBe(end.getTime())
    })
  })

  it('D6: invalid start yields one cell', () => {
    const r = countDays(new Date('x'), d('2026-12-06T10:00:00Z'), d('2026-12-01T10:00:00Z'), TZ)
    expect(r.cells).toHaveLength(1)
    expect(r.expired).toBe(false)
  })

  it('D6: invalid now is treated as expired', () => {
    const r = countDays(d('2026-11-29T10:00:00Z'), d('2026-12-06T10:00:00Z'), new Date(NaN), TZ)
    expect(r.expired).toBe(true)
    expect(r.nextChange).toBeNull()
    expect(r.cells.every((c) => c === 'past')).toBe(true)
  })

  it('default zone (no timeZone) keeps zone-independent invariants', () => {
    const start = d('2026-11-20T12:00:00Z')
    const end = d('2026-12-20T12:00:00Z')
    const live = countDays(start, end, d('2026-12-01T09:00:00Z'))
    expect(live.cells).toHaveLength(MAX_DAY_CELLS)
    expect(live.expired).toBe(false)
    expect(live.nextChange?.getTime() ?? 0).toBeGreaterThan(d('2026-12-01T09:00:00Z').getTime())
    expect(countDays(start, end, d('2027-02-01T00:00:00Z')).expired).toBe(true)
  })

  it('D6: invalid input never throws', () => {
    const start = d('2026-12-01T10:00:00Z')
    expect(countDays(start, d('2026-11-30T10:00:00Z'), d('2026-11-29T10:00:00Z'), TZ).cells).toHaveLength(1)
    const bad = countDays(start, new Date('x'), start, TZ)
    expect(bad.cells.every((c) => c === 'past')).toBe(true)
    expect(bad.nextChange).toBeNull()
  })
})
