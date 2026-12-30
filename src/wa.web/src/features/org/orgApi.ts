import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'

/**
 * T-040-01-02 / T-040-01-03 (F-ENT-003, FR-040-1): client for POST /api/v1/orgs (TA-4.2 #50), GET /api/v1/orgs (#51) and the slug rules the server enforces
 * (Organization.cs, OrgSlug.cs). The server stays the authority: every outcome of the POST is mapped, a rejection is never thrown.
 */

/** Organization.NameMaxLength (wa.domain/Organization.cs:9). */
export const ORG_NAME_MAX = 80
/** Organization.SlugMinLength (wa.domain/Organization.cs:12). */
export const ORG_SLUG_MIN = 3
/** Organization.SlugMaxLength (wa.domain/Organization.cs:15). */
export const ORG_SLUG_MAX = 32
/** The server shows at most this many suggestions on a taken slug (EC-040-5). */
const MAX_SUGGESTIONS = 3

const ORGS_URL = `${API_BASE}/orgs`

function collapseHyphens(text: string): string {
  return text.replace(/-+/g, '-').replace(/^-+|-+$/g, '')
}

/** Port of OrgSlug.Normalize: trim, lowercase, whitespace runs to one hyphen, collapse hyphens, trim hyphens. */
export function normalizeSlug(slug: string): string {
  if (slug.trim() === '') return ''
  return collapseHyphens(slug.trim().toLowerCase().replace(/\s/g, '-'))
}

/** Port of OrgSlug.FromName: normalize, drop chars outside a-z0-9-, collapse hyphens, cut to the maximum length. */
export function slugFromName(name: string): string {
  let text = collapseHyphens(normalizeSlug(name).replace(/[^a-z0-9-]/g, ''))
  if (text.length > ORG_SLUG_MAX) text = text.slice(0, ORG_SLUG_MAX).replace(/-+$/, '')
  return text
}

/** Port of OrgSlug.IsValid: 3 to 32 chars, only a-z0-9-. */
export function isValidSlug(slug: string): boolean {
  return slug.length >= ORG_SLUG_MIN && slug.length <= ORG_SLUG_MAX && /^[a-z0-9-]+$/.test(slug)
}

/** The 201 body fields the web keeps. */
export interface CreatedOrg {
  id: string
  slug: string
  name: string
  region: string
  plan: string
  role: string
}

export type CreateOrgOutcome =
  | { kind: 'created'; org: CreatedOrg }
  | { kind: 'slugTaken'; suggestions: string[] }
  | { kind: 'invalid'; field: 'name' | 'slug' | null }
  | { kind: 'forbidden' }
  | { kind: 'error' }

function str(v: unknown): string | null {
  return typeof v === 'string' ? v : null
}

/** Parses a #50 / #51 / #58 org body; null when a field is missing. */
export function readCreated(json: unknown): CreatedOrg | null {
  if (typeof json !== 'object' || json === null) return null
  const o = json as Record<string, unknown>
  const id = str(o.id), slug = str(o.slug), name = str(o.name), region = str(o.region), plan = str(o.plan), role = str(o.role)
  if (id === null || slug === null || name === null || region === null || plan === null || role === null) return null
  return { id, slug, name, region, plan, role }
}

function errorItems(json: unknown): { field?: unknown; message?: unknown }[] {
  const errors = (json as { errors?: unknown } | null)?.errors
  return Array.isArray(errors) ? (errors as { field?: unknown; message?: unknown }[]) : []
}

/**
 * POST /orgs (region is never sent: the server defaults to West Europe, D-41). 201 created, 409 slugTaken with up to three
 * suggestions in server order (EC-040-5), 400 invalid (field from errors[0].field), 403 forbidden, anything else error.
 * The same Idempotency-Key may be reused across retries: a 4xx releases the claim (TA-4.1.5).
 */
export async function createOrganization(name: string, slug: string, idempotencyKey: string): Promise<CreateOrgOutcome> {
  try {
    const res = await fetch(ORGS_URL, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': idempotencyKey, traceparent: getTraceParent() },
      body: JSON.stringify({ name, slug }),
    })
    const json: unknown = await res.json().catch(() => null)
    if (res.status === 201) {
      const org = readCreated(json)
      return org === null ? { kind: 'error' } : { kind: 'created', org }
    }
    if (res.status === 409) {
      const suggestions = errorItems(json)
        .filter((e) => e.field === 'slug' && typeof e.message === 'string')
        .map((e) => e.message as string)
        .slice(0, MAX_SUGGESTIONS)
      return { kind: 'slugTaken', suggestions }
    }
    if (res.status === 400) {
      const field = errorItems(json)[0]?.field
      return { kind: 'invalid', field: field === 'name' || field === 'slug' ? field : null }
    }
    if (res.status === 403) return { kind: 'forbidden' }
    return { kind: 'error' }
  } catch {
    return { kind: 'error' }
  }
}

export type MyOrgsOutcome = { kind: 'ok'; orgs: CreatedOrg[] } | { kind: 'sessionExpired' } | { kind: 'error' }

/**
 * T-040-01-03: GET /orgs (TA-4.2 #51), the organizations where the caller is an active member, primary organization first.
 * 200 with an `items` array is ok (items that do not parse are dropped), 401 sessionExpired, anything else error. Never throws.
 */
export async function listMyOrgs(signal?: AbortSignal): Promise<MyOrgsOutcome> {
  try {
    const res = await fetch(ORGS_URL, { method: 'GET', credentials: 'include', headers: { traceparent: getTraceParent() }, signal })
    if (res.status === 401) return { kind: 'sessionExpired' }
    if (res.status !== 200) return { kind: 'error' }
    const json: unknown = await res.json().catch(() => null)
    const items = (json as { items?: unknown } | null)?.items
    if (!Array.isArray(items)) return { kind: 'error' }
    return { kind: 'ok', orgs: items.map(readCreated).filter((o): o is CreatedOrg => o !== null) }
  } catch {
    return { kind: 'error' }
  }
}
