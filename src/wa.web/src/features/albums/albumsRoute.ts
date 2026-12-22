/**
 * US-034-01 (F-ALB-001): pure /albums/new and /album/{linkId} path matchers — same shape as collectionsRoute.ts.
 * Exact match only; App reads window.location.pathname and picks the screen.
 */

export const NEW_ALBUM_PATH = '/albums/new'

export function matchNewAlbumPath(pathname: string): boolean {
  return pathname === NEW_ALBUM_PATH
}

// US-034-02: the guest album page; the id charset is LinkId.cs (drift guard in albumsRoute.test.ts).
const ALBUM_PATH_RE = /^\/album\/([0-9a-hjkmnpqrstvwxyz]{8})$/

export function matchAlbumPath(pathname: string): string | null {
  return ALBUM_PATH_RE.exec(pathname)?.[1] ?? null
}

// US-036-01: the contributor page (the token is 64 base64url characters) and the owner's album page (the album id as 32 hex).
const CONTRIBUTE_PATH_RE = /^\/album\/([0-9a-hjkmnpqrstvwxyz]{8})\/contribute\/([A-Za-z0-9_-]{64})$/
const ALBUM_DETAIL_PATH_RE = /^\/albums\/([0-9a-f]{32})$/

export function matchContributePath(pathname: string): { linkId: string; token: string } | null {
  const m = CONTRIBUTE_PATH_RE.exec(pathname)
  return m ? { linkId: m[1], token: m[2] } : null
}

export function matchAlbumDetailPath(pathname: string): string | null {
  return ALBUM_DETAIL_PATH_RE.exec(pathname)?.[1] ?? null
}

/** The API gives the id as a GUID with or without dashes; the path takes 32 lower-case hex characters. */
export function albumDetailPath(id: string): string {
  return `/albums/${id.replace(/-/g, '').toLowerCase()}`
}
