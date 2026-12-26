import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'
import type { PlanLimits } from '../../core/upload/planLimits'
import { createDraftSender } from '../landing/draftSubmission'
import { buildFinalizePayload } from '../landing/finalize'

/**
 * US-030-01 (F-SGN-001): client for sending a document for signature. The server stays the authority for the plan gate,
 * the PDF check and the signer rules; the client pre-checks only what it can show early.
 */

/** The document title cap. Mirrors Document.TitleMaxLength in wa.domain/Document.cs (documents.test.ts reads that file). */
export const DOCUMENT_TITLE_MAX = 80

export interface DocumentsPlan {
  /** From features.sign; null when the read failed (the page then shows the form and lets the server decide). */
  entitled: boolean | null
  limits: PlanLimits | null
}

export interface CreatedDocument {
  id: string
  linkId: string
  title: string
  signerCount: number
}

export type CreateDocumentOutcome =
  | { kind: 'created'; document: CreatedDocument }
  | { kind: 'proRequired' }
  | { kind: 'invalid'; field: 'title' | 'file' | 'signers' | null; message?: string }
  | { kind: 'tooLarge'; details?: string }
  | { kind: 'uploadIncomplete' }
  | { kind: 'error' }

export interface DocumentFields {
  title: string
  /** Email addresses in signing order. */
  signers: string[]
}

export interface TrackedSigner {
  order: number
  email: string
  status: string
  /** US-030-02: whose turn it is: active, waiting, stopped, signed or declined. */
  turn: string
  signedAt: string | null
  /** US-031-03: the reason the signer gave when declining; null when none. */
  declineReason?: string | null
  /** US-033-03: draw | type | upload for a signed signer; null otherwise; absent on an older response. */
  method?: string | null
}

/** US-032-01: one audit entry; type viewed|signed|declined|voided; actor null = anonymous view; no IP, ever. */
export interface TrackedActivity {
  type: string
  actor: string | null
  at: string
}

export interface DocumentTracking {
  id: string
  linkId: string
  title: string
  status: string
  createdAt: string
  signers: TrackedSigner[]
  /** US-032-01: the audit timeline, oldest first; absent on an older response. */
  activity?: TrackedActivity[]
}

export type DocumentTrackingOutcome = { kind: 'found'; document: DocumentTracking } | { kind: 'notFound' } | { kind: 'error' }

