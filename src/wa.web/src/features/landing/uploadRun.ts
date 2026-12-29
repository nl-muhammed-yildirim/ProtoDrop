import { create } from 'zustand'

import { parseProblem } from '../../core/api/errorMap'
import { toBrowserBlobUrl } from '../../core/blob/azuriteSas'
import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'
import { stagedHandles, useUploadEngine } from '../../core/upload/UploadEngine'
import type { StagedFile } from '../../core/upload/UploadEngine'
import { loadPlanLimits } from '../../core/upload/loadPlanLimits'
import { checkLimits, getPlanLimits, limitMessage } from '../../core/upload/planLimits'
import { useFolderDrop } from './folderDrop'

/**
 * T-064-05-02 (spec 5.2, region U): the files of the landing page. The upload starts when files are chosen: one draft request
 * gives a write URL per row, the engine's single runner uploads them one at a time, rows added meanwhile join the same draft
 * (choice 2), expired URLs are renewed in one call. Only rows that the landing added (`addLandingFiles`) take part: rows the
 * contributor page stages into the same engine start nothing here.
 *
 * Module state like the engine's rows, so the upload keeps running while another page of the app is shown (choice 5).
 */

export type FilesState = 'Empty' | 'OverLimit' | 'Uploading' | 'Starting' | 'NeedsYou' | 'StartFailed' | 'Reading' | 'Ready'
/** Spec 5.4 cause texts: lost/5xx/other, 422, 429 or a 4xx without a Problem body. */
export type DraftCause = 'network' | 'tooLarge' | 'rate'

export interface FilesInput {
  rows: readonly StagedFile[]
  overLimit: boolean
  drafting: boolean
  reading: boolean
  hasValidUrl: (id: string) => boolean
}

/** Pure: the first state that fits, in the order of spec 5.2. */
export function filesState(i: FilesInput): FilesState {
  if (i.rows.length === 0) return 'Empty'
  if (i.overLimit) return 'OverLimit'
  if (i.rows.some((r) => r.status === 'uploading' || (r.status === 'queued' && i.hasValidUrl(r.id)))) return 'Uploading'
  if (i.drafting) return 'Starting'
  if (i.rows.some((r) => r.status === 'failed')) return 'NeedsYou'
  if (i.rows.some((r) => r.status === 'queued')) return 'StartFailed' // queued, but no usable URL: its draft request was refused or lost
  if (i.reading) return 'Reading'
  return 'Ready'
}

interface UploadRunState {
  draftId: string | null
  /** Staged ids of the rows the landing added, in order. */
  landingIds: string[]
  drafting: boolean
  cause: DraftCause | null
  /** staged row id -> the file id the API minted for it. */
  fileIds: Record<string, string>
}

const INITIAL: UploadRunState = { draftId: null, landingIds: [], drafting: false, cause: null, fileIds: {} }

export const useUploadRun = create<UploadRunState>(() => INITIAL)

interface Minted { draftId: string; expiresInSec: number; files: Array<{ fileId: string; uploadUrl: string }> }

const DRAFT_ENDPOINT = `${API_BASE}/transfers/draft`
const engine = () => useUploadEngine.getState()
const run = () => useUploadRun.getState()

/** Bumped when the run is reset: an answer to an older request is dropped. */
let epoch = 0
let signedIn = false

/** The signed-in state decides whether a 422 reads the plan again before the limit is shown. */
export function setRunSignedIn(value: boolean): void { signedIn = value }

let personal = false

/** US-040-04: true = the draft is created as a personal transfer instead of one attributed to the org workspace. */
export function setRunPersonal(value: boolean): void { personal = value }

/** The rows of the landing, in engine order. */
export function landingRows(files: readonly StagedFile[] = engine().files, ids: readonly string[] = run().landingIds): StagedFile[] {
  const set = new Set(ids)
  return files.filter((f) => set.has(f.id))
}

export function isOverLimit(rows: readonly StagedFile[]): boolean {
  const limits = getPlanLimits()
  return limitMessage(rows, checkLimits(rows, limits), limits) !== null
}

