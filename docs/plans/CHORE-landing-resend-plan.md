# CHORE-landing-resend plan — a second Send continues the kept draft

## 1. Goal

After a Send that ended in a failed row or a failed finalize, the landing page's next Send finalizes the draft that holds the blobs, without uploading again; a new draft is minted only when necessary and then every row is uploaded to it (FR-001-6, EC-002-1, TA-7.1). **Exit check:** 36 of the 37 new tests fail on f02c24f (the other is a guard) and all pass after; wa.web gate green; the orchestrator's live probe of the six paths ends in a link.

Root cause: `src/wa.web/src/features/landing/StagingList.tsx:116` mints a draft on every Send, while start() uploads only `queued` rows (`src/wa.web/src/core/upload/UploadEngine.ts:205`). Done rows have no blob under draft 2, so the server copy throws and finalize answers 500.

## 2. Design & Decisions

- **D1 Extract** the sequence to sendTransfer.ts beside StagingList (TA-8.2), modelled on `src/wa.web/src/features/collections/submission.ts`. One export, `sendTransfer()`, resolves to an outcome and never rejects; StagingList only maps outcomes to state. The engine is not edited (PR 854 owns it); all 37 tests also pass on PR 854's engine.
- **D2 The kept draft is module state**, like the engine's rows: both survive a remount. It maps staged id to fileId. Row ids are UUIDs, so any reset (Send again, collection page) invalidates it by itself: a draft is reused only if it covers **every** current row. No reset hook, nothing to call from other features.
- **D3 Reuse or mint.** Reuse when the draft covers all rows (a subset is valid: the draft is stateless server-side) and D6/D7 do not forbid it. Otherwise mint, and if **any** row is not queued call `requeueAll()`. This is the robust rule: a done row with no draft is uploaded, never finalized as is. The requeue happens only after the new draft's 201, so a refused or failed draft POST leaves the kept draft usable (add file -> 422 -> remove it -> Send).
- **D4 Rows uploading via Retry:** no new draft is minted or applied while a row uploads (requeueing a live upload would let it mark the row done for the wrong draft). Send does nothing; the row's progress shows why. With a kept draft, Send runs `retry()` on each failed row in turn, on the same draft, then finalizes if all are done. Reason: a silent Send would be a dead button, and a message would need a new i18n key. If rows still fail, they show the usual Retry.
- **D5 Payload = rows staged at finalize time**, each done and covered by the draft; none left means no finalize. So a row removed during upload is not sent (today it is, or it breaks finalize), and an engine reset during upload finalizes nothing. Between draft POST and start(), a removed row shifted every later URL (start() maps by position): the list is re-aligned. A row added in that gap has no URL and would be stuck uploading: mint again for all rows, but only while a row of the clicked selection is still staged. A row added during the upload stays queued and blocks finalize as today; the next Send mints.
- **D6 Which failures keep the draft.** Server facts: the middleware stores only 2xx (`src/wa.api/Middleware/IdempotencyMiddleware.cs:83`), so a retry after any 4xx/5xx runs again; the handler has no draft row and no owner binding (`src/wa.application/UseCases/Transfers/FinalizeTransferHandler.cs:60`), so a subset is accepted, and after a sign-in or sign-out the retry runs under the current session (limits apply then; guests skip them). A key that **was** committed replays the original transfer whatever the body says.

| Finalize answer | Draft | Shown |
|---|---|---|
| 409 ACTIVE_TRANSFERS_EXCEEDED | keep (checked before any copy) | paywall, as today |
| other 409, 429, 507 STORAGE_QUOTA_EXCEEDED | keep (nothing copied) | Try again |
| other 5xx, 408, fetch rejection | keep, outcome **uncertain** | Try again |
| any other 4xx (400 size mismatch, 401, 403, 404, 422) | drop: Try again mints and uploads | Try again |
| 2xx without id + linkId | drop | Try again |

  Uncertain: reuse is then allowed only for exactly the same rows, else a removed file could come back through the replay; a different selection mints a new draft.
- **D6a Not trapped:** the finalize-error state now also renders StagingRows, so a file the server refuses can be removed (existing component, no new key or style). Removing the last row clears the error (unmount effect), or it would greet the next file.
- **D7 Expiry.** expiresAt = time before the draft POST + expiresInSec. It limits the SAS, not finalize; staging blobs live about 24 h (TA-3.5). Expired with a row not done: mint and requeue all (its Retry could only fail). Expired with all rows done: try the finalize (no bytes to send); an uncertain 5xx/408 then drops the draft, so the next Send uploads again. No new constant.
- **D8 Network down on the draft POST:** no unhandled rejection; rows untouched, Send usable; silent like the existing refused-draft case. A minted list of the wrong length is treated the same.
- **D9 Double click:** the React `sending` state let two clicks in one tick through and was lost on remount. Replaced by a module guard holding the running row ids; it blocks only a Send that shares a row with the running one, so a reset never locks the page.
- No package, env, limit, i18n, CSS, telemetry, API or schema change. No section 7 escalation.

