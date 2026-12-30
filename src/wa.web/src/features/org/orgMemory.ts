import { listMyOrgs } from './orgApi'
import type { CreatedOrg } from './orgApi'
import type { MemberRole, SentInvite } from './orgMembersApi'

/**
 * T-040-01-02 / T-040-01-03: the organizations of the signed-in user, kept in memory only (TA-8.2). It is the cache of
 * GET /orgs (TA-4.2 #51; primary organization first) plus the organization this tab just created. Organization.Name is a
 * retained PII column, so nothing is persisted: a reload forgets it and the pages fetch again. Keyed by userId, so a sign-out
 * or user switch never shows another account's organization.
 */
let remembered: { userId: string; orgs: CreatedOrg[] } | null = null

/** T-040-02-02: the invites sent from this tab (there is no member list route yet), same scope and lifetime as the org. */
let sentInvites: { userId: string; orgId: string; invites: SentInvite[] } | null = null

/** Replaces the user's list with the one the server sent. */
export function rememberMyOrgs(userId: string, orgs: CreatedOrg[]): void {
  remembered = { userId, orgs }
}

/** Remembers an organization the user just created: it replaces the entry with the same id, or is added to the user's list. */
export function rememberOrg(userId: string, org: CreatedOrg): void {
  const keep = remembered !== null && remembered.userId === userId ? remembered.orgs : []
  remembered = { userId, orgs: keep.some((o) => o.id === org.id) ? keep.map((o) => (o.id === org.id ? org : o)) : [...keep, org] }
}

/** The remembered organization with this id for this user, or the first one (the primary) when `orgId` is absent; null otherwise. */
export function knownOrg(userId: string, orgId?: string): CreatedOrg | null {
  if (remembered === null || remembered.userId !== userId) return null
  if (orgId === undefined) return remembered.orgs[0] ?? null
  return remembered.orgs.find((o) => o.id === orgId) ?? null
}

/** Reads GET /orgs and, on success, replaces the user's list. Returns the outcome of the call. */
export async function loadMyOrgs(userId: string, signal?: AbortSignal): ReturnType<typeof listMyOrgs> {
  const outcome = await listMyOrgs(signal)
  if (outcome.kind === 'ok' && signal?.aborted !== true) rememberMyOrgs(userId, outcome.orgs)
  return outcome
}

/** Adds invites sent from this tab; a second invite to the same address (case-insensitive) replaces the first. */
export function rememberInvites(userId: string, orgId: string, invites: SentInvite[]): void {
  const keep = sentInvites !== null && sentInvites.userId === userId && sentInvites.orgId === orgId ? sentInvites.invites : []
  const fresh = new Set(invites.map((i) => i.email.toLowerCase()))
  sentInvites = { userId, orgId, invites: [...keep.filter((i) => !fresh.has(i.email.toLowerCase())), ...invites] }
}

/** The invites sent from this tab for this user and org; empty otherwise. */
export function knownInvites(userId: string, orgId: string): SentInvite[] {
  if (sentInvites === null || sentInvites.userId !== userId || sentInvites.orgId !== orgId) return []
  return sentInvites.invites
}

/** Replaces the remembered role after the caller changed their own role. */
export function updateKnownRole(userId: string, orgId: string, role: MemberRole): void {
  if (remembered === null || remembered.userId !== userId) return
  remembered = { userId, orgs: remembered.orgs.map((o) => (o.id === orgId ? { ...o, role } : o)) }
}

/** Clears the memory (tests). */
export function forgetOrgs(): void {
  remembered = null
  sentInvites = null
}