/** The state of region U right now. */
export function currentFilesState(): FilesState {
  const rows = landingRows()
  return filesState({
    rows,
    overLimit: isOverLimit(rows),
    drafting: run().drafting,
    reading: useFolderDrop.getState().reading > 0,
    hasValidUrl: (id) => engine().urlState(id) === 'valid',
  })
}

/** Adds the entries as landing rows and starts their upload. Returns the new row ids. */
export function addLandingFiles(entries: Array<{ name: string; size: number; file?: File }>): string[] {
  if (entries.length === 0) return []
  const ids = engine().addFiles(entries)
  useUploadRun.setState((s) => ({ landingIds: [...s.landingIds, ...ids] }))
  void ensureMint()
  return ids
}

/**
 * One runner pass; when it settles, rows whose URL ran out while they waited get new ones (U-13). `renew: false` after a refused
 * draft: the runner still takes the rows that hold a URL, but the refusal must not start a new draft request by itself (U-06).
 */
function runPump(renew = true): void {
  // U-02: while the list is over the limit no new file starts; the one in flight finishes. Removing files (U-03) calls the runner again.
  const pass = engine().pump(() => !isOverLimit(landingRows()))
  if (renew) void pass.then(() => ensureMint({ renewOnly: true }))
}

/**
 * One draft request for every row that needs a URL (U-01, U-03, U-05, U-07, U-13). Never more than one at a time:
 * rows added meanwhile go into the next call. `renewOnly` = only a queued row with an expired URL starts a request.
 */
export async function ensureMint(opts: { renewOnly?: boolean } = {}): Promise<void> {
  if (run().drafting) return
  const rows = landingRows()
  if (rows.length === 0) return
  if (isOverLimit(rows)) return // U-02: nothing new starts; the one in flight goes on
  const state = (id: string) => engine().urlState(id)
  const needs = (r: StagedFile) => r.status === 'queued' && (opts.renewOnly ? state(r.id) === 'expired' : state(r.id) !== 'valid')
  if (!rows.some(needs)) {
    if (!opts.renewOnly) runPump() // nothing to ask for: let the runner pick up what has a URL
    return
  }
  // U-13: failed rows with an expired URL get new ones in the same call (they still wait for Retry).
  const wanted = rows.filter((r) => (r.status === 'queued' && state(r.id) !== 'valid') || (r.status === 'failed' && state(r.id) === 'expired'))
  const myEpoch = epoch
  const asked = Date.now()
  useUploadRun.setState({ drafting: true, cause: null })

  let cause: DraftCause | null = null
  let minted: Minted | null = null
  try {
    const res = await fetch(DRAFT_ENDPOINT, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({
        files: wanted.map((f) => ({ name: f.name, sizeBytes: f.size, contentType: stagedHandles.get(f.id)?.type || null })),
        ...(run().draftId !== null ? { draftId: run().draftId } : {}), // choice 2: the same draft, new file ids
        ...(personal ? { personal: true } : {}),
      }),
    })
    if (res.ok) {
      const body = (await res.json()) as Minted | null
      if (body && Array.isArray(body.files) && body.files.length === wanted.length && typeof body.draftId === 'string') minted = body
      else cause = 'network'
    } else {
      const problem = parseProblem(await res.json().catch(() => null))
      if (res.status === 422) {
        if (signedIn) await loadPlanLimits() // the limit shown comes from the plan read again (spec 5.4)
        cause = 'tooLarge'
      } else if (res.status === 429 || (problem === null && res.status < 500 && res.status !== 408)) cause = 'rate'
      else cause = 'network'
    }
  } catch {
    cause = 'network' // lost, unreadable
  }
  if (myEpoch !== epoch) return // the run was reset meanwhile: this answer belongs to nothing

  if (minted === null) {
    useUploadRun.setState({ drafting: false, cause: cause ?? 'network' }) // U-06: the rows stay, without a URL
    runPump(false) // rows that already hold a URL still upload; no new draft request until the sender asks (Try again, Send, Remove)
    return
  }

  const urls: Record<string, string> = {}
  const fileIds: Record<string, string> = {}
  for (let i = 0; i < wanted.length; i += 1) {
    urls[wanted[i].id] = await toBrowserBlobUrl(minted.files[i].uploadUrl)
    fileIds[wanted[i].id] = minted.files[i].fileId
  }
  if (myEpoch !== epoch) return
  const staged = new Set(engine().files.map((f) => f.id))
  const stillStaged = Object.keys(urls).filter((id) => staged.has(id))
  engine().attachUrls(urls, asked + minted.expiresInSec * 1000) // U-04: a row removed meanwhile is skipped
  useUploadRun.setState((s) => ({
    drafting: false,
    cause: null,
    draftId: stillStaged.length > 0 || s.landingIds.some((id) => staged.has(id)) ? minted.draftId : s.draftId,
    fileIds: { ...s.fileIds, ...Object.fromEntries(stillStaged.map((id) => [id, fileIds[id]])) },
  }))
  void ensureMint() // U-05: rows added while this call ran go into the next one
  runPump()
}

