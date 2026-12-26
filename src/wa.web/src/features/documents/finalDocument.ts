import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'

/**
 * US-033-01 (F-SGN-004, FR-033-1, TA-4.2): the owner's download of the signed final PDF.
 * GET documents/{id}/final answers 200 {url} (a fresh 30-minute read URL, D-40), 202 {pollAfterSec} (the worker is still merging),
 * 410 (expired, EC-033-3) or anything else (error). Errors land in the outcome and never reject.
 */

export type FinalDocumentOutcome =
  | { kind: 'ready'; url: string }
  | { kind: 'preparing'; pollAfterSec: number }
  | { kind: 'expired' }
  | { kind: 'error' }

export type PollFinalDocumentOutcome = FinalDocumentOutcome | { kind: 'aborted' }

export interface PollFinalDocumentOptions {
  /** Aborts the poll; the outcome is then 'aborted' and no further request is made. */
  signal: AbortSignal
  /** Called once, on the first 202. */
  onPreparing?: () => void
  /** Overrides the owner endpoint, e.g. a party's personal link (US-033-02). */
  endpoint?: string
}

// Fallback poll interval when a 202 omits pollAfterSec (the server sends 2 s) - UX timing, not a plan limit.
const DEFAULT_POLL_AFTER_SEC = 2
// Stop polling after 3 minutes of 202s, measured from the first 202 - UX timing, not a plan limit.
const PREPARE_TIMEOUT_MS = 180_000

/** TA-4.2 URL of the final-document read. */
export function finalDocumentUrl(id: string): string {
  return `${API_BASE}/documents/${id}/final`
}

/** US-033-02 (D-40): URL of a party's personal final-document read. */
export function partyFinalDocumentUrl(linkId: string, token: string): string {
  return `${API_BASE}/sign/${linkId}/final/${token}`
}

/** One read of the endpoint; every failure is an outcome. */
export async function fetchFinalDocument(id: string, signal?: AbortSignal, endpoint: string = finalDocumentUrl(id)): Promise<FinalDocumentOutcome> {
  try {
    const res = await fetch(endpoint, { credentials: 'include', signal, headers: { traceparent: getTraceParent() } })
    if (res.status === 202) {
      const body = (await res.json().catch(() => null)) as { pollAfterSec?: number } | null
      const sec = typeof body?.pollAfterSec === 'number' && body.pollAfterSec > 0 ? body.pollAfterSec : DEFAULT_POLL_AFTER_SEC
      return { kind: 'preparing', pollAfterSec: sec }
    }
    if (res.status === 410 || res.status === 404) return { kind: 'expired' } // deleted after retention, or a bad personal link — US-033-02
    if (!res.ok) return { kind: 'error' }
    const body = (await res.json()) as { url?: unknown }
    return typeof body.url === 'string' && body.url !== '' ? { kind: 'ready', url: body.url } : { kind: 'error' }
  } catch {
    return { kind: 'error' }
  }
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

/** Reads until the file is ready, expired or failed; on 3 minutes of 202s the outcome stays 'preparing' (the email covers it). */
export async function pollFinalDocument(id: string, { signal, onPreparing, endpoint }: PollFinalDocumentOptions): Promise<PollFinalDocumentOutcome> {
  let startedAt: number | null = null
  for (;;) {
    if (signal.aborted) return { kind: 'aborted' }
    const out = await fetchFinalDocument(id, signal, endpoint)
    if (signal.aborted) return { kind: 'aborted' }
    if (out.kind !== 'preparing') return out
    const now = Date.now()
    if (startedAt === null) {
      startedAt = now
      onPreparing?.()
    } else if (now - startedAt >= PREPARE_TIMEOUT_MS) {
      return out
    }
    if (!(await sleep(out.pollAfterSec * 1000, signal))) return { kind: 'aborted' }
  }
}
