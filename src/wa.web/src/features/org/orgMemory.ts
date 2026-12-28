import type { CreatedOrg } from './orgApi'
import type { MemberRole, SentInvite } from './orgMembersApi'

/**
 * T-040-01-02: the organization this tab created, kept in memory only. Organization.Name is a retained PII column and there
 * is no "list my organizations" endpoint yet, so nothing is persisted: a reload forgets it. Keyed by userId, so a sign-out
 * or user switch never shows another account's organization.
 */
let remembered: { userId: string; org: CreatedOrg } | null = null

/** T-040-02-02: the invites sent from this tab (there is no member list route yet), same scope and lifetime as the org. */
let sentInvites: { userId: string; orgId: string; invites: SentInvite[] } | null = null

/** Remembers the organization the user just created. */
export function rememberOrg(userId: string, org: CreatedOrg): void {
  remembered = { userId, org }
}

/** The remembered organization for this user (and for `orgId` when given); null otherwise. */
export function knownOrg(userId: string, orgId?: string): CreatedOrg | null {
  if (remembered === null || remembered.userId !== userId) return null
  if (orgId !== undefined && remembered.org.id !== orgId) return null
  return remembered.org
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
  if (remembered === null || remembered.userId !== userId || remembered.org.id !== orgId) return
  remembered = { userId, org: { ...remembered.org, role } }
}

/** Clears the memory (tests). */
export function forgetOrgs(): void {
  remembered = null
  sentInvites = null
}