/** GET /billing/plan: whether the plan has Sign, and the size limits. */
export async function fetchSignPlan(): Promise<DocumentsPlan> {
  const failed: DocumentsPlan = { entitled: null, limits: null }
  try {
    const res = await fetch(`${API_BASE}/billing/plan`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (!res.ok) return failed
    const dto = (await res.json()) as { features?: { sign?: unknown }; limits?: { maxTransferSize?: unknown; maxSingleFile?: unknown } }
    const size = (v: unknown): number => (typeof v === 'number' && v > 0 ? v : Number.MAX_SAFE_INTEGER)
    return {
      entitled: dto.features?.sign === true,
      limits: { maxTransferSize: size(dto.limits?.maxTransferSize), maxSingleFile: size(dto.limits?.maxSingleFile), retentionDays: 0 },
    }
  } catch {
    return failed
  }
}

function failureOutcome(res: Response, body: unknown): CreateDocumentOutcome {
  if (res.status === 403) return { kind: 'proRequired' }
  if (res.status === 413 || res.status === 422) return { kind: 'tooLarge', details: (body as { details?: unknown } | null)?.details as string | undefined }
  if (res.status === 400) {
    const first = ((body as { errors?: unknown } | null)?.errors as { field?: unknown; message?: unknown }[] | undefined)?.[0]
    const field = first?.field === 'title' || first?.field === 'file' || first?.field === 'signers' ? first.field : null
    return { kind: 'invalid', field, message: typeof first?.message === 'string' ? first.message : undefined }
  }
  return { kind: 'error' }
}

const sender = createDraftSender<null, DocumentFields, CreateDocumentOutcome>({
  scopeKey: () => 'document',
  draftUrl: () => `${API_BASE}/documents/draft`,
  finalizeUrl: () => `${API_BASE}/documents`,
  credentials: () => 'include',
  // The create route takes the draft id in its body. The shared sender hands finalizeBody only what afterUpload returned, so that is how it arrives.
  afterUpload: async (_rows, minted) => ({ draftId: (minted as { draftId: string }).draftId }),
  finalizeBody: (minted, fields, _scope, extra) => ({
    draftId: (extra as { draftId: string }).draftId,
    ...buildFinalizePayload(minted),
    title: fields.title,
    signers: fields.signers,
  }),
  idempotencyKey: (draftId) => `document-${draftId}`,
  success: (body) => {
    const dto = body as { id: string; linkId: string; title: string; signerCount: number }
    return { kind: 'created', document: { id: dto.id, linkId: dto.linkId, title: dto.title, signerCount: dto.signerCount } }
  },
  failure: failureOutcome,
  // A 400 or 403 copied no blob: the draft stays so a corrected Send reuses the upload.
  keepDraft: (res) => res.status === 400 || res.status === 403 || res.status === 409 || res.status === 429,
  incomplete: { kind: 'uploadIncomplete' },
  error: { kind: 'error' },
})

/** Forgets the kept draft and cuts off a Send in progress (page mount/unmount). */
export const resetPendingDocument = sender.reset

/** Uploads the staged PDF and creates the document (see createDraftSender); resolves with an outcome and never rejects. */
export const sendDocument = (fields: DocumentFields): Promise<CreateDocumentOutcome> => sender.send(null, fields)

/** GET /sign/{linkId}: the sender's tracking read. */
export async function loadDocumentTracking(linkId: string): Promise<DocumentTrackingOutcome> {
  try {
    const res = await fetch(`${API_BASE}/sign/${linkId}`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status === 404) return { kind: 'notFound' }
    if (!res.ok) return { kind: 'error' }
    return { kind: 'found', document: (await res.json()) as DocumentTracking }
  } catch {
    return { kind: 'error' }
  }
}

/** What a signer's link shows (US-031-04). Mirrors SignerPageStates.WireName on the server. */
export interface SignerState {
  state: 'active' | 'waiting' | 'signed' | 'declined' | 'voided'
  linkId: string
  title: string
  /** Waiting only: the local part of the earlier signer's address. */
  waitingFor: string | null
  /** Voided only: the sender's name. */
  senderName: string | null
  /** Signed only: ISO instant. */
  signedAt: string | null
  /** Active only (GET): 30-minute read link to the PDF; absent on sign/decline answers. */
  documentUrl?: string | null
}

export type SignerStateOutcome =
  | { kind: 'found'; signer: SignerState }
  | { kind: 'linkChanged' }
  | { kind: 'error' }

/** GET /sign/{linkId}/sign/{token}: the signer's state read. The token in the path is the permission; 404 covers every invalid link. */
export async function loadSignerState(linkId: string, token: string): Promise<SignerStateOutcome> {
  try {
    const res = await fetch(`${API_BASE}/sign/${linkId}/sign/${token}`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status === 404) return { kind: 'linkChanged' }
    if (!res.ok) return { kind: 'error' }
    return { kind: 'found', signer: (await res.json()) as SignerState }
  } catch {
    return { kind: 'error' }
  }
}

/** Largest signature image the server accepts (US-031-01, EC-031-3). Mirrors `Signature.MaxImageBytes` in wa.domain. */
export const MAX_SIGNATURE_BYTES = 1048576

/** How the signature was made; the wire value of `?method=` (mirrors SignMethod.WireName on the server). */
export type SignMethodWire = 'draw' | 'type' | 'upload'

export type SignOutcome =
  | { kind: 'found'; signer: SignerState }
  | { kind: 'conflict' }
  | { kind: 'tooLarge' }
  | { kind: 'linkChanged' }
  | { kind: 'error' }

/**
 * POST /sign/{linkId}/sign/{token}/signature?method=: signs with the image as the raw body (US-031-01, TA-4.2 endpoint 37).
 * 201 and 200 (already signed) both answer the signed state; 409 means the state changed (void, not your turn, declined) so the
 * caller re-reads it; 422 is the 1 MB cap; 404 covers every invalid link.
 */
export async function signDocument(linkId: string, token: string, method: SignMethodWire, image: Blob): Promise<SignOutcome> {
  try {
    const res = await fetch(`${API_BASE}/sign/${linkId}/sign/${token}/signature?method=${method}`, {
      method: 'POST',
      credentials: 'include',
      headers: { traceparent: getTraceParent() },
      body: image,
    })
    if (res.status === 404) return { kind: 'linkChanged' }
    if (res.status === 409) return { kind: 'conflict' }
    if (res.status === 422) return { kind: 'tooLarge' }
    if (!res.ok) return { kind: 'error' }
    return { kind: 'found', signer: (await res.json()) as SignerState }
  } catch {
    return { kind: 'error' }
  }
}

/** Mirrors `DocumentRecipient.DeclineReasonMaxLength` in wa.domain. */
export const MAX_DECLINE_REASON_LENGTH = 200

export type DeclineOutcome =
  | { kind: 'found'; signer: SignerState }
  | { kind: 'conflict' }
  | { kind: 'invalid' }
  | { kind: 'linkChanged' }
  | { kind: 'error' }

/**
 * POST /sign/{linkId}/sign/{token}/decline: the signer declines with an optional reason (US-031-03, TA-4.2 endpoint 38).
 * 200 answers the declined state (also when already declined); 409 means the state changed so the caller re-reads it;
 * 400 is a reason over the limit; 404 covers every invalid link.
 */
export async function declineDocument(linkId: string, token: string, reason: string): Promise<DeclineOutcome> {
  try {
    const res = await fetch(`${API_BASE}/sign/${linkId}/sign/${token}/decline`, {
      method: 'POST',
      credentials: 'include',
      headers: { traceparent: getTraceParent(), 'Content-Type': 'application/json' },
      body: JSON.stringify({ reason }),
    })
    if (res.status === 404) return { kind: 'linkChanged' }
    if (res.status === 409) return { kind: 'conflict' }
    if (res.status === 400) return { kind: 'invalid' }
    if (!res.ok) return { kind: 'error' }
    return { kind: 'found', signer: (await res.json()) as SignerState }
  } catch {
    return { kind: 'error' }
  }
}

export type VoidOutcome = { kind: 'voided' } | { kind: 'conflict' } | { kind: 'notFound' } | { kind: 'error' }

/**
 * US-030-04 (FR-030-7, TA-4.2 endpoint 36): the owner voids a document in flight. `id` is the 32-hex document id from the tracking read.
 * 200 means voided (also on a repeat); 409 means the state changed (e.g. completed), so the caller re-reads it; 404 covers every invalid id.
 */
export async function voidDocument(id: string): Promise<VoidOutcome> {
  try {
    const res = await fetch(`${API_BASE}/documents/${id}/void`, { method: 'POST', credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status === 409) return { kind: 'conflict' }
    if (res.status === 404) return { kind: 'notFound' }
    return res.ok ? { kind: 'voided' } : { kind: 'error' }
  } catch {
    return { kind: 'error' }
  }
}
