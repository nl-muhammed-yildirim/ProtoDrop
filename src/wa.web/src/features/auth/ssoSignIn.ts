/**
 * US-038-02 (F-ENT-001): pure helpers for the "Sign in with your organization account" panel — parsing the `?org=` and
 * `?sso=` query values the callback redirect puts on /account, and building the start URL. No React, no i18n.
 */
import { API_BASE } from '../../core/config/apiBase'
import type { SsoLinkFailure } from './ssoLinkResult'

/** The closed set of outcomes the callback puts in `?sso=` (TA-4.2 #44). `signed_in` is the success value. */
export const SSO_SIGN_IN_OUTCOMES = ['signed_in', 'link_required', 'link_conflict', 'not_entitled', 'not_in_group', 'bad_token', 'state_mismatch', 'upstream', 'unavailable'] as const
export type SsoSignInOutcome = (typeof SSO_SIGN_IN_OUTCOMES)[number]

/** Org slugs are lowercase letters, digits and hyphens (TA-3.5); anything else is ignored so it never reaches a URL. */
const SLUG_RE = /^[a-z0-9](?:[a-z0-9-]{0,62})$/

/** What the panel needs from the address bar. `org` is the organization slug (or null); `outcome` a known `?sso=` value (or null). */
export interface SsoSignInParams {
  org: string | null
  outcome: SsoSignInOutcome | null
}

/** Reads `?org=` and `?sso=` from a location search string; unknown or malformed values give null. */
export function parseSsoSignIn(search: string): SsoSignInParams {
  const params = new URLSearchParams(search)
  const rawOrg = params.get('org')
  const rawOutcome = params.get('sso')
  const org = rawOrg !== null && SLUG_RE.test(rawOrg) ? rawOrg : null
  const outcome = (SSO_SIGN_IN_OUTCOMES as readonly string[]).includes(rawOutcome ?? '') ? (rawOutcome as SsoSignInOutcome) : null
  return { org, outcome }
}

/** The API route that starts the member sign-in for one organization (TA-4.2 #43). */
export function ssoSignInStartUrl(slug: string): string {
  return `${API_BASE}/auth/sso/oidc/${encodeURIComponent(slug)}/start`
}

/** The i18n key of the copy for one outcome. */
export function ssoOutcomeKey(outcome: SsoSignInOutcome): string {
  switch (outcome) {
    case 'signed_in': return 'auth.sso.wait'
    case 'link_required': return 'auth.sso.linkRequired'
    case 'link_conflict': return 'auth.sso.linkConflict'
    case 'not_entitled': return 'auth.sso.notEntitled'
    case 'not_in_group': return 'auth.sso.notInGroup'
    case 'bad_token': return 'auth.sso.badToken'
    case 'state_mismatch': return 'auth.sso.stateMismatch'
    case 'upstream': return 'auth.sso.upstream'
    case 'unavailable': return 'auth.sso.unavailable'
  }
}

/** The i18n key of the generic message for one D-44 link failure. The text never names an email, an account or the identity provider. */
export function ssoLinkFailureKey(value: SsoLinkFailure): string {
  switch (value) {
    case 'other_account': return 'auth.sso.fixOther'
    case 'unconfirmed': return 'auth.sso.fixUnconfirmed'
    case 'conflict': return 'auth.sso.fixConflict'
    case 'expired': return 'auth.sso.fixExpired'
  }
}
