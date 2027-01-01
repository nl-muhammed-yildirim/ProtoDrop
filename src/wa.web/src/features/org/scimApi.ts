import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'

/** US-039-03 (TA-4.2 #73 `scim` object): the provisioning state the Security page shows. No secret or hash ever arrives here. */
export interface ScimState {
  active: boolean
  /** When the previous secret stops working; null when no old secret is live. */
  previousExpiresAt: string | null
  baseUrl: string
  lastSyncAt: string | null
  lastRejectedAt: string | null
  /** True when the secret is active and the last sync is older than 7 days (computed by the server). */
  stale: boolean
  /** Accounts the identity provider created and keeps (active SCIM users with an account); 0 when the server sends none. */
  provisionedUsers: number
}

type Failure = { kind: 'forbidden' } | { kind: 'notFound' } | { kind: 'sessionExpired' } | { kind: 'failed' }
export type RotateScimOutcome = { kind: 'ok'; secret: string } | Failure
export type RevokeScimOutcome = { kind: 'ok' } | Failure

const str = (v: unknown): string | null => (typeof v === 'string' ? v : null)

/** Reads the `scim` object of the #73 body; null when it is absent or has the wrong shape. */
export function readScim(raw: unknown): ScimState | null {
  if (typeof raw !== 'object' || raw === null) return null
  const o = raw as Record<string, unknown>
  const baseUrl = str(o.baseUrl)
  if (typeof o.active !== 'boolean' || baseUrl === null) return null
  return {
    active: o.active,
    previousExpiresAt: str(o.previousExpiresAt),
    baseUrl,
    lastSyncAt: str(o.lastSyncAt),
    lastRejectedAt: str(o.lastRejectedAt),
    stale: o.stale === true,
    provisionedUsers: typeof o.provisionedUsers === 'number' && Number.isInteger(o.provisionedUsers) && o.provisionedUsers > 0 ? o.provisionedUsers : 0,
  }
}

function failure(status: number): Failure {
  if (status === 401) return { kind: 'sessionExpired' }
  if (status === 403) return { kind: 'forbidden' }
  if (status === 404) return { kind: 'notFound' }
  return { kind: 'failed' }
}

const url = (orgId: string, query = ''): string => `${API_BASE}/orgs/${encodeURIComponent(orgId)}/scim/secret${query}`

/** POST /orgs/{orgId}/scim/secret (TA-4.2 #49): generate or rotate. The plain secret is in the answer once. Never throws. */
export async function rotateScimSecret(orgId: string): Promise<RotateScimOutcome> {
  try {
    const res = await fetch(url(orgId), { method: 'POST', credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status !== 200) return failure(res.status)
    const body = (await res.json().catch(() => null)) as { secret?: unknown } | null
    const secret = str(body?.secret)
    return secret === null ? { kind: 'failed' } : { kind: 'ok', secret }
  } catch {
    return { kind: 'failed' }
  }
}

/** DELETE /orgs/{orgId}/scim/secret[?scope=previous] (TA-4.2 #49): turn provisioning off, or revoke only the old secret. Never throws. */
export async function revokeScimSecret(orgId: string, previousOnly: boolean): Promise<RevokeScimOutcome> {
  try {
    const res = await fetch(url(orgId, previousOnly ? '?scope=previous' : ''), { method: 'DELETE', credentials: 'include', headers: { traceparent: getTraceParent() } })
    return res.status === 204 ? { kind: 'ok' } : failure(res.status)
  } catch {
    return { kind: 'failed' }
  }
}
