import { ACTIVE_TRANSFERS_EXCEEDED, parseProblem } from '../../core/api/errorMap'
import { toBrowserBlobUrl } from '../../core/blob/azuriteSas'
import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'
import { stagedHandles, useUploadEngine } from '../../core/upload/UploadEngine'
import type { Draft, StagedFile } from '../../core/upload/UploadEngine'
import { buildFinalizePayload, finalizeKey } from './finalize'
import type { FinalizeResult } from './finalizeState'

/**
 * Landing Send (TA-4.2 #1 and #2): draft, upload through the shared UploadEngine, finalize. The draft of an unfinished send is kept, so
 * the next Send continues it: its blobs exist only under that draft. Module state like the engine's rows, which outlive StagingList.
 */

// T-001-09 (Send wiring): base from VITE_WA_API_BASE (local default is cross-origin :8080; staging is same-origin /api/v1).
const DRAFT_ENDPOINT = `${API_BASE}/transfers/draft`

/** `stopped` = nothing to show beyond the rows themselves (busy, failed rows, refused draft). */
export type SendOutcome =
  | { kind: 'sent'; result: FinalizeResult }
  | { kind: 'activeLimit'; details?: string }
  | { kind: 'finalizeFailed' }
  | { kind: 'stopped' }

/** A draft that rows were uploaded to. `uncertain` = the rows of a finalize whose outcome is unknown: the server may replay exactly that transfer. */
interface KeptDraft { draftId: string; expiresAt: number; fileIds: Map<string, string>; uncertain: string | null }

let kept: KeptDraft | null = null
let running: ReadonlySet<string> | null = null // staged ids of the send in progress

const STOPPED: SendOutcome = { kind: 'stopped' }
const engine = () => useUploadEngine.getState()
const rowKey = (rows: StagedFile[]): string => rows.map((f) => f.id).join()
const allDone = (rows: StagedFile[]): boolean => rows.every((f) => f.status === 'done')
const anyUploading = (rows: StagedFile[]): boolean => rows.some((f) => f.status === 'uploading')

/** Sends the staged rows: continues the kept draft when it covers them, else mints one and uploads every row to it. Never rejects. */
export async function sendTransfer(): Promise<SendOutcome> {
  const rows = engine().files
  if (rows.length === 0 || rows.some((f) => running?.has(f.id))) return STOPPED // double click, or a Send after a remount
  const run = new Set(rows.map((f) => f.id))
  running = run
  try {
    let draft = reusable(rows)
    if (draft) {
      for (const f of rows) if (f.status === 'failed') await engine().retry(f.id) // same draft, resumes at the last block (FR-001-5)
    } else {
      draft = await uploadToNewDraft(run)
    }
    return draft ? await finalize(draft) : STOPPED
  } catch {
    return STOPPED // the draft request or its reply failed (network, unreadable body): nothing was requeued or started; start() and retry() never reject
  } finally {
    if (running === run) running = null
  }
}

/** The kept draft when it covers every row, could not replay a different selection, and (with bytes still to send) its SAS is alive. */
function reusable(rows: StagedFile[]): KeptDraft | null {
  const draft = kept
  if (draft === null || !rows.every((f) => draft.fileIds.has(f.id))) return null
  if (draft.uncertain !== null && draft.uncertain !== rowKey(rows)) return null
  return allDone(rows) || Date.now() < draft.expiresAt ? draft : null
}

async function uploadToNewDraft(run: ReadonlySet<string>): Promise<KeptDraft | null> {
  for (;;) {
    const rows = engine().files
    // A row in flight goes to its old draft: requeueing it would let that upload mark it done for the new one.
    if (!rows.some((f) => run.has(f.id)) || anyUploading(rows)) return null
    const asked = Date.now()
    const res = await fetch(DRAFT_ENDPOINT, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ files: rows.map((f) => ({ name: f.name, sizeBytes: f.size, contentType: stagedHandles.get(f.id)?.type || null })) }),
    })
    if (!res.ok) return null // 422 Problem+JSON (TRANSFER_SIZE_EXCEEDED): the limit message already explains it; keep minimal.
    const minted = (await res.json()) as Draft
    if (minted.files.length !== rows.length) return null
    const files = await Promise.all(minted.files.map(async (f) => ({ ...f, uploadUrl: await toBrowserBlobUrl(f.uploadUrl) })))
    const byRow = new Map(files.map((f, i) => [rows[i].id, f]))

    // From here to start() nothing awaits. The rows may have changed meanwhile and start() maps URLs by position: re-align them.
    const now = engine().files
    if (!now.some((f) => run.has(f.id)) || anyUploading(now)) return null // every row of this send is gone, or one is in flight
    if (!now.every((f) => byRow.has(f.id))) continue // a row was added: it needs a URL of its own
    if (now.some((f) => f.status !== 'queued')) engine().requeueAll() // a new draft needs every blob at its own paths
    const aligned = now.map((f) => byRow.get(f.id)!)
    const draft: KeptDraft = {
      draftId: minted.draftId,
      expiresAt: asked + minted.expiresInSec * 1000,
      fileIds: new Map(now.map((f, i) => [f.id, aligned[i].fileId])),
      uncertain: null,
    }
    kept = draft
    await engine().start({ ...minted, files: aligned })
    return draft
  }
}

/** Finalizes the draft with the rows staged now (a subset is valid), only when each of them is done under it. */
async function finalize(draft: KeptDraft): Promise<SendOutcome> {
  const rows = engine().files
  if (rows.length === 0 || !allDone(rows) || !rows.every((f) => draft.fileIds.has(f.id))) return STOPPED
  const forget = (): void => { if (kept === draft) kept = null }
  let res: Response
  try {
    res = await fetch(`${DRAFT_ENDPOINT}/${draft.draftId}/finalize`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': finalizeKey(draft.draftId), traceparent: getTraceParent() },
      body: JSON.stringify(buildFinalizePayload(rows.map((f) => ({ stagedId: f.id, name: f.name, sizeBytes: f.size, fileId: draft.fileIds.get(f.id)! })))),
    })
  } catch {
    draft.uncertain = rowKey(rows) // it may have been committed: the same rows replay it (EC-002-1)
    return { kind: 'finalizeFailed' }
  }
  let body: unknown = null
  let unreadable = false
  try { body = await res.json() } catch { unreadable = true }
  if (res.ok && unreadable) { // committed on the server, reply lost: like a rejected fetch, the same rows replay it
    draft.uncertain = rowKey(rows)
    return { kind: 'finalizeFailed' }
  }
  if (res.ok) {
    forget()
    const result = body as Partial<FinalizeResult> | null
    return result?.id && result.linkId ? { kind: 'sent', result: result as FinalizeResult } : { kind: 'finalizeFailed' }
  }
  const problem = parseProblem(body)
  if (problem?.code === ACTIVE_TRANSFERS_EXCEEDED) return { kind: 'activeLimit', details: problem.details } // FR-020-6; nothing was copied, the draft stays usable
  const limit = [409, 429, 507].includes(res.status) // account or rate limit: nothing was copied, the draft stays usable
  const server = res.status >= 500 || res.status === 408
  if (server && !limit) draft.uncertain = rowKey(rows)
  // A permanent 4xx cannot succeed on this draft, and past the SAS lifetime a server error may mean the staging blobs are gone.
  if (!limit && (!server || Date.now() >= draft.expiresAt)) forget()
  return { kind: 'finalizeFailed' }
}