## 3. Implementation Plan

1. Append the test block to StagingList.test.tsx; run `npx vitest run src/features/landing/StagingList.test.tsx` in src/wa.web: exactly **36 failed, 27 passed**. Paths 1-6 carry exact draft, upload (commit PUT) and finalize counts with the real engine and SDK over a stubbed fetch. The 26 existing tests need no change; the two send-flow tests that replace start() stay.
2. Create sendTransfer.ts, apply the StagingList diff. Same command: **63 passed**.
3. Gate: in src/wa.web `npm run lint && npm run test:run && npm run build`, then `node ../../scripts/check-theme-tokens.mjs`, `node ../../scripts/check-contrast.mjs`, `node ../../scripts/check-telemetry-pii.mjs` and the same with selftest. No .NET change; .NET suites unaffected.
4. Live probe (orchestrator). Path 3: while the blob route still fails, the second Send now retries the failed row (after its backoff) and issues 0 draft POSTs; if the route is open again it completes without the Retry click. The finalize-error state contains rows.

The Architect ran the code and tests below in a scratch copy: red/green as stated, eslint, tsc and vite build clean, and 20 single-line mutations of sendTransfer.ts (reuse rules, requeue, guards, expiry, keep/drop sets) each fail at least one test.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.web/src/features/landing/sendTransfer.ts` | CREATE | Content below, verbatim |
| `src/wa.web/src/features/landing/StagingList.tsx` | MODIFY | Diff below |
| `src/wa.web/src/features/landing/StagingList.test.tsx` | MODIFY | Append the block below; no import change |

StagingList has one caller, `src/wa.web/src/App.tsx:207` (unchanged). finalize.ts, finalizeState.ts, StagingRows.tsx and UploadEngine.ts are unchanged.

**sendTransfer.ts**

```ts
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
    return STOPPED // the draft request failed (network); no row was touched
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
    if (now.length === 0 || anyUploading(now)) return null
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
  const body: unknown = await res.json().catch(() => null)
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
```

**StagingList.tsx** — diff, plus in the header comment replace the last sentence ("Send. now posts every staged file ... the engine's start().", its tail of line 32 and line 33) by: "Send. runs sendTransfer" / " * (draft, upload, finalize) and shows its outcome."

```diff
--- a/src/wa.web/src/features/landing/StagingList.tsx
+++ b/src/wa.web/src/features/landing/StagingList.tsx
@@ -1,19 +1,15 @@
 import { useEffect, useRef, useState } from 'react'
 
-import { API_BASE } from '../../core/config/apiBase'
 import i18n from '../../core/i18n/init'
 import { useAriaLive } from '../../core/ui/useAriaLive'
 import { ProgressThrottle } from '../../core/ui/ariaLiveThrottle'
 import { toastRole } from '../../core/ui/toastRole'
-import { useUploadEngine, stagedHandles, type Draft } from '../../core/upload/UploadEngine'
-import { getTraceParent } from '../../core/traceparent'
+import { useUploadEngine } from '../../core/upload/UploadEngine'
 import { formatBytes } from '../../core/upload/formatBytes'
 import { checkLimits, getPlanLimits, limitMessage } from '../../core/upload/planLimits'
-import { ACTIVE_TRANSFERS_EXCEEDED, parseProblem } from '../../core/api/errorMap'
 import ActiveTransfersLimit from '../sender/ActiveTransfersLimit'
 import LinkScreen from '../sender/LinkScreen'
-import { buildFinalizePayload, finalizeKey, type MintedFile } from './finalize'
 import { useFinalize } from './finalizeState'
-import { toBrowserBlobUrl } from '../../core/blob/azuriteSas'
+import { sendTransfer } from './sendTransfer'
 import StagingRows from './StagingRows'
 import { useFolderDrop } from './folderDrop'
@@ -34,38 +30,8 @@
  */
 
