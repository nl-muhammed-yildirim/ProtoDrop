import { API_BASE } from '../../core/config/apiBase'
import { parseProblem } from '../../core/api/errorMap'
import { readCollectorName } from './collectorName'
import { createDraftSender } from '../landing/draftSubmission'
import { buildFinalizePayload } from '../landing/finalize'
import type { FinalizeFileRow, MintedFile } from '../landing/finalize'

/**
 * US-026-01 (F-COL-002): the guest's submission to a collection — draft (TA-4.2 #28), upload through the shared UploadEngine,
 * finalize (TA-4.2 #29). The sequence itself is draftSubmission.ts; this file says where it goes and what the answers mean. A guest needs no account, so no
 * request carries credentials (same posture as publicCollection.ts).
 */

const draftPath = (linkId: string): string => `${API_BASE}/public/collections/${linkId}/submissions/draft`
const finalizePath = (linkId: string, draftId: string): string => `${API_BASE}/public/collections/${linkId}/submissions/draft/${draftId}/finalize`

/** What the contributor typed; blank values are sent as null (the server normalizes again). */
export interface SubmissionFields { name: string; email: string }

/** The finalize body: the shared file rows plus the contributor fields. */
export interface SubmissionPayload { senderName: string | null; senderEmail: string | null; files: FinalizeFileRow[] }

export type SubmissionOutcome =
  | { kind: 'submitted'; collectorName: string | null }
  | { kind: 'tooLarge'; details?: string }
  | { kind: 'invalidField'; field: 'name' | 'email'; details?: string }
  | { kind: 'closed' }
  | { kind: 'full' }
  | { kind: 'storageFull' }
  | { kind: 'notFound' }
  | { kind: 'uploadIncomplete' }
  | { kind: 'error'; correlationId?: string }

/** EC-002-1 precedent (finalize.ts): derived from the draft id, so a retried finalize replays instead of creating a second entry. */
export function submissionKey(draftId: string): string {
  return `submission-${draftId}`
}

/** The finalize body for the minted files and the typed fields (trimmed; blank -> null). */
export function buildSubmissionPayload(minted: MintedFile[], fields: SubmissionFields): SubmissionPayload {
  const orNull = (v: string): string | null => (v.trim() === '' ? null : v.trim())
  return { senderName: orNull(fields.name), senderEmail: orNull(fields.email)?.toLowerCase() ?? null, ...buildFinalizePayload(minted) }
}

/** Maps a non-2xx response to its outcome: 422 over the owner's limit, 507 the owner's storage is full, 403 closed, 404 gone, anything else a generic error. */
function failureOutcome(res: Response, body: unknown): SubmissionOutcome {
  const problem = parseProblem(body)
  if (problem?.code === 'COLLECTION_FULL') return { kind: 'full' } // D-37: told apart from the finalize IDEMPOTENCY_CONFLICT 409 by its code
  if (problem?.code === 'STORAGE_QUOTA_EXCEEDED') return { kind: 'storageFull' } // D-37: the owner's storage is full; the server text carries no numbers
  if (res.status === 400) { // US-026-02: a refused sender field keeps the page on the form, under that field
    const first = (body as { errors?: { field?: unknown; message?: unknown }[] } | null)?.errors?.[0]
    const details = typeof first?.message === 'string' ? first.message : problem?.details
    if (first?.field === 'senderName') return { kind: 'invalidField', field: 'name', details }
    if (first?.field === 'senderEmail') return { kind: 'invalidField', field: 'email', details }
  }
  if (res.status === 422) return { kind: 'tooLarge', details: problem?.details }
  if (res.status === 403) return { kind: 'closed' }
  if (res.status === 404) return { kind: 'notFound' }
  return { kind: 'error', correlationId: problem?.correlationId }
}

const sender = createDraftSender<string, SubmissionFields, SubmissionOutcome>({
  scopeKey: (linkId) => linkId,
  draftUrl: draftPath,
  finalizeUrl: finalizePath,
  finalizeBody: buildSubmissionPayload,
  idempotencyKey: submissionKey,
  success: (body) => ({ kind: 'submitted', collectorName: readCollectorName((body as { collectorName?: unknown } | null)?.collectorName) }),
  failure: failureOutcome,
  // 409, 429 and a refused sender field copied no blob. A full collection (D-37) cannot take this draft.
  keepDraft: (res, failure) => ([409, 429].includes(res.status) && failure.kind !== 'full') || failure.kind === 'invalidField',
  incomplete: { kind: 'uploadIncomplete' },
  error: { kind: 'error' },
})

/** Forgets the kept draft and cuts off a Send in progress (page mount/unmount, Send something else). */
export const resetPendingSubmission = sender.reset

/** Sends the staged files and typed fields to the collection (see createDraftSender); resolves with an outcome and never rejects. */
export const submitToCollection = sender.send
