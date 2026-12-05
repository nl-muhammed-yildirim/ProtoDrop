/**
 * US-025-01 (F-COL-001, TA-4.3 extension): pure /collections/new path matcher — same shape as filesRoute.ts / planRoute.ts.
 * Exact match only; App reads window.location.pathname and picks the screen.
 */

export const NEW_COLLECTION_PATH = '/collections/new'

export function matchNewCollectionPath(pathname: string): boolean {
  return pathname === NEW_COLLECTION_PATH
}

/**
 * US-025-02 (F-COL-001, TA-4.3): /collect/{linkId} guest path. The class MUST equal LinkId.Charset
 * (wa.domain/ValueObjects/LinkId.cs) — collectionsRoute.test.ts reads that file, so the two can't drift.
 * Malformed ids fall through to the SPA 404 instead of a bogus fetch.
 */
export const COLLECT_PATH_RE = /^\/collect\/([0-9a-hjkmnpqrstvwxyz]{8})$/

export function matchCollectPath(pathname: string): string | null {
  const m = pathname.match(COLLECT_PATH_RE)
  return m?.[1] ?? null
}

/** US-029-03 (FR-029-4): the declined email's Resubmit link adds ?resubmit — client-side state only, no token. */
export function isResubmit(search: string): boolean {
  return new URLSearchParams(search).has('resubmit')
}

/**
 * US-027-01 (F-COL-003, TA-4.3): /collections/{id} owner dashboard. The id is the 32-hex "n" form the create response returns;
 * anything else (including /collections/new) falls through to the other routes.
 */
export const COLLECTION_DASHBOARD_RE = /^\/collections\/([0-9a-f]{32})$/

export function matchCollectionDashboardPath(pathname: string): string | null {
  const m = pathname.match(COLLECTION_DASHBOARD_RE)
  return m?.[1] ?? null
}

/** The dashboard path of one collection. */
export function collectionDashboardPath(id: string): string {
  return `/collections/${id}`
}
