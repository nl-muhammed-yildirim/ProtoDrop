/**
 * T-038-02 (D-44): the non-success values of the `ssoLink` field a password or magic-link sign-in returns when the request carried the
 * wa.sso.link cookie. `linked` needs no message. Kept tiny and free of i18n: AuthPage and MagicLinkRedeemPage import it eagerly.
 */
export const SSO_LINK_FAILURES = ['other_account', 'unconfirmed', 'conflict', 'expired'] as const
export type SsoLinkFailure = (typeof SSO_LINK_FAILURES)[number]

/** Returns the failure value in a sign-in response body, or null (field absent, `linked`, or unknown). */
export function ssoLinkFailure(dto: unknown): SsoLinkFailure | null {
  const v = (dto as { ssoLink?: unknown } | null)?.ssoLink
  return (SSO_LINK_FAILURES as readonly unknown[]).includes(v) ? (v as SsoLinkFailure) : null
}
