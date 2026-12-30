import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'
import { readOverrides } from './workspaceLimits'
import type { LimitsOverrides } from './workspaceLimits'

/** TA-4.2 #67: the longest workspace name (wa.domain/Workspace.cs NameMaxLength); the server stays the authority. */
export const WORKSPACE_NAME_MAX = 80

/** Workspace.GeneralName (wa.domain): the fallback workspace; its name never changes (EC-043-6). */
export const GENERAL_WORKSPACE_NAME = 'General'

/** One workspace row of GET /orgs/{orgId}/workspaces (TA-4.2 #68, the WorkspaceBody shape). */
export interface WorkspaceRow {
  id: string
  name: string
  plan: string
  status: string
  memberCount: number
  storageBytes: number
  activeTransfers: number
  /** null = not computed. */
  storageAllowedBytes: number | null
  /** null = unlimited. */
  activeTransfersAllowed: number | null
  sentBytes30d: number
  sentCount30d: number
  /** T-043-02-04: present override keys only; {} when every limit is inherited. */
  limitsOverrides: LimitsOverrides
}

type Failure = { kind: 'forbidden' } | { kind: 'sessionExpired' } | { kind: 'error' }

export type ListWorkspacesOutcome = { kind: 'list'; items: WorkspaceRow[] } | Failure

export type CreateWorkspaceOutcome =
  | { kind: 'created'; workspace: WorkspaceRow }
  | { kind: 'nameTaken'; existingName: string }
  | { kind: 'invalid' }
  | Failure

export type UpdateWorkspaceOutcome = { kind: 'saved' } | { kind: 'invalid' } | Failure

export type ArchiveWorkspaceOutcome = { kind: 'archived' } | { kind: 'invalid' } | Failure

export type MoveMemberOutcome = { kind: 'moved'; workspaceId: string; workspaceName: string } | { kind: 'archived' } | { kind: 'notFound' } | Failure

function listUrl(orgId: string): string {
  return `${API_BASE}/orgs/${encodeURIComponent(orgId)}/workspaces`
}

function workspaceUrl(orgId: string, wsId: string): string {
  return `${listUrl(orgId)}/${encodeURIComponent(wsId)}`
}

const isCount = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v)
const isCountOrNull = (v: unknown): v is number | null => v === null || isCount(v)

/** Strict reader: any malformed member makes the whole row null. */
function readRow(json: unknown): WorkspaceRow | null {
  if (typeof json !== 'object' || json === null) return null
  const o = json as Record<string, unknown>
  if (typeof o.id !== 'string' || typeof o.name !== 'string' || typeof o.plan !== 'string') return null
  if (!isCount(o.memberCount) || !isCount(o.storageBytes) || !isCount(o.activeTransfers) || !isCount(o.sentBytes30d) || !isCount(o.sentCount30d)) return null
  if (!isCountOrNull(o.storageAllowedBytes) || !isCountOrNull(o.activeTransfersAllowed)) return null
  const limitsOverrides = readOverrides(o.limitsOverrides)
  if (limitsOverrides === null) return null
  return {
    id: o.id,
    name: o.name,
    plan: o.plan,
    status: typeof o.status === 'string' ? o.status : '',
    memberCount: o.memberCount,
    storageBytes: o.storageBytes,
    activeTransfers: o.activeTransfers,
    storageAllowedBytes: o.storageAllowedBytes,
    activeTransfersAllowed: o.activeTransfersAllowed,
    sentBytes30d: o.sentBytes30d,
    sentCount30d: o.sentCount30d,
    limitsOverrides,
  }
}

function failure(status: number): Failure {
  if (status === 401) return { kind: 'sessionExpired' }
  if (status === 403 || status === 404) return { kind: 'forbidden' }
  return { kind: 'error' }
}

