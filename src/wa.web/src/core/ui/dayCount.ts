/**
 * US-061-04 (AC-061-4.1, AC-061-4.2, EC-061-4.1..4.4): pure day-count logic for the day strip. Turns a transfer's
 * start, expiry and the current instant into strip cells, the days-left number the text uses, an expired flag and
 * the next instant the result changes. Days are calendar days in the viewer's time zone (Intl), never 24 h chunks,
 * so a 23 h or 25 h DST day still counts as one day.
 */

/** One strip cell: elapsed day, upcoming day, or the final day. */
export type DayCell = 'past' | 'remaining' | 'last'

/** Result of {@link countDays}. */
export interface DayCount {
  /** Strip cells, oldest first; at most MAX_DAY_CELLS. */
  cells: DayCell[]
  /** Whole calendar days until the expiry day in the viewer's zone; 0 on the last day and when expired. */
  daysLeft: number
  /** True once now >= end. */
  expired: boolean
  /** Next instant the result can change (local midnight or the expiry), null when expired. */
  nextChange: Date | null
}

/** Rendering cap for the strip (widest mockup strip); longer plans are scaled proportionally. */
export const MAX_DAY_CELLS = 14

const MS_PER_DAY = 86_400_000
const MS_PER_HOUR = 3_600_000

const formatters = new Map<string, Intl.DateTimeFormat>()

function formatterFor(timeZone: string | undefined): Intl.DateTimeFormat {
  const key = timeZone ?? ''
  let f = formatters.get(key)
  if (!f) {
    f = new Intl.DateTimeFormat('en-US', {
      ...(timeZone ? { timeZone } : {}),
      year: 'numeric',
      month: 'numeric',
      day: 'numeric',
      hour: 'numeric',
      minute: 'numeric',
      second: 'numeric',
      hourCycle: 'h23',
    })
    formatters.set(key, f)
  }
  return f
}

function parts(instant: Date, timeZone: string | undefined): Record<string, number> {
  const out: Record<string, number> = {}
  for (const p of formatterFor(timeZone).formatToParts(instant)) {
    if (p.type !== 'literal') out[p.type] = Number(p.value)
  }
  return out
}

/** Calendar day of the instant in the zone, as days since the epoch. */
function dayNumber(instant: Date, timeZone: string | undefined): number {
  const p = parts(instant, timeZone)
  return Date.UTC(p.year, p.month - 1, p.day) / MS_PER_DAY
}

/** Milliseconds elapsed since local midnight in the zone. */
function wallMsSinceMidnight(instant: Date, timeZone: string | undefined): number {
  const p = parts(instant, timeZone)
  return ((p.hour % 24) * 3600 + p.minute * 60 + p.second) * 1000 + instant.getUTCMilliseconds()
}

/** Next local midnight after `now` in the zone; one correction step absorbs a +-1 h DST shift. */
function nextMidnight(now: Date, timeZone: string | undefined): Date {
  const candidate = now.getTime() - wallMsSinceMidnight(now, timeZone) + MS_PER_DAY
  const w = wallMsSinceMidnight(new Date(candidate), timeZone)
  const corrected = w < 12 * MS_PER_HOUR ? candidate - w : candidate + (MS_PER_DAY - w)
  // Zones whose DST starts at local midnight have no 00:00; the correction then lands on 23:00 of the previous day.
  // Keep the candidate (the first instant of the next local day) unless the correction is later than now and on a later day.
  if (corrected <= now.getTime() || dayNumber(new Date(corrected), timeZone) <= dayNumber(now, timeZone)) {
    return new Date(candidate)
  }
  return new Date(corrected)
}

function buildCells(pastCount: number, total: number): DayCell[] {
  const cells: DayCell[] = []
  for (let i = 0; i < total; i++) {
    if (i < pastCount) cells.push('past')
    else cells.push(i === total - 1 ? 'last' : 'remaining')
  }
  return cells
}

/**
 * Computes the day-strip state. `timeZone` is an IANA zone; omitted = the browser's (viewer's) zone.
 * Never throws: invalid dates yield a single-cell or fully elapsed strip.
 */
export function countDays(start: Date, end: Date, now: Date, timeZone?: string): DayCount {
  if (Number.isNaN(end.getTime()) || Number.isNaN(now.getTime())) {
    return { cells: ['past'], daysLeft: 0, expired: true, nextChange: null }
  }

  const startValid = !Number.isNaN(start.getTime())
  const rawTotal = startValid && end > start ? dayNumber(end, timeZone) - dayNumber(start, timeZone) : 1
  const total = Math.max(1, rawTotal)
  const cellCount = Math.min(total, MAX_DAY_CELLS)

  if (now >= end) {
    return { cells: buildCells(cellCount, cellCount), daysLeft: 0, expired: true, nextChange: null }
  }

  const daysLeft = Math.max(0, dayNumber(end, timeZone) - dayNumber(now, timeZone))
  const nonPast = Math.min(Math.max(daysLeft, 1), total)
  const pastDays = total - nonPast
  const pastCells =
    total > MAX_DAY_CELLS ? Math.min(Math.floor((pastDays * MAX_DAY_CELLS) / total), cellCount - 1) : pastDays

  const midnight = nextMidnight(now, timeZone)
  return {
    cells: buildCells(pastCells, cellCount),
    daysLeft,
    expired: false,
    nextChange: midnight < end ? midnight : new Date(end.getTime()),
  }
}
