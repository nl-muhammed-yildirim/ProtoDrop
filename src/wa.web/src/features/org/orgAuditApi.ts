import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'
import { auditQuery, createCsvRowCounter, fileNameFromDisposition } from './auditLog'
import type { AuditFilter } from './auditLog'

/**
 * T-040-03-02 (F-ENT-003, FR-040-3/6/7): clients for the audit routes (TA-4.2 #56 list, #57 CSV export). Same shape as
 * orgMembersApi: session cookie, traceparent, a rejection is never thrown, every status is mapped to an outcome. The client
 * never sends `limit` (the server default is the TA-4.1.4 page size). The server stays the authority.
 */

/** One audit row as the list route returns it. ipHash is a hash only (TA-9.4). */
export interface AuditRow {
  id: number
  atUtc: string
  actorId: string | null
  actorName: string | null
  actorEmail: string | null
  action: string
  entityType: string
  entityId: string | null
  ipHash: string | null
  details: string | null
}

type Failure = { kind: 'invalid' } | { kind: 'forbidden' } | { kind: 'sessionExpired' } | { kind: 'error' }

export type AuditPageOutcome = { kind: 'page'; rows: AuditRow[]; nextCursor: string | null } | Failure

export type AuditExportOutcome =
  | { kind: 'exported'; rows: number; blob: Blob; fileName: string | null }
  | { kind: 'tooLarge'; rows: number | null }
  | Failure

function obj(json: unknown): Record<string, unknown> | null {
  return typeof json === 'object' && json !== null ? (json as Record<string, unknown>) : null
}

function failure(status: number): Failure {
  if (status === 400) return { kind: 'invalid' }
  if (status === 401) return { kind: 'sessionExpired' }
  if (status === 403 || status === 404) return { kind: 'forbidden' }
  return { kind: 'error' }
}

const isStrOrNull = (v: unknown): v is string | null => v === null || typeof v === 'string'

function readRow(item: unknown): AuditRow | null {
  const o = obj(item)
  if (o === null) return null
  if (typeof o.id !== 'number' || typeof o.atUtc !== 'string' || typeof o.action !== 'string' || typeof o.entityType !== 'string') return null
  const optional = [o.actorId, o.actorName, o.actorEmail, o.entityId, o.ipHash, o.details]
  if (!optional.every(isStrOrNull)) return null
  return {
    id: o.id, atUtc: o.atUtc, actorId: o.actorId as string | null, actorName: o.actorName as string | null,
    actorEmail: o.actorEmail as string | null, action: o.action, entityType: o.entityType, entityId: o.entityId as string | null,
    ipHash: o.ipHash as string | null, details: o.details as string | null,
  }
}

function url(orgId: string, tail: string, query: string): string {
  return `${API_BASE}/orgs/${encodeURIComponent(orgId)}/audit${tail}${query === '' ? '' : `?${query}`}`
}

/** GET /orgs/{orgId}/audit: one page (newest first) for the filter, from the cursor when given. */
export async function fetchAuditPage(orgId: string, filter: AuditFilter, cursor: string | null): Promise<AuditPageOutcome> {
  try {
    const res = await fetch(url(orgId, '', auditQuery(filter, cursor)), { method: 'GET', credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status !== 200) return failure(res.status)
    const json: unknown = await res.json().catch(() => null)
    const o = obj(json)
    if (o === null || !Array.isArray(o.items) || !isStrOrNull(o.nextCursor ?? null)) return { kind: 'error' }
    const rows: AuditRow[] = []
    for (const item of o.items) {
      const row = readRow(item)
      if (row === null) return { kind: 'error' }
      rows.push(row)
    }
    return { kind: 'page', rows, nextCursor: (o.nextCursor as string | null | undefined) ?? null }
  } catch {
    return { kind: 'error' }
  }
}

function tooLargeRows(json: unknown): number | null {
  const errors = obj(json)?.errors
  if (!Array.isArray(errors)) return null
  const first = obj(errors[0])
  if (first === null || first.field !== 'rows' || typeof first.message !== 'string' || !/^\d+$/.test(first.message)) return null
  return Number(first.message)
}

/** Reads the whole body, counting CSV rows per chunk. Stream reader when there is one, else arrayBuffer. */
async function readBody(res: Response, onProgress: (rows: number) => void): Promise<{ blob: Blob; rows: number }> {
  const counter = createCsvRowCounter()
  const parts: Uint8Array[] = []
  const take = (chunk: Uint8Array): void => {
    parts.push(chunk)
    counter.push(chunk)
    onProgress(counter.rows())
  }
  if (res.body !== null && typeof res.body.getReader === 'function') {
    const reader = res.body.getReader()
    for (;;) {
      const { done, value } = await reader.read()
      if (done) break
      take(value)
    }
  } else {
    take(new Uint8Array(await res.arrayBuffer()))
  }
  return { blob: new Blob(parts as BlobPart[], { type: 'text/csv;charset=utf-8' }), rows: counter.rows() }
}

/** GET /orgs/{orgId}/audit/export.csv with the same filter (no cursor); onProgress gets the row count so far. */
export async function exportAudit(orgId: string, filter: AuditFilter, onProgress: (rows: number) => void): Promise<AuditExportOutcome> {
  try {
    const res = await fetch(url(orgId, '/export.csv', auditQuery(filter, null)), { method: 'GET', credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status === 406) {
      const json: unknown = await res.json().catch(() => null)
      if (obj(json)?.code === 'AUDIT_EXPORT_TOO_LARGE') return { kind: 'tooLarge', rows: tooLargeRows(json) }
      return { kind: 'error' }
    }
    if (res.status !== 200) return failure(res.status)
    const { blob, rows } = await readBody(res, onProgress)
    return { kind: 'exported', rows, blob, fileName: fileNameFromDisposition(res.headers.get('Content-Disposition')) }
  } catch {
    return { kind: 'error' }
  }
}
