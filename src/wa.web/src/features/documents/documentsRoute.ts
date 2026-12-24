/**
 * US-030-01 (F-SGN-001): pure /documents/new and /sign/{linkId} path matchers, same shape as albumsRoute.ts.
 * /sign/{linkId} is the sender's tracking page. The signer's own page (/sign/{linkId}/sign/{token}) is a later task and must not match here.
 */

export const NEW_DOCUMENT_PATH = '/documents/new'

export function matchNewDocumentPath(pathname: string): boolean {
  return pathname === NEW_DOCUMENT_PATH
}

// The id charset is LinkId.cs (drift guard in documentsRoute.test.ts).
const TRACKING_PATH_RE = /^\/sign\/([0-9a-hjkmnpqrstvwxyz]{8})$/

export function matchDocumentTrackingPath(pathname: string): string | null {
  return TRACKING_PATH_RE.exec(pathname)?.[1] ?? null
}

/** The page the sender follows after sending: {origin}/sign/{linkId}. */
export function documentTrackingUrl(linkId: string): string {
  return `${window.location.origin}/sign/${linkId}`
}
