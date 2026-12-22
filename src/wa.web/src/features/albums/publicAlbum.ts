import { API_BASE } from '../../core/config/apiBase'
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

export function albumTokenKey(linkId: string): string {
  return `pd.albumUnlock.${linkId}`
}

// Storage can be blocked by the browser; the page then re-prompts instead of failing.
function readToken(linkId: string): string | null {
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

async function errorOutcome(res: Response): Promise<{ kind: 'error'; correlationId?: string }> {
  const problem = parseProblem(await res.json().catch(() => null))
  return { kind: 'error', correlationId: problem?.correlationId }
}

/** `token` defaults to the stored one; the page passes the fresh token so a blocked storage still opens the album. */
export async function fetchPublicAlbum(linkId: string, token: string | null = readToken(linkId)): Promise<PublicAlbumOutcome> {
  try {
    const query = token === null ? '' : `?t=${encodeURIComponent(token)}`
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
