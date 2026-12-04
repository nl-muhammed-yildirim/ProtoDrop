import { API_BASE } from '../../core/config/apiBase'
import { parseProblem } from '../../core/api/errorMap'
import { getTraceParent } from '../../core/traceparent'

/**
 * US-027-02 (F-COL-003, FR-027-2, TA-4.2 #33): the owner's one-zip-per-person download.
 * GET download-all-url answers 200 {url} (the zip is ready), 202 {pollAfterSec} (f-zip is building it; poll again) or a Problem+JSON
 * (422 TRANSFER_SIZE_EXCEEDED: over the owner plan's zip limit; anything else is a failure). Errors land in the outcome and never reject.
 */

export type EntryZipOutcome =
  | { kind: 'ready'; url: string }
  | { kind: 'tooLarge' }
  | { kind: 'error' }
  | { kind: 'aborted' }

export interface PollEntryZipOptions {
  /** Aborts the poll; the outcome is then 'aborted' and no further request is made. */
  signal: AbortSignal
  /** Called once, on the first 202. */
  onPreparing: () => void
}

// Fallback poll interval when a 202 omits pollAfterSec (the server sends 2 s) - UX timing, not a plan limit.
const DEFAULT_POLL_AFTER_SEC = 2
// Give up after 3 minutes of 202s, measured from the first 202 - UX timing, not a plan limit.
const PREPARE_TIMEOUT_MS = 180_000
// Per-request timeout - UX timing, not a plan limit.
const REQUEST_TIMEOUT_MS = 30_000
const TOO_LARGE_CODE = 'TRANSFER_SIZE_EXCEEDED'

/** TA-4.2 #33 URL. */
export function entryZipUrl(id: string, entryId: string): string {
  return `${API_BASE}/collections/${id}/entries/${entryId}/download-all-url`
}

/** Waits `ms`, resolving early (false) when the signal aborts. */
function sleep(ms: number, signal: AbortSignal): Promise<boolean> {
  return new Promise((resolve) => {
    if (signal.aborted) { resolve(false); return }
    const onAbort = (): void => { clearTimeout(timer); resolve(false) }
    const timer = setTimeout(() => { signal.removeEventListener('abort', onAbort); resolve(true) }, ms)
    signal.addEventListener('abort', onAbort, { once: true })
  })
}

export async function pollEntryZip(id: string, entryId: string, { signal, onPreparing }: PollEntryZipOptions): Promise<EntryZipOutcome> {
  let preparingStartedAt: number | null = null
  for (;;) {
    if (signal.aborted) return { kind: 'aborted' }
    const request = new AbortController()
    const forward = (): void => request.abort()
    signal.addEventListener('abort', forward, { once: true })
    const timer = setTimeout(() => request.abort(), REQUEST_TIMEOUT_MS)
    try {
      const res = await fetch(entryZipUrl(id, entryId), {
        credentials: 'include',
        signal: request.signal,
        headers: { traceparent: getTraceParent() },
      })
      if (res.status === 202) {
        const body = (await res.json().catch(() => null)) as { pollAfterSec?: number } | null
        const now = Date.now()
        if (preparingStartedAt === null) {
          preparingStartedAt = now
          onPreparing()
        } else if (now - preparingStartedAt >= PREPARE_TIMEOUT_MS) {
          return { kind: 'error' }
        }
        const sec = typeof body?.pollAfterSec === 'number' && body.pollAfterSec > 0 ? body.pollAfterSec : DEFAULT_POLL_AFTER_SEC
        if (!(await sleep(sec * 1000, signal))) return { kind: 'aborted' }
        continue
      }
      if (!res.ok) {
        const problem = parseProblem(await res.json().catch(() => null))
        return problem?.code === TOO_LARGE_CODE ? { kind: 'tooLarge' } : { kind: 'error' }
      }
      const body = (await res.json()) as { url?: string }
      return typeof body.url === 'string' ? { kind: 'ready', url: body.url } : { kind: 'error' }
    } catch {
      return signal.aborted ? { kind: 'aborted' } : { kind: 'error' }
    } finally {
      clearTimeout(timer)
      signal.removeEventListener('abort', forward)
    }
  }
}
