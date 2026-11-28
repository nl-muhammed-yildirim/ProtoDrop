import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'
import type { FieldSetup } from './fieldSetup'

/**
 * US-025-01 (F-COL-001): client for the entitlement read (GET /billing/plan) and POST /api/v1/collections.
 * The server stays the authority: a 403 from the POST lands on the same gate panel as a Free entitlement read.
 */

const PLAN_URL = `${API_BASE}/billing/plan`
const COLLECTIONS_URL = `${API_BASE}/collections`

export interface CreatedCollection {
  id: string
  linkId: string
  title: string
  description: string | null
}

export type CreateCollectionOutcome =
  | { kind: 'created'; collection: CreatedCollection }
  | { kind: 'proRequired' }
  | { kind: 'invalid'; field: 'title' | 'description' | null }
  | { kind: 'error' }

/** true / false from `features.collect`; null when the read failed (the page then shows the form and lets the server decide). */
export async function fetchCollectEntitlement(): Promise<boolean | null> {
  try {
    const res = await fetch(PLAN_URL, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (!res.ok) return null
    const dto = (await res.json()) as { features?: { collect?: unknown } }
    return dto.features?.collect === true
  } catch {
    return null
  }
}

/** POST /collections (dueAt = D-24 ISO instant, sent only when given): 201 created, 403 proRequired, 400 invalid (field from errors[0].field), anything else error. */
export async function createCollection(title: string, description: string | null, setup: FieldSetup, dueAt: string | null = null): Promise<CreateCollectionOutcome> {
  try {
    const res = await fetch(COLLECTIONS_URL, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ title, description, ...setup, ...(dueAt !== null ? { dueAt } : {}) }),
    })
    if (res.status === 403) return { kind: 'proRequired' }
    if (res.status === 400) {
      const body = (await res.json().catch(() => null)) as { errors?: { field?: unknown }[] } | null
      const field = body?.errors?.[0]?.field
      return { kind: 'invalid', field: field === 'title' || field === 'description' ? field : null }
    }
    if (res.status !== 201) return { kind: 'error' }
    const dto = (await res.json()) as { id: string; linkId: string; title: string; description: string | null }
    return { kind: 'created', collection: { id: dto.id, linkId: dto.linkId, title: dto.title, description: dto.description ?? null } }
  } catch {
    return { kind: 'error' }
  }
}

/** The public link a contributor opens: {origin}/collect/{linkId}. */
export function collectUrl(linkId: string): string {
  return `${window.location.origin}/collect/${linkId}`
}
