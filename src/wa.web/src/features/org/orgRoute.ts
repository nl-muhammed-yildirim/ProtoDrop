/**
 * T-040-01-02 (F-ENT-003, TA-8): pure /org/new and /org/{orgId} path matchers, same shape as collectionsRoute.ts.
 * App reads window.location.pathname and picks the screen. The org id is the 32-hex "n" form the create response returns.
 */

export const NEW_ORG_PATH = '/org/new'

/** Exact match only. */
export function matchNewOrgPath(pathname: string): boolean {
  return pathname === NEW_ORG_PATH
}

export const ORG_SETTINGS_RE = /^\/org\/([0-9a-f]{32})$/

/** The org id of an /org/{id} settings path; null for anything else (including /org/new). */
export function matchOrgSettingsPath(pathname: string): string | null {
  const m = pathname.match(ORG_SETTINGS_RE)
  return m?.[1] ?? null
}

/** The settings (Overview) path of one organization. */
export function orgSettingsPath(id: string): string {
  return `/org/${id}`
}

export const ORG_MEMBERS_RE = /^\/org\/([0-9a-f]{32})\/members$/

/** The org id of an /org/{id}/members path; null for anything else. */
export function matchOrgMembersPath(pathname: string): string | null {
  const m = pathname.match(ORG_MEMBERS_RE)
  return m?.[1] ?? null
}

/** The Members section path of one organization. */
export function orgMembersPath(id: string): string {
  return `/org/${id}/members`
}

export const ORG_AUDIT_RE = /^\/org\/([0-9a-f]{32})\/audit$/

/** T-040-03-02: the org id of an /org/{id}/audit path; null for anything else. */
export function matchOrgAuditPath(pathname: string): string | null {
  const m = pathname.match(ORG_AUDIT_RE)
  return m?.[1] ?? null
}

/** T-040-03-02: the Audit section path of one organization. */
export function orgAuditPath(id: string): string {
  return `/org/${id}/audit`
}

export const ORG_WORKSPACES_RE = /^\/org\/([0-9a-f]{32})\/workspaces$/

/** T-043-01-02: the org id of an /org/{id}/workspaces path; null for anything else. */
export function matchOrgWorkspacesPath(pathname: string): string | null {
  const m = pathname.match(ORG_WORKSPACES_RE)
  return m?.[1] ?? null
}

/** T-043-01-02: the Workspaces section path of one organization. */
export function orgWorkspacesPath(id: string): string {
  return `/org/${id}/workspaces`
}

/** T-040-02-02: the path of the invite email CTA ({Wa:Url:Public}/orgs/invite?token=). Plural "orgs", unlike the settings path. */
export const ORG_INVITE_PATH = '/orgs/invite'

/** Exact match only (the token lives in the query, which is not part of the pathname). */
export function matchOrgInvitePath(pathname: string): boolean {
  return pathname === ORG_INVITE_PATH
}

export const ORG_SECURITY_RE = /^\/org\/([0-9a-f]{32})\/security$/

/** T-038-01: the org id of an /org/{id}/security path; null for anything else. */
export function matchOrgSecurityPath(pathname: string): string | null {
  const m = pathname.match(ORG_SECURITY_RE)
  return m?.[1] ?? null
}

/** T-038-01: the Security section path of one organization. */
export function orgSecurityPath(id: string): string {
  return `/org/${id}/security`
}

/** T-038-01: where the API redirects the admin's test sign-in popup ({Wa:Url:Public}/org/sso-test?outcome=...). */
export const SSO_TEST_PATH = '/org/sso-test'

/** Exact match only (the outcome lives in the query). */
export function matchSsoTestPath(pathname: string): boolean {
  return pathname === SSO_TEST_PATH
}
