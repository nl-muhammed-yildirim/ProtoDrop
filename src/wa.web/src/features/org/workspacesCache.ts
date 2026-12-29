import type { WorkspaceRow } from './workspacesApi'

/** Flags/Plans cache TTL, 30 s (Open-Decisions-and-Constants, TA-3.4; US-043-01 "30 s WorkspacesCache"). A cache TTL, not a Limits Registry value. */
export const WORKSPACES_CACHE_MS = 30_000

/** T-043-01-02: the last workspace list of one user + organization, in memory only (same practice as orgMemory). */
let entry: { userId: string; orgId: string; fetchedAt: number; items: WorkspaceRow[] } | null = null

/** The cached list when it belongs to this user and org and is younger than the TTL; null otherwise. */
export function cachedWorkspaces(userId: string, orgId: string, now: () => number = Date.now): WorkspaceRow[] | null {
  if (entry === null || entry.userId !== userId || entry.orgId !== orgId) return null
  return now() - entry.fetchedAt >= WORKSPACES_CACHE_MS ? null : entry.items
}

/** Stores a fresh list, replacing any older entry. */
export function rememberWorkspaces(userId: string, orgId: string, items: WorkspaceRow[], now: () => number = Date.now): void {
  entry = { userId, orgId, fetchedAt: now(), items }
}

/** Drops the entry (after a create, and in tests). */
export function forgetWorkspaces(): void {
  entry = null
}