/** U-12 / U-13: Retry on a failed row. */
export function retryRow(id: string): void {
  const row = engine().files.find((f) => f.id === id)
  if (!row || row.status !== 'failed') return // ignored: Retry on a row that has not failed
  engine().requeue(id)
  if (engine().urlState(id) === 'valid') runPump() // the row takes its turn and goes on after its last finished block
  else void ensureMint() // expired: new URLs in one call
}

/** S-05: every failed row goes back in line, and rows without a URL ask for one. */
export function retryAllStopped(): void {
  for (const r of landingRows()) if (r.status === 'failed') engine().requeue(r.id)
  void ensureMint()
}

/** U-07: Try again. */
export function tryAgain(): void {
  void ensureMint()
}

/** U-14 / U-15: Remove. */
export function removeRow(id: string): void {
  engine().remove(id) // aborts the file if it is in flight
  forgetRow(id)
  clearCauseIfSettled()
  void ensureMint() // U-03 / U-07: removing can lift the limit or leave rows without a URL
}

/** U-06 / U-14: the cause of a refused draft request belongs to rows without a usable URL; when none is left, it goes. */
function clearCauseIfSettled(): void {
  if (run().cause === null || run().drafting) return
  const lacking = landingRows().some((r) => r.status === 'queued' && engine().urlState(r.id) !== 'valid')
  if (!lacking) useUploadRun.setState({ cause: null })
}

function forgetRow(id: string): void {
  useUploadRun.setState((s) => {
    const landingIds = s.landingIds.filter((x) => x !== id)
    const { [id]: _gone, ...fileIds } = s.fileIds
    void _gone
    return landingIds.length === 0 ? { ...INITIAL } : { landingIds, fileIds }
  })
  if (run().landingIds.length === 0) epoch += 1 // the last file is gone: an answer in flight belongs to nothing
}

/** U-16: Upload again — a new draft, every row from 0 bytes. */
export function uploadAgain(): void {
  epoch += 1
  useUploadRun.setState((s) => ({ draftId: null, fileIds: {}, cause: null, drafting: false, landingIds: s.landingIds }))
  engine().requeueAll()
  void ensureMint()
}

/** U-17: the flow is reset (S-29 to S-31): stop what runs, forget the draft. Only landing rows go; the contributor page keeps its own. */
export function resetRun(): void {
  epoch += 1
  const ids = run().landingIds
  useUploadRun.setState({ ...INITIAL })
  for (const id of ids) engine().remove(id)
}

/** The contributor page empties the shared store, or a row is removed elsewhere: forget landing rows that left the engine. */
function syncFromEngine(): void {
  const present = new Set(engine().files.map((f) => f.id))
  const ids = run().landingIds
  if (ids.every((id) => present.has(id))) return
  const kept = ids.filter((id) => present.has(id))
  epoch += kept.length === 0 ? 1 : 0
  useUploadRun.setState((s) => kept.length === 0 ? { ...INITIAL } : { landingIds: kept, fileIds: Object.fromEntries(Object.entries(s.fileIds).filter(([id]) => present.has(id))) })
}
useUploadEngine.subscribe(syncFromEngine)

/** Tests: back to a clean run. */
export function resetRunForTests(): void {
  epoch += 1
  signedIn = false
  useUploadRun.setState({ ...INITIAL })
}
