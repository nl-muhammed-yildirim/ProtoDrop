import { API_BASE } from '../config/apiBase'
import { getTraceParent } from '../traceparent'
import { getPlanLimits, setMaxEmails, setPlanLimits } from './planLimits'

// Fixed-port absolute base, same precedent as PlanPage BILLING_BASE.
const PLAN_URL = `${API_BASE}/billing/plan`

/**
 * Loads the signed-in user's per-upload caps from GET /billing/plan (PlanContext.Limits) into planLimits.
 * Best effort: any failure keeps the current (Free) defaults and never blocks the upload page.
 * Resolves true when limits were applied.
 */
export async function loadPlanLimits(): Promise<boolean> {
  try {
    const res = await fetch(PLAN_URL, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (!res.ok) return false
    const dto = (await res.json()) as { limits?: { maxTransferSize?: unknown; maxSingleFile?: unknown; retentionDays?: unknown; maxEmails?: unknown } }
    const l = dto.limits
    if (!l || typeof l.maxTransferSize !== 'number' || typeof l.maxSingleFile !== 'number') return false
    // An older API without retentionDays keeps the current retention but still applies the byte caps.
    const retentionDays = typeof l.retentionDays === 'number' && l.retentionDays > 0 ? l.retentionDays : getPlanLimits().retentionDays
    setPlanLimits({ maxTransferSize: l.maxTransferSize, maxSingleFile: l.maxSingleFile, retentionDays })
    // maxEmails is forward-compatible: applied only when the API sends a positive integer.
    if (typeof l.maxEmails === 'number' && Number.isInteger(l.maxEmails) && l.maxEmails > 0) setMaxEmails(l.maxEmails)
    return true
  } catch {
    return false
  }
}
