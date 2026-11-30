# CHORE-collection-resend plan — a collection Send delivers what is on the page, once

## 1. Goal

On the guest collection page every Send ends in an entry with exactly the rows and fields on screen, or in no entry: continue the kept draft when it is safe, mint and upload everything otherwise (FR-026-1, AC-026-2, EC-002-1, FR-001-5/6, TA-7.1, TA-8.2/8.3). **Exit check:** on the unmodified code the new tests give exactly **37 failed, 30 passed** (submission.test.ts) and **4 failed, 36 passed** (CollectPage.test.tsx); after the change **67 passed** and **40 passed**; wa.web gate green. No existing test changes.

## 2. Design & Decisions

**Reproduction** (unmodified `src/wa.web/src/features/collections/submission.ts`, real engine and SDK, fake server with blobs, entries and idempotency replays). All six reproduce; none dropped.

| Gap | Path in the UI | Observed harm |
|---|---|---|
| G1 | finalize reply lost (network, bodyless 502/408), remove b, Send | "Your files are in", but the only entry still holds a and b |
| G1 fields | same, correct the email, Send (also with zero files) | "Your files are in", entry keeps the wrong address |
| G1 body | 2xx body unreadable, Send | done rows finalized under a second draft without blobs: server error |
| G2 | failed row, 2 h pass, Send | 0 drafts, silent uploadIncomplete for ever; all done and staging purged: server error for ever |
| G3 | finalize 400/422/403, remove a row, Send | draft 2 finalized with blobs that were never uploaded to it: server error |
| G3 | failed row retried, add c, draft 2 refused or lost, remove c, Send | same (the kept draft was dropped and the rows requeued before the 201) |
| G4 | failed b, add c, Retry b, Send while b uploads | requeue of a live upload; the old upload marks b done; draft 2 finalized without b |
| G5 | remove a while minting | b's bytes go to a's URL; a is still in the finalize body |
| G5 | add a file while minting | it fails at once (no URL); on a zero-file Send the file is silently left out of an accepted submission |
| G6 | remove a during the upload | a is delivered to the collector; every row removed: still delivered |
| Leave | leave while minting, come back, add z | z is uploaded to the old draft without a Send and the old submission is finalized; leaving a zero-file mint or an upload also submits |
| Twice | two submits in one tick (`src/wa.web/src/features/collections/CollectPage.tsx:106`) | two drafts, two entries |

- **D1 Same shape as sendTransfer.ts, no shared code.** The rules differ (zero files, fields, outcomes, 4xx set); a shared helper would need parameters. sendTransfer.ts, UploadEngine.ts and CollectPage.tsx are not edited. Exports and SubmissionOutcome unchanged.
- **D2 Payload = rows staged at finalize time**, each done. An entry without files needs a Send that was clicked with none staged: if the Send had rows and none is left, it ends silently as uploadIncomplete. After that the kept draft has zero rows to cover, so an explicit Send of the empty form (only possible when files are optional) is a normal zero-file submission. Independent of requireFiles.
- **D3 One run token, `running`.** It is the double-send guard, and resetPendingSubmission (page mount, unmount, Send something else) clears it: a cut-off Send sets no kept draft, starts no upload, sends no finalize and reports the silent uploadIncomplete, so it cannot steal focus or change the next page. A finalize already on the wire is not recalled. The next page can send at once. A linkId change without a remount is not reachable (no in-app link to a collection page; the address bar reloads); the Send uses its own linkId throughout and a kept draft of another link is never continued.
- **D4 Reuse or mint** as landing D3/D5: reuse when the draft covers every row, is for this link, could not replay something else, and (rows not all done) its SAS is alive. Otherwise mint; only after a usable 201 replace the kept draft and requeue if any row is not queued. URLs are re-aligned by row id; a row added while minting mints again, also on a zero-file Send, as long as a clicked row is left.
- **D5 Unknown outcome = the finalize body is remembered; only an identical body reuses the draft.** Same rows and same normalized fields replay (one entry). Any edit of rows, name or email mints a new draft and re-uploads, with or without files. **Deliberate:** if the first was committed the collector gets two entries, the later one right. The alternative confirms a correction that was silently dropped, and the contributor cannot see it.
- **D6 Unknown is narrow:** a rejected request, an unreadable 2xx, or a 5xx/408 **without** a Problem+JSON body (a gateway answered). Our own Problem+JSON 5xx proves nothing was stored to replay: `src/wa.api/Middleware/IdempotencyMiddleware.cs:83` keeps only 2xx and wraps the error middleware. So after a problem 500 a removed row or corrected field continues the same draft without re-upload (an existing test asserts it). Differs from landing on purpose. Once unknown, it stays unknown.
- **D7 What keeps the draft.** FinalizeSubmissionHandler refuses 404, 422 and every field 400 before a copy; the size-mismatch 400 and a failure up to the save delete their copies (best effort).

