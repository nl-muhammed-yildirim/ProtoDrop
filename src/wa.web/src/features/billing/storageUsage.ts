import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'

/** T-065-04-01 (AC-065-4.2/4.3): storage usage for the My Files line, from GET /billing/plan. */
const PLAN_URL = `${API_BASE}/billing/plan`

export interface StorageUsage { usedBytes: number; allowedBytes: number }

/** Pure shape guard: both byte counts must be finite numbers >= 0, else null. */
export function parseStorageUsage(dto: unknown): StorageUsage | null {
  const s = (dto as { storage?: { usedBytes?: unknown; allowedBytes?: unknown } } | null)?.storage
  if (!s) return null
  const { usedBytes, allowedBytes } = s
  if (typeof usedBytes !== 'number' || typeof allowedBytes !== 'number') return null
  if (!Number.isFinite(usedBytes) || !Number.isFinite(allowedBytes) || usedBytes < 0 || allowedBytes < 0) return null
  return { usedBytes, allowedBytes }
}

/** Best effort: any non-2xx, network error or unexpected body resolves null (the page works without it). */
export async function loadStorageUsage(): Promise<StorageUsage | null> {
  try {
    const res = await fetch(PLAN_URL, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (!res.ok) return null
    return parseStorageUsage(await res.json())
  } catch {
    return null
  }
}
