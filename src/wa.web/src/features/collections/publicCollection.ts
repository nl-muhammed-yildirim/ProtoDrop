import { API_BASE } from '../../core/config/apiBase'
import { parseProblem } from '../../core/api/errorMap'
import { getTraceParent } from '../../core/traceparent'
import { getPlanLimits } from '../../core/upload/planLimits'
import type { PlanLimits } from '../../core/upload/planLimits'
import { readCollectorName } from './collectorName'
import { pastDueUntil, readDueAt } from './dueDate'
import { readFieldSetup } from './fieldSetup'
import type { FieldSetup } from './fieldSetup'

/**
 * US-025-02 (F-COL-001, AC-025-2): anonymous read of a collection by its link id. No credentials are sent —
 * a guest needs no account (TA-4.2). A gate-off 404 (FEATURE_DISABLED) and an unknown link (NOT_FOUND) both
 * map to notFound: a disabled feature is "absent, never disabled".
 * US-026-01 (FR-026-4): the found outcome carries the OWNER's plan size limits, which bound a submission; a response without
 * valid limits falls back to the guest defaults (the server still enforces the real ones).
 * US-028-01 (F-COL-004): the found outcome carries `pastDueUntil` — the server's grace end, only while the collection is pastDue.
 * US-028-03: and `closed` — true once the collection is closed (no form, no drop zone).
 * D-37: `full` — the collection takes no more entries (the server never sends the count).
 * US-068-03 (D-34): and `collectorName` (the server's public name, null when it withholds it) and `dueAt` (the one due field, EC-068-3.2); US-068-04: `graceEndsAt` is the server's grace end for every status; the page shows it as the last day for late files.
 */

export type PublicCollectionOutcome =
  | { kind: 'found'; title: string; description: string | null; fieldSetup: FieldSetup; limits: PlanLimits; pastDueUntil: string | null; closed: boolean; full: boolean; collectorName: string | null; dueAt: string | null; graceEndsAt: string | null }
  | { kind: 'notFound' }
  | { kind: 'error'; correlationId?: string }

/** Wire -> limits; a missing or non-positive member falls back to the default plan limits. */
function readLimits(dto: { maxTransferSize?: unknown; maxSingleFile?: unknown } | undefined): PlanLimits {
  const fallback = getPlanLimits()
  const pick = (v: unknown, d: number): number => (typeof v === 'number' && Number.isFinite(v) && v > 0 ? v : d)
  return { maxTransferSize: pick(dto?.maxTransferSize, fallback.maxTransferSize), maxSingleFile: pick(dto?.maxSingleFile, fallback.maxSingleFile), retentionDays: fallback.retentionDays }
}

export async function fetchPublicCollection(linkId: string): Promise<PublicCollectionOutcome> {
  try {
    const res = await fetch(`${API_BASE}/public/collections/${linkId}`, { headers: { traceparent: getTraceParent() } })
    if (res.ok) {
      const dto = (await res.json()) as { title: string; description?: string | null; requireName?: unknown; requireEmail?: unknown; requireFiles?: unknown; status?: unknown; graceEndsAt?: unknown; collectorName?: unknown; dueAt?: unknown; full?: unknown; limits?: { maxTransferSize?: unknown; maxSingleFile?: unknown } }
      return { kind: 'found', title: dto.title, description: dto.description ?? null, fieldSetup: readFieldSetup(dto), limits: readLimits(dto.limits), pastDueUntil: pastDueUntil(dto.status, dto.graceEndsAt), closed: dto.status === 'closed', full: dto.full === true, collectorName: readCollectorName(dto.collectorName), dueAt: readDueAt(dto.dueAt), graceEndsAt: readDueAt(dto.graceEndsAt) }
    }
    if (res.status === 404) return { kind: 'notFound' }
    const problem = parseProblem(await res.json().catch(() => null))
    return { kind: 'error', correlationId: problem?.correlationId }
  } catch {
    return { kind: 'error' }
  }
}
