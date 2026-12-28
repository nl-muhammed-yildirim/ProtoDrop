import type { CreatedOrg } from './orgApi'

/**
 * T-040-01-02: the organization this tab created, kept in memory only. Organization.Name is a retained PII column and there
 * is no "list my organizations" endpoint yet, so nothing is persisted: a reload forgets it. Keyed by userId, so a sign-out
 * or user switch never shows another account's organization.
 */
let remembered: { userId: string; org: CreatedOrg } | null = null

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

/** Clears the memory (tests). */
export function forgetOrgs(): void {
  remembered = null
}
