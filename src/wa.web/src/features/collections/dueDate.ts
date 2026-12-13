/**
 * US-025-04 (F-COL-001, D-24): a picked due date means the end of that day (local 23:59:59.999) in the collector's
 * browser time zone. The server never sees a date-only value or a zone, only the resulting UTC ISO instant.
 */

/** `YYYY-MM-DD` (native date input value) to the ISO instant of that local end of day; null when empty or not a real date. */
export function dueDateToIso(value: string): string | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value)
  if (!match) return null
  const y = Number(match[1])
  const m = Number(match[2])
  const d = Number(match[3])
  const date = new Date(y, m - 1, d, 23, 59, 59, 999)
  if (date.getFullYear() !== y || date.getMonth() !== m - 1 || date.getDate() !== d) return null
  return date.toISOString()
}

/** US-028-03: today in the browser's zone as a native date input value (`YYYY-MM-DD`); the earliest date a re-open accepts (D-24: end of that day). */
export function todayInputValue(now: Date = new Date()): string {
  const pad = (n: number): string => String(n).padStart(2, '0')
  return `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`
}

/** US-028-01 (FR-028-1/5): the grace-end ISO instant to show, or null — only a pastDue collection with a server grace end gets a banner. */
export function pastDueUntil(status: unknown, graceEndsAt: unknown): string | null {
  return status === 'pastDue' && typeof graceEndsAt === 'string' && graceEndsAt !== '' ? graceEndsAt : null
}

/** US-068-03: the due instant of a public collection (wire dueAt, the only source: EC-068-3.2), or null when missing, not a string, or not a date. */
export function readDueAt(value: unknown): string | null {
  return typeof value === 'string' && !Number.isNaN(Date.parse(value)) ? value : null
}
