import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'
import { readCreated } from './orgApi'
import type { CreatedOrg } from './orgApi'

export type RenameOrgOutcome =
  | { kind: 'saved'; org: CreatedOrg }
  | { kind: 'invalid' }
  | { kind: 'forbidden' }
  | { kind: 'notFound' }
  | { kind: 'sessionExpired' }
  | { kind: 'error' }

/** T-040-01-04: PATCH /orgs/{orgId} (TA-4.2 #58) with { name } only; a region is never sent (FR-041-3). Never throws. */
export async function renameOrganization(orgId: string, name: string): Promise<RenameOrgOutcome> {
  try {
    const res = await fetch(`${API_BASE}/orgs/${encodeURIComponent(orgId)}`, {
      method: 'PATCH',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ name }),
    })
    if (res.status === 200) {
      const org = readCreated(await res.json().catch(() => null))
      return org === null ? { kind: 'error' } : { kind: 'saved', org }
    }
    if (res.status === 400) return { kind: 'invalid' }
    if (res.status === 401) return { kind: 'sessionExpired' }
    if (res.status === 403) return { kind: 'forbidden' }
    if (res.status === 404) return { kind: 'notFound' }
    return { kind: 'error' }
  } catch {
    return { kind: 'error' }
  }
}
