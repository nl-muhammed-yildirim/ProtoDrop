import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'

// Fixed-port absolute base, same precedent as loadPlanLimits / PlanPage BILLING_BASE.
const PLAN_URL = `${API_BASE}/billing/plan`

/**
 * US-022-01 (FR-022-1, EC-022-6): datetime-local value (the sender's local wall clock, no offset) -> UTC ISO string.
 * Null for an empty or unparseable value so the caller can show the inline error instead of sending.
 */
export function toUtcIso(local: string): string | null {
  if (local.trim() === '') return null
  const d = new Date(local)
  if (Number.isNaN(d.getTime())) return null
  return d.toISOString()
}

export interface ScheduleWindow { minMinutes: number; maxDays: number }
export type ScheduleError = 'required' | 'tooSoon' | 'tooLate' | 'outOfWindow'
/** The scheduling permission and window as the send-flow store holds them. allowed null = not known yet, or the read failed (`failed`). */
export interface SchedulingInfo { allowed: boolean | null; window: ScheduleWindow | null; failed: boolean }
/** One plan read. `failed` tells a read that did not work (network, 5xx, unreadable body) from a plan that says no (T-064-05-02, spec 5.3). */
export interface SchedulingPlan { allowed: boolean; window: ScheduleWindow | null; failed: boolean }

const MS_PER_MINUTE = 60_000
const MS_PER_DAY = 86_400_000

/**
 * US-022-03 (FR-022-2, AC-022-2/3): submit-time window check, inclusive on both ends. The window values come from the
 * server (GET /billing/plan scheduleWindow); the server re-validates with its own clock.
 */
export function checkSchedule(local: string, nowMs: number, w: ScheduleWindow): Exclude<ScheduleError, 'outOfWindow'> | null {
  const iso = toUtcIso(local)
  if (iso === null) return 'required'
  const t = Date.parse(iso)
  if (t < nowMs + w.minMinutes * MS_PER_MINUTE) return 'tooSoon'
  if (t > nowMs + w.maxDays * MS_PER_DAY) return 'tooLate'
  return null
}

function isPositive(n: unknown): n is number {
  return typeof n === 'number' && Number.isFinite(n) && n > 0
}

const NOT_ALLOWED: SchedulingPlan = { allowed: false, window: null, failed: false }
const READ_FAILED: SchedulingPlan = { allowed: false, window: null, failed: true }

/**
 * US-022-01 (FR-022-3, AC-022-4) + US-022-03 (D-4): whether the signed-in user's plan allows scheduling, and the window,
 * both read from GET /billing/plan. Allowed only on a literal `features.scheduling === true` AND a window of two positive
 * finite numbers; any failure, 401 (guest) or network error fails closed — the server gate stays the authority.
 * T-064-05-02: 401/403 and a plan that says no are `failed: false`; a network error, 5xx, other non-ok answer or unreadable body is `failed: true`.
 */
export async function loadSchedulingPlan(): Promise<SchedulingPlan> {
  try {
    const res = await fetch(PLAN_URL, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status === 401 || res.status === 403) return NOT_ALLOWED
    if (!res.ok) return READ_FAILED
    const dto = (await res.json()) as {
      features?: { scheduling?: unknown }
      scheduleWindow?: { minMinutes?: unknown; maxDays?: unknown }
    }
    const w = dto.scheduleWindow
    if (dto.features?.scheduling !== true) return NOT_ALLOWED
    if (!w || !isPositive(w.minMinutes) || !isPositive(w.maxDays)) return READ_FAILED // the plan allows it but the window is unusable: a failed read, not a "no"
    return { allowed: true, window: { minMinutes: w.minMinutes, maxDays: w.maxDays }, failed: false }
  } catch {
    return READ_FAILED
  }
}
