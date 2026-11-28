import { API_BASE } from '../../core/config/apiBase'
import { parseProblem } from '../../core/api/errorMap'
import { getTraceParent } from '../../core/traceparent'
import { readFieldSetup } from './fieldSetup'
import type { FieldSetup } from './fieldSetup'

/**
 * US-025-02 (F-COL-001, AC-025-2): anonymous read of a collection by its link id. No credentials are sent —
 * a guest needs no account (TA-4.2). A gate-off 404 (FEATURE_DISABLED) and an unknown link (NOT_FOUND) both
 * map to notFound: a disabled feature is "absent, never disabled".
 */

export type PublicCollectionOutcome =
  | { kind: 'found'; title: string; description: string | null; fieldSetup: FieldSetup }
  | { kind: 'notFound' }
  | { kind: 'error'; correlationId?: string }

export async function fetchPublicCollection(linkId: string): Promise<PublicCollectionOutcome> {
  try {
    const res = await fetch(`${API_BASE}/public/collections/${linkId}`, { headers: { traceparent: getTraceParent() } })
    if (res.ok) {
      const dto = (await res.json()) as { title: string; description?: string | null; requireName?: unknown; requireEmail?: unknown; requireFiles?: unknown }
      return { kind: 'found', title: dto.title, description: dto.description ?? null, fieldSetup: readFieldSetup(dto) }
    }
    if (res.status === 404) return { kind: 'notFound' }
    const problem = parseProblem(await res.json().catch(() => null))
    return { kind: 'error', correlationId: problem?.correlationId }
  } catch {
    return { kind: 'error' }
  }
}
