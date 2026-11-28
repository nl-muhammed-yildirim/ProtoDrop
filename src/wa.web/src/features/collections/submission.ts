import { API_BASE } from '../../core/config/apiBase'
import { parseProblem } from '../../core/api/errorMap'
import { toBrowserBlobUrl } from '../../core/blob/azuriteSas'
import { getTraceParent } from '../../core/traceparent'
import { stagedHandles, useUploadEngine } from '../../core/upload/UploadEngine'
import type { Draft } from '../../core/upload/UploadEngine'
import { buildFinalizePayload } from '../landing/finalize'
import type { FinalizeFileRow, MintedFile } from '../landing/finalize'

/**
 * US-026-01 (F-COL-002): the guest's submission to a collection — draft (TA-4.2 #28), upload through the shared UploadEngine,
 * finalize (TA-4.2 #29). Lives here, not in CollectPage, so the sequence is unit-testable. A guest needs no account, so no
 * request carries credentials (same posture as publicCollection.ts).
 */

const draftPath = (linkId: string): string => `${API_BASE}/public/collections/${linkId}/submissions/draft`
const finalizePath = (linkId: string, draftId: string): string => `${API_BASE}/public/collections/${linkId}/submissions/draft/${draftId}/finalize`

/** What the contributor typed; blank values are sent as null (the server normalizes again). */
export interface SubmissionFields { name: string; email: string }

/** The finalize body: the shared file rows plus the contributor fields. */
export interface SubmissionPayload { senderName: string | null; senderEmail: string | null; files: FinalizeFileRow[] }

export type SubmissionOutcome =
  | { kind: 'submitted'; collectorName: string }
  | { kind: 'tooLarge'; details?: string }
  | { kind: 'closed' }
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
  return { senderName: orNull(fields.name), senderEmail: orNull(fields.email), ...buildFinalizePayload(minted) }
}

/** Re-addresses each minted upload URL for the browser leg (local Azurite only; real Azure URLs pass through). */
async function reSign(draft: Draft): Promise<Draft> {
  const files = await Promise.all(draft.files.map(async (f) => ({ ...f, uploadUrl: await toBrowserBlobUrl(f.uploadUrl) })))
  return { ...draft, files }
}

/** Maps a non-2xx response to its outcome: 422 over the owner's limit, 403 closed, 404 gone, anything else a generic error. */
async function failureOutcome(res: Response): Promise<SubmissionOutcome> {
  const problem = parseProblem(await res.json().catch(() => null))
  if (res.status === 422) return { kind: 'tooLarge', details: problem?.details }
  if (res.status === 403) return { kind: 'closed' }
  if (res.status === 404) return { kind: 'notFound' }
  return { kind: 'error', correlationId: problem?.correlationId }
}

/**
 * Runs the whole submission for the files staged in the upload store: draft, upload (skipped when nothing is staged), finalize.
 * Resolves with an outcome and never rejects; a failed upload row leaves the store for the contributor to retry (T-001-08).
 */
export async function submitToCollection(linkId: string, fields: SubmissionFields): Promise<SubmissionOutcome> {
  try {
    const files = useUploadEngine.getState().files
    const rows = files.map((f) => ({ name: f.name, sizeBytes: f.size, contentType: stagedHandles.get(f.id)?.type || null }))
    const draftRes = await fetch(draftPath(linkId), {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ files: rows }),
    })
    if (!draftRes.ok) return await failureOutcome(draftRes)
    const draft = (await draftRes.json()) as Draft

    const minted: MintedFile[] = files.map((f, i) => ({ stagedId: f.id, name: f.name, sizeBytes: f.size, fileId: draft.files[i]?.fileId ?? '' }))
    if (files.length > 0) {
      await useUploadEngine.getState().start(await reSign(draft))
      // start() never rejects — per-file failures surface as 'failed' rows; finalize only when every file is done.
      if (!useUploadEngine.getState().files.every((f) => f.status === 'done')) return { kind: 'uploadIncomplete' }
    }

    const finRes = await fetch(finalizePath(linkId, draft.draftId), {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': submissionKey(draft.draftId), traceparent: getTraceParent() },
      body: JSON.stringify(buildSubmissionPayload(minted, fields)),
    })
    if (!finRes.ok) return await failureOutcome(finRes)
    const result = (await finRes.json()) as { collectorName?: string }
    return { kind: 'submitted', collectorName: result.collectorName ?? '' }
  } catch {
    return { kind: 'error' }
  }
}
