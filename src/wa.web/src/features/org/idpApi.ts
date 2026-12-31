import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'
import { readScim } from './scimApi'
import type { ScimState } from './scimApi'

/** T-038-01: provider code of Microsoft Entra ID (OIDC) in the idp routes (IdpProvider.EntraOidc). */
export const ENTRA_PROVIDER = 0

/** One saved identity-provider connection. No secret exists: the OIDC flow is a public client with PKCE. */
export interface IdpConfig {
  provider: number
  tenantId: string
  clientId: string
  enforced: boolean
  /** US-038-05: the group a member must belong to for SSO; null when the whole tenant may sign in. */
  requiredGroup: string | null
  createdAt: string
}

/** The fields the server can reject on save (Problem+JSON VALIDATION, errors[].field). */
export type IdpField = 'tenantId' | 'clientId' | 'provider' | 'enforced' | 'requiredGroup'

type Failure = { kind: 'forbidden' } | { kind: 'notFound' } | { kind: 'sessionExpired' } | { kind: 'failed' }

/** `unlinkedMembers` (US-038-04): active members who have not signed in with the organization account yet; 0 when the server omits it. */
export type LoadIdpOutcome = { kind: 'ok'; entra: IdpConfig | null; redirectUri: string; unlinkedMembers: number; scim: ScimState | null } | Failure
export type SaveIdpOutcome = { kind: 'ok'; config: IdpConfig } | { kind: 'validation'; field: IdpField | null } | Failure
export type RemoveIdpOutcome = { kind: 'ok' } | Failure

const str = (v: unknown): string | null => (typeof v === 'string' ? v : null)

/** Reads one config item of the server body; null when the shape is wrong. */
export function readIdpConfig(raw: unknown): IdpConfig | null {
  if (typeof raw !== 'object' || raw === null) return null
  const o = raw as Record<string, unknown>
  const tenantId = str(o.tenantId), clientId = str(o.clientId), createdAt = str(o.createdAt)
  if (typeof o.provider !== 'number' || tenantId === null || clientId === null || createdAt === null || typeof o.enforced !== 'boolean') return null
  return { provider: o.provider, tenantId, clientId, enforced: o.enforced, requiredGroup: str(o.requiredGroup), createdAt }
}

function failure(status: number): Failure {
  if (status === 401) return { kind: 'sessionExpired' }
  if (status === 403) return { kind: 'forbidden' }
  if (status === 404) return { kind: 'notFound' }
  return { kind: 'failed' }
}

const url = (orgId: string, suffix = ''): string => `${API_BASE}/orgs/${encodeURIComponent(orgId)}/idp${suffix}`

/** GET /orgs/{orgId}/idp (TA-4.2 #73): the Entra connection (or null) and the redirect URI to register. Never throws. */
export async function loadIdp(orgId: string): Promise<LoadIdpOutcome> {
  try {
    const res = await fetch(url(orgId), { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status !== 200) return failure(res.status)
    const body = (await res.json().catch(() => null)) as { items?: unknown; redirectUri?: unknown; unlinkedMembers?: unknown; scim?: unknown } | null
    const redirectUri = str(body?.redirectUri)
    if (body === null || !Array.isArray(body.items) || redirectUri === null) return { kind: 'failed' }
    const entra = body.items.map(readIdpConfig).find((c) => c !== null && c.provider === ENTRA_PROVIDER) ?? null
    const unlinkedMembers = typeof body.unlinkedMembers === 'number' ? body.unlinkedMembers : 0
    return { kind: 'ok', entra, redirectUri, unlinkedMembers, scim: readScim(body.scim) }
  } catch {
    return { kind: 'failed' }
  }
}

/** POST /orgs/{orgId}/idp/0 (TA-4.2 #46): connect or update Entra ID. Never throws. */
export async function saveIdp(orgId: string, tenantId: string, clientId: string): Promise<SaveIdpOutcome> {
  return postIdp(orgId, { tenantId, clientId })
}

/** POST /orgs/{orgId}/idp/0 with `{ enforced }` only (US-038-04, FR-038-5): turn "Require organization sign-in" on or off. Never throws. */
export async function setIdpEnforced(orgId: string, enforced: boolean): Promise<SaveIdpOutcome> {
  return postIdp(orgId, { enforced })
}

/** POST /orgs/{orgId}/idp/0 with `{ requiredGroup }` only (US-038-05, FR-038-4): restrict SSO to one group; an empty string clears it. Never throws. */
export async function setIdpRequiredGroup(orgId: string, group: string): Promise<SaveIdpOutcome> {
  return postIdp(orgId, { requiredGroup: group })
}

async function postIdp(orgId: string, payload: Record<string, unknown>): Promise<SaveIdpOutcome> {
  try {
    const res = await fetch(url(orgId, `/${ENTRA_PROVIDER}`), {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify(payload),
    })
    if (res.status === 200) {
      const config = readIdpConfig(await res.json().catch(() => null))
      return config === null ? { kind: 'failed' } : { kind: 'ok', config }
    }
    if (res.status === 400) {
      const body = (await res.json().catch(() => null)) as { errors?: { field?: unknown }[] } | null
      const field = body?.errors?.[0]?.field
      return { kind: 'validation', field: field === 'tenantId' || field === 'clientId' || field === 'provider' || field === 'enforced' || field === 'requiredGroup' ? field : null }
    }
    return failure(res.status)
  } catch {
    return { kind: 'failed' }
  }
}

/** DELETE /orgs/{orgId}/idp/0: remove the Entra connection. Never throws. */
export async function removeIdp(orgId: string): Promise<RemoveIdpOutcome> {
  try {
    const res = await fetch(url(orgId, `/${ENTRA_PROVIDER}`), { method: 'DELETE', credentials: 'include', headers: { traceparent: getTraceParent() } })
    return res.status === 204 ? { kind: 'ok' } : failure(res.status)
  } catch {
    return { kind: 'failed' }
  }
}
