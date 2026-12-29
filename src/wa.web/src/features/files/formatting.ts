/**
 * T-009-05 (FR-009-1/2/4/5, AC-009-3 client half, EC-009-4): pure display helpers for the
 * My Files rows. NO React here — unit-tested by formatting.test.ts (row 5 of the plan).
 * Every function is total (never throws) so a bad wire row can't crash the list.
 */

import { formatDate } from '../../core/i18n/format'
import i18n from '../../core/i18n/init'

// T-009-01/T-009-02 wire (TA-4.2#14), verified against src/wa.api/Program.cs MapGet("/api/v1/transfers"):
// anonymous return serializes these camelCase fields (System.Text.Json default) — mirror them exactly.
// US-043-04 wire: endpoint 14 row workspace and the admin's filter.
export interface WorkspaceTagDto { id: string; name: string; archived: boolean }

export interface MyTransferRowDto {
  id: string              // Guid in 'n' form (no dashes, 32 hex chars)
  name: string            // the transfer's display name (truncated in the row via CSS + title attr)
  fileCount: number       // int
  totalBytes: number      // long
  status: number          // byte 0..5 as a JSON number
  expiresAtUtc: string    // ISO DateTime string
  downloadsCount: number  // int
  maxDownloads: number    // int
  recipientCount: number  // int; 0 = link-only transfer (EC-009-4)
  workspace?: WorkspaceTagDto | null  // US-043-04: the workspace the transfer was sent from (null = personal send)
  linkId: string          // T-009-06 (FR-009-3): 8-char Crockford — Copy/View build {origin}/t/{linkId} client-side (no round-trip)
}

export interface ListTransfersResponse {
  items: MyTransferRowDto[]
  nextCursor: string | null   // opaque cursor (null = last page, TA-4.1.4)
  workspaceFilter?: { selected: string; options: WorkspaceTagDto[] } | null   // US-043-04: org admins only
}

// T-009-02 canonical status filter wire values — the client forwards these to ?status= unchanged;
// the server resolves them (Program.cs ResolveStatusFilter). Never re-filter rows client-side.
export type StatusFilter = 'all' | 'active' | 'expired'

// T-009-02 canonical byte map (verified: Program.cs ResolveStatusFilter — active={1}, expired={2,3}):
//   5 → "Scheduled" / amber (F-PRF-002; the server's "active" filter includes 5 too); 1 → "Active" / green; 3 → "Download limit reached" / amber (US-009-01 edge copy); 2 → "Expired" / gray.
// Unknown byte → defensive gray text, never a throw (a future status can't crash the list).
export function statusChip(status: number): { text: string; tone: 'green' | 'amber' | 'gray' } {
  switch (status) {
    case 1: return { text: i18n.t('files.status.active'), tone: 'green' }
    case 5: return { text: i18n.t('files.status.scheduled'), tone: 'amber' }
    case 3: return { text: i18n.t('files.status.limitReached'), tone: 'amber' }
    case 2: return { text: i18n.t('files.status.expired'), tone: 'gray' }
    default: return { text: String(status), tone: 'gray' }
  }
}

/**
 * Locale month-day-year short date via the shared Intl helper (T-014-03 / FR-014-4) — so the
 * "Expired {date}" copy is deterministic in tests. Total: an unparseable/empty ISO string falls
 * back to a stable string, no throw. Explicit { month: 'short' } keeps the abbreviated form the
 * original en-US call produced (the shared default is 2-digit month for d.M.y locales).
 */
export function formatShortDate(iso: string): string {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return i18n.t('files.status.expired')
  return formatDate(iso, { month: 'short' })
}

/**
 * AC-009-3 client half: the row countdown ticks purely from expiresAtUtc — no per-second server calls.
 *   - remaining <= 0 (including exactly now) → { kind: 'expired', text: "Expired {date}" }
 *   - else → { kind: 'countdown', text: largest whole unit only, e.g. "expires in 2 days", "1h 4m" }.
 */
export function formatRemaining(
  expiresAtUtcIso: string,
  nowMs: number,
): { kind: 'countdown'; text: string } | { kind: 'expired'; text: string } {
  const d = new Date(expiresAtUtcIso)
  if (Number.isNaN(d.getTime())) return { kind: 'expired', text: i18n.t('files.status.expired') }

  const remaining = d.getTime() - nowMs
  if (remaining <= 0) return { kind: 'expired', text: i18n.t('files.expired.label', { date: formatShortDate(expiresAtUtcIso) }) }

  const sec = Math.floor(remaining / 1000)
  const days = Math.floor(sec / 86400)
  const hours = Math.floor((sec % 86400) / 3600)
  const minutes = Math.floor((sec % 3600) / 60)
  const seconds = sec % 60

  if (days >= 1) return { kind: 'countdown', text: days === 1 ? i18n.t('files.countdown.dayOne') : i18n.t('files.countdown.daysMany', { count: days }) }
  if (hours >= 1) return { kind: 'countdown', text: i18n.t('files.countdown.hoursMinutes', { hours, minutes }) }
  if (minutes >= 1) return { kind: 'countdown', text: i18n.t('files.countdown.minutesSeconds', { minutes, seconds }) }
  return { kind: 'countdown', text: i18n.t('files.countdown.secondsOnly', { seconds }) }
}

// EC-009-4: a link-only transfer (no named recipients) shows "Link only"; otherwise "Sent to N people" (T-065-01-01).
export function recipientLabel(count: number): string {
  if (count === 0) return i18n.t('files.recipient.linkOnly')
  return i18n.t('files.row.sentTo', { count })
}

// FR-009-1 row meta (T-065-01-01): "87 of 100 downloads"; MaxDownloads <= 0 means unlimited → "4 downloads".
export function downloadsLabel(count: number, max: number): string {
  if (max > 0) return i18n.t('files.row.downloadsOf', { used: count, max })
  return i18n.t('files.row.downloads', { count })
}

/** Row actions that depend on the transfer's state, in display order (T-065-01-01, AC-065-1.2). */
export type RowAction = 'copy' | 'view' | 'resend'

/** AC-065-1.2 / EC-065-1.1 / EC-065-1.2: closed links lead with Send again, live links with Copy link; drafts have no link, deleted transfers no Send again. */
export function rowActions(status: number): RowAction[] {
  const order: RowAction[] = status === 2 || status === 3 ? ['resend', 'copy', 'view'] : ['copy', 'view', 'resend']
  return order.filter((a) => (a === 'resend' ? status !== 4 : status !== 0))
}

/** D3: true while the transfer is still open but closes within 24 hours — the row then also shows the h/m countdown. */
export function isUnderOneDay(expiresAtUtcIso: string, nowMs: number): boolean {
  const remaining = new Date(expiresAtUtcIso).getTime() - nowMs
  return remaining > 0 && remaining < 86_400_000
}
