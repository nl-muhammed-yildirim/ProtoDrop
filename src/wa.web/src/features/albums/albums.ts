import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'

/**
 * US-034-01 (F-ALB-001): client for the entitlement read (GET /billing/plan), POST /api/v1/albums and GET /api/v1/albums.
 * The server stays the authority: a 403 from the POST lands on the same gate panel as a Free entitlement read.
 */

const PLAN_URL = `${API_BASE}/billing/plan`
const ALBUMS_URL = `${API_BASE}/albums`

export interface AlbumsPlan {
  /** From features.albums; null when the read failed (the page then shows the form and lets the server decide). */
  entitled: boolean | null
  /** The plan storage quota in bytes (upper bound of the album size cap); null when unknown. */
  allowedBytes: number | null
}

export interface CreatedAlbum {
  id: string
  linkId: string
  title: string
}

export type CreateAlbumOutcome =
  | { kind: 'created'; album: CreatedAlbum }
  | { kind: 'proRequired' }
  | { kind: 'invalid'; field: 'title' | 'maxSizeBytes' | 'password' | null }
  | { kind: 'error' }

export interface AlbumRow {
  id: string
  linkId: string
  title: string
  itemCount: number
  sizeBytes: number
  maxSizeBytes: number | null
  status: string
  createdAt: string
  /** Cover thumbnail read URL (chosen cover, else first item); null = placeholder. */
  coverThumbUrl: string | null
}

export type ListAlbumsOutcome = { kind: 'ok'; items: AlbumRow[] } | { kind: 'error' }

/** GET /billing/plan: whether the plan has Albums, and the storage quota. */
export async function fetchAlbumsPlan(): Promise<AlbumsPlan> {
  const failed: AlbumsPlan = { entitled: null, allowedBytes: null }
  try {
    const res = await fetch(PLAN_URL, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (!res.ok) return failed
    const dto = (await res.json()) as { features?: { albums?: unknown }; storage?: { allowedBytes?: unknown } }
    const allowed = dto.storage?.allowedBytes
    return { entitled: dto.features?.albums === true, allowedBytes: typeof allowed === 'number' ? allowed : null }
  } catch {
    return failed
  }
}

/** POST /albums: 201 created, 403 proRequired, 400 invalid (field from errors[0].field), anything else error. Null password/size are omitted. */
export async function createAlbum(title: string, password: string | null, maxSizeBytes: number | null): Promise<CreateAlbumOutcome> {
  try {
    const res = await fetch(ALBUMS_URL, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ title, ...(password !== null ? { password } : {}), ...(maxSizeBytes !== null ? { maxSizeBytes } : {}) }),
    })
    if (res.status === 403) return { kind: 'proRequired' }
    if (res.status === 400) {
      const body = (await res.json().catch(() => null)) as { errors?: { field?: unknown }[] } | null
      const field = body?.errors?.[0]?.field
      return { kind: 'invalid', field: field === 'title' || field === 'maxSizeBytes' || field === 'password' ? field : null }
    }
    if (res.status !== 201) return { kind: 'error' }
    const dto = (await res.json()) as { id: string; linkId: string; title: string }
    return { kind: 'created', album: { id: dto.id, linkId: dto.linkId, title: dto.title } }
  } catch {
    return { kind: 'error' }
  }
}

/** GET /albums, newest first; follows nextCursor until exhausted (bounded). */
export async function listMyAlbums(): Promise<ListAlbumsOutcome> {
  try {
    const items: AlbumRow[] = []
    let cursor: string | null = null
    for (let page = 0; page < 100; page++) {
      const url: string = cursor === null ? ALBUMS_URL : `${ALBUMS_URL}?cursor=${encodeURIComponent(cursor)}`
      const res = await fetch(url, { credentials: 'include', headers: { traceparent: getTraceParent() } })
      if (!res.ok) return { kind: 'error' }
      const dto = (await res.json()) as { items?: AlbumRow[]; nextCursor?: string | null }
      if (Array.isArray(dto.items)) items.push(...dto.items)
      if (typeof dto.nextCursor !== 'string' || dto.nextCursor === '') break
      cursor = dto.nextCursor
    }
    return { kind: 'ok', items }
  } catch {
    return { kind: 'error' }
  }
}

/** The public link a visitor opens: {origin}/album/{linkId}. */
export function albumUrl(linkId: string): string {
  return `${window.location.origin}/album/${linkId}`
}
