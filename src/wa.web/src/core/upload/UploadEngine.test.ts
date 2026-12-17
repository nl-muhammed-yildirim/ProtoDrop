import { beforeEach, describe, expect, it, vi } from 'vitest'

import { clientTelemetryLog } from '../telemetry/clientTelemetry'
import { BLOCK_SIZE_BYTES, MAX_ATTEMPTS, RETRY_BACKOFF_MS, fileAttempts, setSleepFnForTests, useUploadEngine, type Draft } from './UploadEngine'
import { formatBytes } from './formatBytes'

// T-013-03: browser Azure builds reference self; Node test env lacks it → SDK drops statusCode.
;(globalThis as Record<string, unknown>).self = globalThis

const state = () => useUploadEngine.getState()

// ── T-001-06 harness: capture every request the real BlockBlobClient makes against a stubbed fetch. ───────────────
interface CaptureEntry { method: string; url: string; bodyBytes: number | null; blobType: string | null }

let entries: CaptureEntry[] = []
function stageUrl(url: string): boolean { return url.includes('comp=block') && !url.includes('comp=blocklist') }
function commitUrl(url: string): boolean { return url.includes('comp=blocklist') }

/** blockid query param is base64 of `${offset.padStart(14,'0')}:${fileSize}` — decode to the offset (field 0). */
function stagedOffsetOf(url: string): number {
  const id = new URL(url).searchParams.get('blockid')
  if (id == null) throw new Error(`no blockid in stage url: ${url}`)
  return Number(atob(id).split(':')[0])
}

function stubFetch(responder?: (req: Request) => Response): void {
  entries = [] // fresh capture per test — vi.stubGlobal is NOT auto-restore, so reset explicitly here
  vi.stubGlobal(
    'fetch',
    async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const req = new Request(input as string, init ?? undefined)
      let bodyBytes: number | null = null
      if (req.body != null) {
        const buf = await req.arrayBuffer()
        bodyBytes = buf.byteLength
      }
      entries.push({ method: req.method, url: req.url, bodyBytes, blobType: req.headers.get('x-ms-blob-type') })
      return responder ? responder(req) : new Response(null, { status: 201 })
    },
  )
}

function makeDraft(urls: string[]): Draft {
  return { draftId: 'd1', expiresInSec: 7200, files: urls.map((uploadUrl) => ({ fileId: crypto.randomUUID(), uploadUrl })) }
}

beforeEach(() => {
  state().reset()
  setSleepFnForTests(async () => {}) // FR-001-6 backoff is delay-injected — no test waits real seconds (T-001-08)
})

// ── Staging (T-001-01, TA-8.3) — unchanged. ───────────────────────────────────────────────────────────────────────
describe('UploadEngine staging (T-001-01, TA-8.3)', () => {
  it('removing one of two staged files updates the list and total immediately', () => {
    const s = state()
    s.addFiles([{ name: 'a.bin', size: 4 * 1024 * 1024 }, { name: 'b.bin', size: 8 * 1024 * 1024 }])

    const [first] = state().files
    state().remove(first.id)

    const after = state()
    expect(after.files).toHaveLength(1)
    expect(after.files[0].name).toBe('b.bin')
    expect(after.overall.totalBytes).toBe(8 * 1024 * 1024) // recomputed, not stale
    expect(after.overall.sentBytes).toBe(0)
  })

  it('keeps two files with the same name in selection order (EC-001-2)', () => {
    const s = state()
    s.addFiles([{ name: 'report.pdf', size: 100 }, { name: 'notes.txt', size: 50 }])
    s.addFiles([{ name: 'report.pdf', size: 777 }])

    const files = state().files
    expect(files.map((f) => f.name)).toEqual(['report.pdf', 'notes.txt', 'report.pdf'])
    // Order survives to finalize payload order.
    expect(files[2].size).toBe(777)
  })

  it('stages a 0-byte file without error and renders "0 B" (EC-001-3)', () => {
    state().addFiles([{ name: 'empty.bin', size: 0 }])

    const files = state().files
    expect(files).toHaveLength(1)
    expect(formatBytes(files[0].size)).toBe('0 B')
    expect(state().overall.totalBytes).toBe(0)
  })

  it('staging keeps status queued and progress 0 — no upload started', () => {
    state().addFiles([{ name: 'x.bin', size: 16 }])

    const [f] = state().files
    expect(f.status).toBe('queued')
    expect(f.progress).toBe(0)
  })

  it('resets to the empty drop-zone state (removing the last file)', () => {
    state().addFiles([{ name: 'x.bin', size: 16 }])
    const [f] = state().files
    state().remove(f.id)

    expect(state().files).toHaveLength(0)
    expect(state().overall).toEqual({ sentBytes: 0, totalBytes: 0 })
  })
})

