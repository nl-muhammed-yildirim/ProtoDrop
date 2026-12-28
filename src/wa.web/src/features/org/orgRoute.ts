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