| Finalize answer | Draft | Outcome (unchanged) |
|---|---|---|
| 400 on senderName/senderEmail | keep, nothing copied | invalidField |
| 409, 429 | keep, nothing copied | error |
| rejected request, unreadable 2xx | keep, unknown | error |
| 5xx, 408 without a problem body | keep, unknown (also past the SAS lifetime: an unchanged re-Send must replay) | error |
| 5xx, 408 with a problem body | keep until the SAS lifetime ends, then drop | error |
| any other 4xx | drop: the next Send uploads to a new draft | as today |
| readable 2xx | drop | submitted |

  Expiry counts from before the draft request. All rows done past it: finalize is still tried (staging lives about 24 h, TA-3.5).
- **D8 A row uploading via Retry at Send** (or started while minting): no mint, no requeue, silent uploadIncomplete, as the kept-draft case today. Send does not retry failed rows (existing test); the row's Retry does.
- A draft list of the wrong length is an error. No package, limit, i18n, CSS, telemetry, API or schema change. No AGENT section 7 escalation.

## 3. Implementation Plan

1. Append the two test blocks (and the one import change). In src/wa.web: `npx vitest run src/features/collections/submission.test.ts` -> 37 failed, 30 passed; `npx vitest run src/features/collections/CollectPage.test.tsx` -> 4 failed, 36 passed.
2. Replace submission.ts. Same commands: 67 passed; 40 passed.
3. Gate, in src/wa.web: `npm run lint && npm run test:run && npm run build`, then `node ../../scripts/check-theme-tokens.mjs`, `node ../../scripts/check-contrast.mjs`, `node ../../scripts/check-telemetry-pii.mjs` and the same with selftest. No .NET change.

The Architect ran exactly this code and these tests in a scratch copy: counts as stated, eslint and tsc clean, and 49 single-guard mutations of submission.ts each fail at least one test of submission.test.ts.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.web/src/features/collections/submission.ts` | MODIFY | Replace the whole file with the content below, verbatim |
| `src/wa.web/src/features/collections/submission.test.ts` | MODIFY | Import change + append block A |
| `src/wa.web/src/features/collections/CollectPage.test.tsx` | MODIFY | Append block B |

Only caller: CollectPage.tsx (resetPendingSubmission, submitToCollection; unchanged). Unchanged in the file: paths, SubmissionFields, SubmissionPayload, SubmissionOutcome, submissionKey, buildSubmissionPayload. failureOutcome takes the body already read; reSign is inlined.

**submission.ts**

```ts
import { API_BASE } from '../../core/config/apiBase'
import { parseProblem } from '../../core/api/errorMap'
import { toBrowserBlobUrl } from '../../core/blob/azuriteSas'
import { getTraceParent } from '../../core/traceparent'
import { stagedHandles, useUploadEngine } from '../../core/upload/UploadEngine'
import type { Draft, StagedFile } from '../../core/upload/UploadEngine'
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

/** Maps a non-2xx response to its outcome: 422 over the owner's limit, 403 closed, 404 gone, anything else a generic error. */
function failureOutcome(res: Response, body: unknown): SubmissionOutcome {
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
    return { kind: 'submitted', collectorName: (body as { collectorName?: string } | null)?.collectorName ?? '' }
  }
  const failure = failureOutcome(res, body)
  const server = res.status >= 500 || res.status === 408
  // A problem body is our API: it stores only 2xx answers, so there is nothing to replay. Without one a gateway answered for it.
  if (server && parseProblem(body) === null) draft.uncertain = sent
  // 409, 429 and a refused sender field copied no blob: the next Send finalizes the same draft without uploading again. Any other 4xx
  // cannot succeed on this draft, and past the SAS lifetime a server error may mean the staging blobs are gone.
  const keep = server ? Date.now() < draft.expiresAt : [409, 429].includes(res.status) || failure.kind === 'invalidField'
  if (!keep) forget()
  return failure
}
```

**submission.test.ts** — line 4 becomes:

```ts
import { setSleepFnForTests, useUploadEngine } from '../../core/upload/UploadEngine'
```

Block A, appended:

```ts
// ---- CHORE-collection-resend: the real engine and SDK upload through a stubbed fetch to a fake server that stores blobs, entries and replays ----

