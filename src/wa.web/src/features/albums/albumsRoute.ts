/**
 * US-034-01 (F-ALB-001): pure /albums/new path matcher — same shape as collectionsRoute.ts.
 * Exact match only; App reads window.location.pathname and picks the screen.
 */

export const NEW_ALBUM_PATH = '/albums/new'

export function matchNewAlbumPath(pathname: string): boolean {
  return pathname === NEW_ALBUM_PATH
}
