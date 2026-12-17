import { BlockBlobClient } from '@azure/storage-blob'

import { create } from 'zustand'

import { trackClientEvent } from '../telemetry/clientTelemetry'

/**
 * UploadEngine store — the exact TA-8.3 contract (T-001-01).
 * State: `{ files: [{id, name, size, status, progress}], overall: {sentBytes, totalBytes} }`.
 * API: `start(draft)`, `retry(fileId)`, `remove(fileId)`, `reset()` + staging (`addFiles`).
 * T-001-06 adds the block-upload loop (TA-8.3): 8 MiB blocks staged per file with a worker pool of 4,
 * files serialized one at a time; progress is bytes-based and frozen on failure so `retry` resumes
 * from the last completed block (FR-001-5). T-001-08 adds per-block retry: each block gets up to 5 total
 * attempts with backoff RETRY_BACKOFF_MS before the row turns failed; per-file attempt counts are
 * tracked in `fileAttempts` for T-001-10's finalize payload (FR-001-6).
 * T-064-05-02 (US-064-05): a file in flight can be aborted (`remove`, `reset`); URLs can be attached later to rows
 * that were staged first (`attachUrls`, `urlState`); `pump()` is one runner that picks the next queued row with a
 * valid URL, one file at a time; `requeue(id)` puts a failed row back in the line.
 */

export type FileStatus = 'queued' | 'uploading' | 'done' | 'failed'

/** Frozen web constants — docs/Open-Decisions-and-Constants.md Part 2 (TA-8.3) + FR-001-7. */
export const BLOCK_SIZE_BYTES = 8 * 1024 * 1024 // block size (browser upload)
export const MAX_PARALLEL_BLOCKS = 4 // parallelism per file, files serialized
/** FR-001-7: uploads above this never go as a single PUT — the block path is the only path. */
export const CHUNK_THRESHOLD_BYTES = 10 * 1024 * 1024
/** FR-001-6 (T-001-08): a block gets up to 5 total requests — the initial try plus one retry per delay below. */
export const MAX_ATTEMPTS = 5
/** Retry delays in ms, applied between consecutive attempts: 0.5 s → 4 s exponential (T-001-08). */
export const RETRY_BACKOFF_MS = [500, 1000, 2000, 4000] as readonly number[]

export interface StagedFile {
  id: string
  name: string
  size: number
  /** queued|uploading|done/failed (TA-8.3) */
  status: FileStatus
  /** Bytes-based progress, 0..1 — `size * progress` is the bytes already sent. */
  progress: number
  /** T-013-04 (FR-013-3): true when the failure was a blob 503 after the retry ladder — the row renders the degraded copy. */
  isBlobUnavailable?: boolean
}

export interface DraftFile { fileId: string; uploadUrl: string }
export interface Draft { draftId: string; expiresInSec: number; files: DraftFile[] }

interface UploadEngineState { files: StagedFile[]; overall: { sentBytes: number; totalBytes: number } }

interface UploadEngineActions {
  addFiles(entries: Array<{ name: string; size: number; file?: File }>): string[]
  start(draft: Draft): Promise<void>
  retry(fileId: string): Promise<void>
  remove(fileId: string): void
  /** Puts every staged row back to queued with its saved progress, resume offsets, attempts and URL cleared, so the next start() uploads all of them (US-026-01: a new draft needs every blob). */
  requeueAll(): void
  reset(): void
  /** Gives rows that are still staged their upload URL (one per row id). A row that already had a URL starts again at 0 bytes (its blob is under a new URL). */
  attachUrls(urls: Record<string, string>, expiresAtMs: number): void
  /** none: no URL for the row; valid: URL not expired; expired: past its lifetime. */
  urlState(id: string): 'none' | 'valid' | 'expired'
  /** A failed row goes back to queued and keeps its finished blocks, so it resumes in turn. */
  requeue(fileId: string): void
  /**
   * The single runner: uploads queued rows that have a valid URL, one at a time, re-reading the list every turn. Rows added while it runs join it.
   * `canStart` is asked before every new file: false = no new file starts (the one in flight goes on); the landing uses it for U-02.
   */
  pump(canStart?: () => boolean): Promise<void>
}