- // T-001-09 (Send wiring): base from VITE_WA_API_BASE (local default is cross-origin :8080; staging is same-origin /api/v1).
- const DRAFT_ENDPOINT = `${API_BASE}/transfers/draft`
- // T-001-10 (TA-4.2#2): finalize — server-side blob copy staging→transfers + mint linkId; {draftId} filled per send().
- const FINALIZE_ENDPOINT = `${API_BASE}/transfers/draft/{draftId}/finalize`
-
- /**
-  * T-001-10 (TA-4.2#2): finalize response wire shape — mirrors Program.cs L229 exactly (id in 'n'-form, status "Draft").
-  * linkId + id are what LinkScreen needs to render the public URL and activate endpoint 3 on send.
-  */
- type FinalizeResult = {
-   id: string
-   linkId: string
-   status: string
-   expiresAt: string
-   totalBytes: number
-   files: Array<{ id: string; name: string }>
- }
-
- /**
-  * Maps each minted uploadUrl through `toBrowserBlobUrl`: re-signed for a plain-HTTP browser leg against local Azurite only;
-  * production (real Azure Blob) URLs pass through untouched. Minted values are otherwise untouched.
-  */
- const reSignForHttp = async (draft: Draft): Promise<Draft> => {
-   const files = await Promise.all(
-     draft.files.map(async (f) => ({ ...f, uploadUrl: await toBrowserBlobUrl(f.uploadUrl) })),
-   )
-   return { ...draft, files }
- }
-
 export function StagingList() {
   const files = useUploadEngine((s) => s.files)
   const overall = useUploadEngine((s) => s.overall)
   const reading = useFolderDrop((s) => s.reading > 0) // a dropped folder is still being read: Send waits so its files are not left out
-  const [sending, setSending] = useState(false) // double-click guard — start() itself serializes files (TA-8.3).
   const [activeLimit, setActiveLimit] = useState<{ details?: string } | null>(null) // US-020-02: ACTIVE_TRANSFERS_EXCEEDED paywall (finalize 409)
   // T-001-10 handoff: shared store so App can hide the DropZone once LinkScreen is showing (see finalizeState.ts).
@@ -101,4 +67,7 @@
   }, [files])
 
