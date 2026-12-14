import i18n from '../../core/i18n/init'
import { API_BASE } from '../../core/config/apiBase'
import { parseProblem } from '../../core/api/errorMap'
import { formatDate } from '../../core/i18n/format'
import { getTraceParent } from '../../core/traceparent'

/**
 * US-027-01 (F-COL-003, TA-4.2 #30): the owner's submissions of one collection, cursor-paged, newest first.
 * A 404 (not yours, unknown, or the feature gate off) maps to notFound — "absent, never disabled".
 */

export type EntryStatus = 'received' | 'accepted' | 'declined' | 'done'

export interface CollectionEntryDto {
  id: string
  senderName: string | null
  senderEmail: string | null
  fileCount: number
  sizeBytes: number
  status: EntryStatus
  submittedAt: string
  /** US-028-02 (FR-028-2): submitted after the due date; computed by the server. Missing = false. */
  late?: boolean
}

export interface CollectionHeaderDto {
  id: string
  title: string
  linkId: string
  status: 'open' | 'pastDue' | 'closed'
  /** US-068-02: when the collection was created, the strip's "Opened" date. Optional: an older API does not send it. */
  createdAt?: string
  dueAt: string | null
  /** US-028-01: due + the D-29 grace, computed by the server; null without a due date. */
  graceEndsAt?: string | null
  /** US-028-03: when the collection was closed; null while it is not. */
  closedAt?: string | null
}

export type EntriesOutcome =
  | { kind: 'found'; collection: CollectionHeaderDto; total: number; receivedCount: number | null; items: CollectionEntryDto[]; nextCursor: string | null }
  | { kind: 'notFound' }
  | { kind: 'error'; correlationId?: string }

export type FoundEntries = Extract<EntriesOutcome, { kind: 'found' }>

/** US-027-04: the dashboard filter; `status` '' means every status, `q` '' means no search. */
export type EntryStatusFilter = EntryStatus | ''

export interface EntriesFilter {
  q: string
  status: EntryStatusFilter
}

export const NO_FILTER: EntriesFilter = { q: '', status: '' }

/** Page URL; the limit is never sent (the server default of 25 applies, TA-4.1.4). US-027-04: q and status are sent only when set. */
export function entriesUrl(id: string, cursor: string | null, filter: EntriesFilter = NO_FILTER): string {
  const base = `${API_BASE}/collections/${id}/entries`
  const params = new URLSearchParams()
  if (filter.q !== '') params.set('q', filter.q)
  if (filter.status !== '') params.set('status', filter.status)
  if (cursor) params.set('cursor', cursor)
  const query = params.toString()
  return query === '' ? base : `${base}?${query}`
}

export async function fetchCollectionEntries(id: string, cursor: string | null, filter: EntriesFilter = NO_FILTER): Promise<EntriesOutcome> {
  try {
    const res = await fetch(entriesUrl(id, cursor, filter), { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.ok) {
      const dto = (await res.json()) as { collection: CollectionHeaderDto; total: number; receivedCount?: number; items?: CollectionEntryDto[]; nextCursor?: string | null }
      return { kind: 'found', collection: dto.collection, total: dto.total, receivedCount: dto.receivedCount ?? null, items: dto.items ?? [], nextCursor: dto.nextCursor ?? null }
    }
    if (res.status === 404) return { kind: 'notFound' }
    const problem = parseProblem(await res.json().catch(() => null))
    return { kind: 'error', correlationId: problem?.correlationId }
  } catch {
    return { kind: 'error' }
  }
}

export type ChipTone = 'gray' | 'blue' | 'amber' | 'green'

/** Status chip: always text plus colour (F-TRF-016). An unknown status shows its raw text in gray. */
export function entryStatusChip(status: string): { text: string; tone: ChipTone } {
  switch (status) {
    case 'received': return { text: i18n.t('collect.dashboard.statusReceived'), tone: 'gray' }
    case 'accepted': return { text: i18n.t('collect.dashboard.statusAccepted'), tone: 'blue' }
    case 'declined': return { text: i18n.t('collect.dashboard.statusDeclined'), tone: 'amber' }
    case 'done': return { text: i18n.t('collect.dashboard.statusDone'), tone: 'green' }
    default: return { text: status, tone: 'gray' }
  }
}

/** US-028-01: the collection's own status chip — text plus colour (F-TRF-016); an unknown status shows its raw text in gray. US-028-03: a closed one shows its date when known. */
export function collectionStatusChip(status: string, closedAt?: string | null): { text: string; tone: ChipTone } {
  switch (status) {
    case 'open': return { text: i18n.t('collect.dashboard.statusOpen'), tone: 'green' }
    case 'pastDue': return { text: i18n.t('collect.dashboard.statusPastDue'), tone: 'amber' }
    case 'closed': return { text: closedAt ? i18n.t('collect.dashboard.closedOn', { date: formatDate(closedAt) }) : i18n.t('collect.dashboard.closed'), tone: 'gray' }
    default: return { text: status, tone: 'gray' }
  }
}

/** US-027-03 (F-COL-003): the three owner actions; `received` is never an owner action. */
export type EntryAction = 'accepted' | 'declined' | 'done'

/**
 * US-068-02 (AC-068-2.1): the answers a row offers, the next one first. The server allows more (EntryStatusRules: every change until
 * Done). An accepted row can still be declined and a declined one accepted (EC-027-3). Done and unknown statuses offer none.
 */
export function entryActions(status: string): EntryAction[] {
  switch (status) {
    case 'received': return ['accepted', 'declined']
    case 'accepted': return ['done', 'declined']
    case 'declined': return ['accepted']
    default: return []
  }
}

/** TA-4.2 #31 URL. */
export function entryStatusUrl(id: string, entryId: string): string {
  return `${API_BASE}/collections/${id}/entries/${entryId}`
}

export type SetStatusOutcome = { kind: 'ok'; status: EntryStatus } | { kind: 'error' }

/** PATCH the entry status. The server is authoritative: any non-200 or a network failure is an error (the caller resyncs). */
export async function setEntryStatus(id: string, entryId: string, action: EntryAction): Promise<SetStatusOutcome> {
  try {
    const res = await fetch(entryStatusUrl(id, entryId), {
      method: 'PATCH',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify({ status: action }),
    })
    if (res.status !== 200) return { kind: 'error' }
    const dto = (await res.json()) as { status: EntryStatus }
    return { kind: 'ok', status: dto.status }
  } catch {
    return { kind: 'error' }
  }
}

/** US-028-03 (FR-028-4): the collection state the server answers after a re-open. */
export interface ReopenedState { status: CollectionHeaderDto['status']; dueAt: string | null; graceEndsAt: string | null }

export type ReopenOutcome = { kind: 'ok'; state: ReopenedState } | { kind: 'invalidDue' } | { kind: 'error' }

/** TA-4.2 #32. `dueAt` null = re-open without a due date (the server drops the old one). 400 = the date was refused. */
export async function reopenCollection(id: string, dueAt: string | null): Promise<ReopenOutcome> {
  try {
    const res = await fetch(`${API_BASE}/collections/${id}/reopen`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      body: JSON.stringify(dueAt === null ? {} : { dueAt }),
    })
    if (res.status === 400) return { kind: 'invalidDue' }
    if (res.status !== 200) return { kind: 'error' }
    const dto = (await res.json()) as ReopenedState
    return { kind: 'ok', state: { status: dto.status, dueAt: dto.dueAt, graceEndsAt: dto.graceEndsAt } }
  } catch {
    return { kind: 'error' }
  }
}
