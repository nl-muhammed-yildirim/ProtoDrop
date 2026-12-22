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
