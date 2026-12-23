import { API_BASE } from '../../core/config/apiBase'
import { parseProblem } from '../../core/api/errorMap'
import { getTraceParent } from '../../core/traceparent'
import type { PlanLimits } from '../../core/upload/planLimits'
import { createDraftSender } from '../landing/draftSubmission'
import { buildFinalizePayload } from '../landing/finalize'

/**
 * US-036-01 (F-ALB-003): client for adding to an album. A contributor works through the token in their link and sends no
 * credentials; the owner works through the session. Upload and retry rules are the shared draftSubmission.ts.
 */

export interface ContributeState {
  albumId: string
  title: string
  status: string
  contributorName: string | null
  limits: PlanLimits
}

export type ContributeStateOutcome =
  | ({ kind: 'found' } & ContributeState)
  | { kind: 'notFound' }
  | { kind: 'linkUpdated' }
  | { kind: 'error'; correlationId?: string }

export interface MyAlbum {
  id: string
  linkId: string
  title: string
  status: string
  itemCount: number
  sizeBytes: number
  maxSizeBytes: number | null
  limits: PlanLimits
  /** US-035-01: MAX_EMAILS, the most addresses one invite may carry; null when the server sent none. */
  maxEmails: number | null
}

export type MyAlbumOutcome =
  | { kind: 'found'; album: MyAlbum }
  | { kind: 'notFound' }
  | { kind: 'error'; correlationId?: string }

export type InviteOutcome =
  | { kind: 'invited' }
  | { kind: 'invalidEmail' }
  | { kind: 'closed' }
  | { kind: 'notFound' }
  | { kind: 'error' }

/** Who sends: `token` is the contributor link's token, null for the signed-in owner. */
export interface ContributionScope {
  albumId: string
  token: string | null
}

export interface ContributionFields {
  /** The contributor's optional name; blank clears the stored one. Not sent for the owner. */
  name: string
}

export type ContributionOutcome =
  | { kind: 'added'; count: number }
  | { kind: 'tooLarge'; details?: string }
  | { kind: 'storageFull'; details?: string }
  | { kind: 'closed' }
  | { kind: 'linkUpdated' }
  | { kind: 'notFound' }
  | { kind: 'invalidName'; details?: string }
  | { kind: 'uploadIncomplete' }
  | { kind: 'error' }

// The album reads carry no retention: files stay with the album. Only the two size limits are used here.
function readLimits(raw: unknown): PlanLimits {
  const dto = (raw ?? {}) as { maxTransferSize?: unknown; maxSingleFile?: unknown }
  // A missing limit does not block the client; the server enforces the real one.
  const size = (v: unknown): number => (typeof v === 'number' && v > 0 ? v : Number.MAX_SAFE_INTEGER)
  return { maxTransferSize: size(dto.maxTransferSize), maxSingleFile: size(dto.maxSingleFile), retentionDays: 0 }
}

async function errorOutcome(res: Response): Promise<{ kind: 'error'; correlationId?: string }> {
  return { kind: 'error', correlationId: parseProblem(await res.json().catch(() => null))?.correlationId }
}

export async function loadContributeState(linkId: string, token: string): Promise<ContributeStateOutcome> {
  try {
    const res = await fetch(`${API_BASE}/public/albums/${linkId}/contribute?t=${encodeURIComponent(token)}`, {
      credentials: 'omit',
      headers: { traceparent: getTraceParent() },
    })
    if (res.status === 404) return { kind: 'notFound' }
    if (res.status === 410) return { kind: 'linkUpdated' }
    if (!res.ok) return await errorOutcome(res)
    const dto = (await res.json()) as { albumId: string; title?: string | null; status: string; contributorName?: string | null; limits?: unknown }
    return { kind: 'found', albumId: dto.albumId, title: dto.title ?? '', status: dto.status, contributorName: dto.contributorName ?? null, limits: readLimits(dto.limits) }
  } catch {
    return { kind: 'error' }
  }
}

export async function loadMyAlbum(id: string): Promise<MyAlbumOutcome> {
  try {
    const res = await fetch(`${API_BASE}/albums/${id}`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status === 404) return { kind: 'notFound' }
    if (!res.ok) return await errorOutcome(res)
    const dto = (await res.json()) as Omit<MyAlbum, 'limits' | 'maxEmails'> & { limits?: unknown }
    const maxEmails = (dto.limits as { maxEmails?: unknown } | undefined)?.maxEmails
    return { kind: 'found', album: { ...dto, limits: readLimits(dto.limits), maxEmails: typeof maxEmails === 'number' && Number.isInteger(maxEmails) && maxEmails > 0 ? maxEmails : null } }
  } catch {
    return { kind: 'error' }
  }
}

export async function inviteContributor(albumId: string, email: string): Promise<InviteOutcome> {
  try {
    const res = await fetch(`${API_BASE}/albums/${albumId}/contributors`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ email }),
    })
    if (res.ok) return { kind: 'invited' }
    if (res.status === 400) return { kind: 'invalidEmail' }
    if (res.status === 403) return { kind: 'closed' }
    if (res.status === 404) return { kind: 'notFound' }
    return { kind: 'error' }
  } catch {
    return { kind: 'error' }
  }
}

export type AlbumInviteOutcome = { kind: 'invited'; count: number } | { kind: 'invalid' } | { kind: 'tooMany'; max: number | null } | { kind: 'notFound' } | { kind: 'error' }