// ── Upload loop (T-001-06, TA-8.3): real BlockBlobClient, stubbed fetch. ──────────────────────────────────────────
describe('UploadEngine upload loop (T-001-06, TA-8.3)', () => {
  it('start uploads queued files to completion via the block path', async () => {
    stubFetch()
    state().addFiles([
      { name: 'x.bin', size: 16, file: new File(['x'.repeat(16)], 'x.bin') },
      { name: 'y.bin', size: 32, file: new File(['x'.repeat(32)], 'y.bin') },
    ])

    await state().start(makeDraft([`https://host/c/x?sv=2024&sp=cwr`, `https://host/c/y?sv=2024&sp=cwr`]))

    expect(state().files.every((f) => f.status === 'done')).toBe(true)
    expect(state().overall).toEqual({ sentBytes: 48, totalBytes: 48 })
    // Each file went through exactly one stage PUT + one commit — the block path is the only path (FR-001-7).
    for (const mark of ['/x?', '/y?']) {
      expect(entries.filter((e) => e.url.includes(mark) && stageUrl(e.url))).toHaveLength(1)
      expect(entries.filter((e) => e.url.includes(mark) && commitUrl(e.url))).toHaveLength(1)
    }
  })

  it('retry resumes a failed file — progress is preserved, not reset (FR-001-5)', async () => {
    const size = BLOCK_SIZE_BYTES * 2 // two blocks; the second block's stage dies while the network is down
    let killSecondBlock = true
    stubFetch((req) => (killSecondBlock && stageUrl(req.url) && stagedOffsetOf(req.url) !== 0 ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 })))
    const [id] = state().addFiles([{ name: 'big.bin', size, file: new File(['x'.repeat(size)], 'big.bin') }])

    await state().start(makeDraft([`https://host/c/big?sv=2024&sp=cwr`]))

    // First block completed before the second stage was killed — progress frozen at those bytes, NOT reset to 0.
    expect(state().files[0].status).toBe('failed')
    expect(state().files[0].progress).toBe(BLOCK_SIZE_BYTES / size)
    expect(state().overall.sentBytes).toBe(BLOCK_SIZE_BYTES)

    const runLength = entries.length
    killSecondBlock = false // retry: network back, all stages succeed
    await state().retry(id)

    expect(state().files[0].status).toBe('done')
    expect(state().files[0].progress).toBe(1)
    expect(state().overall.sentBytes).toBe(size)
    // Only the unfinished block is re-sent — finished bytes are not re-uploaded.
    const replay = entries.slice(runLength).filter((e) => e.method === 'PUT' && stageUrl(e.url))
    expect(replay.map((e) => stagedOffsetOf(e.url)).sort((a, b) => a - b)).toEqual([BLOCK_SIZE_BYTES])
  })
})

