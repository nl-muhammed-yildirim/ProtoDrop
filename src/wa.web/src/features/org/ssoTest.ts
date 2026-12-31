import { API_BASE } from '../../core/config/apiBase'

/** T-038-01: type of the window message the result popup posts to the settings page that opened it. */
export const SSO_TEST_MESSAGE_TYPE = 'wa.sso.test'

/** The outcomes the API puts in /org/sso-test?outcome= (a redirect value, not a Problem code). */
export const SSO_OUTCOMES = ['ok', 'bad_token', 'state_mismatch', 'upstream'] as const
export type SsoOutcome = (typeof SSO_OUTCOMES)[number]

/** The outcome of a raw value; null when it is not one of the four (a tampered link shows nothing). */
export function parseSsoOutcome(raw: unknown): SsoOutcome | null {
  return typeof raw === 'string' && (SSO_OUTCOMES as readonly string[]).includes(raw) ? (raw as SsoOutcome) : null
}

/** The outcome in a location.search string (`?outcome=ok`). */
export function outcomeFromSearch(search: string): SsoOutcome | null {
  return parseSsoOutcome(new URLSearchParams(search).get('outcome'))
}

const OUTCOME_KEYS: Record<SsoOutcome, string> = {
  ok: 'org.security.outcomeOk',
  bad_token: 'org.security.outcomeBadToken',
  state_mismatch: 'org.security.outcomeStateMismatch',
  upstream: 'org.security.outcomeUpstream',
}

/** The i18n key of the friendly text for an outcome. Raw codes are never shown. */
export function ssoOutcomeKey(outcome: SsoOutcome): string {
  return OUTCOME_KEYS[outcome]
}

/** The API route that starts the admin test sign-in (TA-4.2 #43, mode=test only). */
export function ssoTestStartUrl(orgSlug: string): string {
  return `${API_BASE}/auth/sso/oidc/${encodeURIComponent(orgSlug)}/start?mode=test`
}
