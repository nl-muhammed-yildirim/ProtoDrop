import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'

/** The org plan of the sending workspace, as the server enforces it (GET /auth/me workspace.limits). */
export interface WorkspacePlan {
  planCode: string
  maxTransferSize: number
  maxSingleFile: number
  retentionDays: number
  maxEmails: number
  storageQuota: number
  /** null = unlimited. */
  activeTransfersMax: number | null
}

/** The workspace a signed-in org member sends from; `plan` is null when the server sent no plan facts. */
export interface SendingWorkspace {
  id: string
  name: string
  plan: WorkspacePlan | null
}

const isPositive = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v) && v > 0

function readPlan(ws: { planCode?: unknown; limits?: unknown }): WorkspacePlan | null {
  if (typeof ws.planCode !== 'string' || typeof ws.limits !== 'object' || ws.limits === null) return null
  const l = ws.limits as Record<string, unknown>
  const active = l.activeTransfersMax
  if (!isPositive(l.maxTransferSize) || !isPositive(l.maxSingleFile) || !isPositive(l.retentionDays) || !isPositive(l.maxEmails) || !isPositive(l.storageQuota)) return null
  if (active !== null && typeof active !== 'number') return null
  return {
    planCode: ws.planCode,
    maxTransferSize: l.maxTransferSize,
    maxSingleFile: l.maxSingleFile,
    retentionDays: l.retentionDays,
    maxEmails: l.maxEmails,
    storageQuota: l.storageQuota,
    activeTransfersMax: active,
  }
}

/**
 * T-040-04-02 (US-040-04): reads the additive `workspace` key of the GET /auth/me body (present only for an org member).
 * A body for another user, or a key without id and name, is null. The server stays the authority.
 */
export function readSendingWorkspace(body: unknown, userId: string): SendingWorkspace | null {
  if (typeof body !== 'object' || body === null) return null
  const me = body as { userId?: unknown; workspace?: unknown }
  if (me.userId !== userId) return null
  if (typeof me.workspace !== 'object' || me.workspace === null) return null
  const ws = me.workspace as { id?: unknown; name?: unknown; planCode?: unknown; limits?: unknown }
  if (typeof ws.id !== 'string' || typeof ws.name !== 'string' || ws.name === '') return null
  return { id: ws.id, name: ws.name, plan: readPlan(ws) }
}

/** Loads the sending workspace of `userId`; any failure is null and never blocks. A hit registers the lazy strings first. */
export async function loadSendingWorkspace(userId: string): Promise<SendingWorkspace | null> {
  try {
    const res = await fetch(`${API_BASE}/auth/me`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (!res.ok) return null
    const found = readSendingWorkspace(await res.json(), userId)
    if (found !== null) await import('./workspaceStrings')
    return found
  } catch {
    return null
  }
}