+  // Removing the last row unmounts this list: its finalize error must not greet the next file.
+  useEffect(() => () => { if (useUploadEngine.getState().files.length === 0) setFinalizeError(false) }, [setFinalizeError])
+
   // "Send again" (LinkScreen sent-phase): reset finalize + staged files so staging reappears for the next transfer.
   const handleSendAgain = (): void => {
@@ -111,55 +80,13 @@
   const check = checkLimits(files, limits)
   const message = limitMessage(files, check, limits)
-  // T-001-09 (Send wiring): post the whole staged selection in row order — start() mints uploadUrls by position.
-  // T-001-10: capture each file's minted fileId as it uploads so finalize can build its payload; after all files are
-  // done, POST /finalize with an Idempotency-Key (EC-002-1) and swap the staging list for LinkScreen.
+  // T-001-09/T-001-10: the sequence and its double-click guard live in sendTransfer; here only the outcome is shown.
   const send = async () => {
-    if (sending || finalized !== null || useFolderDrop.getState().reading > 0) return
-    setSending(true)
+    if (finalized !== null || useFolderDrop.getState().reading > 0) return
     setFinalizeError(false)
     setActiveLimit(null)
-    try {
-      const rows = files.map((f) => ({
-        name: f.name,
-        sizeBytes: f.size,
-        contentType: stagedHandles.get(f.id)?.type || null,
-      }))
-      const res = await fetch(DRAFT_ENDPOINT, {
-        method: 'POST',
-        credentials: 'include',
-        headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
-        body: JSON.stringify({ files: rows }),
-      })
-      if (!res.ok) return // 422 Problem+JSON (TRANSFER_SIZE_EXCEEDED): the limit message already explains it; keep minimal.
-      const draft = (await res.json()) as Draft
-      // Minted fileIds by staged-row position — Program.cs L213 Guid.Parse's each one against this list.
-      const minted: MintedFile[] = files.map((f, i) => ({
-        stagedId: f.id,
-        name: f.name,
-        sizeBytes: f.size,
-        fileId: draft.files[i]?.fileId ?? '',
-      }))
-      await useUploadEngine.getState().start(await reSignForHttp(draft))
-      // start() never rejects — per-file failures surface as 'failed' status. Finalize only when every file is done;
-      // a failed row means the user retries it (T-001-08) before finalize, so don't mint a partial transfer.
-      const allDone = files.length > 0 && useUploadEngine.getState().files.every((f) => f.status === 'done')
-      if (!allDone) return
-      const finRes = await fetch(FINALIZE_ENDPOINT.replace('{draftId}', draft.draftId), {
-        method: 'POST',
-        credentials: 'include',
-        headers: { 'Content-Type': 'application/json', 'Idempotency-Key': finalizeKey(draft.draftId), traceparent: getTraceParent() },
-        body: JSON.stringify(buildFinalizePayload(minted)),
-      })
-      if (!finRes.ok) {
-        const problem = parseProblem(await finRes.json().catch(() => null))
-        if (problem?.code === ACTIVE_TRANSFERS_EXCEEDED) { setActiveLimit({ details: problem.details }); return } // FR-020-6: exact number + Upgrade CTA, no pointless retry
-        setFinalizeError(true)
-        return
-      } // inline error below — the blobs are staged; retry re-finalizes (EC-002-1).
-      const result = (await finRes.json()) as FinalizeResult
-      setFinalized(result)
-    } finally {
-      setSending(false)
-    }
+    const outcome = await sendTransfer()
+    if (outcome.kind === 'sent') setFinalized(outcome.result)
+    else if (outcome.kind === 'activeLimit') setActiveLimit({ details: outcome.details }) // FR-020-6: exact number + Upgrade CTA, no pointless retry
+    else if (outcome.kind === 'finalizeFailed') setFinalizeError(true)
   }
 
@@ -171,9 +98,10 @@
 
   if (finalizeError) {
-    // EC-002-1: finalize failed — blobs are staged, so retrying re-finalizes with the same key; no half-filled form.
+    // EC-002-1: finalize failed — Try again continues the kept draft; the rows stay removable, a refusal may be about one of them.
     return (
       <section className="sl" aria-label={i18n.t('landing.staging.finalizeFailed')}>
         {/* T-016-02: the error toast's role comes from the single-source mapping (FR-016-3). */}
         <p role={toastRole('error')} className="sl-limit-msg">{i18n.t('landing.staging.finalizeFailedMsg')}</p>
+        <StagingRows files={files} overFileIds={check.overFileIds} />
         <div className="sl-footer">
           <button type="button" className="btn-primary sl-send" onClick={() => void send()} disabled={reading}>{i18n.t('landing.staging.tryAgain')}</button>
```

**StagingList.test.tsx** (append at the end of the file)

```tsx

// ---- CHORE-landing-resend: a second Send continues the kept draft; the real engine uploads through a stubbed fetch ----

describe('CHORE-landing-resend: Send after an unfinished send', () => {
  interface Call { kind: 'draft' | 'block' | 'commit' | 'finalize'; draft: string; file: string; body: { files: Array<{ fileId: string; name: string }> } | null; key: string | null }
  type Reply = Response | Error | Promise<Response>
  let calls: Call[] = []
  let drafts = 0
  let broken = new Set<string>() // file names whose block PUTs fail
  let onDraft: (n: number) => Reply | undefined = () => undefined
  let onFinalize: (n: number) => Reply | undefined = () => undefined
  let onBlock: (file: string) => Promise<void> | undefined = () => undefined
  let mounts: Array<() => void> = []

  const reply = (status: number, body: unknown): Response => new Response(JSON.stringify(body), { status })
  const problem = (status: number, code: string): Response => reply(status, { code, status })
  const linked = (): Response => reply(201, { id: 't1', linkId: 'Ab3dEf5g', status: 'Draft', expiresAt: '2027-01-01T00:00:00Z', totalBytes: 3, files: [] })
  const of = (kind: Call['kind'], draft?: string): Call[] => calls.filter((c) => c.kind === kind && (draft === undefined || c.draft === draft))
  const commits = (draft: string): string[] => of('commit', draft).map((c) => c.file)
  const finalized = (i: number): string[] => of('finalize')[i].body!.files.map((f) => f.fileId)
  const counts = (): string => `${of('draft').length} drafts, ${of('commit').length} uploads, ${of('finalize').length} finalizes`
  const done = (): boolean => useFinalize.getState().finalized !== null
  const row = (name: string) => useUploadEngine.getState().files.find((f) => f.name === name)!

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-12-01T00:00:00Z') })
    vi.stubGlobal('self', globalThis) // the Azure browser build reads self
    setSleepFnForTests(async () => {})
    calls = []
    drafts = 0
    broken = new Set()
    onDraft = onFinalize = () => undefined
    onBlock = () => undefined
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const url = String(input)
      const parsed = typeof init?.body === 'string' && url.includes('/api/v1/') ? JSON.parse(init.body) as Call['body'] : null
      const settle = async (answer: Reply | undefined, fallback: () => Response): Promise<Response> => {
        if (answer instanceof Error) throw answer
        return answer === undefined ? fallback() : await answer
      }
      if (url.endsWith('/finalize')) {
        const key = (init?.headers as Record<string, string>)['Idempotency-Key']
        calls.push({ kind: 'finalize', draft: /draft\/(\w+)\/finalize/.exec(url)![1], file: '', body: parsed, key })
        return settle(onFinalize(of('finalize').length), linked)
      }
      if (url.endsWith('/transfers/draft')) {
        const draft = `d${drafts += 1}`
        calls.push({ kind: 'draft', draft, file: '', body: parsed, key: null })
        const names = parsed!.files.map((f) => f.name)
        return settle(onDraft(drafts), () => reply(201, {
          draftId: draft, expiresInSec: 7200,
          files: names.map((n) => ({ fileId: `${draft}-${n}`, uploadUrl: `https://acct.blob.core.windows.net/staging/${draft}/${n}?sv=2024&sig=x` })),
        }))
      }
      const [, draft, file] = /staging\/(\w+)\/([\w.]+)\?/.exec(url)!
      const kind = url.includes('comp=blocklist') ? 'commit' : 'block'
      if (kind === 'block') await onBlock(file)
      if (broken.has(file)) return new Response(null, { status: 403 })
      calls.push({ kind, draft, file, body: null, key: null })
      return new Response(null, { status: 201 })
    })
  })

  afterEach(() => {
    for (const u of mounts.splice(0)) u()
    vi.useRealTimers()
    vi.unstubAllGlobals()
  })

  function add(...names: string[]): void {
    act(() => { useUploadEngine.getState().addFiles(names.map((name) => ({ name, size: 3, file: new File(['abc'], name) }))) })
  }

  function mount(): { host: HTMLElement; unmount: () => void } {
    const host = document.createElement('div')
    document.body.appendChild(host)
    const root = createRoot(host)
    act(() => { root.render(createElement(StagingList)) })
    const unmount = (): void => { act(() => root.unmount()); host.remove() }
    mounts.push(unmount)
    return { host, unmount }
  }

  /** Lets the fetch/SDK promise chains run until nothing changes any more. */
  async function quiet(): Promise<void> {
    await act(async () => {
      for (let same = 0, last = ''; same < 5;) {
        await new Promise<void>((r) => setTimeout(r, 2))
        const now = `${calls.length} ${JSON.stringify(useUploadEngine.getState().files)} ${done()}`
        same = now === last ? same + 1 : 0
        last = now
      }
    })
  }

  async function click(host: HTMLElement, selector = '.sl-send'): Promise<void> {
    act(() => { (host.querySelector(selector) as HTMLButtonElement).click() })
    await quiet()
  }

  const retry = (host: HTMLElement, name: string): Promise<void> => click(host, `[aria-label="Retry ${name}"]`)
  const removeRow = (host: HTMLElement, name: string): Promise<void> => click(host, `[aria-label="Remove ${name}"]`)

  /** a.bin uploaded and b.bin failed under draft d1. */
  async function failB(): Promise<HTMLElement> {
    add('a.bin', 'b.bin')
    broken.add('b.bin')
    const { host } = mount()
    await click(host)
    broken.clear()
    expect(counts()).toBe('1 drafts, 1 uploads, 0 finalizes')
    expect(row('b.bin').status).toBe('failed')
    return host
  }

  it('path 1: finalize 500 -> Try again re-finalizes the same draft with the same key, no PUT', async () => {
    onFinalize = (n) => (n === 1 ? problem(500, 'INTERNAL') : undefined)
    add('a.bin', 'b.bin')
    const { host } = mount()
    await click(host)
    expect(host.textContent).toContain('Try again')
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 2 finalizes')
    expect(of('finalize').map((c) => c.key)).toEqual(['finalize-d1', 'finalize-d1'])
    expect(of('finalize')[1].body).toEqual(of('finalize')[0].body)
    expect(done()).toBe(true)
  })

  it('path 2: failed row -> Retry -> Send', async () => {
    const host = await failB()
    await retry(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
    expect(finalized(0)).toEqual(['d1-a.bin', 'd1-b.bin'])
    expect(done()).toBe(true)
  })

  it('path 3: failed row -> Send again (still failing) mints nothing -> Retry -> Send', async () => {
    const host = await failB()
    broken.add('b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 0 finalizes')
    broken.clear()
    await retry(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
    expect(done()).toBe(true)
  })

  it('Send alone retries the failed row on the kept draft, then finalizes', async () => {
    const host = await failB()
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
    expect(commits('d1')).toEqual(['a.bin', 'b.bin'])
    expect(done()).toBe(true)
  })

  it('path 4: failed row -> remove it -> Send finalizes the rest', async () => {
    const host = await failB()
    await removeRow(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 1 finalizes')
    expect(finalized(0)).toEqual(['d1-a.bin'])
    expect(done()).toBe(true)
  })

  it('path 5: failed row -> remove the done one -> Retry -> Send', async () => {
    const host = await failB()
    await removeRow(host, 'a.bin')
    await retry(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
    expect(finalized(0)).toEqual(['d1-b.bin'])
    expect(done()).toBe(true)
  })

  it('path 6: failed row -> Retry -> add a file -> Send uploads every row to the new draft', async () => {
    const host = await failB()
    await retry(host, 'b.bin')
    add('c.bin')
    await click(host)
    expect(counts()).toBe('2 drafts, 5 uploads, 1 finalizes')
    expect(commits('d2')).toEqual(['a.bin', 'b.bin', 'c.bin'])
    expect(of('block', 'd2')).toHaveLength(3)
    expect(finalized(0)).toEqual(['d2-a.bin', 'd2-b.bin', 'd2-c.bin'])
    expect(of('finalize')[0].draft).toBe('d2')
    expect(done()).toBe(true)
  })

  it('a refused or failed new draft leaves the kept one: remove the added file -> Send re-finalizes d1', async () => {
    const host = await failB()
    await retry(host, 'b.bin')
    add('c.bin')
    onDraft = () => problem(422, 'TRANSFER_SIZE_EXCEEDED')
    await click(host)
    onDraft = () => new TypeError('Failed to fetch')
    await click(host)
    expect(row('a.bin').status).toBe('done')
    await removeRow(host, 'c.bin')
    await click(host)
    expect(counts()).toBe('3 drafts, 2 uploads, 1 finalizes')
    expect(of('finalize')[0].draft).toBe('d1')
    expect(done()).toBe(true)
  })

  it('network down on the first draft POST: no unhandled rejection, the row stays queued, Send works again', async () => {
    const seen: unknown[] = []
    const onReject = (e: unknown): void => { seen.push(e) }
    const saved = process.listeners('unhandledRejection')
    process.removeAllListeners('unhandledRejection')
    process.on('unhandledRejection', onReject)
    try {
      onDraft = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      add('a.bin')
      const { host } = mount()
      await click(host)
      expect(row('a.bin').status).toBe('queued')
      await click(host)
      expect(counts()).toBe('2 drafts, 1 uploads, 1 finalizes')
    } finally {
      process.removeAllListeners('unhandledRejection')
      for (const l of saved) process.on('unhandledRejection', l)
    }
    expect(seen).toEqual([])
  })

  it('network down on finalize shows Try again, which re-finalizes the same draft', async () => {
    onFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    expect(host.textContent).toContain('Try again')
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 2 finalizes')
    expect(done()).toBe(true)
  })

  it.each([
    ['409 ACTIVE_TRANSFERS_EXCEEDED', 409, 'ACTIVE_TRANSFERS_EXCEEDED'],
    ['507 STORAGE_QUOTA_EXCEEDED', 507, 'STORAGE_QUOTA_EXCEEDED'],
    ['429 RATE_LIMITED', 429, 'RATE_LIMITED'],
  ])('%s keeps the draft, also for a smaller selection', async (_name, status, code) => {
    onFinalize = (n) => (n === 1 ? problem(status, code) : undefined)
    add('a.bin', 'b.bin')
    const { host } = mount()
    await click(host)
    await removeRow(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 2 finalizes')
    expect(finalized(1)).toEqual(['d1-a.bin'])
    expect(done()).toBe(true)
  })

  it.each([400, 401, 403, 404, 422])('a permanent %i drops the draft: Try again uploads everything to a new one', async (status) => {
    onFinalize = (n) => (n === 1 ? problem(status, 'VALIDATION') : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    await click(host)
    expect(counts()).toBe('2 drafts, 2 uploads, 2 finalizes')
    expect(commits('d2')).toEqual(['a.bin'])
    expect(done()).toBe(true)
  })

  it('the finalize-error state keeps the rows removable; removing the last one clears the error', async () => {
    onFinalize = () => problem(400, 'VALIDATION')
    add('a.bin')
    const { host, unmount } = mount()
    await click(host)
    expect(host.textContent).toContain('Try again')
    await removeRow(host, 'a.bin')
    unmount() // App unmounts the list when no row is left
    mounts = []
    add('b.bin')
    expect(mount().host.textContent).not.toContain('Try again')
  })

  it('an unknown finalize outcome is never replayed for a different selection', async () => {
    onFinalize = (n) => (n === 1 ? problem(500, 'INTERNAL') : undefined)
    add('a.bin', 'b.bin')
    const { host } = mount()
    await click(host)
    await removeRow(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('2 drafts, 3 uploads, 2 finalizes')
    expect(of('finalize')[1].draft).toBe('d2')
    expect(finalized(1)).toEqual(['d2-a.bin'])
  })

  it('a 2xx without a usable link shows Try again, which starts a new draft', async () => {
    onFinalize = (n) => (n === 1 ? reply(201, { TransferId: 't1', LinkId: 'Ab3dEf5g' }) : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    expect(host.textContent).toContain('Try again')
    await click(host)
    expect(counts()).toBe('2 drafts, 2 uploads, 2 finalizes')
    expect(done()).toBe(true)
  })

  it('expired SAS with a failed row: Send mints a new draft and uploads every row', async () => {
    const host = await failB()
    vi.setSystemTime(Date.now() + 7200 * 1000)
    await click(host)
    expect(counts()).toBe('2 drafts, 3 uploads, 1 finalizes')
    expect(commits('d2')).toEqual(['a.bin', 'b.bin'])
    expect(done()).toBe(true)
  })

  it('one millisecond before expiry the kept draft is still used', async () => {
    const host = await failB()
    vi.setSystemTime(Date.now() + 7200 * 1000 - 1)
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
  })

  it('expired draft, all rows done: one re-finalize is tried, a 5xx then drops it and the next Send re-uploads', async () => {
    onFinalize = (n) => (n <= 2 ? problem(500, 'INTERNAL') : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    vi.setSystemTime(Date.now() + 7200 * 1000)
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 2 finalizes')
    await click(host)
    expect(counts()).toBe('2 drafts, 2 uploads, 3 finalizes')
    expect(done()).toBe(true)
  })

  it('expired draft, all rows done: the re-finalize may simply succeed without an upload', async () => {
    onFinalize = (n) => (n === 1 ? problem(503, 'INTERNAL') : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    vi.setSystemTime(Date.now() + 3 * 7200 * 1000)
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 2 finalizes')
    expect(done()).toBe(true)
  })

  it('the kept draft survives a remount (route change)', async () => {
    await failB()
    for (const u of mounts.splice(0)) u()
    const { host } = mount()
    await retry(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
    expect(done()).toBe(true)
  })

  it('an engine reset (Send again, collection page) makes the kept draft unusable: new rows get a new draft', async () => {
    const host = await failB()
    act(() => { useUploadEngine.getState().reset() })
    add('a.bin')
    await click(host)
    expect(counts()).toBe('2 drafts, 2 uploads, 1 finalizes')
    expect(finalized(0)).toEqual(['d2-a.bin'])
  })

  it('done rows the landing has no draft for are uploaded, never finalized as they are', async () => {
    add('a.bin', 'b.bin')
    act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f, i) => (i === 0 ? { ...f, status: 'done' as const, progress: 1 } : f)) })) })
    const { host } = mount()
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
    expect(commits('d1')).toEqual(['a.bin', 'b.bin'])
  })

  it('two rapid clicks in one tick: one draft, one upload, one finalize', async () => {
    add('a.bin')
    const { host } = mount()
    const button = host.querySelector('.sl-send') as HTMLButtonElement
    act(() => { button.click(); button.click() })
    await quiet()
    expect(counts()).toBe('1 drafts, 1 uploads, 1 finalizes')
  })

  it('two rapid clicks on Try again: one finalize', async () => {
    onFinalize = (n) => (n === 1 ? problem(500, 'INTERNAL') : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    const button = host.querySelector('.sl-send') as HTMLButtonElement
    act(() => { button.click(); button.click() })
    await quiet()
    expect(counts()).toBe('1 drafts, 1 uploads, 2 finalizes')
  })

  it('Send while a remounted list still has the first send running does nothing', async () => {
    const held = gate()
    onBlock = () => held.wait
    add('a.bin')
    const first = mount()
    await click(first.host)
    first.unmount()
    mounts = []
    const again = mount()
    await click(again.host)
    held.release()
    await quiet()
    expect(counts()).toBe('1 drafts, 1 uploads, 1 finalizes')
    expect(done()).toBe(true)
  })

  it('a row in flight through Retry blocks a new draft; Send works once it settles', async () => {
    const host = await failB()
    const held = gate()
    onBlock = (file) => (file === 'b.bin' ? held.wait : undefined)
    await retry(host, 'b.bin')
    add('c.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 0 finalizes')
    held.release()
    await quiet()
    onBlock = () => undefined
    await click(host)
    expect(counts()).toBe('2 drafts, 5 uploads, 1 finalizes')
    expect(done()).toBe(true)
  })

  it('a Retry started while the new draft is being minted is not requeued underneath', async () => {
    const host = await failB()
    add('c.bin')
    const draftHeld = gate()
    const blockHeld = gate()
    onDraft = (n) => (n === 2 ? draftHeld.wait.then(() => reply(201, { draftId: 'd2', expiresInSec: 7200, files: ['a', 'b', 'c'].map((n2) => ({ fileId: n2, uploadUrl: `https://acct.blob.core.windows.net/staging/d2/${n2}.bin?sig=x` })) })) : undefined)
    onBlock = () => blockHeld.wait
    await click(host)
    await retry(host, 'b.bin')
    draftHeld.release()
    await quiet()
    expect(row('b.bin').status).toBe('uploading')
    expect(of('block', 'd2')).toHaveLength(0)
    blockHeld.release()
    await quiet()
    expect(row('b.bin').status).toBe('done')
    expect(of('finalize')).toHaveLength(0)
  })

  it('a row removed while the draft is minted: each remaining row uploads to its own URL', async () => {
    const held = gate()
    onDraft = () => held.wait.then(() => reply(201, { draftId: 'd1', expiresInSec: 7200, files: ['a.bin', 'b.bin'].map((n) => ({ fileId: `d1-${n}`, uploadUrl: `https://acct.blob.core.windows.net/staging/d1/${n}?sig=x` })) }))
    add('a.bin', 'b.bin')
    const { host } = mount()
    await click(host)
    await removeRow(host, 'a.bin')
    held.release()
    await quiet()
    expect(commits('d1')).toEqual(['b.bin'])
    expect(finalized(0)).toEqual(['d1-b.bin'])
  })

  it('a row added while the draft is minted gets a draft of its own covering every row', async () => {
    const held = gate()
    onDraft = (n) => (n === 1 ? held.wait.then(() => reply(201, { draftId: 'd1', expiresInSec: 7200, files: [{ fileId: 'x', uploadUrl: 'https://acct.blob.core.windows.net/staging/d1/a.bin?sig=x' }] })) : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    add('b.bin')
    held.release()
    await quiet()
    expect(counts()).toBe('2 drafts, 2 uploads, 1 finalizes')
    expect(commits('d2')).toEqual(['a.bin', 'b.bin'])
    expect(done()).toBe(true)
  })

  it('rows staged after a reset while the draft was being minted are not sent without a click', async () => {
    const held = gate()
    onDraft = (n) => (n === 1 ? held.wait.then(() => reply(201, { draftId: 'd1', expiresInSec: 7200, files: [{ fileId: 'x', uploadUrl: 'https://acct.blob.core.windows.net/staging/d1/a.bin?sig=x' }] })) : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    act(() => { useUploadEngine.getState().reset() })
    add('b.bin')
    held.release()
    await quiet()
    expect(counts()).toBe('1 drafts, 0 uploads, 0 finalizes')
    expect(row('b.bin').status).toBe('queued')
    await click(host)
    expect(finalized(0)).toEqual(['d2-b.bin'])
  })

  it('a row removed during the upload is left out of the finalize; an engine reset during it finalizes nothing', async () => {
    const held = gate()
    onBlock = () => held.wait
    add('a.bin', 'b.bin')
    const { host } = mount()
    await click(host)
    await removeRow(host, 'b.bin')
    held.release()
    await quiet()
    expect(finalized(0)).toEqual(['d1-a.bin'])

    act(() => { useFinalize.getState().clear(); useUploadEngine.getState().reset() })
    const second = gate()
    onBlock = () => second.wait
    add('c.bin')
    await click(host)
    act(() => { useUploadEngine.getState().reset() })
    second.release()
    await quiet()
    expect(of('finalize')).toHaveLength(1)
    expect(done()).toBe(false)
  })
})
```

## 5. Open Questions / Risks

- **Residual:** a 5xx that is deterministic for another reason keeps the draft until it expires (2 h); changing the selection or reloading leaves it. Dropping earlier would re-upload gigabytes on every brief outage. After a fetch rejection or an unreadable 2xx the draft is kept past the SAS lifetime too; changing the selection or reloading leaves it.
- **Residual (pre-existing):** rows stay removable and addable during the finalize request. One removed then is still in the link; one added then is not.
- **Residual:** D6 does not hold for a finalize that was committed with its answer lost: the idempotency replay runs before the session is read, so after a sign-in or sign-out Try again shows the earlier transfer. If it was finalized by a signed-in owner its send is refused; if by a guest, the send is accepted and attributed to the new user. No cross-account send is possible. Read from code.
- **Before PR 854** a 0-byte row still makes finalize fail (no blob), now removable in the error state.
- Orphan drafts remain possible (row added while minting, Retry during minting); they are stateless and expire with staging.
- Each new draft emits the upload_started event again, as today.
- **Docs step later:** US-001-05 happy path 6 and TA-7.1 step 3: add "a re-Send continues the kept draft; a new draft re-uploads every row". US-001-05 edge case "a failed and removed file ... the draft is created from the remaining files" becomes "the kept draft is finalized with the remaining files". US-002-01 alternative flows: which finalize failures keep the draft. PROGRESS entry.
- **Follow-ups (not here):**
  1. Server: FinalizeTransferHandler stores its result with default (Pascal) names; if the client disconnects before the middleware overwrites the row, the replay has no linkId. D6's last row makes it harmless for the SPA. Read from code, not reproduced.
  2. `src/wa.web/src/features/collections/submission.ts` has the same gaps handled here: network throw and changed selection after an uncertain finalize, expiry, requeue only when a draft is kept, a row uploading during requeue, URL shift on removal, removed rows in the first finalize. Closed by CHORE-collection-resend.
  3. The draft POST failure is silent on the landing page (needs an i18n key).
  4. A visit to a collection page resets the rows but not a finalize error on the landing page: the next staged file shows it. Try again works.
  5. "Paused" overall state and first-failure toast of US-001-05 are not implemented.