/** T-043-01-02: GET /orgs/{orgId}/workspaces (OrgAdmin only). A rejection is never thrown. */
export async function fetchWorkspaces(orgId: string): Promise<ListWorkspacesOutcome> {
  try {
    const res = await fetch(listUrl(orgId), { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status !== 200) return failure(res.status)
    const json: unknown = await res.json().catch(() => null)
    const raw = typeof json === 'object' && json !== null ? (json as { items?: unknown }).items : null
    if (!Array.isArray(raw)) return { kind: 'error' }
    const items: WorkspaceRow[] = []
    for (const r of raw) {
      const row = readRow(r)
      if (row === null) return { kind: 'error' }
      items.push(row)
    }
    return { kind: 'list', items }
  } catch {
    return { kind: 'error' }
  }
}

/** T-043-01-02: POST /orgs/{orgId}/workspaces with { name } only (the workspace runs on the organization's plan). */
export async function createWorkspace(orgId: string, name: string): Promise<CreateWorkspaceOutcome> {
  try {
    const res = await fetch(listUrl(orgId), {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ name }),
    })
    const json: unknown = await res.json().catch(() => null)
    if (res.status === 201) {
      const workspace = readRow(json)
      return workspace === null ? { kind: 'error' } : { kind: 'created', workspace }
    }
    if (res.status === 409) {
      const errors = typeof json === 'object' && json !== null ? (json as { errors?: unknown }).errors : null
      const first = Array.isArray(errors) ? (errors[0] as { message?: unknown } | undefined) : undefined
      return { kind: 'nameTaken', existingName: typeof first?.message === 'string' ? first.message : name }
    }
    if (res.status === 400) return { kind: 'invalid' }
    return failure(res.status)
  } catch {
    return { kind: 'error' }
  }
}

/** T-043-02-04: PATCH /orgs/{orgId}/workspaces/{wsId} with the plan and the full override set ({} clears). Never throws. */
export async function updateWorkspace(orgId: string, wsId: string, body: { plan: string; limitsOverrides: LimitsOverrides }): Promise<UpdateWorkspaceOutcome> {
  try {
    const res = await fetch(workspaceUrl(orgId, wsId), {
      method: 'PATCH',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify(body),
    })
    if (res.status === 200) return { kind: 'saved' }
    if (res.status === 400) return { kind: 'invalid' }
    return failure(res.status)
  } catch {
    return { kind: 'error' }
  }
}

/** T-043-02-04: POST /orgs/{orgId}/workspaces/{wsId}/archive (no body). Never throws. */
export async function archiveWorkspace(orgId: string, wsId: string): Promise<ArchiveWorkspaceOutcome> {
  try {
    const res = await fetch(`${workspaceUrl(orgId, wsId)}/archive`, {
      method: 'POST',
      credentials: 'include',
      headers: { traceparent: getTraceParent() },
    })
    if (res.status === 200) return { kind: 'archived' }
    if (res.status === 400) return { kind: 'invalid' }
    return failure(res.status)
  } catch {
    return { kind: 'error' }
  }
}

/** T-043-01-03: PATCH /orgs/{orgId}/workspaces/{wsId}/members/{userId} (TA-4.2 #71, no body). 400 = workspace archived. Never throws. */
export async function moveMemberToWorkspace(orgId: string, wsId: string, userId: string): Promise<MoveMemberOutcome> {
  try {
    const res = await fetch(`${workspaceUrl(orgId, wsId)}/members/${encodeURIComponent(userId)}`, {
      method: 'PATCH',
      credentials: 'include',
      headers: { traceparent: getTraceParent() },
    })
    if (res.status === 200) {
      const json: unknown = await res.json().catch(() => null)
      const o = typeof json === 'object' && json !== null ? (json as Record<string, unknown>) : null
      return o !== null && typeof o.workspaceId === 'string' && typeof o.workspaceName === 'string'
        ? { kind: 'moved', workspaceId: o.workspaceId, workspaceName: o.workspaceName }
        : { kind: 'error' }
    }
    if (res.status === 400) return { kind: 'archived' }
    if (res.status === 404) return { kind: 'notFound' }
    return failure(res.status)
  } catch {
    return { kind: 'error' }
  }
}
