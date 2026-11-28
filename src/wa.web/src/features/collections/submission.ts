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
  | { kind: 'invalidField'; field: 'name' | 'email'; details?: string }
  | { kind: 'closed' }
  | { kind: 'notFound' }
  | { kind: 'uploadIncomplete' }
  | { kind: 'error'; correlationId?: string }

/** The draft of a submission whose upload or finalize did not finish, kept so a re-send continues it instead of minting a second draft (Retry uploads to the first draft's URLs). */
interface PendingDraft { linkId: string; draftId: string; stagedIds: string[]; minted: MintedFile[] }

let pending: PendingDraft | null = null

/** Forgets the kept draft (page mount/unmount, Send something else). */
export function resetPendingSubmission(): void {
  pending = null
}

/** EC-002-1 precedent (finalize.ts): derived from the draft id, so a retried finalize replays instead of creating a second entry. */
export function submissionKey(draftId: string): string {
  return `submission-${draftId}`
}

/** The finalize body for the minted files and the typed fields (trimmed; blank -> null). */
export function buildSubmissionPayload(minted: MintedFile[], fields: SubmissionFields): SubmissionPayload {
  const orNull = (v: string): string | null => (v.trim() === '' ? null : v.trim())
  return { senderName: orNull(fields.name), senderEmail: orNull(fields.email)?.toLowerCase() ?? null, ...buildFinalizePayload(minted) }
}

/** Re-addresses each minted upload URL for the browser leg (local Azurite only; real Azure URLs pass through). */
async function reSign(draft: Draft): Promise<Draft> {
  const files = await Promise.all(draft.files.map(async (f) => ({ ...f, uploadUrl: await toBrowserBlobUrl(f.uploadUrl) })))
  return { ...draft, files }
}

/** Maps a non-2xx response to its outcome: 422 over the owner's limit, 403 closed, 404 gone, anything else a generic error. */
async function failureOutcome(res: Response): Promise<SubmissionOutcome> {
  const body: unknown = await res.json().catch(() => null)
  const problem = parseProblem(body)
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

/**
 * Runs the whole submission for the files staged in the upload store: draft, upload (skipped when nothing is staged), finalize.
 * Resolves with an outcome and never rejects; a failed upload row leaves the store for the contributor to retry (T-001-08).
 */
export async function submitToCollection(linkId: string, fields: SubmissionFields): Promise<SubmissionOutcome> {
  try {
    const files = useUploadEngine.getState().files
    const kept = pending !== null && pending.linkId === linkId ? pending : null
    let draftId: string
    let minted: MintedFile[]
    if (kept !== null && files.every((f) => kept.stagedIds.includes(f.id))) {
      // The staged files are those of the unfinished attempt or a subset of them (rows removed since): they were uploaded or retried
      // against that draft, so finalize it with the rows still staged once every one is done. The draft is stateless, a subset is valid.
      draftId = kept.draftId
      minted = files.map((f) => kept.minted.find((m) => m.stagedId === f.id)!)
      if (!files.every((f) => f.status === 'done')) return { kind: 'uploadIncomplete' }
    } else {
      pending = null
      // A new draft needs every blob at its own staging paths: rows uploaded (or half uploaded) for the old draft would never get there.
      if (kept !== null) useUploadEngine.getState().requeueAll()
      const rows = files.map((f) => ({ name: f.name, sizeBytes: f.size, contentType: stagedHandles.get(f.id)?.type || null }))
      const draftRes = await fetch(draftPath(linkId), {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
        body: JSON.stringify({ files: rows }),
      })
      if (!draftRes.ok) return await failureOutcome(draftRes)
      const draft = (await draftRes.json()) as Draft
      draftId = draft.draftId
      minted = files.map((f, i) => ({ stagedId: f.id, name: f.name, sizeBytes: f.size, fileId: draft.files[i]?.fileId ?? '' }))
      pending = { linkId, draftId, stagedIds: files.map((f) => f.id), minted }
      if (files.length > 0) {
        await useUploadEngine.getState().start(await reSign(draft))
        // start() never rejects — per-file failures surface as 'failed' rows; finalize only when every file is done.
        if (!useUploadEngine.getState().files.every((f) => f.status === 'done')) return { kind: 'uploadIncomplete' }
      }
    }

    const finRes = await fetch(finalizePath(linkId, draftId), {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': submissionKey(draftId), traceparent: getTraceParent() },
      body: JSON.stringify(buildSubmissionPayload(minted, fields)),
    })
    if (!finRes.ok) {
      const failure = await failureOutcome(finRes)
      // The draft cannot succeed any more (limit, closed, gone, or a permanent 4xx); only a transient failure keeps it for a retry.
      const transient = finRes.status >= 500 || [408, 409, 429].includes(finRes.status)
      // A refused sender field copied no blob, so the corrected re-send finalizes the same draft without uploading again.
      if (!transient && failure.kind !== 'invalidField') pending = null
      return failure
    }
    pending = null
    const result = (await finRes.json()) as { collectorName?: string }
    return { kind: 'submitted', collectorName: result.collectorName ?? '' }
  } catch {
    return { kind: 'error' }
  }
}
