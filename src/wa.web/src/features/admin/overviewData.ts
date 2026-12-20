/**
 * T-011-10 (FR-011-2/6): endpoint 20 types + pure display helpers for the admin Overview screen.
 * NO React here — unit-tested by overviewData.test.ts. Every function is total (never throws) so a
 * bad wire row can't crash the screen. Do NOT import across features — admin owns its own helpers.
 */

import { formatDate, formatTime } from '../../core/i18n/format'
import i18n from '../../core/i18n/init'

// T-011-03 wire shape (TA-4.2#20), verified against src/wa.api/Program.cs L513–L521:
// GET /api/v1/admin/overview returns exactly these camelCase fields — mirror them, no more.
export interface RecentTransferRow {
  linkId: string            // 8-char Crockford
  ownerEmail: string | null // nullable — null → "—" in the table
  status: number            // byte 0..4 as a JSON number (src/wa.domain/Transfer.cs L10)
  totalBytes: number        // long
  createdAtUtc: string      // ISO DateTime string
}

export interface OverviewDto {
  activeTransfers: number
  storageBytesUsed: number
  newUsersToday: number
  emailsSent7d: number
  emailsFailed7d: number
  // T-013-05 (AC-013-3): email health surface — pending/failed totals + last successful delivery + broker DLQ count.
  emailPendingCount: number
  emailFailedTotal: number
  lastSuccessfulDeliveryAge: string | null // nullable — null when nothing was ever delivered
  dlqCount: number
  snapshotAtUtc: string     // ISO DateTime — the FR-011-6 staleness line states this, no client math
  recentTransfers: RecentTransferRow[]
}

// Status byte map (src/wa.domain/Transfer.cs L10): 0=Draft, 1=Active, 2=Expired, 3=DownloadLimit, 4=Deleted.
// Labels come from the admin.status.* locale keys (T-069-02-01).
// Read-only display — unknown byte → String(status), never throws (same defensive style as files/statusChip).
export function statusLabel(status: number): string {
  switch (status) {
    case 0: return i18n.t('admin.status.draft')
    case 1: return i18n.t('admin.status.active')
    case 2: return i18n.t('admin.status.expired')
    case 3: return i18n.t('admin.status.downloadLimit')
    case 4: return i18n.t('admin.status.deleted')
    case 5: return i18n.t('admin.status.scheduled')
    default: return String(status)
  }
}

// Tone for the status chip — text + color (color never the only signal; the chip carries its label).
export function statusTone(status: number): 'green' | 'amber' | 'gray' {
  switch (status) {
    case 1: return 'green'
    case 3: return 'amber'
    default: return 'gray'
  }
}

/**
 * FR-011-6: "Updated {time}" line — locale month-day-year + time via the shared Intl helpers
 * (T-014-03 / FR-014-4) so the copy is deterministic in tests. Total: unparseable ISO → stable fallback, no throw.
 */
export function formatUpdatedAt(iso: string): string {
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return 'Unknown'
  const date = formatDate(iso, { month: 'short' })
  const time = formatTime(iso)
  return `${date}, ${time}`
}

/**
 * T-013-05 (AC-013-3): "Last successful delivery" line — locale month-day-year + time (en-US) so the copy is
 * deterministic in tests. Total: null or unparseable ISO → stable fallback, no throw (same defensive style as formatUpdatedAt).
 */
export function formatLastDelivery(iso: string | null): string {
  if (!iso) return 'Never'
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return 'Unknown'
  const date = formatDate(iso, { month: 'short' })
  const time = formatTime(iso)
  return `${date}, ${time}`
}

/** T-069-01-01 (EC-069-1.1): a count from the wire, or 0 when missing / NaN / negative — never throws. */
export function safeCount(n: unknown): number {
  return typeof n === 'number' && Number.isFinite(n) && n > 0 ? n : 0
}

export type AttentionKind = 'dlq' | 'failed' | 'pending'

export interface AttentionItem {
  kind: AttentionKind
  count: number
  tone: 'bad' | 'warn'
}

/**
 * T-069-01-01 (AC-069-1.1/1.2, EC-069-1.1): Needs-attention rows from today's overview fields only —
 * DLQ and 7-day failures (bad), then waiting email (warn). Empty array = everything recent delivered.
 */
export function attentionItems(data: Pick<OverviewDto, 'dlqCount' | 'emailsFailed7d' | 'emailPendingCount'>): AttentionItem[] {
  const items: AttentionItem[] = []
  const dlq = safeCount(data.dlqCount)
  const failed = safeCount(data.emailsFailed7d)
  const pending = safeCount(data.emailPendingCount)
  if (dlq > 0) items.push({ kind: 'dlq', count: dlq, tone: 'bad' })
  if (failed > 0) items.push({ kind: 'failed', count: failed, tone: 'bad' })
  if (pending > 0) items.push({ kind: 'pending', count: pending, tone: 'warn' })
  return items
}