export const stagedHandles = new Map<string, File>() // drop zone registers real Files by staged id; start() reads them
// Minted upload URLs survive staging removals so retry can re-enter the same block path (FR-001-5).
const uploadUrls = new Map<string, string>()
/** T-064-05-02: when each minted URL stops working (epoch ms). */
const urlExpiry = new Map<string, number>()
/** T-064-05-02: one controller per file in flight, so remove/reset can stop it. */
const aborts = new Map<string, AbortController>()
let pumping: Promise<void> | null = null
// Within-session resume (FR-001-5): successful blocks survive failure — the engine skips offsets already sent.
const completedOffsets = new Map<string, Set<number>>()
/** FR-001-6 telemetry plumbing (T-001-08 → T-001-10 finalize payload): per-file retry counts + last error code; stage failures only — commit retries are re-entry via `retry(fileId)`. */
export const fileAttempts = new Map<string, { retries: number; lastErrorCode: string | null }>()
/** T-013-03 (FR-013-3): tracks whether any block failure was a blob 503 — used to emit reason:'blob_unavailable' on upload_failed. */
const blobUnavailableFlags = new Map<string, boolean>()
/** Replaces a file's FR-001-6 record (a retry resets it so upload_failed counts stay per failure run). */
function recordAttempts(id: string, retries: number, lastErrorCode: string | null): void {
  fileAttempts.set(id, { retries, lastErrorCode })
}
/** Overridable sleep so tests can stub the backoff near-zero (T-001-08). */
let sleepFn: (ms: number) => Promise<void> = (ms) => new Promise((resolve) => { setTimeout(resolve, ms) })
export const setSleepFnForTests = (fn: (ms: number) => Promise<void>): void => { sleepFn = fn }

// Totals recomputed on every mutation (lockstep — T-001-04 pre-check reads them).
function totals(files: StagedFile[]): UploadEngineState['overall'] {
  return { totalBytes: files.reduce((sum, f) => sum + f.size, 0), sentBytes: files.reduce((sum, f) => sum + Math.round(f.size * f.progress), 0) }
}

function setProgress(id: string, progress: number): void {
  const state = useUploadEngine.getState()
  const files = state.files.map((f) => (f.id === id ? { ...f, progress } : f))
  useUploadEngine.setState({ files, overall: totals(files) })
}

function setStatus(id: string, status: FileStatus): void {
  const state = useUploadEngine.getState()
  const files = state.files.map((f) => (f.id === id ? { ...f, status } : f))
  useUploadEngine.setState({ files, overall: totals(files) })
}

/** T-013-04 (FR-013-3): sets the row's degraded flag — true on a blob-503 failure, false on success/retry re-arm. */
function setBlobUnavailable(id: string, value: boolean): void {
  const state = useUploadEngine.getState()
  const files = state.files.map((f) => (f.id === id ? { ...f, isBlobUnavailable: value } : f))
  useUploadEngine.setState({ files, overall: totals(files) })
}

/** Offsets to send; an empty file is one empty part at offset 0, so it runs through the same attempt loop (EC-001-3). */
function blockOffsets(size: number): number[] {
  if (size === 0) return [0]
  const offsets: number[] = []
  for (let off = 0; off < size; off += BLOCK_SIZE_BYTES) offsets.push(off)
  return offsets
}

/** Deterministic per (file, offset); base64 of ASCII ≤64 bytes. The decoded ID must be the same length for every block of one blob — Azurite 3.37 rejects a new uncommitted block whose decoded ID length differs from the first staged one (LokiBlobMetadataStore L2408–2415) — so offset is fixed-width and fileSize rides along in a constant-per-blob form: total length = 14 + 1 + digits(fileSize). */
function blockId(fileSize: number, offset: number): string {
  return btoa(`${String(offset).padStart(14, '0')}:${fileSize}`)
}

/** Progress = completed bytes / size; the done set only grows within a run, so it never decreases. */
function progressFor(id: string, size: number): number {
  if (size === 0) return 1
  const done = completedOffsets.get(id) ?? new Set<number>()
  let sentBytes = 0
  for (const off of blockOffsets(size)) if (done.has(off)) sentBytes += Math.min(BLOCK_SIZE_BYTES, size - off)
  return sentBytes / size
}

function releaseAbort(id: string, controller: AbortController): void {
  if (aborts.get(id) === controller) aborts.delete(id)
}

function abortFile(id: string): void {
  aborts.get(id)?.abort()
  aborts.delete(id)
}

