import { ACTIVE_TRANSFERS_EXCEEDED, parseProblem } from '../../core/api/errorMap'
import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'
import { finalizeKey } from './finalize'

/**
 * T-064-05-02 (spec 5.2 S-17..S-21, 5.6): endpoint 2 of TA-4.2 — finalize a draft — as one call with one outcome type.
 * Never rejects. "unknown" = the request may have been committed (lost, unreadable 2xx, 5xx/408 without a Problem body):
 * the caller repeats the same key and body. No answer drops a draft by itself (#862 is closed by this story): only the sender does.
 */

/** Finalize response wire shape (id in 'n'-form, status "Draft"). */
export interface FinalizeResult {
  id: string
  linkId: string
  status: string
  expiresAt: string
  totalBytes: number
  files: Array<{ id: string; name: string }>
}

export type FinalizeOutcome =
  | { kind: 'made'; id: string; linkId: string }
  | { kind: 'activeLimit'; details?: string }
  | { kind: 'storageLimit' }
  | { kind: 'rate' }
  | { kind: 'refused'; details?: string }
  | { kind: 'serverError'; details?: string }
  | { kind: 'unknown'; details?: string }

const DRAFT_ENDPOINT = `${API_BASE}/transfers/draft`

/** Posts the finalize body of a draft with its fixed key `finalize-{draftId}`. */
export async function postFinalize(draftId: string, body: string): Promise<FinalizeOutcome> {
  let res: Response
  try {
    res = await fetch(`${DRAFT_ENDPOINT}/${draftId}/finalize`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': finalizeKey(draftId), traceparent: getTraceParent() },
      body,
    })
  } catch {
    return { kind: 'unknown' } // the request may have been committed (EC-002-1): the same key replays it
  }
  let json: unknown = null
  let unreadable = false
  try { json = await res.json() } catch { unreadable = true }

  if (res.ok) {
    if (unreadable) return { kind: 'unknown' } // committed on the server, reply lost
    const r = json as Partial<FinalizeResult> | null
    return r?.id && r.linkId ? { kind: 'made', id: r.id, linkId: r.linkId } : { kind: 'refused' }
  }

  const problem = parseProblem(json)
  if (problem?.code === ACTIVE_TRANSFERS_EXCEEDED) return { kind: 'activeLimit', details: problem.details }
  if (res.status === 507) return { kind: 'storageLimit' }
  if (res.status === 429) return { kind: 'rate' }
  const server = res.status >= 500 || res.status === 408
  if (problem === null) return server ? { kind: 'unknown' } : { kind: 'rate' } // a gateway spoke for the API (5xx/408), or a block without a body
  if (res.status >= 500) return { kind: 'serverError', details: problem.details }
  if (res.status === 408) return { kind: 'unknown', details: problem.details }
  return { kind: 'refused', details: problem.details }
}
