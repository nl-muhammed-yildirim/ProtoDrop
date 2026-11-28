/**
 * US-025-01 (F-COL-001, TA-4.3 extension): pure /collections/new path matcher — same shape as filesRoute.ts / planRoute.ts.
 * Exact match only; App reads window.location.pathname and picks the screen.
 */

export const NEW_COLLECTION_PATH = '/collections/new'

export function matchNewCollectionPath(pathname: string): boolean {
  return pathname === NEW_COLLECTION_PATH
}