// ── Exit checks (T-001-06 task doc). ──────────────────────────────────────────────────────────────────────────────
describe('UploadEngine exit checks (T-001-06)', () => {
  it('a 25 MB file uploads via multiple 8 MiB blocks — never one giant PUT', async () => {
    const size = 25 * 1024 * 1024 // > CHUNK_THRESHOLD_BYTES → block path required (FR-001-7)
    stubFetch()
    state().addFiles([{ name: 'big.bin', size, file: new File(['x'.repeat(size)], 'big.bin') }])

    await state().start(makeDraft([`https://host/c/big?sv=2024&sp=cwr`]))

    const stages = entries.filter((e) => e.method === 'PUT' && stageUrl(e.url))
    expect(stages).toHaveLength(4) // 8 MiB ×3 + 1 MiB — exactly the block plan for 25 MB
    expect([...stages.map((e) => stagedOffsetOf(e.url))].sort((a, b) => a - b)).toEqual([0, BLOCK_SIZE_BYTES, BLOCK_SIZE_BYTES * 2, BLOCK_SIZE_BYTES * 3])
    expect(Math.max(...stages.map((e) => e.bodyBytes ?? 0))).toBe(BLOCK_SIZE_BYTES) // no request carries more than one block
    expect(entries.filter((e) => commitUrl(e.url))).toHaveLength(1) // single commit with the full block list
    expect(state().files[0].status).toBe('done')
    expect(state().overall.sentBytes).toBe(size)
  })

  it('files upload strictly one at a time — A is done before B starts', async () => {
    const size = BLOCK_SIZE_BYTES + 5 // two blocks each; real block sizes so both files use the pool path
    let snapshotAtBStart: Array<'queued' | 'uploading' | 'done' | 'failed'> = []
    stubFetch((req) => {
      if (snapshotAtBStart.length === 0 && req.url.includes('/b?')) snapshotAtBStart = state().files.map((f) => f.status)
      return new Response(null, { status: 201 })
    })
    state().addFiles([
      { name: 'a.bin', size, file: new File(['x'.repeat(size)], 'a.bin') },
      { name: 'b.bin', size, file: new File(['x'.repeat(size)], 'b.bin') },
    ])

    await state().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`, `https://host/c/b?sv=2024&sp=cwr`]))

    const lastA = entries.reduce((acc, e) => Math.max(acc, e.url.includes('/a?') ? entries.indexOf(e) : acc), -1)
    const firstB = entries.findIndex((e) => e.url.includes('/b?'))
    expect(lastA).toBeGreaterThanOrEqual(0) // A actually uploaded (stages + commit captured)
    expect(firstB).toBeGreaterThan(lastA) // every one of A's requests, including its commit, precedes B's first request
    // At the moment B's first block hits the network: A is done and B has just started.
    expect(snapshotAtBStart).toEqual(['done', 'uploading'])
  })

  it('killing the network mid-file then re-running resumes — finished bytes are not re-uploaded (FR-001-5)', async () => {
    const size = BLOCK_SIZE_BYTES * 3 // three blocks; only offset 0 survives run 1 (network dies mid-file)
    let killNonZeroBlocks = true
    stubFetch((req) => (killNonZeroBlocks && stageUrl(req.url) && stagedOffsetOf(req.url) !== 0 ? new Response('timeout', { status: 408 }) : new Response(null, { status: 201 })))
    const [id] = state().addFiles([{ name: 'big.bin', size, file: new File(['x'.repeat(size)], 'big.bin') }])

    await state().start(makeDraft([`https://host/c/big?sv=2024&sp=cwr`]))

    expect(state().files[0].status).toBe('failed')
    // Progress frozen at last completed bytes — neither 0 nor 1.
    expect(state().files[0].progress).toBe(BLOCK_SIZE_BYTES / size)
    const runLength = entries.length
    killNonZeroBlocks = false // network back — the retry re-runs only what had not completed
    await state().retry(id)

    expect(state().files[0].status).toBe('done')
    expect(state().overall.sentBytes).toBe(size)
    // Only the blocks that had NOT completed in the killed run are staged again — finished bytes never re-uploaded.
    const replay = entries.slice(runLength).filter((e) => e.method === 'PUT' && stageUrl(e.url))
    expect(replay.map((e) => stagedOffsetOf(e.url)).sort((a, b) => a - b)).toEqual([BLOCK_SIZE_BYTES, BLOCK_SIZE_BYTES * 2])
  })
})