async function uploadFile(
  id: string,
  file: File | undefined,
  size: number,
  url: string | undefined,
): Promise<boolean> {
  const done = completedOffsets.get(id) ?? new Set<number>()
  completedOffsets.set(id, done)
  const offsets = blockOffsets(size).filter((off) => !done.has(off))
  if (file == null || !url) { setStatus(id, 'failed'); return false } // nothing to send with

  const controller = new AbortController()
  aborts.set(id, controller)
  const signal = controller.signal
  const client = new BlockBlobClient(url, undefined, { retryOptions: { maxTries: 1 } })
  let nextIndex = 0 // shared cursor — atomic between awaits in single-threaded JS (TA-8.3 pool)
  const worker = async (): Promise<boolean> => {
    for (;;) {
      if (signal.aborted) return false
      const i = nextIndex++
      if (i >= offsets.length) break
      const off = offsets[i]
      const len = Math.min(BLOCK_SIZE_BYTES, size - off)
      // FR-001-6: up to MAX_ATTEMPTS total requests per block; deterministic block IDs → re-issue is idempotent.
      let staged = false
      for (let attempt = 0; attempt < MAX_ATTEMPTS && !staged; attempt += 1) {
        try {
          if (size === 0) await client.upload('', 0, { abortSignal: signal }) // EC-001-3: one empty Put Blob; finalize copies this blob
          else await client.stageBlock(blockId(size, off), file.slice(off, off + len), len, { abortSignal: signal })
          done.add(off)
          setProgress(id, progressFor(id, size)) // bytes uploaded so far (TA-8.3 — bytes-based)
          staged = true
        } catch (error: unknown) {
          if (signal.aborted) return false // removed or reset: stop at once, no sleep, no retry, no failure record
          const entry = fileAttempts.get(id) ?? { retries: 0, lastErrorCode: null } // record is re-armed by retry() before each run
          if (attempt < MAX_ATTEMPTS - 1) {
            entry.retries += 1 // a retry is coming — T-001-10's upload_failed count reads this
            await sleepFn(RETRY_BACKOFF_MS[attempt]) // backoff between attempts; the final attempt waits nothing
          }
          recordAttempts(id, entry.retries, error instanceof Error ? error.name : 'unknown')
          // T-013-03 (FR-013-3): detect blob 503 — RequestFailedException carries statusCode/status === 503.
          const status = (error as Record<string, unknown>)?.statusCode ?? (error as Record<string, unknown>)?.status
          if (status === 503) blobUnavailableFlags.set(id, true)
        }
      }
      if (!staged) return false // all 5 attempts exhausted — remaining blocks stay resumable (FR-001-5/6)
    }
    return true
  }

  try {
    const ok = await Promise.all(Array.from({ length: MAX_PARALLEL_BLOCKS }, () => worker()))
    if (signal.aborted) { releaseAbort(id, controller); return false } // aborted by remove/reset: the row is gone, nothing to mark
    if (!ok.every(Boolean)) throw new Error('block stage failed') // wait for ALL workers before returning — no stragglers into retry (FR-001-5)
  } catch {
    releaseAbort(id, controller)
    // T-012-02 (TA-10.2): final-failure path — all retries exhausted, uploadFile returns false.
    // The no-file early return and the commit-failed branch must NOT emit; only this outer catch does.
    const isBlobUnavailable = blobUnavailableFlags.get(id) === true
    trackClientEvent('upload_failed', { fileId: id, retries: fileAttempts.get(id)?.retries, ...(isBlobUnavailable ? { reason: 'blob_unavailable' } : {}) })
    setStatus(id, 'failed') // progress frozen at last completed bytes; row-local Retry (T-001-08)
    setBlobUnavailable(id, isBlobUnavailable) // T-013-04 (FR-013-3): expose the degraded state on the row.
    return false
  }

  try {
    // An empty file is complete after its single PUT: there are no blocks to commit.
    if (size > 0) await client.commitBlockList(blockOffsets(size).map((off) => blockId(size, off)), { abortSignal: signal })
  } catch {
    releaseAbort(id, controller)
    if (signal.aborted) return false
    setStatus(id, 'failed') // staged blocks stay resumable; progress frozen (FR-001-5)
    setBlobUnavailable(id, false) // T-013-04: a commit failure is not a blob-503 degradation — the row keeps the generic copy.
    return false
  }

  releaseAbort(id, controller)
  setProgress(id, 1)
  setStatus(id, 'done')
  setBlobUnavailable(id, false) // T-013-04 (EC-013-2): a successful upload clears the degraded state.
  return true
}