describe('CHORE-collection-resend: Send after an unfinished or disturbed send', () => {
  interface Row { fileId: string; name: string; sizeBytes: number }
  interface Entry { draft: string; email: string | null; files: string[] } // files = "name:bytes stored under its fileId"
  type Reply = Response | Error | undefined
  let drafts: string[][] = [] // file names of each draft POST
  let finalizes: string[] = [] // "draft:name,name" of each finalize POST
  let keys: string[] = []
  let uploads: string[] = [] // "draft/name" of each committed blob
  let blobs = new Map<string, string>()
  let staged = new Map<string, string>()
  let entries: Entry[] = []
  let replays = new Map<string, Response>()
  let broken = new Set<string>() // "draft/name" whose PUTs fail
  let onDraft: (n: number) => Reply | Promise<Reply> = () => undefined // answers instead of the server
  let onFinalize: (n: number) => Reply = () => undefined // answers instead of the server: nothing is stored
  let afterFinalize: (n: number) => Reply = () => undefined // the server handled the request, its answer is lost
  let onBlock: (blob: string) => Promise<void> | undefined = () => undefined

  const error = (status: number, code = 'INTERNAL'): Response => json(status, { code, status })
  const submitted = { kind: 'submitted', collectorName: 'Ana' }
  const incomplete = { kind: 'uploadIncomplete' }
  const engine = () => useUploadEngine.getState()
  const row = (name: string) => engine().files.find((f) => f.name === name)!
  const add = (...names: string[]): void => { engine().addFiles(names.map((name) => ({ name, size: 3, file: new File([name.repeat(3)], name) }))) }
  const remove = (name: string): void => engine().remove(row(name).id)
  const retry = (name: string): Promise<void> => engine().retry(row(name).id)
  const send = (email = '') => submitToCollection(LINK, { name: 'Bo', email })
  const leavePage = (): void => { engine().reset(); resetPendingSubmission() } // what CollectPage does on unmount and on mount

  function gate(): { wait: Promise<void>; open: () => void } {
    let open = (): void => {}
    const wait = new Promise<void>((r) => { open = r })
    return { wait, open }
  }

  function serveFinalize(draft: string, key: string, body: { senderEmail: string | null; files: Row[] }): Response {
    const replay = replays.get(key)
    if (replay) return replay.clone()
    if (!body.files.every((f) => blobs.has(`${draft}/${f.name}`) && f.fileId === `${draft}-${f.name}`)) return error(500) // the server copy throws
    entries.push({ draft, email: body.senderEmail, files: body.files.map((f) => `${f.name}:${blobs.get(`${draft}/${f.name}`)}`) })
    replays.set(key, json(201, { collectorName: 'Ana' }))
    return replays.get(key)!.clone()
  }

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-12-01T00:00:00Z') })
    vi.stubGlobal('self', globalThis) // the Azure browser build reads self
    setSleepFnForTests(async () => {})
    useUploadEngine.setState({ start: realStart })
    drafts = []; finalizes = []; keys = []; uploads = []; entries = []
    blobs = new Map(); staged = new Map(); replays = new Map(); broken = new Set()
    onDraft = onFinalize = afterFinalize = () => undefined
    onBlock = () => undefined
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const url = String(input)
      const give = (reply: Reply, fallback: () => Response): Response => {
        if (reply instanceof Error) throw reply
        return reply ?? fallback()
      }
      if (url.endsWith('/finalize')) {
        const draft = /draft\/(\w+)\/finalize/.exec(url)![1]
        const body = JSON.parse(init!.body as string) as { senderEmail: string | null; files: Row[] }
        const key = (init!.headers as Record<string, string>)['Idempotency-Key']
        const n = finalizes.push(`${draft}:${body.files.map((f) => f.name).join()}`)
        keys.push(key)
        return give(onFinalize(n), () => {
          const answer = serveFinalize(draft, key, body)
          return give(afterFinalize(n), () => answer)
        })
      }
      if (url.endsWith('/draft')) {
        const names = (JSON.parse(init!.body as string) as { files: Row[] }).files.map((f) => f.name)
        const n = drafts.push(names)
        return give(await onDraft(n), () => json(201, {
          draftId: `d${n}`, expiresInSec: 7200,
          files: names.map((name) => ({ fileId: `d${n}-${name}`, uploadUrl: `https://acct.blob.core.windows.net/staging/d${n}/${name}?sv=2024&sig=x` })),
        }))
      }
      const blob = /staging\/(\w+\/\w+)\?/.exec(url)![1]
      const commit = url.includes('comp=blocklist')
      if (!commit) await onBlock(blob)
      if (broken.has(blob)) return new Response(null, { status: 403 })
      if (commit) {
        blobs.set(blob, staged.get(blob) ?? '')
        uploads.push(blob)
      } else staged.set(blob, await new Response(init!.body).text())
      return new Response(null, { status: 201 })
    })
  })

  afterEach(() => { vi.useRealTimers() })

  /** a uploaded and b failed under draft d1. */
  async function failB(): Promise<void> {
    add('a', 'b')
    broken.add('d1/b')
    expect(await send()).toEqual(incomplete)
    expect([row('a').status, row('b').status]).toEqual(['done', 'failed'])
    broken.clear()
  }

  it('guard: failed row -> Retry -> Send finalizes the same draft', async () => {
    await failB()
    await retry('b')
    expect(await send()).toEqual(submitted)
    expect(drafts).toHaveLength(1)
    expect(entries).toEqual([{ draft: 'd1', email: null, files: ['a:aaa', 'b:bbb'] }])
  })

  describe('finalize with an unknown outcome', () => {
    const lost: Array<[string, () => Reply]> = [
      ['the request rejects', () => new TypeError('Failed to fetch')],
      ['a gateway answers 502 without a problem body', () => new Response('<html>', { status: 502 })],
      ['a gateway answers 408 without a problem body', () => new Response('', { status: 408 })],
      ['the 2xx body is unreadable', () => new Response('{', { status: 201 })],
    ]

    it.each(lost)('%s, then a row is removed: the selection on screen arrives, not a replay of the old one', async (_, reply) => {
      afterFinalize = (n) => (n === 1 ? reply() : undefined)
      add('a', 'b')
      expect((await send()).kind).toBe('error')
      remove('b')
      expect(await send()).toEqual(submitted)
      expect(entries.at(-1)).toEqual({ draft: 'd2', email: null, files: ['a:aaa'] })
    })

    it.each(lost)('%s, nothing changed: the same draft replays, one entry, no second upload', async (_, reply) => {
      afterFinalize = (n) => (n === 1 ? reply() : undefined)
      add('a')
      expect((await send()).kind).toBe('error')
      expect(await send()).toEqual(submitted)
      expect(entries).toHaveLength(1)
      expect(keys).toEqual(['submission-d1', 'submission-d1'])
      expect(uploads).toEqual(['d1/a'])
    })

    it('then the email is corrected: the corrected address arrives', async () => {
      afterFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      add('a')
      await send('bo@exmple.com')
      expect(await send('bo@example.com')).toEqual(submitted)
      expect(entries.at(-1)).toEqual({ draft: 'd2', email: 'bo@example.com', files: ['a:aaa'] })
    })

    it('guard: only blanks or letter case of the email changed: still the same submission', async () => {
      afterFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      add('a')
      await send('bo@example.com')
      expect(await send(' BO@example.com ')).toEqual(submitted)
      expect(entries).toHaveLength(1)
    })

    it('guard: without files, unchanged fields replay: one entry', async () => {
      afterFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      await send('bo@example.com')
      expect(await send('bo@example.com')).toEqual(submitted)
      expect(entries).toHaveLength(1)
    })

    it('without files, the corrected email arrives', async () => {
      afterFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      await send('bo@exmple.com')
      expect(await send('bo@example.com')).toEqual(submitted)
      expect(entries.at(-1)!.email).toBe('bo@example.com')
    })

    it('stays unknown after a later problem answer', async () => {
      afterFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      onFinalize = (n) => (n === 2 ? error(500) : undefined)
      add('a', 'b')
      await send()
      await send()
      remove('b')
      expect(await send()).toEqual(submitted)
      expect(entries.at(-1)!.files).toEqual(['a:aaa'])
    })
  })

  it('guard: a problem 500 stored nothing to replay: fewer rows and a corrected email go on the same draft', async () => {
    onFinalize = (n) => (n === 1 ? error(500) : undefined)
    add('a', 'b')
    await send('bo@exmple.com')
    remove('b')
    expect(await send('bo@example.com')).toEqual(submitted)
    expect(entries).toEqual([{ draft: 'd1', email: 'bo@example.com', files: ['a:aaa'] }])
  })

  it('guard: a 429 without a problem body is no unknown outcome either', async () => {
    onFinalize = (n) => (n === 1 ? new Response('', { status: 429 }) : undefined)
    add('a', 'b')
    await send()
    remove('b')
    expect(await send()).toEqual(submitted)
    expect(entries).toEqual([{ draft: 'd1', email: null, files: ['a:aaa'] }])
  })

  it('a firewall 403 without a problem body is final: the next Send uploads to a new draft', async () => {
    onFinalize = (n) => (n === 1 ? new Response('<html>', { status: 403 }) : undefined)
    add('a')
    expect(await send()).toEqual({ kind: 'closed' })
    expect(await send()).toEqual(submitted)
    expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa'] }])
  })

  it('guard: every Send after a finished one is a new entry (AC-026-2)', async () => {
    expect([await send(), await send()]).toEqual([submitted, submitted])
    expect(entries.map((e) => e.draft)).toEqual(['d1', 'd2'])
  })

  describe('SAS expiry', () => {
    const LIFETIME = 7_200_000

    it('a failed row past the SAS lifetime: Send uploads every row to a new draft', async () => {
      await failB()
      vi.setSystemTime(Date.now() + LIFETIME)
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa', 'b:bbb'] }])
    })

    it('guard: one moment before, the draft is kept', async () => {
      await failB()
      vi.setSystemTime(Date.now() + LIFETIME - 1)
      expect(await send()).toEqual(incomplete)
      expect(drafts).toHaveLength(1)
    })

    it('the lifetime counts from before the draft request', async () => {
      onDraft = (n) => { if (n === 1) vi.setSystemTime(Date.now() + 60_000); return undefined }
      await failB()
      vi.setSystemTime(Date.now() + LIFETIME - 60_000)
      expect(await send()).toEqual(submitted)
      expect(drafts).toHaveLength(2)
    })

    it('guard: every row done past the SAS lifetime still finalizes the kept draft', async () => {
      onFinalize = (n) => (n === 1 ? error(429) : undefined)
      add('a')
      await send()
      vi.setSystemTime(Date.now() + LIFETIME)
      expect(await send()).toEqual(submitted)
      expect(uploads).toEqual(['d1/a'])
    })

    it('past the SAS lifetime a server error drops the draft (the staging blobs may be gone): the next Send uploads again', async () => {
      onFinalize = (n) => (n === 1 ? error(500) : undefined)
      add('a')
      await send()
      vi.setSystemTime(Date.now() + 24 * LIFETIME)
      blobs.clear() // the staging lifecycle ran
      expect((await send()).kind).toBe('error')
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa'] }])
    })

    it.each([409, 429])('guard: a %s past the SAS lifetime keeps the draft (nothing was copied)', async (status) => {
      onFinalize = (n) => (n < 3 ? error(status) : undefined)
      add('a')
      await send()
      vi.setSystemTime(Date.now() + LIFETIME)
      await send()
      expect(await send()).toEqual(submitted)
      expect(uploads).toEqual(['d1/a'])
    })
  })

  describe('done rows without a kept draft', () => {
    it.each([400, 422, 403])('after a permanent %s the next Send uploads every row to the new draft', async (status) => {
      onFinalize = (n) => (n === 1 ? error(status, 'VALIDATION') : undefined)
      add('a', 'b')
      await send()
      remove('b')
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa'] }])
    })

    it.each<[string, () => Reply]>([
      ['refused', () => error(422, 'TRANSFER_SIZE_EXCEEDED')],
      ['lost', () => new TypeError('Failed to fetch')],
      ['unreadable', () => new Response('{', { status: 201 })],
      ['of the wrong length', () => json(201, { draftId: 'd2', expiresInSec: 7200, files: [] })],
    ])('a new draft that is %s leaves the kept one and its rows: remove the added file, Send finalizes d1', async (_, reply) => {
      await failB()
      await retry('b')
      add('c')
      onDraft = () => reply()
      expect((await send()).kind).not.toBe('submitted')
      expect(row('a').status).toBe('done')
      remove('c')
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd1', email: null, files: ['a:aaa', 'b:bbb'] }])
    })
  })

  describe('a row uploading through Retry', () => {
    it('at Send: no new draft while it runs, and never a finalize without the blob', async () => {
      add('b')
      broken.add('d1/b')
      await send()
      broken = new Set(['d2/b'])
      add('c')
      const old = gate()
      const c = gate()
      onBlock = (blob) => (blob === 'd1/b' ? old.wait : blob === 'd2/c' ? c.wait : undefined)
      const retried = retry('b')
      const sent = send()
      await new Promise((r) => setTimeout(r, 20))
      old.open()
      await retried
      c.open()
      expect(await sent).toEqual(incomplete)
      expect(finalizes).toEqual([])
      expect(drafts).toHaveLength(1)
      broken.clear()
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['b:bbb', 'c:ccc'] }])
    })

    it('started while minting: the new draft is not applied', async () => {
      add('b')
      broken.add('d1/b')
      await send()
      broken.clear()
      add('c')
      const draft = gate()
      const old = gate()
      onDraft = async () => { await draft.wait; return undefined }
      onBlock = (blob) => (blob === 'd1/b' ? old.wait : undefined)
      const sent = send()
      const retried = retry('b')
      draft.open()
      expect(await sent).toEqual(incomplete)
      old.open()
      await retried
      expect(uploads).toEqual(['d1/b'])
      expect(await send()).toEqual(submitted)
      expect(entries.at(-1)!.files).toEqual(['b:bbb', 'c:ccc'])
    })
  })

  /** Send with the first draft request held; `change` runs before `reply` answers it. */
  async function whileMinting(change: () => void, reply?: Response): Promise<unknown> {
    const held = gate()
    onDraft = async (n) => { if (n > 1) return undefined; await held.wait; return reply }
    const sent = send()
    change()
    held.open()
    return sent
  }

  /** Send with the first block of `blob` held; `change` runs before it goes on. */
  async function whileUploading(blob: string, change: () => void): Promise<unknown> {
    const held = gate()
    const reached = gate()
    onBlock = (b) => { if (b !== blob) return undefined; reached.open(); return held.wait }
    const sent = send()
    await reached.wait
    change()
    held.open()
    return sent
  }

  describe('rows changed while minting', () => {
    it('a removed row: every other row uploads to its own URL and only those are sent', async () => {
      add('a', 'b', 'c')
      expect(await whileMinting(() => remove('a'))).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd1', email: null, files: ['b:bbb', 'c:ccc'] }])
    })

    it('an added row gets a URL of its own and is sent', async () => {
      add('a')
      expect(await whileMinting(() => add('b'))).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa', 'b:bbb'] }])
    })

    it('a file added to a submission without files is sent, not dropped', async () => {
      expect(await whileMinting(() => add('a'))).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa'] }])
    })

    it('every row removed: no submission', async () => {
      add('a', 'b')
      expect(await whileMinting(() => { remove('a'); remove('b') })).toEqual(incomplete)
      expect(finalizes).toEqual([])
    })

    it('every row removed and another added: not sent without its own Send', async () => {
      add('a')
      expect(await whileMinting(() => { remove('a'); add('b') })).toEqual(incomplete)
      expect([uploads, finalizes]).toEqual([[], []])
      expect(row('b').status).toBe('queued')
    })
  })

  describe('rows changed during the upload', () => {
    it('a removed row is not in the entry', async () => {
      add('a', 'b')
      expect(await whileUploading('d1/b', () => remove('a'))).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd1', email: null, files: ['b:bbb'] }])
    })

    it('every row removed: nothing is submitted until an explicit Send of the empty form', async () => {
      add('a')
      expect(await whileUploading('d1/a', () => remove('a'))).toEqual(incomplete)
      expect(finalizes).toEqual([])
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd1', email: null, files: [] }])
    })

    it('guard: a row added stays unsent and blocks the finalize', async () => {
      add('a')
      expect(await whileUploading('d1/a', () => add('b'))).toEqual(incomplete)
      expect(finalizes).toEqual([])
    })
  })

  describe('leaving the page while sending', () => {
    it('during the draft request: the rows of the next page are neither uploaded nor sent', async () => {
      add('a')
      expect(await whileMinting(() => { leavePage(); add('z') })).toEqual(incomplete)
      expect([uploads, finalizes]).toEqual([[], []])
      expect(row('z').status).toBe('queued')
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['z:zzz'] }])
    })

    it('during the draft request of a submission without files: nothing is submitted, nor the next page', async () => {
      expect(await whileMinting(() => { leavePage(); add('z') })).toEqual(incomplete)
      expect([uploads, finalizes]).toEqual([[], []])
    })

    it('during the upload: nothing is submitted', async () => {
      add('a')
      expect(await whileUploading('d1/a', leavePage)).toEqual(incomplete)
      expect(finalizes).toEqual([])
    })

    it('during the upload of a file that joined an empty Send: nothing is submitted, not even empty', async () => {
      const draft = gate()
      const block = gate()
      const reached = gate()
      onDraft = async (n) => { if (n === 1) await draft.wait; return undefined }
      onBlock = () => { reached.open(); return block.wait }
      const sent = send()
      add('a')
      draft.open()
      await Promise.race([reached.wait, sent])
      leavePage()
      block.open()
      expect(await sent).toEqual(incomplete)
      expect(finalizes).toEqual([])
    })

    it('a refused or lost draft request of the left page shows nothing on the next one', async () => {
      add('a')
      expect(await whileMinting(leavePage, error(404, 'NOT_FOUND'))).toEqual(incomplete)
      drafts = []
      add('a')
      expect(await whileMinting(leavePage, json(201, null))).toEqual(incomplete)
    })

    it('a finalize answered after leaving does not touch the kept draft of the next page', async () => {
      const inFlight = gate()
      const answer = gate()
      const serve = globalThis.fetch
      vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
        const res = await serve(input, init)
        if (String(input).includes('/d1/finalize')) { inFlight.open(); await answer.wait }
        return res
      })
      add('a')
      const old = send()
      await inFlight.wait
      leavePage()
      add('z')
      onFinalize = (n) => (n === 2 ? error(500) : undefined)
      expect((await send()).kind).toBe('error') // keeps d2
      answer.open()
      expect(await old).toEqual(incomplete)
      expect(await send()).toEqual(submitted)
      expect(drafts).toHaveLength(2)
      expect(uploads).toEqual(['d1/a', 'd2/z'])
    })

    it('the next page can send at once, and a left Send that ends does not free its double-send guard', async () => {
      const one = gate()
      const two = gate()
      onDraft = async (n) => { await (n === 1 ? one.wait : n === 2 ? two.wait : undefined); return undefined }
      add('a')
      const old = send()
      leavePage()
      add('z')
      const current = send()
      one.open()
      expect(await old).toEqual(incomplete)
      const third = send()
      two.open()
      expect(await third).toEqual(incomplete)
      expect(await current).toEqual(submitted)
      expect(drafts).toHaveLength(2)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['z:zzz'] }])
    })
  })

  it('two Sends of one page at once create one entry', async () => {
    add('a')
    expect(await Promise.all([send(), send()])).toEqual([submitted, incomplete])
    expect(drafts).toHaveLength(1)
    expect(entries).toHaveLength(1)
  })

  it('guard: a kept draft of another collection is not continued', async () => {
    onFinalize = (n) => (n === 1 ? error(500) : undefined)
    add('a')
    await send()
    expect(await submitToCollection('wxyz6789', { name: 'Bo', email: '' })).toEqual(submitted)
    expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa'] }])
  })
})
```

**CollectPage.test.tsx** — block B, appended:

```ts
// ---- CHORE-collection-resend: what a contributor can do on the page while a Send runs ----

