import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'
import type { DownloadPlatform } from './albumDownload'
import { readItemUrl } from './albumItemUrl'
import type { AlbumItemUrlOutcome } from './albumItemUrl'
import { readItemsPage } from './publicAlbum'
import type { AlbumItemsOutcome } from './publicAlbum'

/**
 * T-036-02-02 (F-ALB-003, TA-4.2 #35 to #37): the owner's own album reads and Set as cover. The owner has no password gate, so the session cookie
 * replaces the unlock token and a 401 is an error, never `gated`. Imported only by the grid and the lightbox, so it ships in their lazy chunk,
 * off the landing path (TA-8.4).
 */

export type SetCoverOutcome = { kind: 'ok' } | { kind: 'notFound' } | { kind: 'error' }

/** One page of the owner's items, the cover first. */
export async function fetchOwnerAlbumItems(albumId: string, cursor: string | null = null): Promise<AlbumItemsOutcome> {
  try {
    const query = cursor === null ? '' : `?cursor=${encodeURIComponent(cursor)}`
    const res = await fetch(`${API_BASE}/albums/${albumId}/items${query}`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status === 401) return { kind: 'error' }
    return await readItemsPage(res)
  } catch {
    return { kind: 'error' }
  }
}

/** A 30-minute attachment SAS for one of the owner's items; `platform` marks a Download tap. */
export async function fetchOwnerAlbumItemUrl(albumId: string, itemId: string, platform: DownloadPlatform | null = null): Promise<AlbumItemUrlOutcome> {
  try {
    const query = platform === null ? '' : `?platform=${platform}`
    const res = await fetch(`${API_BASE}/albums/${albumId}/items/${itemId}/download-url${query}`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status === 401) return { kind: 'error' }
    return await readItemUrl(res)
  } catch {
    return { kind: 'error' }
  }
}

/** PATCH /albums/{id} { coverItemId }: the item shows first in the grid, to guests and in My Albums. The status is not sent, so it stays. */
export async function setAlbumCover(albumId: string, itemId: string): Promise<SetCoverOutcome> {
  try {
    const res = await fetch(`${API_BASE}/albums/${albumId}`, {
      method: 'PATCH',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ coverItemId: itemId }),
    })
    if (res.status === 404) return { kind: 'notFound' }
    return res.ok ? { kind: 'ok' } : { kind: 'error' }
  } catch {
    return { kind: 'error' }
  }
}