/** US-035-01: POST /albums/{id}/invite { emails } with the session; 202 carries the number of addresses accepted. */
export async function inviteToAlbum(albumId: string, emails: string[]): Promise<AlbumInviteOutcome> {
  try {
    const res = await fetch(`${API_BASE}/albums/${albumId}/invite`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ emails }),
    })
    if (res.status === 202) {
      const body = (await res.json().catch(() => null)) as { invited?: unknown } | null
      return { kind: 'invited', count: typeof body?.invited === 'number' ? body.invited : emails.length }
    }
    if (res.status === 400) return inviteTooMany(await res.json().catch(() => null)) ?? { kind: 'invalid' }
    if (res.status === 404) return { kind: 'notFound' }
    return { kind: 'error' }
  } catch {
    return { kind: 'error' }
  }
}

/** EC-035-4: the API has no distinct code for it; the 400 is `errors[0] = { field: 'emails', message: 'You can invite at most N people at once.' }`. */
function inviteTooMany(body: unknown): { kind: 'tooMany'; max: number | null } | null {
  const errors = (body as { errors?: unknown } | null)?.errors
  const first = Array.isArray(errors) ? (errors[0] as { field?: unknown; message?: unknown } | undefined) : undefined
  if (first?.field !== 'emails' || typeof first.message !== 'string') return null
  const match = /at most (\d+) people/.exec(first.message)
  return match ? { kind: 'tooMany', max: Number(match[1]) } : null
}

export type AlbumStatusOutcome = { kind: 'ok'; status: string } | { kind: 'notFound' } | { kind: 'error' }

/** US-036-04: PATCH /albums/{id} { status } with the session; 200 carries the stored status (same status = no-op). */
export async function setAlbumStatus(albumId: string, status: 'active' | 'closed'): Promise<AlbumStatusOutcome> {
  try {
    const res = await fetch(`${API_BASE}/albums/${albumId}`, {
      method: 'PATCH',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ status }),
    })
    if (res.status === 404) return { kind: 'notFound' }
    if (!res.ok) return { kind: 'error' }
    const dto = (await res.json()) as { status?: unknown }
    return { kind: 'ok', status: typeof dto.status === 'string' ? dto.status : status }
  } catch {
    return { kind: 'error' }
  }
}

const contributionsPath = (scope: ContributionScope): string => `${API_BASE}/albums/${scope.albumId}/contributions/draft`

function failureOutcome(res: Response, body: unknown): ContributionOutcome {
  const details = parseProblem(body)?.details
  if (res.status === 403) return { kind: 'closed' }
  if (res.status === 410) return { kind: 'linkUpdated' }
  if (res.status === 404) return { kind: 'notFound' }
  if (res.status === 422) return { kind: 'tooLarge', details }
  if (res.status === 507) return { kind: 'storageFull', details }
  const errors = (body as { errors?: unknown } | null)?.errors
  if (res.status === 400 && Array.isArray(errors) && (errors[0] as { field?: unknown } | undefined)?.field === 'contributorName') {
    return { kind: 'invalidName', details }
  }
  return { kind: 'error' }
}

/** Adds `thumbFileId` to the rows whose thumbnail landed (`extra` maps fileId to thumbFileId). Same input, same body: a replay is byte-identical. */
function withThumbs(payload: ReturnType<typeof buildFinalizePayload>, extra: unknown): ReturnType<typeof buildFinalizePayload> {
  const thumbs = (extra ?? {}) as Record<string, string>
  return { files: payload.files.map((f) => (thumbs[f.fileId] ? { ...f, thumbFileId: thumbs[f.fileId] } : f)) }
}

const sender = createDraftSender<ContributionScope, ContributionFields, ContributionOutcome>({
  scopeKey: (scope) => `${scope.albumId}:${scope.token ?? ''}`,
  draftUrl: contributionsPath,
  finalizeUrl: (scope, draftId) => `${contributionsPath(scope)}/${draftId}/finalize`,
  credentials: (scope) => (scope.token === null ? 'include' : 'omit'),
  draftExtras: (scope) => (scope.token === null ? {} : { contributorToken: scope.token }),
  // US-036-02: the grid thumbnail of each file that reached its blob; loaded on demand to keep the landing payload (TA-8.4) small
  afterUpload: async (rows, minted) => (await import('./albumThumbnail')).uploadThumbnails(rows, minted),
  finalizeBody: (minted, fields, scope, extra) => ({
    ...withThumbs(buildFinalizePayload(minted), extra),
    ...(scope.token === null ? {} : { contributorToken: scope.token, contributorName: fields.name }),
  }),
  idempotencyKey: (draftId) => `contribution-${draftId}`,
  success: (body) => {
    const items = (body as { items?: unknown } | null)?.items
    return { kind: 'added', count: Array.isArray(items) ? items.length : 0 }
  },
  failure: failureOutcome,
  // 409, 429 and a refused name copied no blob.
  keepDraft: (res, failure) => res.status === 409 || res.status === 429 || failure.kind === 'invalidName',
  incomplete: { kind: 'uploadIncomplete' },
  error: { kind: 'error' },
})

/** Forgets the kept draft and cuts off a Send in progress (uploader mount/unmount). */
export const resetPendingContribution = sender.reset

/** Sends the staged files to the album (see createDraftSender); resolves with an outcome and never rejects. */
export const sendContribution = sender.send
