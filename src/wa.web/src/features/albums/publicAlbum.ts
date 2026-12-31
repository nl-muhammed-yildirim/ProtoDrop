import { API_BASE } from '../../core/config/apiBase'
import { AZURITE_LOOPBACK_ORIGIN, toBrowserBlobUrl } from '../../core/blob/azuriteSas'
import { parseProblem } from '../../core/api/errorMap'
import { getTraceParent } from '../../core/traceparent'

/**
 * US-034-02 (F-ALB-001): anonymous album read and password unlock. The unlock token (D-38, 7 days) is kept per tab in
 * sessionStorage and sent back as `?t=` — no cookie. Its key prefix differs from the transfer one, as link ids may collide.
 */

export type PublicAlbumOutcome =
  | { kind: 'found'; title: string; status: string; passwordRequired: boolean }
  | { kind: 'notFound' }
  | { kind: 'error'; correlationId?: string }

export type UnlockAlbumOutcome =
  | { kind: 'unlocked' }
  | { kind: 'wrongPassword' }
  | { kind: 'notFound' }
  | { kind: 'error'; correlationId?: string }

/** One tile of the album grid (US-036-02). `thumbUrl` is null for a type without a thumbnail. */
export interface AlbumGridItem {
  id: string
  name: string
  contentType: string
  sizeBytes: number
  isCover: boolean
  thumbUrl: string | null
}

export type AlbumItemsOutcome =
  | { kind: 'page'; items: AlbumGridItem[]; nextCursor: string | null }
  | { kind: 'gated' }
  | { kind: 'notFound' }
  | { kind: 'error'; correlationId?: string }

export function albumTokenKey(linkId: string): string {
  return `pd.albumUnlock.${linkId}`
}

// Storage can be blocked by the browser; the page then re-prompts instead of failing.
export function readToken(linkId: string): string | null {
  try {
    return window.sessionStorage.getItem(albumTokenKey(linkId)) || null
  } catch {
    return null
  }
}

function writeToken(linkId: string, token: string | null): void {
  try {
    if (token === null) window.sessionStorage.removeItem(albumTokenKey(linkId))
    else window.sessionStorage.setItem(albumTokenKey(linkId), token)
  } catch {
    // ignored: see readToken
  }
}

export async function errorOutcome(res: Response): Promise<{ kind: 'error'; correlationId?: string }> {
  const problem = parseProblem(await res.json().catch(() => null))
  return { kind: 'error', correlationId: problem?.correlationId }
}

// FR-037-4: the same breakpoint as the one-column grid in index.css; only feeds the album_opened telemetry (US-037-01).
const MOBILE_QUERY = '(max-width: 640px)'

function isMobileViewport(): boolean {
  return typeof window.matchMedia === 'function' && window.matchMedia(MOBILE_QUERY).matches
}

/** `token` defaults to the stored one; the page passes the fresh token so a blocked storage still opens the album. */
export async function fetchPublicAlbum(linkId: string, token: string | null = readToken(linkId)): Promise<PublicAlbumOutcome> {
  try {
    const parts: string[] = []
    if (token !== null) parts.push(`t=${encodeURIComponent(token)}`)
    if (isMobileViewport()) parts.push('m=1') // phone viewport, for album_opened (US-037-01)
    const query = parts.length === 0 ? '' : `?${parts.join('&')}`
    const res = await fetch(`${API_BASE}/public/albums/${linkId}${query}`, { headers: { traceparent: getTraceParent() } })
    if (res.status === 404) return { kind: 'notFound' }
    if (!res.ok) return await errorOutcome(res)
    const dto = (await res.json()) as { title?: string | null; status: string; passwordRequired?: boolean }
    const passwordRequired = dto.passwordRequired === true
    if (passwordRequired && token !== null) writeToken(linkId, null) // stale or expired
    return { kind: 'found', title: dto.title ?? '', status: dto.status, passwordRequired }
  } catch {
    return { kind: 'error' }
  }
}

/** Maps an items response (public or owner route) to an outcome; 401 = `gated`, 404 = `notFound`. A thumbnail URL is re-signed for local Azurite only. */
export async function readItemsPage(res: Response): Promise<AlbumItemsOutcome> {
  if (res.status === 401) return { kind: 'gated' }
  if (res.status === 404) return { kind: 'notFound' }
  if (!res.ok) return await errorOutcome(res)
  const dto = (await res.json()) as { items?: unknown; nextCursor?: unknown }
  if (!Array.isArray(dto.items)) return { kind: 'error' }
  const items = await Promise.all((dto.items as Array<Omit<AlbumGridItem, 'thumbUrl'> & { thumbUrl?: string | null }>).map(async (i) => ({
    id: i.id,
    name: i.name,
    contentType: i.contentType,
    sizeBytes: i.sizeBytes,
    isCover: i.isCover === true,
    thumbUrl: i.thumbUrl ? await toBrowserBlobUrl(i.thumbUrl, AZURITE_LOOPBACK_ORIGIN) : null,
  })))
  return { kind: 'page', items, nextCursor: typeof dto.nextCursor === 'string' ? dto.nextCursor : null }
}

/**
 * One page of the album's items, the cover first (US-036-02). `gated` = the unlock token is missing or expired (401), so the page asks
 * for the password again. A thumbnail URL is re-signed for local Azurite only; a production SAS is used as it is.
 */
export async function fetchAlbumItems(linkId: string, cursor: string | null = null, token: string | null = readToken(linkId)): Promise<AlbumItemsOutcome> {
  try {
    const params = new URLSearchParams()
    if (token !== null) params.set('t', token)
    if (cursor !== null) params.set('cursor', cursor)
    const query = params.size === 0 ? '' : `?${params.toString()}`
    const res = await fetch(`${API_BASE}/public/albums/${linkId}/items${query}`, { headers: { traceparent: getTraceParent() } })
    return await readItemsPage(res)
  } catch {
    return { kind: 'error' }
  }
}

export async function unlockAlbum(linkId: string, password: string): Promise<UnlockAlbumOutcome & { token?: string }> {
  try {
    const res = await fetch(`${API_BASE}/public/albums/${linkId}/unlock`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ password }),
    })
    if (res.status === 401) return { kind: 'wrongPassword' }
    if (res.status === 404) return { kind: 'notFound' }
    if (!res.ok) return await errorOutcome(res)
    const body = (await res.json()) as { token?: unknown }
    if (typeof body.token !== 'string' || body.token.length === 0) return { kind: 'error' }
    writeToken(linkId, body.token)
    return { kind: 'unlocked', token: body.token }
  } catch {
    return { kind: 'error' }
  }
}
