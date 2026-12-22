import { parseProblem } from '../../core/api/errorMap'
import { toBrowserBlobUrl } from '../../core/blob/azuriteSas'
import { getTraceParent } from '../../core/traceparent'
import { stagedHandles, useUploadEngine } from '../../core/upload/UploadEngine'
import type { Draft, StagedFile } from '../../core/upload/UploadEngine'
import type { MintedFile } from './finalize'

/**
 * The draft -> upload -> finalize sequence behind a "Send" that runs through the shared UploadEngine: a collection submission
 * (US-026-01) and an album contribution (US-036-01). A target describes the endpoints and the outcomes; the retry rules live here.
 */
/** A row of a new draft after its upload ran: the staged row, the minted fileId and the raw minted JSON of the file (it may carry extra slots). */
export interface UploadedRow {
  stagedId: string
  fileId: string
  minted: unknown
  /** True when the file reached its blob; a hook skips the rest. */
  done: boolean
}

export interface DraftTarget<TScope, TFields, TOutcome extends { kind: string }> {
  /** Identifies what is being sent to; a kept draft is only continued for the same key. */
  scopeKey: (scope: TScope) => string
  draftUrl: (scope: TScope) => string
  finalizeUrl: (scope: TScope, draftId: string) => string
  /** Left out = the fetch default (no credentials cross-origin). */
  credentials?: (scope: TScope) => RequestCredentials
  /** Extra draft body fields next to `files`. */
  draftExtras?: (scope: TScope) => Record<string, unknown>
  /** `extra` is what `afterUpload` resolved to for this draft (undefined without the hook). */
  finalizeBody: (minted: MintedFile[], fields: TFields, scope: TScope, extra?: unknown) => object
  /**
   * Runs once per new draft after its files were uploaded (US-036-02: the album thumbnails). It must never reject. Its result is kept on the
   * draft and handed to `finalizeBody`, so a replayed finalize carries a byte-identical body (EC-002-1).
   */
  afterUpload?: (rows: UploadedRow[], minted: unknown) => Promise<unknown>
  /** Derived from the draft id, so a retried finalize replays instead of creating a second entry (EC-002-1). */
  idempotencyKey: (draftId: string) => string
  success: (body: unknown) => TOutcome
  /** Maps a non-2xx response of the draft or the finalize. */
  failure: (res: Response, body: unknown) => TOutcome
  /** Whether a refused finalize (a 4xx) leaves the draft usable for the next Send. */
  keepDraft: (res: Response, failure: TOutcome) => boolean
  /** The silent outcome: nothing to show, a failed row already offers Retry. */
  incomplete: TOutcome
  error: TOutcome
}

export interface DraftSender<TScope, TFields, TOutcome> {
  send: (scope: TScope, fields: TFields) => Promise<TOutcome>
  /** Forgets the kept draft and cuts off a Send in progress (page mount/unmount, Send something else). */
  reset: () => void
}