// ── Per-block retry + backoff (T-001-08, FR-001-6): real BlockBlobClient, delay-injected. ────────────────────────
describe('UploadEngine retry/backoff (T-001-08)', () => {
  it('a block failing 5 times marks the row failed with Retry; sibling files continue unaffected (AC-001-3)', async () => {
    const size = 16 // one block per file — smallest real path through the pool
    stubFetch((req) => (stageUrl(req.url) && req.url.includes('/a?') ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 })))
    const [idA] = state().addFiles([
      { name: 'a.bin', size, file: new File(['x'.repeat(size)], 'a.bin') },
      { name: 'b.bin', size, file: new File(['y'.repeat(size)], 'b.bin') },
    ])

    await state().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`, `https://host/c/b?sv=2024&sp=cwr`]))

    const aStages = entries.filter((e) => stageUrl(e.url) && e.url.includes('/a?'))
    expect(aStages).toHaveLength(MAX_ATTEMPTS) // exactly 5 requests for the one block — deterministic IDs keep re-issuing idempotent (FR-001-6)
    const record = fileAttempts.get(idA)
    expect(record?.retries).toBe(MAX_ATTEMPTS - 1) // FR-001-6 counter — T-001-10's upload_failed payload reads this.
    expect(record?.lastErrorCode ?? '').not.toBe('') // TA-10.2 last error code recorded for the same emission.
    expect(state().files[0].status).toBe('failed') // row-local failure — no global state (FR-001-6)
    expect(state().files[1].status).toBe('done') // sibling B ran to completion after A's run settled (AC-001-3)
  })

  it('backoff waits the exact FR-001-6 schedule between attempts — no wait before attempt 1 or after the last', async () => {
    const waits: number[] = []
    setSleepFnForTests(async (ms) => { waits.push(ms) }) // capture instead of sleeping — real ms would blow the 5 s timeout.
    stubFetch(() => new Response('timeout', { status: 408 }))
    state().addFiles([{ name: 'a.bin', size: 16, file: new File(['x'.repeat(16)], 'a.bin') }])

    await state().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`]))

    expect(waits).toEqual([...RETRY_BACKOFF_MS]) // 0.5 s, 1 s, 2 s, 4 s (capped) — exact order, MAX_ATTEMPTS-1 waits for MAX_ATTEMPTS requests (TA-8.3)
  })

  it('retry after a partial failure re-enters skipping finished bytes — no finished block re-uploaded (FR-001-5/6)', async () => {
    const size = BLOCK_SIZE_BYTES * 2 // two blocks; the second block's stage dies while the network is down.
    let killSecondBlock = true
    stubFetch((req) => (killSecondBlock && stageUrl(req.url) && stagedOffsetOf(req.url) !== 0 ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 })))
    const [id] = state().addFiles([{ name: 'big.bin', size, file: new File(['x'.repeat(size)], 'big.bin') }])

    await state().start(makeDraft([`https://host/c/big?sv=2024&sp=cwr`]))
    expect(state().files[0].status).toBe('failed')
    expect(fileAttempts.get(id)?.retries).toBe(MAX_ATTEMPTS - 1) // the first run burned its full FR-001-6 budget...

    const runLength = entries.length
    killSecondBlock = false // network back — retry() re-arms the counter and resumes from the last completed block.
    await state().retry(id)

    expect(state().files[0].status).toBe('done')
    expect(fileAttempts.get(id)?.retries).toBe(0) // fresh run recorded no new retries (T-001-10 counts per failure run, not cumulative).
    const replay = entries.slice(runLength).filter((e) => e.method === 'PUT' && stageUrl(e.url))
    expect(replay.map((e) => stagedOffsetOf(e.url)).sort((a, b) => a - b)).toEqual([BLOCK_SIZE_BYTES]) // only the unfinished offset re-sent.
  })

  it('the row-local state machine reaches every FR status — queued → uploading → done/failed (T-001-08 exit check)', async () => {
    const size = 16
    stubFetch((req) => (stageUrl(req.url) && req.url.includes('/b?') ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 })))
    const [idA, idB] = state().addFiles([
      { name: 'a.bin', size, file: new File(['x'.repeat(size)], 'a.bin') },
      { name: 'b.bin', size, file: new File(['y'.repeat(size)], 'b.bin') },
    ])
    const seenA: string[] = ['queued'] // queued is the staged status (T-001-01) — predates subscribing.
    const seenB: string[] = ['queued']
    let unsub = () => {}
    unsub = useUploadEngine.subscribe((s) => { for (const f of s.files) if (f.id === idA || f.id === idB) (f.id === idA ? seenA : seenB).push(f.status) })

    await state().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`, `https://host/c/b?sv=2024&sp=cwr`]))
    unsub()

    expect(seenA).toContain('uploading') // queued → uploading happened live (serialization: B only starts after A settles).
    expect(seenA[seenA.length - 1]!).toBe('done') // A's final state.
    expect(seenB).toContain('uploading')
    expect(seenB[seenB.length - 1]!).toBe('failed') // B's final state — row-local, no shared failure flag (FR-001-6).
  })

  it('final failure emits upload_failed once (T-012-02, TA-10.2)', async () => {
    const size = 16 // one block per file — smallest real path through the pool
    clientTelemetryLog.splice(0) // module-level record — keep tests hermetic.
    stubFetch((req) => (stageUrl(req.url) && req.url.includes('/a?') ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 })))
    const [idA] = state().addFiles([{ name: 'a.bin', size, file: new File(['x'.repeat(size)], 'a.bin') }])

    await state().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`]))

    // Exactly one upload_failed entry — the outer catch after Promise.all(workers) is the only emission site.
    const uploadFailed = clientTelemetryLog.filter((e) => e.event === 'upload_failed')
    expect(uploadFailed).toHaveLength(1)
    expect(uploadFailed[0].props).toEqual({ fileId: idA, retries: MAX_ATTEMPTS - 1 }) // the file's retry count from fileAttempts.
  })

  it('no-file early return does NOT emit upload_failed (T-012-02)', async () => {
    clientTelemetryLog.splice(0) // module-level record — keep tests hermetic.
    stubFetch()
    state().addFiles([{ name: 'a.bin', size: 16 }]) // no File registered — stagedHandles.get(id) is undefined.

    await state().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`]))

    expect(state().files[0].status).toBe('failed') // the no-file early return at L114 marks it failed...
    expect(clientTelemetryLog.filter((e) => e.event === 'upload_failed')).toHaveLength(0) // ...but must NOT emit.
  })
})

