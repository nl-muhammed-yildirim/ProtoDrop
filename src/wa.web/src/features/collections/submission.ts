import { API_BASE } from '../../core/config/apiBase'
import { parseProblem } from '../../core/api/errorMap'
import { toBrowserBlobUrl } from '../../core/blob/azuriteSas'
import { getTraceParent } from '../../core/traceparent'
import { stagedHandles, useUploadEngine } from '../../core/upload/UploadEngine'
import type { Draft, StagedFile } from '../../core/upload/UploadEngine'
import { readCollectorName } from './collectorName'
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
  | { kind: 'submitted'; collectorName: string | null }
  | { kind: 'tooLarge'; details?: string }
  | { kind: 'invalidField'; field: 'name' | 'email'; details?: string }
  | { kind: 'closed' }
  | { kind: 'full' }
  | { kind: 'storageFull' }
  | { kind: 'notFound' }
  | { kind: 'uploadIncomplete' }
  | { kind: 'error'; correlationId?: string }

/**
 * The draft of a submission that did not finish, kept so the next Send continues it: its blobs exist only under that draft. `fileIds` maps
 * staged id to fileId. `uncertain` = the body of a finalize whose outcome is unknown: the server may replay exactly that submission.
 */
interface PendingDraft { linkId: string; draftId: string; expiresAt: number; fileIds: Map<string, string>; uncertain: string | null }

let pending: PendingDraft | null = null
let running: ReadonlySet<string> | null = null // staged ids at the Send in progress; null = none, or its page is gone

/** Forgets the kept draft and cuts off a Send in progress (page mount/unmount, Send something else). */
export function resetPendingSubmission(): void {
  pending = null
  running = null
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

const INCOMPLETE: SubmissionOutcome = { kind: 'uploadIncomplete' }
const engine = () => useUploadEngine.getState()
const anyUploading = (rows: StagedFile[]): boolean => rows.some((f) => f.status === 'uploading')
const bodyOf = (draft: PendingDraft, rows: StagedFile[], fields: SubmissionFields): string =>
  JSON.stringify(buildSubmissionPayload(rows.map((f) => ({ stagedId: f.id, name: f.name, sizeBytes: f.size, fileId: draft.fileIds.get(f.id)! })), fields))

/**
 * Runs the whole submission for the files staged in the upload store: continues the kept draft when it can, else draft and upload (skipped
 * when nothing is staged); then finalize. Resolves with an outcome and never rejects; a failed upload row leaves the store for the contributor
 * to retry (T-001-08). A second Send while one runs, and a Send whose page is gone, end in the silent uploadIncomplete.
 */
export async function submitToCollection(linkId: string, fields: SubmissionFields): Promise<SubmissionOutcome> {
  if (running !== null) return INCOMPLETE
  const run: ReadonlySet<string> = new Set(engine().files.map((f) => f.id))
  running = run
  let outcome: SubmissionOutcome
  try {
    const draft = reusable(linkId, fields) ?? await uploadToNewDraft(linkId, run)
    outcome = 'kind' in draft ? draft : await finalize(draft, fields, run)
  } catch {
    outcome = { kind: 'error' } // the draft request or its reply failed: no row was touched
  }
  if (running !== run) return INCOMPLETE
  running = null
  return outcome
}

/** The kept draft when it covers every row (a subset is valid), could not replay a different submission, and (with bytes still to send) its SAS is alive. */
function reusable(linkId: string, fields: SubmissionFields): PendingDraft | null {
  const draft = pending
  const rows = engine().files
  if (draft === null || draft.linkId !== linkId || !rows.every((f) => draft.fileIds.has(f.id))) return null
  if (draft.uncertain !== null && draft.uncertain !== bodyOf(draft, rows, fields)) return null
  return rows.every((f) => f.status === 'done') || Date.now() < draft.expiresAt ? draft : null
}

/** Mints a draft and uploads every row to it. Resolves to the draft, or to the outcome that ends this Send. */
async function uploadToNewDraft(linkId: string, run: ReadonlySet<string>): Promise<PendingDraft | SubmissionOutcome> {
  for (;;) {
    const rows = engine().files
    if (anyUploading(rows)) return INCOMPLETE // in flight to its old draft: requeueing it would let that upload mark it done for the new one
    const asked = Date.now()
    const res = await fetch(draftPath(linkId), {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ files: rows.map((f) => ({ name: f.name, sizeBytes: f.size, contentType: stagedHandles.get(f.id)?.type || null })) }),
    })
    if (!res.ok) return failureOutcome(res, await res.json().catch(() => null))
    const minted = (await res.json()) as Draft
    if (minted.files.length !== rows.length) return { kind: 'error' }
    const files = await Promise.all(minted.files.map(async (f) => ({ ...f, uploadUrl: await toBrowserBlobUrl(f.uploadUrl) }))) // re-signed for local Azurite only
    const byRow = new Map(files.map((f, i) => [rows[i].id, f]))

    // From here to start() nothing awaits. The page or its rows may have changed meanwhile and start() maps URLs by position: re-align them.
    const now = engine().files
    if (running !== run || anyUploading(now)) return INCOMPLETE
    if (run.size > 0 && !now.some((f) => run.has(f.id))) return INCOMPLETE // every file of this Send was removed: that is not an empty submission
    if (!now.every((f) => byRow.has(f.id))) continue // a row was added: it needs a URL of its own
    if (now.some((f) => f.status !== 'queued')) engine().requeueAll() // a new draft needs every blob at its own paths
    const aligned = now.map((f) => byRow.get(f.id)!)
    const draft: PendingDraft = {
      linkId,
      draftId: minted.draftId,
      expiresAt: asked + minted.expiresInSec * 1000,
      fileIds: new Map(now.map((f, i) => [f.id, aligned[i].fileId])),
      uncertain: null,
    }
    pending = draft
    if (now.length > 0) await engine().start({ ...minted, files: aligned }) // never rejects: per-file failures surface as 'failed' rows
    return draft
  }
}