export function createDraftSender<TScope, TFields, TOutcome extends { kind: string }>(
  target: DraftTarget<TScope, TFields, TOutcome>,
): DraftSender<TScope, TFields, TOutcome> {
  /**
   * The draft of a Send that did not finish, kept so the next Send continues it: its blobs exist only under that draft. `fileIds` maps
   * staged id to fileId. `uncertain` = the body of a finalize whose outcome is unknown: the server may replay exactly that submission.
   */
  interface PendingDraft { scope: TScope; draftId: string; expiresAt: number; fileIds: Map<string, string>; uncertain: string | null; extra: unknown }

  let pending: PendingDraft | null = null
  let running: ReadonlySet<string> | null = null // staged ids at the Send in progress; null = none, or its page is gone

  const engine = () => useUploadEngine.getState()
  const anyUploading = (rows: StagedFile[]): boolean => rows.some((f) => f.status === 'uploading')
  const credentialsOf = (scope: TScope): { credentials?: RequestCredentials } =>
    target.credentials ? { credentials: target.credentials(scope) } : {}
  const bodyOf = (draft: PendingDraft, rows: StagedFile[], fields: TFields): string =>
    JSON.stringify(target.finalizeBody(rows.map((f) => ({ stagedId: f.id, name: f.name, sizeBytes: f.size, fileId: draft.fileIds.get(f.id)! })), fields, draft.scope, draft.extra))

  /**
   * Runs the whole Send for the files staged in the upload store: continues the kept draft when it can, else draft and upload (skipped
   * when nothing is staged); then finalize. Resolves with an outcome and never rejects; a failed upload row leaves the store to be
   * retried (T-001-08). A second Send while one runs, and a Send whose page is gone, end in the silent incomplete outcome.
   */
  async function send(scope: TScope, fields: TFields): Promise<TOutcome> {
    if (running !== null) return target.incomplete
    const run: ReadonlySet<string> = new Set(engine().files.map((f) => f.id))
    running = run
    let outcome: TOutcome
    try {
      const draft = reusable(scope, fields) ?? await uploadToNewDraft(scope, run)
      outcome = 'kind' in draft ? draft : await finalize(draft, fields, run)
    } catch {
      outcome = target.error // the draft request or its reply failed: no row was touched
    }
    if (running !== run) return target.incomplete
    running = null
    return outcome
  }

  /** The kept draft when it covers every row (a subset is valid), could not replay a different submission, and (with bytes still to send) its SAS is alive. */
  function reusable(scope: TScope, fields: TFields): PendingDraft | null {
    const draft = pending
    const rows = engine().files
    if (draft === null || target.scopeKey(draft.scope) !== target.scopeKey(scope) || !rows.every((f) => draft.fileIds.has(f.id))) return null
    if (draft.uncertain !== null && draft.uncertain !== bodyOf(draft, rows, fields)) return null
    return rows.every((f) => f.status === 'done') || Date.now() < draft.expiresAt ? draft : null
  }

  /** Mints a draft and uploads every row to it. Resolves to the draft, or to the outcome that ends this Send. */
  async function uploadToNewDraft(scope: TScope, run: ReadonlySet<string>): Promise<PendingDraft | TOutcome> {
    for (;;) {
      const rows = engine().files
      if (anyUploading(rows)) return target.incomplete // in flight to its old draft: requeueing it would let that upload mark it done for the new one
      const asked = Date.now()
      const res = await fetch(target.draftUrl(scope), {
        method: 'POST',
        ...credentialsOf(scope),
        headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
        body: JSON.stringify({ ...target.draftExtras?.(scope), files: rows.map((f) => ({ name: f.name, sizeBytes: f.size, contentType: stagedHandles.get(f.id)?.type || null })) }),
      })
      if (!res.ok) return target.failure(res, await res.json().catch(() => null))
      const minted = (await res.json()) as Draft
      if (minted.files.length !== rows.length) return target.error
      const files = await Promise.all(minted.files.map(async (f) => ({ ...f, uploadUrl: await toBrowserBlobUrl(f.uploadUrl) }))) // re-signed for local Azurite only
      const byRow = new Map(files.map((f, i) => [rows[i].id, f]))

      // From here to start() nothing awaits. The page or its rows may have changed meanwhile and start() maps URLs by position: re-align them.
      const now = engine().files
      if (running !== run || anyUploading(now)) return target.incomplete
      if (run.size > 0 && !now.some((f) => run.has(f.id))) return target.incomplete // every file of this Send was removed: that is not an empty submission
      if (!now.every((f) => byRow.has(f.id))) continue // a row was added: it needs a URL of its own
      if (now.some((f) => f.status !== 'queued')) engine().requeueAll() // a new draft needs every blob at its own paths
      const aligned = now.map((f) => byRow.get(f.id)!)
      const draft: PendingDraft = {
        scope,
        draftId: minted.draftId,
        expiresAt: asked + minted.expiresInSec * 1000,
        fileIds: new Map(now.map((f, i) => [f.id, aligned[i].fileId])),
        uncertain: null,
        extra: undefined,
      }
      pending = draft
      if (now.length > 0) await engine().start({ ...minted, files: aligned }) // never rejects: per-file failures surface as 'failed' rows
      if (target.afterUpload && now.length > 0) {
        const status = new Map(engine().files.map((f) => [f.id, f.status]))
        draft.extra = await target.afterUpload(
          now.map((f, i) => ({ stagedId: f.id, fileId: aligned[i].fileId, minted: aligned[i] as unknown, done: status.get(f.id) === 'done' })),
          minted as unknown,
        )
      }
      return draft
    }
  }

  /** Finalizes the draft with the rows staged now, only when each of them is done under it. */
  async function finalize(draft: PendingDraft, fields: TFields, run: ReadonlySet<string>): Promise<TOutcome> {
    const rows = engine().files
    if (running !== run || (rows.length === 0 && run.size > 0)) return target.incomplete // left, or every file removed, during the upload
    if (!rows.every((f) => f.status === 'done')) return target.incomplete // failed, or added during the upload
    const sent = bodyOf(draft, rows, fields)
    let res: Response
    let body: unknown
    try {
      res = await fetch(target.finalizeUrl(draft.scope, draft.draftId), {
        method: 'POST',
        ...credentialsOf(draft.scope),
        headers: { 'Content-Type': 'application/json', 'Idempotency-Key': target.idempotencyKey(draft.draftId), traceparent: getTraceParent() },
        body: sent,
      })
      body = await res.json().catch((e: unknown) => { if (res.ok) throw e; return null })
    } catch {
      draft.uncertain = sent // it may have been committed (request or reply lost): the same submission replays it (EC-002-1)
      return target.error
    }
    const forget = (): void => { if (pending === draft) pending = null }
    if (res.ok) {
      forget()
      return target.success(body)
    }
    const failure = target.failure(res, body)
    const server = res.status >= 500 || res.status === 408
    // A problem body is our API: it stores only 2xx answers, so there is nothing to replay. Without one a gateway answered for it.
    if (server && parseProblem(body) === null) draft.uncertain = sent
    // A refusal the target can recover from copied no blob: the next Send finalizes the same draft without uploading again. Any other 4xx
    // cannot succeed on this draft. Only our own problem 5xx past the SAS lifetime drops it (the staging blobs may be gone); an unknown
    // outcome always keeps it, so the same submission replays.
    const keep = server ? parseProblem(body) === null || Date.now() < draft.expiresAt : target.keepDraft(res, failure)
    if (!keep) forget()
    return failure
  }

  return {
    send,
    reset: () => {
      pending = null
      running = null
    },
  }
}