// ── Blob-down detection (T-013-03, FR-013-3): block-level blob 503 → reason on upload_failed. ───────────────────
describe('UploadEngine blob-down detection (T-013-03)', () => {
  it('a block failing on blob 503 runs the full retry ladder then emits upload_failed with reason blob_unavailable', async () => {
    const waits: number[] = []
    setSleepFnForTests(async (ms) => { waits.push(ms) }) // capture instead of sleeping — real ms would blow the 5 s timeout.
    clientTelemetryLog.splice(0) // module-level record — keep tests hermetic.
    stubFetch((req) => (stageUrl(req.url) ? new Response('blob down', { status: 503 }) : new Response(null, { status: 201 })))
    const [idA] = state().addFiles([{ name: 'a.bin', size: 16, file: new File(['x'.repeat(16)], 'a.bin') }])

    await state().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`]))

    const aStages = entries.filter((e) => stageUrl(e.url) && e.url.includes('/a?'))
    expect(aStages).toHaveLength(MAX_ATTEMPTS) // the 5-retry ladder ran (FR-013-3: detection at block level, no new machinery)
    expect(waits).toEqual([...RETRY_BACKOFF_MS]) // exact FR-001-6 schedule — no wait before attempt 1 or after the last.
    expect(state().files[0].status).toBe('failed') // row-local failure (FR-013-3: no global degradation flag)
    const uploadFailed = clientTelemetryLog.filter((e) => e.event === 'upload_failed')
    expect(uploadFailed).toHaveLength(1)
    // T-013-03: the reason distinguishes "storage unavailable" (T-013-04's row-local copy) from a generic failure.
    expect(uploadFailed[0].props).toEqual({ fileId: idA, retries: MAX_ATTEMPTS - 1, reason: 'blob_unavailable' })
  })

  it('a non-503 block failure keeps the T-012-02 payload — no reason key', async () => {
    clientTelemetryLog.splice(0) // module-level record — keep tests hermetic.
    stubFetch((req) => (stageUrl(req.url) ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 })))
    const [idA] = state().addFiles([{ name: 'a.bin', size: 16, file: new File(['x'.repeat(16)], 'a.bin') }])

    await state().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`]))

    const uploadFailed = clientTelemetryLog.filter((e) => e.event === 'upload_failed')
    expect(uploadFailed).toHaveLength(1)
    expect(uploadFailed[0].props).toEqual({ fileId: idA, retries: MAX_ATTEMPTS - 1 }) // unchanged for non-blob failures (T-012-02 contract).
  })

  it('a retry after a blob-down failure re-arms the flag — success emits no upload_failed', async () => {
    const size = BLOCK_SIZE_BYTES // ONE block → one worker, so retries == MAX_ATTEMPTS - 1 (multi-block files accumulate per-block counts — T-012-02 semantics). First run dies on 503; second run: network back.
    let blobDown = true
    clientTelemetryLog.splice(0)
    stubFetch((req) => (blobDown && stageUrl(req.url) ? new Response('blob down', { status: 503 }) : new Response(null, { status: 201 })))
    const [id] = state().addFiles([{ name: 'big.bin', size, file: new File(['x'.repeat(size)], 'big.bin') }])

    await state().start(makeDraft([`https://host/c/big?sv=2024&sp=cwr`]))
    expect(state().files[0].status).toBe('failed')
    const firstRun = clientTelemetryLog.filter((e) => e.event === 'upload_failed')
    expect(firstRun[0]?.props).toEqual({ fileId: id, retries: MAX_ATTEMPTS - 1, reason: 'blob_unavailable' })

    blobDown = false // storage back — the retry re-arms the flag (T-013-03) so a later non-blob failure is not mislabeled.
    await state().retry(id)
    expect(state().files[0].status).toBe('done')
  })
})

