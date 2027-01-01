import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'

/**
 * T-040-02-02 (F-ENT-003, FR-040-2/3/4): clients for the member routes (TA-4.2 #52 list, #53 invite, #54 role, #55 remove) and the invite
 * accept route. Same shape as orgApi.createOrganization: session cookie, traceparent, a rejection is never thrown, every status
 * is mapped to an outcome. The server stays the authority. The invite token is only ever sent in the accept body.
 */

export type MemberRole = 'member' | 'orgAdmin'

/** One invite the server created (200 body of the invite route). */
export interface SentInvite {
  inviteId: string
  email: string
  expiresAt: string
}

/** One row of GET /orgs/{orgId}/members (#52): a membership or an open invite. */
export interface OrgMemberItem {
  userId: string | null
  inviteId: string | null
  name: string | null
  email: string
  role: MemberRole | null
  status: 'active' | 'invited' | 'left'
  joinedAt: string | null
  leftAt: string | null
  expiresAt: string | null
  workspaceId: string | null
  /** True when the identity provider (SCIM) manages this member. */
  provisioned: boolean
}

export type MembersOutcome =
  | { kind: 'ok'; items: OrgMemberItem[] }
  | { kind: 'forbidden' }
  | { kind: 'notFound' }
  | { kind: 'sessionExpired' }
  | { kind: 'error' }

type Failure = { kind: 'forbidden' } | { kind: 'sessionExpired' } | { kind: 'error' }
type MemberFailure = Failure | { kind: 'notFound' } | { kind: 'lastAdmin' }

export type InviteOutcome =
  | { kind: 'sent'; invites: SentInvite[]; alreadyMembers: string[] }
  | { kind: 'selfInvite' }
  | { kind: 'invalid' }
  | Failure

export type RoleOutcome = { kind: 'changed'; role: MemberRole } | MemberFailure

export type RemoveOutcome = { kind: 'removed'; reHomedTransfers: number } | MemberFailure

export type AcceptOutcome =
  | { kind: 'joined'; orgId: string }
  | { kind: 'expired' }
  | { kind: 'used' }
  | { kind: 'wrongAccount' }
  | { kind: 'sessionExpired' }
  | { kind: 'error' }

function orgUrl(orgId: string): string {
  return `${API_BASE}/orgs/${encodeURIComponent(orgId)}`
}

async function send(url: string, method: string, body?: unknown, signal?: AbortSignal): Promise<{ status: number; json: unknown }> {
  const headers: Record<string, string> = { traceparent: getTraceParent() }
  if (body !== undefined) headers['Content-Type'] = 'application/json'
  const res = await fetch(url, { method, credentials: 'include', headers, body: body === undefined ? undefined : JSON.stringify(body), signal })
  const json: unknown = await res.json().catch(() => null)
  return { status: res.status, json }
}

function obj(json: unknown): Record<string, unknown> | null {
  return typeof json === 'object' && json !== null ? (json as Record<string, unknown>) : null
}

function code(json: unknown): string | null {
  const c = obj(json)?.code
  return typeof c === 'string' ? c : null
}

function readInvites(json: unknown): { invites: SentInvite[]; alreadyMembers: string[] } | null {
  const o = obj(json)
  if (o === null || !Array.isArray(o.invites) || !Array.isArray(o.alreadyMembers)) return null
  const invites: SentInvite[] = []
  for (const item of o.invites) {
    const i = obj(item)
    if (i === null || typeof i.inviteId !== 'string' || typeof i.email !== 'string' || typeof i.expiresAt !== 'string') return null
    invites.push({ inviteId: i.inviteId, email: i.email, expiresAt: i.expiresAt })
  }
  if (!o.alreadyMembers.every((e) => typeof e === 'string')) return null
  return { invites, alreadyMembers: o.alreadyMembers as string[] }
}

function strOrNull(v: unknown): string | null | undefined {
  return v === null ? null : typeof v === 'string' ? v : undefined
}

function readMember(item: unknown): OrgMemberItem | null {
  const o = obj(item)
  if (o === null || typeof o.email !== 'string') return null
  const status = o.status
  if (status !== 'active' && status !== 'invited' && status !== 'left') return null
  const role = o.role
  if (role !== null && role !== 'member' && role !== 'orgAdmin') return null
  const userId = strOrNull(o.userId)
  const inviteId = strOrNull(o.inviteId)
  const name = strOrNull(o.name)
  const joinedAt = strOrNull(o.joinedAt)
  const leftAt = strOrNull(o.leftAt)
  const expiresAt = strOrNull(o.expiresAt)
  const workspaceId = strOrNull(o.workspaceId)
  if ([userId, inviteId, name, joinedAt, leftAt, expiresAt, workspaceId].includes(undefined)) return null
  if (userId == null && inviteId == null) return null
  return {
    userId: userId ?? null,
    inviteId: inviteId ?? null,
    name: name ?? null,
    email: o.email,
    role,
    status,
    joinedAt: joinedAt ?? null,
    leftAt: leftAt ?? null,
    expiresAt: expiresAt ?? null,
    workspaceId: workspaceId ?? null,
    provisioned: o.provisioned === true
  }
}