describe('CollectPage while sending (CHORE-collection-resend)', () => {
  const add = (...names: string[]): void => { act(() => { useUploadEngine.getState().addFiles(names.map((name) => ({ name, size: 3 }))) }) }
  const send = async (host: HTMLElement): Promise<void> => {
    await act(async () => { (host.querySelector('.cp-submit') as HTMLButtonElement).click() })
    await flush()
  }

  /** Answers the page read and the drafts; the first draft waits for `hold`. */
  function serve(hold?: Promise<void>): { finalized: string[][] } {
    let drafts = 0
    const finalized: string[][] = []
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const url = String(input)
      const names = typeof init?.body === 'string' ? (JSON.parse(init.body) as { files: Array<{ name: string }> }).files.map((f) => f.name) : []
      if (url.endsWith('/finalize')) {
        finalized.push(names)
        return new Response(JSON.stringify({ collectorName: 'Ana' }), { status: 201 })
      }
      if (!url.endsWith('/draft')) return withSetup({ requireName: false, requireFiles: false })()
      const n = drafts += 1
      if (n === 1) await hold
      return new Response(JSON.stringify({ draftId: `d${n}`, expiresInSec: 7200, files: names.map((name) => ({ fileId: `d${n}-${name}`, uploadUrl: 'https://stub.blob.local/x' })) }), { status: 201 })
    })
    return { finalized }
  }

  function gate(): { wait: Promise<void>; open: () => void } {
    let open = (): void => {}
    const wait = new Promise<void>((r) => { open = r })
    return { wait, open }
  }

  it('leaving during the draft request and coming back: the file staged on the new page is not sent until its own Send', async () => {
    const held = gate()
    const { finalized } = serve(held.wait)
    fakeUploadDone()
    const first = render('abcd2345')
    await flush()
    add('old.txt')
    await send(first.host)
    first.cleanup()
    const again = render('abcd2345')
    try {
      await flush()
      add('new.txt')
      held.open()
      await flush()
      await flush()
      expect(finalized).toEqual([])
      expect(useUploadEngine.getState().files[0].status).toBe('queued')
      await send(again.host)
      expect(finalized).toEqual([['new.txt']])
      expect(again.host.textContent).toContain('Your files are in.')
    } finally { again.cleanup() }
  })

  it('a row removed with its ✕ during the upload is not sent', async () => {
    const { finalized } = serve()
    const held = gate()
    useUploadEngine.setState({
      start: async () => {
        await held.wait
        useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'done' as const })) }))
      },
    })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      add('a.txt', 'b.txt')
      await send(host)
      act(() => { (host.querySelector('[aria-label="Remove a.txt"]') as HTMLButtonElement).click() })
      held.open()
      await flush()
      await flush()
      expect(finalized).toEqual([['b.txt']])
    } finally { cleanup() }
  })

  it('every row removed with its ✕ during the upload: the form stays, nothing is submitted', async () => {
    const { finalized } = serve()
    const held = gate()
    useUploadEngine.setState({ start: () => held.wait })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      add('a.txt')
      await send(host)
      act(() => { (host.querySelector('[aria-label="Remove a.txt"]') as HTMLButtonElement).click() })
      held.open()
      await flush()
      await flush()
      expect(finalized).toEqual([])
      expect((host.querySelector('.cp-submit') as HTMLButtonElement).disabled).toBe(false)
    } finally { cleanup() }
  })

  it('two submits in one tick create one entry', async () => {
    const { finalized } = serve()
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      const form = host.querySelector('form')!
      act(() => { for (let i = 0; i < 2; i += 1) form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })) })
      await flush()
      await flush()
      expect(finalized).toEqual([[]])
      expect(host.textContent).toContain('Your files are in.')
    } finally { cleanup() }
  })
})
```

## 5. Open Questions / Risks

- **Review round 1:** past the SAS lifetime the code as planned also dropped an unknown outcome (bodyless 5xx/408), so an unchanged re-Send made a second entry. Fixed in the D7 table and in submission.ts; the submission.ts listing and the counts above are those of the first commit.
- **Residual (pre-existing):** name and email are read at the click; a correction typed during the upload is not sent. A malformed upload URL makes the engine throw outside its own try and leaves the row uploading.
- **Follow-up:** sendTransfer.ts drops an unknown outcome past the SAS lifetime in the same way.

- **Residual:** a second entry after an unknown outcome plus an edit (D5). An invalidField answer after an unknown outcome also mints and re-uploads.
- **Residual (pre-existing):** rows and fields stay editable during the finalize request; what is removed then is still in the entry, what is added then is not. Leaving the page during it does not recall it.
- **Residual (server, read from code, not reproduced):** the middleware saves the replay with the request's abort token. If the client disconnects after the entry was saved, no replay exists: an identical re-Send with files hits the file primary key (FileItem.Id = fileId) and fails with 500 until the SAS lifetime ends, then re-uploads (second entry); without files it creates a second entry at once. The same follows an event-publish failure after the save. There is also no lock against two concurrent requests with one key. Follow-up: save with CancellationToken.None, store the replay with the entry.
- **Residual:** a deterministic problem 5xx keeps the draft until the SAS lifetime ends; changing the selection or reloading leaves it. After a rejected request or an unreadable 2xx it is kept past it too.
- A cut-off upload loop ends by itself (its rows and handles are gone). Orphan drafts expire with staging.
- uploadIncomplete stays silent in the UI (an uploading or removed row); a message would need an i18n key.
- Other features that mint drafts are out of scope.
- **Docs at close-out:** US-026-01: happy path 2 and edge cases (a re-Send continues the draft; a new draft re-uploads every row; what is staged at finalize is sent; leaving cancels; an unknown outcome plus an edit may create a second entry). US-026-02 (the corrected re-send after a refused field keeps the draft). US-026-03 (a double Send is one entry). TA-7.1 re-send sentence: applies to collections, with the D6 difference. PROGRESS entry. Landing plan section 5 follow-up 2: closed by this task.