// ── 0-byte files (EC-001-3): one empty Put Blob through the same attempt loop. ────────────────────────────────────
describe('UploadEngine 0-byte file (EC-001-3)', () => {
  const emptyUrl = 'https://host/c/empty?sv=2024&sp=cwr'
  const stageEmpty = () => state().addFiles([{ name: 'empty.bin', size: 0, file: new File([], 'empty.bin') }])
  const toEmpty = () => entries.filter((e) => e.url.includes('/empty?'))

  it('sends exactly one empty BlockBlob PUT to the minted URL, then the row is done', async () => {
    stubFetch()
    stageEmpty()

    await state().start(makeDraft([emptyUrl]))

    expect(entries).toHaveLength(1)
    expect(entries[0].method).toBe('PUT')
    expect(entries[0].url).toBe(emptyUrl) // no comp= parameter: neither a block nor a block list
    expect(entries[0].blobType).toBe('BlockBlob')
    expect(entries[0].bodyBytes ?? 0).toBe(0)
    expect(state().files[0]).toMatchObject({ status: 'done', progress: 1 })
    expect(state().overall).toEqual({ sentBytes: 0, totalBytes: 0 })
  })

  it('uploads next to a non-empty file: one PUT for the empty file, the block path for the other', async () => {
    stubFetch()
    stageEmpty()
    state().addFiles([{ name: 'five.bin', size: 5, file: new File(['12345'], 'five.bin') }])

    await state().start(makeDraft([emptyUrl, 'https://host/c/five?sv=2024&sp=cwr']))

    expect(toEmpty()).toHaveLength(1)
    const five = entries.filter((e) => e.url.includes('/five?'))
    expect(five.filter((e) => stageUrl(e.url))).toHaveLength(1)
    expect(five.filter((e) => commitUrl(e.url))).toHaveLength(1)
    expect(five).toHaveLength(2)
    expect(state().files.map((f) => f.status)).toEqual(['done', 'done'])
    expect(state().overall).toEqual({ sentBytes: 5, totalBytes: 5 })
  })

  it('retries with the block backoff, then fails the row and emits upload_failed once; Retry uploads it', async () => {
    const waits: number[] = []
    setSleepFnForTests(async (ms) => { waits.push(ms) })
    clientTelemetryLog.splice(0)
    let down = true
    stubFetch(() => new Response(null, { status: down ? 404 : 201 }))
    const [id] = stageEmpty()

    await state().start(makeDraft([emptyUrl]))

    expect(entries).toHaveLength(MAX_ATTEMPTS)
    expect(waits).toEqual([...RETRY_BACKOFF_MS])
    expect(state().files[0]).toMatchObject({ status: 'failed', progress: 0, isBlobUnavailable: false })
    expect(fileAttempts.get(id)?.retries).toBe(MAX_ATTEMPTS - 1)
    expect(clientTelemetryLog.filter((e) => e.event === 'upload_failed').map((e) => e.props)).toEqual([{ fileId: id, retries: MAX_ATTEMPTS - 1 }])

    down = false
    await state().retry(id)

    expect(entries).toHaveLength(MAX_ATTEMPTS + 1)
    expect(entries[MAX_ATTEMPTS].url).toBe(emptyUrl)
    expect(state().files[0]).toMatchObject({ status: 'done', progress: 1 })
    expect(fileAttempts.get(id)?.retries).toBe(0)
  })

  it('a blob 503 on the empty PUT sets the degraded flag and the blob_unavailable reason', async () => {
    clientTelemetryLog.splice(0)
    stubFetch(() => new Response('blob down', { status: 503 }))
    const [id] = stageEmpty()

    await state().start(makeDraft([emptyUrl]))

    expect(entries).toHaveLength(MAX_ATTEMPTS)
    expect(state().files[0]).toMatchObject({ status: 'failed', isBlobUnavailable: true })
    expect(clientTelemetryLog.filter((e) => e.event === 'upload_failed').map((e) => e.props)).toEqual([{ fileId: id, retries: MAX_ATTEMPTS - 1, reason: 'blob_unavailable' }])
  })

  it('a transient failure is retried within the same run', async () => {
    let calls = 0
    stubFetch(() => new Response(null, { status: (calls += 1) === 1 ? 408 : 201 }))
    const [id] = stageEmpty()

    await state().start(makeDraft([emptyUrl]))

    expect(entries).toHaveLength(2)
    expect(state().files[0].status).toBe('done')
    expect(fileAttempts.get(id)?.retries).toBe(1)
  })

  it('requeueAll + a new draft uploads the empty file again, to the new URL', async () => {
    stubFetch()
    stageEmpty()
    await state().start(makeDraft([emptyUrl]))

    state().requeueAll()
    await state().start(makeDraft(['https://host/c/empty2?sv=2024&sp=cwr']))

    expect(entries.map((e) => new URL(e.url).pathname)).toEqual(['/c/empty', '/c/empty2'])
    expect(state().files[0].status).toBe('done')
  })

  it('without a File or a minted URL the row fails with no request', async () => {
    stubFetch()
    state().addFiles([{ name: 'nofile.bin', size: 0 }])
    stageEmpty()
    state().addFiles([{ name: 'five.bin', size: 5, file: new File(['12345'], 'five.bin') }])

    await state().start(makeDraft(['https://host/c/nofile?sv=2024&sp=cwr'])) // rows 2 and 3 got no URL

    expect(entries).toHaveLength(0)
    expect(state().files.map((f) => f.status)).toEqual(['failed', 'failed', 'failed'])
  })
})