function memberFailure(status: number, json: unknown): MemberFailure {
  if (status === 401) return { kind: 'sessionExpired' }
  if (status === 403) return { kind: 'forbidden' }
  if (status === 404) return { kind: 'notFound' }
  if (status === 409 && code(json) === 'ORG_LAST_ADMIN') return { kind: 'lastAdmin' }
  return { kind: 'error' }
}

/**
 * GET /orgs/{orgId}/members (#52, OrgAdmin only): 200 with an items array ok (an invalid item is dropped), 200 without one error,
 * 401 sessionExpired, 403 forbidden, 404 notFound, anything else (or a network error) error. Never throws.
 */
export async function listMembers(orgId: string, signal?: AbortSignal): Promise<MembersOutcome> {
  try {
    const { status, json } = await send(`${orgUrl(orgId)}/members`, 'GET', undefined, signal)
    if (status === 200) {
      const items = obj(json)?.items
      if (!Array.isArray(items)) return { kind: 'error' }
      return { kind: 'ok', items: items.map(readMember).filter((m): m is OrgMemberItem => m !== null) }
    }
    if (status === 401) return { kind: 'sessionExpired' }
    if (status === 403) return { kind: 'forbidden' }
    if (status === 404) return { kind: 'notFound' }
    return { kind: 'error' }
  } catch {
    return { kind: 'error' }
  }
}

/**
 * POST /orgs/{orgId}/members/invite with the raw address list (the server splits it, D5). 200 sent, 400 SELF_INVITE selfInvite,
 * other 400 invalid, 403 and 404 forbidden, 401 sessionExpired, anything else (or a malformed 200) error.
 */
export async function inviteMembers(orgId: string, emails: string): Promise<InviteOutcome> {
  try {
    const { status, json } = await send(`${orgUrl(orgId)}/members/invite`, 'POST', { emails })
    if (status === 200) {
      const read = readInvites(json)
      return read === null ? { kind: 'error' } : { kind: 'sent', ...read }
    }
    if (status === 400) return code(json) === 'SELF_INVITE' ? { kind: 'selfInvite' } : { kind: 'invalid' }
    if (status === 403 || status === 404) return { kind: 'forbidden' }
    if (status === 401) return { kind: 'sessionExpired' }
    return { kind: 'error' }
  } catch {
    return { kind: 'error' }
  }
}

/** PATCH /orgs/{orgId}/members/{userId}: 200 changed, 409 ORG_LAST_ADMIN lastAdmin, 404 notFound, 403 forbidden, 401 sessionExpired. */
export async function updateMemberRole(orgId: string, userId: string, role: MemberRole): Promise<RoleOutcome> {
  try {
    const { status, json } = await send(`${orgUrl(orgId)}/members/${encodeURIComponent(userId)}`, 'PATCH', { role })
    if (status === 200) {
      const r = obj(json)?.role
      return r === 'member' || r === 'orgAdmin' ? { kind: 'changed', role: r } : { kind: 'error' }
    }
    return memberFailure(status, json)
  } catch {
    return { kind: 'error' }
  }
}

/** DELETE /orgs/{orgId}/members/{userId}: 200 removed with the count of re-homed transfers, same failures as the role change. */
export async function removeMember(orgId: string, userId: string): Promise<RemoveOutcome> {
  try {
    const { status, json } = await send(`${orgUrl(orgId)}/members/${encodeURIComponent(userId)}`, 'DELETE')
    if (status === 200) {
      const n = obj(json)?.reHomedTransfers
      return typeof n === 'number' ? { kind: 'removed', reHomedTransfers: n } : { kind: 'error' }
    }
    return memberFailure(status, json)
  } catch {
    return { kind: 'error' }
  }
}

/**
 * POST /orgs/invites/accept with the held token. 200 joined, 410 and 400 expired, 409 INVITE_REDEEMED used, 403 wrongAccount
 * (the token stays open server-side), 401 sessionExpired, anything else error.
 */
export async function acceptInvite(token: string): Promise<AcceptOutcome> {
  try {
    const { status, json } = await send(`${API_BASE}/orgs/invites/accept`, 'POST', { token })
    if (status === 200) {
      const orgId = obj(json)?.orgId
      return typeof orgId === 'string' ? { kind: 'joined', orgId } : { kind: 'error' }
    }
    if (status === 410 || status === 400) return { kind: 'expired' }
    if (status === 409 && code(json) === 'INVITE_REDEEMED') return { kind: 'used' }
    if (status === 403) return { kind: 'wrongAccount' }
    if (status === 401) return { kind: 'sessionExpired' }
    return { kind: 'error' }
  } catch {
    return { kind: 'error' }
  }
}
