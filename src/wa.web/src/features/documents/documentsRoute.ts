/**
 * US-030-01 (F-SGN-001): pure /documents/new and /sign/{linkId} path matchers, same shape as albumsRoute.ts.
 * /sign/{linkId} is the sender's tracking page. The signer's own page (/sign/{linkId}/sign/{token}, US-031-04) is matched by
 * matchSignerPath and never by matchDocumentTrackingPath. A party's final-document page (/sign/{linkId}/final/{token}, US-033-02) is matched by matchFinalPartyPath.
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

// US-031-04: the signer's page; the token is SignerLinkToken: 48 bytes as 64 base64url chars.
const SIGNER_PATH_RE = /^\/sign\/([0-9a-hjkmnpqrstvwxyz]{8})\/sign\/([A-Za-z0-9_-]{64})$/

export function matchSignerPath(pathname: string): { linkId: string; token: string } | null {
  const m = SIGNER_PATH_RE.exec(pathname)
  return m ? { linkId: m[1], token: m[2] } : null
}

// US-033-02: a party's personal final-document page; the token is FinalLinkToken: 48 bytes as 64 base64url chars.
const FINAL_PARTY_PATH_RE = /^\/sign\/([0-9a-hjkmnpqrstvwxyz]{8})\/final\/([A-Za-z0-9_-]{64})$/

export function matchFinalPartyPath(pathname: string): { linkId: string; token: string } | null {
  const m = FINAL_PARTY_PATH_RE.exec(pathname)
  return m ? { linkId: m[1], token: m[2] } : null
}

/** The page the sender follows after sending: {origin}/sign/{linkId}. */
export function documentTrackingUrl(linkId: string): string {
  return `${window.location.origin}/sign/${linkId}`
}