describe('requeueAll (US-026-01)', () => {
  it('puts every row back to queued with zero progress and no failure flag', () => {
    state().addFiles([{ name: 'a.bin', size: 10 }, { name: 'b.bin', size: 20 }])
    const [a, b] = state().files
    useUploadEngine.setState({ files: [{ ...a, status: 'done', progress: 1 }, { ...b, status: 'failed', progress: 0.5, isBlobUnavailable: true }], overall: { sentBytes: 20, totalBytes: 30 } })

    state().requeueAll()

    expect(state().files.map((f) => [f.status, f.progress, f.isBlobUnavailable])).toEqual([['queued', 0, false], ['queued', 0, false]])
    expect(state().overall).toEqual({ sentBytes: 0, totalBytes: 30 })
  })
})

describe('T-064-05-02 engine', () => {
  /** A fetch that never answers a stage request until its signal aborts; other requests succeed. Records stage urls and aborts. */
  function hangingFetch(log: { staged: string[]; aborted: string[] }): void {
    vi.stubGlobal('fetch', (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const req = new Request(input as string, init ?? undefined)
      if (!stageUrl(req.url)) return Promise.resolve(new Response(null, { status: 201 }))
      log.staged.push(req.url)
      return new Promise<Response>((_resolve, reject) => {
        const signal = (init?.signal ?? req.signal) as AbortSignal
        const onAbort = (): void => { log.aborted.push(req.url); reject(new DOMException('aborted', 'AbortError')) }
        if (signal.aborted) onAbort()
        else signal.addEventListener('abort', onAbort)
      })
    })
  }

  it('remove aborts the file in flight and logs no upload_failed', async () => {
    const log = { staged: [] as string[], aborted: [] as string[] }
    hangingFetch(log)
    clientTelemetryLog.length = 0
    const [id] = state().addFiles([{ name: 'a.bin', size: 16, file: new File(['x'.repeat(16)], 'a.bin') }])
    state().attachUrls({ [id]: 'https://host/c/a?sv=2024&sp=cwr' }, Date.now() + 60_000)

    const run = state().pump()
    await vi.waitFor(() => expect(log.staged).toHaveLength(1))
    state().remove(id)
    await run

    expect(log.aborted).toHaveLength(1)
    expect(state().files).toHaveLength(0)
    expect(clientTelemetryLog.filter((e) => e.event === 'upload_failed')).toHaveLength(0)
  })

  it('a removed queued row is not uploaded by start', async () => {
    stubFetch()
    const [a, b] = state().addFiles([
      { name: 'a.bin', size: 16, file: new File(['x'.repeat(16)], 'a.bin') },
      { name: 'b.bin', size: 16, file: new File(['x'.repeat(16)], 'b.bin') },
    ])
    const run = state().start(makeDraft(['https://host/c/a?sv=2024&sp=cwr', 'https://host/c/b?sv=2024&sp=cwr']))
    state().remove(b) // removed while A is in flight
    await run

    expect(state().files.map((f) => f.id)).toEqual([a])
    expect(entries.filter((e) => e.url.includes('/b?'))).toHaveLength(0)
  })

  it('rows attached to a running pump join it', async () => {
    stubFetch()
    const [a] = state().addFiles([{ name: 'a.bin', size: 16, file: new File(['x'.repeat(16)], 'a.bin') }])
    state().attachUrls({ [a]: 'https://host/c/a?sv=2024&sp=cwr' }, Date.now() + 60_000)
    const run = state().pump()
    const [b] = state().addFiles([{ name: 'b.bin', size: 16, file: new File(['x'.repeat(16)], 'b.bin') }])
    state().attachUrls({ [b]: 'https://host/c/b?sv=2024&sp=cwr' }, Date.now() + 60_000)
    expect(state().pump()).toBe(run) // one runner
    await run

    expect(state().files.map((f) => f.status)).toEqual(['done', 'done'])
  })

  it('uploads one file at a time', async () => {
    let maxUploading = 0
    stubFetch(() => {
      maxUploading = Math.max(maxUploading, state().files.filter((f) => f.status === 'uploading').length)
      return new Response(null, { status: 201 })
    })
    const ids = state().addFiles([
      { name: 'a.bin', size: 16, file: new File(['x'.repeat(16)], 'a.bin') },
      { name: 'b.bin', size: 16, file: new File(['x'.repeat(16)], 'b.bin') },
      { name: 'c.bin', size: 16, file: new File(['x'.repeat(16)], 'c.bin') },
    ])
    state().attachUrls(Object.fromEntries(ids.map((id, i) => [id, `https://host/c/f${i}?sv=2024&sp=cwr`])), Date.now() + 60_000)

    await state().pump()

    expect(maxUploading).toBe(1)
    expect(state().files.every((f) => f.status === 'done')).toBe(true)
  })

  it('requeue resumes after the last finished block', async () => {
    const size = BLOCK_SIZE_BYTES * 2
    let kill = true
    stubFetch((req) => (kill && stageUrl(req.url) && stagedOffsetOf(req.url) !== 0 ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 })))
    const [id] = state().addFiles([{ name: 'big.bin', size, file: new File(['x'.repeat(size)], 'big.bin') }])
    state().attachUrls({ [id]: 'https://host/c/big?sv=2024&sp=cwr' }, Date.now() + 60_000)
    await state().pump()
    expect(state().files[0].status).toBe('failed')
    const runLength = entries.length

    kill = false
    state().requeue(id)
    expect(state().files[0].status).toBe('queued')
    await state().pump()

    expect(state().files[0].status).toBe('done')
    const replay = entries.slice(runLength).filter((e) => e.method === 'PUT' && stageUrl(e.url))
    expect(replay.map((e) => stagedOffsetOf(e.url))).toEqual([BLOCK_SIZE_BYTES])
  })

  it('urlState tells none, valid and expired', () => {
    const [id] = state().addFiles([{ name: 'a.bin', size: 1 }])
    expect(state().urlState(id)).toBe('none')
    state().attachUrls({ [id]: 'https://host/c/a' }, Date.now() + 60_000)
    expect(state().urlState(id)).toBe('valid')
    state().attachUrls({ [id]: 'https://host/c/a2' }, Date.now() - 1)
    expect(state().urlState(id)).toBe('expired')
  })
})

describe('formatBytes (TA-8.5, 1024-based)', () => {
  it('formats bytes in the right unit', () => {
    expect(formatBytes(0)).toBe('0 B')
    expect(formatBytes(512)).toBe('512 B')
    expect(formatBytes(1024)).toBe('1.00 KB')
    expect(formatBytes(8 * 1024 * 1024)).toBe('8.00 MB')
    expect(formatBytes(5 * 1024 ** 3)).toBe('5.00 GB')
  })
})
