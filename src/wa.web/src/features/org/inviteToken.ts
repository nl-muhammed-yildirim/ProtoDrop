import { ORG_INVITE_PATH } from './orgRoute'

/**
 * T-040-02-02 (F-ENT-003, FR-040-2; TA-9.1/TA-9.4): the invite token of /orgs/invite?token=, held in module memory only.
 * No storage key, no prop through App, never rendered, logged or sent to telemetry. It is taken out of the address bar
 * before the first render (main.tsx) so no later request, Referer or client event can carry it. A reload forgets it.
 */
let held: string | null = null

/**
 * On /orgs/invite with a non-empty `token` query: holds the token and replaces the address with the bare path (replaceState,
 * no push, so Back never re-lands on the token). Any other address, or no token, is a no-op. A space maps back to `+`
 * (same rule as matchMagicLinkRedeem).
 */
export function captureInviteToken(): void {
  if (typeof window === 'undefined') return
  if (window.location.pathname !== ORG_INVITE_PATH) return
  const raw = new URLSearchParams(window.location.search).get('token')
  if (!raw) return
  held = raw.replace(/ /g, '+')
  window.history.replaceState(window.history.state, '', ORG_INVITE_PATH)
}

/** The held invite token, or null. */
export function heldInviteToken(): string | null {
  return held
}

/** Forgets the held token (after a final outcome, and in tests). */
export function clearInviteToken(): void {
  held = null
}
