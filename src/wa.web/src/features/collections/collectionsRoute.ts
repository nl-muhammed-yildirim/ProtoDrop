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
