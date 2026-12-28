/** Cosmetic answer to "may this user create an organization?", read from the GET /auth/me body. The server stays the authority. */
export type OrgEligibility = 'create' | 'notBusiness' | 'member' | 'unknown'

/**
 * T-040-01-02 (US-040-01): reads `planCode` and the additive `workspace` key (present only for an org member, US-040-04).
 * A body for another user, or without a usable plan, is `unknown` (the create page then lets the server decide).
 */
export function readOrgEligibility(body: unknown, userId: string): OrgEligibility {
  if (typeof body !== 'object' || body === null) return 'unknown'
  const me = body as { userId?: unknown; planCode?: unknown; workspace?: unknown }
  if (me.userId !== userId) return 'unknown'
  if (typeof me.workspace === 'object' && me.workspace !== null) return 'member'
  if (me.planCode === 'business') return 'create'
  return typeof me.planCode === 'string' ? 'notBusiness' : 'unknown'
}
