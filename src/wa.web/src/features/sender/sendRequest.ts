import { ACTIVE_TRANSFERS_EXCEEDED, SCHEDULE_OUT_OF_WINDOW, parseProblem } from '../../core/api/errorMap'
import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'
import { parseRecipients } from './recipients'
import type { SendMode } from './ScheduleControl'

/**
 * T-064-05-02 (spec 5.2 S-23..S-28, 5.6): endpoint 3 of TA-4.2 — send a finalized transfer — as body builder, key rule and
 * one outcome type. Used by the landing flow and by re-send (`LinkScreen`). Never rejects.
 */

export type Intent = 'email' | 'linkOnly'

/** What the sender typed. Kept in the send-flow store on the landing, in component state on re-send. */
export interface Details {
  recipientsRaw: string
  fromName: string
  senderEmail: string
  note: string
  password: string
  sendMode: SendMode
  /** datetime-local value (the sender's local wall clock). */
  scheduleLocal: string
  /** US-040-04: true = personal send instead of the org workspace; absent = org attribution when the user has one. */
  personal?: boolean
}

export const EMPTY_DETAILS: Details = { recipientsRaw: '', fromName: '', senderEmail: '', note: '', password: '', sendMode: 'now', scheduleLocal: '' }

/** The facts the sent screen shows; sentAtMs anchors the day strip. */
export interface SentInfo { expiresAt: string; recipientCount: number; scheduledSendAt: string | null; sentAtMs: number }

/**
 * What a send call came to (S-23..S-27). Every refusal carries `details`, the Problem text of the answer when it had one:
 * after an unknown send the flow stays Unconfirmed whatever came back, and adds that text (S-27).
 */
export type SendOutcome =
  | { kind: 'sent'; info: SentInfo }
  | { kind: 'activeLimit'; details?: string }
  | { kind: 'scheduleWindow'; details?: string }
  | { kind: 'forbidden'; details?: string }
  | { kind: 'detailsRefused'; details?: string }
  | { kind: 'notAvailable'; details?: string }
  | { kind: 'tooLarge'; details?: string }
  | { kind: 'filesNotAccepted'; details?: string }
  | { kind: 'rate'; details?: string }
  | { kind: 'unknown'; details?: string }

const blankOr = (value: string): string | undefined => (value.trim() === '' ? undefined : value) // blank sender fields are omitted

/**
 * The send body. Link only ALWAYS posts `emails: []` and never a time: the typed recipients stay in the form but are not sent (D9 / spec 5.3).
 * `scheduledIso` is a UTC ISO instant; it is only used for the email intent.
 */
export function buildSendBody(d: Details, intent: Intent, scheduledIso: string | null): string {
  return JSON.stringify({
    emails: intent === 'linkOnly' ? [] : parseRecipients(d.recipientsRaw),
    senderName: blankOr(d.fromName),
    senderEmail: blankOr(d.senderEmail),
    note: blankOr(d.note),
    password: blankOr(d.password), // only when non-empty
    ...(intent === 'email' && scheduledIso !== null ? { scheduledSendAt: scheduledIso } : {}), // absent = send now
    ...(d.personal === true ? { personal: true } : {}), // US-040-04: absent = org attribution
  })
}

/** Spec 5.6: the same body for the same transfer keeps the key (a repeat replays); any change makes a new random key. */
export function sendKeyFor(prev: { key: string; body: string; transferId: string } | null, body: string, transferId: string): string {
  return prev !== null && prev.body === body && prev.transferId === transferId ? prev.key : crypto.randomUUID()
}

interface SendResponse { expiresAt: string; recipients: string[]; scheduledSendAt?: string | null }

/** Posts endpoint 3 with the given key and body. */
export async function postSend(transferId: string, key: string, body: string): Promise<SendOutcome> {
  let res: Response
  try {
    res = await fetch(`${API_BASE}/transfers/${transferId}/send`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': key, traceparent: getTraceParent() },
      body,
    })
  } catch {
    return { kind: 'unknown' }
  }
  let json: unknown = null
  let unreadable = false
  try { json = await res.json() } catch { unreadable = true }

  if (res.ok) {
    const r = json as Partial<SendResponse> | null
    if (unreadable || !r || typeof r.expiresAt !== 'string' || !Array.isArray(r.recipients)) return { kind: 'unknown' } // committed, reply not usable
    return { kind: 'sent', info: { expiresAt: r.expiresAt, recipientCount: r.recipients.length, scheduledSendAt: r.scheduledSendAt ?? null, sentAtMs: Date.now() } }
  }

  const problem = parseProblem(json)
  if (res.status >= 500 || res.status === 408) return { kind: 'unknown', details: problem?.details } // a send commits before its later steps can fail
  if (res.status === 429 || problem === null) return { kind: 'rate', details: problem?.details } // 429, or a 4xx without a Problem body
  const details = problem.details
  if (problem.code === ACTIVE_TRANSFERS_EXCEEDED) return { kind: 'activeLimit', details }
  if (problem.code === SCHEDULE_OUT_OF_WINDOW) return { kind: 'scheduleWindow', details }
  if (res.status === 403) return { kind: 'forbidden', details }
  if (res.status === 400) return { kind: 'detailsRefused', details }
  if (res.status === 404) return { kind: 'notAvailable', details }
  if (res.status === 422 && problem.code === 'TRANSFER_SIZE_EXCEEDED') return { kind: 'tooLarge', details }
  return { kind: 'filesNotAccepted', details } // any other 4xx problem, incl. 410 FILES_GONE
}

/** Re-send keeps today's texts: the two it had, and "Sending failed. Please try again." for everything else. */
export function resendMessage(o: SendOutcome): 'activeLimit' | 'scheduleWindow' | 'failed' {
  if (o.kind === 'activeLimit') return 'activeLimit'
  if (o.kind === 'scheduleWindow') return 'scheduleWindow'
  return 'failed'
}