export const useUploadEngine = create<UploadEngineState & UploadEngineActions>((set) => ({
  files: [], overall: { sentBytes: 0, totalBytes: 0 },
  addFiles: (entries) => {
    const staged = entries.map((e) => {
      const file = { id: crypto.randomUUID(), name: e.name, size: e.size, status: 'queued' as FileStatus, progress: 0 }
      if (e.file) stagedHandles.set(file.id, e.file)
      return file
    })
    set((state) => { const files = [...state.files, ...staged]; return { files, overall: totals(files) } })
    return staged.map((f) => f.id)
  },
  start: (draft) => {
    // Minted URLs registered up front so retry can re-enter even after staging rows are removed.
    const allFiles = useUploadEngine.getState().files
    const queued = allFiles.filter((f) => f.status === 'queued')
    for (const stagedFile of queued) uploadUrls.set(stagedFile.id, draft.files[allFiles.findIndex((f) => f.id === stagedFile.id)]?.uploadUrl ?? '')
    return (async () => {
      for (const stagedFile of queued) { // files strictly one at a time — TA-8.3 serialization
        // T-064-05-02: a row removed (or no longer queued) since the list was taken is skipped.
        if (!useUploadEngine.getState().files.some((f) => f.id === stagedFile.id && f.status === 'queued')) continue
        setStatus(stagedFile.id, 'uploading')
        await uploadFile(stagedFile.id, stagedHandles.get(stagedFile.id), stagedFile.size, uploadUrls.get(stagedFile.id))
      }
    })() // never rejects: per-file errors surface as failed status (TA-8.3)
  },
  /** Retry (FR-001-6): re-enter uploadFile with a zeroed attempt record — finished blocks are skipped via completedOffsets, so no finished bytes re-uploaded. */
  retry: (fileId) => {
    const file = useUploadEngine.getState().files.find((f) => f.id === fileId)
    return (async () => {
      if (file?.status !== 'failed') return
      recordAttempts(fileId, 0, null) // the retry re-arms the FR-001-6 counter — a subsequent failure is fresh telemetry data
      blobUnavailableFlags.set(fileId, false) // T-013-03: re-arm the blob-503 flag so the next failure's reason reflects THIS run only.
      setStatus(fileId, 'uploading') // progress NOT reset — resume skips finished bytes (FR-001-5)
      await uploadFile(fileId, stagedHandles.get(fileId), file.size, uploadUrls.get(fileId))
    })()
  },
  remove: (fileId) => { abortFile(fileId); uploadUrls.delete(fileId); urlExpiry.delete(fileId); completedOffsets.delete(fileId); fileAttempts.delete(fileId); blobUnavailableFlags.delete(fileId); set((state) => { const files = state.files.filter((f) => f.id !== fileId); return { files, overall: totals(files) } }) },
  requeueAll: () => {
    for (const f of useUploadEngine.getState().files) { abortFile(f.id); completedOffsets.delete(f.id); fileAttempts.delete(f.id); blobUnavailableFlags.delete(f.id); uploadUrls.delete(f.id); urlExpiry.delete(f.id) }
    set((state) => { const files = state.files.map((f) => ({ ...f, status: 'queued' as FileStatus, progress: 0, isBlobUnavailable: false })); return { files, overall: totals(files) } })
  },
  reset: () => { for (const c of aborts.values()) c.abort(); aborts.clear(); urlExpiry.clear(); stagedHandles.clear(); uploadUrls.clear(); completedOffsets.clear(); fileAttempts.clear(); blobUnavailableFlags.clear(); set({ files: [], overall: { sentBytes: 0, totalBytes: 0 } }) },
  attachUrls: (urls, expiresAtMs) => {
    const staged = new Set(useUploadEngine.getState().files.map((f) => f.id))
    for (const [id, url] of Object.entries(urls)) {
      if (!staged.has(id)) continue // a row removed meanwhile is skipped
      if (uploadUrls.has(id)) { // a new URL means a new blob: start this row again at 0 bytes
        completedOffsets.delete(id); fileAttempts.delete(id); blobUnavailableFlags.delete(id)
        setProgress(id, 0)
        setBlobUnavailable(id, false)
      }
      uploadUrls.set(id, url)
      urlExpiry.set(id, expiresAtMs)
    }
  },
  urlState: (id) => {
    if (!uploadUrls.has(id)) return 'none'
    return Date.now() >= (urlExpiry.get(id) ?? Infinity) ? 'expired' : 'valid'
  },
  requeue: (fileId) => {
    const file = useUploadEngine.getState().files.find((f) => f.id === fileId)
    if (file?.status !== 'failed') return
    recordAttempts(fileId, 0, null)
    blobUnavailableFlags.set(fileId, false)
    setStatus(fileId, 'queued') // progress NOT reset — resume skips finished blocks
    setBlobUnavailable(fileId, false)
  },
  pump: (canStart) => {
    if (pumping) return pumping
    const run: Promise<void> = (async () => {
      for (;;) { // re-reads the list every turn: rows added or removed meanwhile are seen
        if (canStart && !canStart()) return
        const next = useUploadEngine.getState().files.find((f) => f.status === 'queued' && useUploadEngine.getState().urlState(f.id) === 'valid')
        if (!next) return
        setStatus(next.id, 'uploading')
        await uploadFile(next.id, stagedHandles.get(next.id), next.size, uploadUrls.get(next.id))
      }
    })().finally(() => { if (pumping === run) pumping = null })
    pumping = run
    return run
  },
}))
