import { API_BASE } from '../../core/config/apiBase'
import { AZURITE_LOOPBACK_ORIGIN, toBrowserBlobUrl } from '../../core/blob/azuriteSas'
import { getTraceParent } from '../../core/traceparent'
import type { DownloadPlatform } from './albumDownload'
import { errorOutcome, readToken } from './publicAlbum'

/**
 * US-036-03 (F-ALB-003): the read URL of one album item's original. Kept apart from publicAlbum.ts so it ships in the lightbox chunk,
 * not in the landing bundle (TA-8.4 budget).
 */

export type AlbumItemUrlOutcome =
  | { kind: 'url'; url: string; expiresAt: number }
  | { kind: 'gated' }
  | { kind: 'notFound' }
  | { kind: 'error'; correlationId?: string }

/** Maps a download-url response (public or owner route) to an outcome; 401 = `gated`, 404 = `notFound`. */
export async function readItemUrl(res: Response): Promise<AlbumItemUrlOutcome> {
  if (res.status === 401) return { kind: 'gated' }
  if (res.status === 404) return { kind: 'notFound' }
  if (!res.ok) return await errorOutcome(res)
  const dto = (await res.json()) as { url?: unknown; expiresAt?: unknown }
  const expiresAt = typeof dto.expiresAt === 'string' ? Date.parse(dto.expiresAt) : Number.NaN
  if (typeof dto.url !== 'string' || dto.url.length === 0 || Number.isNaN(expiresAt)) return { kind: 'error' }
  return { kind: 'url', url: await toBrowserBlobUrl(dto.url, AZURITE_LOOPBACK_ORIGIN), expiresAt }
}

/**
 * A 30-minute attachment SAS: the same URL shows the media in `img`/`video` and saves the file when followed. `gated` = the unlock token is
 * missing or expired (401). `platform` marks a Download tap (US-037-03). Re-signed for local Azurite only; a production SAS is used as it is.
 */
export async function fetchAlbumItemUrl(linkId: string, itemId: string, token: string | null = readToken(linkId), platform: DownloadPlatform | null = null): Promise<AlbumItemUrlOutcome> {
  try {
    const parts: string[] = []
    if (token !== null) parts.push(`t=${encodeURIComponent(token)}`)
    if (platform !== null) parts.push(`platform=${platform}`) // a Download tap, for album_download (US-037-03)
    const query = parts.length === 0 ? '' : `?${parts.join('&')}`
    const res = await fetch(`${API_BASE}/public/albums/${linkId}/items/${itemId}/download-url${query}`, { headers: { traceparent: getTraceParent() } })
    return await readItemUrl(res)
  } catch {
    return { kind: 'error' }
  }
}