/** Finalizes the draft with the rows staged now, only when each of them is done under it. */
async function finalize(draft: PendingDraft, fields: SubmissionFields, run: ReadonlySet<string>): Promise<SubmissionOutcome> {
  const rows = engine().files
  if (running !== run || (rows.length === 0 && run.size > 0)) return INCOMPLETE // left, or every file removed, during the upload
  if (!rows.every((f) => f.status === 'done')) return INCOMPLETE // failed, or added during the upload
  const sent = bodyOf(draft, rows, fields)
  let res: Response
  let body: unknown
  try {
    res = await fetch(finalizePath(draft.linkId, draft.draftId), {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': submissionKey(draft.draftId), traceparent: getTraceParent() },
      body: sent,
    })
    body = await res.json().catch((e: unknown) => { if (res.ok) throw e; return null })
  } catch {
    draft.uncertain = sent // it may have been committed (request or reply lost): the same submission replays it (EC-002-1)
    return { kind: 'error' }
  }
  const forget = (): void => { if (pending === draft) pending = null }
  if (res.ok) {
    forget()
    return { kind: 'submitted', collectorName: readCollectorName((body as { collectorName?: unknown } | null)?.collectorName) }
  }
  const failure = failureOutcome(res, body)
  const server = res.status >= 500 || res.status === 408
  // A problem body is our API: it stores only 2xx answers, so there is nothing to replay. Without one a gateway answered for it.
  if (server && parseProblem(body) === null) draft.uncertain = sent
  // 409, 429 and a refused sender field copied no blob: the next Send finalizes the same draft without uploading again. Any other 4xx
  // cannot succeed on this draft. Only our own problem 5xx past the SAS lifetime drops it (the staging blobs may be gone); an unknown
  // outcome always keeps it, so the same submission replays.
  const keep = server ? parseProblem(body) === null || Date.now() < draft.expiresAt : ([409, 429].includes(res.status) && failure.kind !== 'full') || failure.kind === 'invalidField'
  if (!keep) forget()
  return failure
}
