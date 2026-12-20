import { useEffect, useRef, useState } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import i18n from '../../core/i18n/init'
import { formatBytes } from '../../core/upload/formatBytes'
import { statusLabel, statusTone } from './overviewData'
import type { AdminTransferRowDto, RangePair, SearchParams } from './transfersData'
import { buildSearchQuery, formatCreatedAt, parseSearchResponse, toSearchParams } from './transfersData'
import { getTraceParent } from '../../core/traceparent'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'

interface AdminTransfersPageProps {
  role: 'SuperAdmin' | 'Operator'   // T-011-10 precedent — AdminShell narrows /auth/me's role and passes it down.
}

// T-011-03 (FR-011-2): fixed local port, no proxy, base from VITE_WA_API_BASE (CHORE-deploy-hardening) (AdminShell + FilesPage precedent).

// FR-011-3 status vocabulary (TA-4.2#21) — the wire words, verbatim; absent → all.
const STATUS_OPTIONS = ['all', 'draft', 'active', 'expired', 'download_limit', 'deleted'] as const

// T-069-02-01: option text per wire word (the option VALUE stays the wire word).
const STATUS_KEY: Record<(typeof STATUS_OPTIONS)[number], string> = {
  all: 'admin.transfers.statusAll',
  draft: 'admin.status.draft',
  active: 'admin.status.active',
  expired: 'admin.status.expired',
  download_limit: 'admin.status.downloadLimit',
  deleted: 'admin.status.deleted',
}

/**
 * T-011-11 (FR-011-3 / FR-011-4): admin Transfers screen at /admin/transfers — endpoint 21.
 * Filter bar: ONE q box (server OR = LinkId exact CI OR EmailRecipient LIKE %q%), status select,
 * size range (minBytes/maxBytes pair), date range (from/to pair). Pairs are only sent when BOTH are
 * filled — the server rejects an unpaired range with 400 VALIDATION. Cursor pagination at 25 rows
 * (TA-4.1.4): Next/Previous walk the opaque nextCursor; Previous is disabled on page 0.
 * FR-011-4: force-delete via the confirm modal (the shared ConfirmDialog).
 * Success = 204 NoContent OR 404 NOT_FOUND (EC-011-2: in-flight SAS may outlive the row — no client
 * special handling; render success immediately, then refetch). Operator role: both row action buttons
 * are disabled with a tooltip — NOT hidden (SuperAdmin-only force-delete via the T-011-01 gate).
 * T-069-02-01 (FR-069-2) redesign: labelled filter fields, a half-filled size/date pair shows a field error and
 * sends nothing (EC-069-2.1), the Operator reason is visible text (AC-069-2.3), the dialog names link id and size
 * (AC-069-2.2), all copy via i18n.
 */
export function AdminTransfersPage({ role }: AdminTransfersPageProps) {
  // Filter bar inputs (uncontrolled until Search is pressed — the form owns the search lifecycle).
  const [q, setQ] = useState('')
  const [status, setStatus] = useState<string>('all')
  const [minBytes, setMinBytes] = useState('')
  const [maxBytes, setMaxBytes] = useState('')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [incomplete, setIncomplete] = useState<RangePair[]>([])   // EC-069-2.1: pairs filled in only one half.

  // The committed search — the form's submit writes it; pagination reuses it via the ref.
  const paramsRef = useRef<SearchParams>({})
  const cursorsRef = useRef<(string | null)[]>([null])   // cursorsRef[i] loads page i+1; page 0 is null.
  const pageIndexRef = useRef(0)                         // current page index — force-delete refetches THIS page, not page 0.

  const [rows, setRows] = useState<AdminTransferRowDto[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [pageIndex, setPageIndex] = useState(0)
  const [hasNext, setHasNext] = useState(false)
  const [refreshTick, setRefreshTick] = useState(0)      // force-delete success → refetch the current page.

  // Force-delete ConfirmDialog state.
  const [deleteTargetId, setDeleteTargetId] = useState<string | null>(null)
  const deleteTargetIdRef = useRef<string | null>(null)   // review r1: the dialog's current target, read by a late answer (a captured id may be stale).
  const [deleteError, setDeleteError] = useState<string | null>(null)
  const [toast, setToast] = useState<string | null>(null)

  // Initial load + refetch after a successful force-delete (refreshTick). Targets the CURRENT page —
  // a SuperAdmin on page 2+ must not be bounced back to page 1 when one row disappears.
  useEffect(() => {
    void fetchPage(pageIndexRef.current)
  }, [refreshTick])

  async function fetchPage(index: number): Promise<void> {
    const cursor = cursorsRef.current[index]   // null for page 0, opaque for later pages.
    setLoading(true)
    setError(null)
    try {
      const qs = buildSearchQuery({ ...paramsRef.current, cursor: cursor ?? undefined })
      const res = await fetch(`${API_BASE}/admin/transfers?${qs}`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
      if (!res.ok) throw new Error(i18n.t('admin.transfers.loadError'))
      const data = parseSearchResponse((await res.json()) as { items?: unknown[]; nextCursor?: string | null })
      // TA-4.1.4: the returned nextCursor becomes the cursor for the NEXT page past this one.
      cursorsRef.current[index + 1] = data.nextCursor
      setRows(data.rows)
      setPageIndex(index)
      pageIndexRef.current = index   // keep the ref in sync so force-delete's refetch hits THIS page.
      setHasNext(data.nextCursor !== null)   // Next enabled only when the current page still has a next.
    } catch {
      setError(i18n.t('admin.transfers.loadError'))
    } finally {
      setLoading(false)
    }
  }

  function onSearchSubmit(e: React.FormEvent<HTMLFormElement>): void {
    e.preventDefault()   // no navigation — the screen owns its own fetch lifecycle.
    const result = toSearchParams({ q, status, minBytes, maxBytes, from, to })
    setIncomplete(result.incomplete)
    if (result.incomplete.length > 0) {
      // EC-069-2.1: show why the filter was not applied, focus the empty half, send nothing.
      const first = result.incomplete[0]
      const id = first === 'date' ? (from ? 'ad-tf-to' : 'ad-tf-from') : (minBytes ? 'ad-tf-max' : 'ad-tf-min')
      document.getElementById(id)?.focus()
      return
    }
    paramsRef.current = result.params
    cursorsRef.current = [null]   // a new search resets paging (FilesPage pill-change precedent).
    void fetchPage(0)
  }

  const deleteTarget = rows.find((r) => r.id === deleteTargetId)

  /**
   * FR-011-4: DELETE /api/v1/admin/transfers/{id}. Success = 204 NoContent OR 404 with a problem body
   * of code === 'NOT_FOUND' (EC-011-2: already force-deleted in another tab — no error, render success).
   * Success → role=status toast + refetch the current page (the row is gone server-side). Failure
   * (anything else) → inline role=alert error in the modal; the modal stays open.
   */
  async function confirmDelete(): Promise<void> {
    const id = deleteTargetId
    if (id === null) return
    const linkId = rows.find((r) => r.id === id)?.linkId ?? ''
    setDeleteError(null)
    try {
      const res = await fetch(`${API_BASE}/admin/transfers/${id}`, { method: 'DELETE', credentials: 'include', headers: { traceparent: getTraceParent() } })
      const parsedBody = (await res.json().catch(() => null)) as { code?: string } | null
      const ok = res.status === 204 || (res.status === 404 && parsedBody?.code === 'NOT_FOUND')
      if (!ok) throw new Error(i18n.t('admin.transfers.deleteError'))
      if (deleteTargetIdRef.current === id) {   // a late answer must not close another row's dialog
        deleteTargetIdRef.current = null
        setDeleteTargetId(null)
      }
      setToast(i18n.t('admin.transfers.deleted', { linkId }))
      setRefreshTick((t) => t + 1)   // refetch the current page — the row is gone server-side.
    } catch {
      if (deleteTargetIdRef.current === id) setDeleteError(i18n.t('admin.transfers.deleteError'))   // role=alert; modal stays open.
    }
  }

  function openDelete(row: AdminTransferRowDto): void {
    setDeleteError(null)   // a fresh open must not show the previous failure.
    deleteTargetIdRef.current = row.id
    setDeleteTargetId(row.id)
  }

  function closeDelete(): void {
    deleteTargetIdRef.current = null
    setDeleteTargetId(null)
    setDeleteError(null)
  }

  // D4 (FilesPage precedent): View opens the recipient page in a new context — /t/{linkId} is a guest route.
  function viewLink(row: AdminTransferRowDto): void {
    window.open(`${window.location.origin}/t/${row.linkId}`, '_blank', 'noopener')
  }

  const prevDisabled = pageIndex === 0
  const locked = role === 'Operator'
  const lockProps = {
    disabled: locked,
    title: locked ? i18n.t('admin.transfers.operatorReason') : undefined,
    'aria-describedby': locked ? 'ad-tf-role-note' : undefined,
  }
  const pairProps = (pair: RangePair) => ({
    'aria-invalid': incomplete.includes(pair) || undefined,
    'aria-describedby': incomplete.includes(pair) ? `ad-tf-${pair}-error` : undefined,
  })

  return (
    <div className="ad-transfers">
      <h1 id="ad-transfers-title" className="mf-h1">{i18n.t('admin.transfers.title')}</h1>

      {/* AC-069-2.3: the Operator reason is visible text, not only a tooltip (a disabled button takes no focus). */}
      {locked && <p id="ad-tf-role-note" className="ad-hint">{i18n.t('admin.transfers.operatorReason')}</p>}

      {/* FR-011-3: the five search dimensions — one q box (server OR), status, size pair, date pair. */}
      <form className="ad-filter-bar ad-search" role="search" aria-label={i18n.t('admin.transfers.searchLabel')} onSubmit={onSearchSubmit} noValidate>
        <div className="field ad-search-q">
          <label className="field-label" htmlFor="ad-tf-q">{i18n.t('admin.transfers.qLabel')}</label>
          <input id="ad-tf-q" type="text" className="input" value={q} onChange={(e) => setQ(e.target.value)} />
        </div>
        <div className="field ad-search-status">
          <label className="field-label" htmlFor="ad-tf-status">{i18n.t('admin.transfers.statusLabel')}</label>
          <select id="ad-tf-status" className="input" value={status} onChange={(e) => setStatus(e.target.value)}>
            {STATUS_OPTIONS.map((s) => (
              <option key={s} value={s}>{i18n.t(STATUS_KEY[s])}</option>
            ))}
          </select>
        </div>
        <div className="field">
          <label className="field-label" htmlFor="ad-tf-from">{i18n.t('admin.transfers.fromLabel')}</label>
          <input id="ad-tf-from" type="date" className="input" value={from} onChange={(e) => setFrom(e.target.value)} {...pairProps('date')} />
        </div>
        <div className="field">
          <label className="field-label" htmlFor="ad-tf-to">{i18n.t('admin.transfers.toLabel')}</label>
          <input id="ad-tf-to" type="date" className="input" value={to} onChange={(e) => setTo(e.target.value)} {...pairProps('date')} />
        </div>
        <div className="field ad-search-size">
          <label className="field-label" htmlFor="ad-tf-min">{i18n.t('admin.transfers.minLabel')}</label>
          <input id="ad-tf-min" type="number" inputMode="numeric" className="input" value={minBytes} onChange={(e) => setMinBytes(e.target.value)} {...pairProps('size')} />
        </div>
        <div className="field ad-search-size">
          <label className="field-label" htmlFor="ad-tf-max">{i18n.t('admin.transfers.maxLabel')}</label>
          <input id="ad-tf-max" type="number" inputMode="numeric" className="input" value={maxBytes} onChange={(e) => setMaxBytes(e.target.value)} {...pairProps('size')} />
        </div>
        <button type="submit" className="btn-primary">{i18n.t('admin.transfers.search')}</button>
      </form>
      {incomplete.map((pair) => (
        <p key={pair} id={`ad-tf-${pair}-error`} className="field-error" role="alert">
          {i18n.t(pair === 'date' ? 'admin.transfers.datePairError' : 'admin.transfers.sizePairError')}
        </p>
      ))}

      {loading && <p className="ad-loading">{i18n.t('admin.transfers.loading')}</p>}

      {!loading && error && (
        <p role="alert" className="mf-error">
          {error}
          {' '}
          <button type="button" className="mf-retry" onClick={() => void fetchPage(pageIndex)}>{i18n.t('admin.transfers.retry')}</button>
        </p>
      )}

      {!loading && !error && rows.length > 0 && (
        <>
          {/* §4.7 table — ad- classes; status via overviewData.ts maps (reused, not duplicated). */}
          <div className="ad-scroll" tabIndex={0} aria-labelledby="ad-transfers-title">
            <table className="ad-table">
              <thead>
                <tr>
                  <th scope="col">{i18n.t('admin.transfers.colLink')}</th>
                  <th scope="col">{i18n.t('admin.transfers.colOwner')}</th>
                  <th scope="col">{i18n.t('admin.transfers.colStatus')}</th>
                  <th scope="col">{i18n.t('admin.transfers.colFiles')}</th>
                  <th scope="col">{i18n.t('admin.transfers.colSize')}</th>
                  <th scope="col">{i18n.t('admin.transfers.colCreated')}</th>
                  <th scope="col">{i18n.t('admin.transfers.colDownloads')}</th>
                  <th scope="col">{i18n.t('admin.transfers.colActions')}</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((row) => (
                  <tr key={row.id}>
                    <td className="ad-linkid">{row.linkId}</td>
                    <td>{row.ownerEmail ?? '—'}</td>
                    <td><span className={`ad-chip ad-chip-${statusTone(row.status)}`}>{statusLabel(row.status)}</span></td>
                    <td>{row.fileCount}</td>
                    <td>{formatBytes(row.totalBytes)}</td>
                    <td>{formatCreatedAt(row.createdAtUtc)}</td>
                    <td>{row.downloadsCount}</td>
                    {/* Operator: disabled with a visible reason — NOT hidden (exit check). */}
                    <td className="ad-row-actions">
                      <button
                        type="button"
                        className="au-ghost-btn ad-row-action"
                        aria-label={i18n.t('admin.transfers.viewLabel', { linkId: row.linkId })}
                        {...lockProps}
                        onClick={() => viewLink(row)}
                      >
                        {i18n.t('admin.transfers.view')}
                      </button>
                      <button
                        type="button"
                        className="btn-danger ad-row-action"
                        aria-label={i18n.t('admin.transfers.deleteLabel', { linkId: row.linkId })}
                        {...lockProps}
                        onClick={(e) => { e.currentTarget.focus(); openDelete(row) }}
                      >
                        {i18n.t('admin.transfers.delete')}
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <div className="ad-pagination">
            <button type="button" className="mf-prev" disabled={prevDisabled} onClick={() => void fetchPage(pageIndex - 1)}>
              {i18n.t('admin.transfers.prev')}
            </button>
            <button type="button" className="mf-next" disabled={!hasNext} onClick={() => void fetchPage(pageIndex + 1)}>
              {i18n.t('admin.transfers.next')}
            </button>
          </div>
        </>
      )}

      {!loading && !error && rows.length === 0 && (
        <p className="ad-loading">{i18n.t('admin.transfers.empty')}</p>
      )}

      {/* FR-011-4: force-delete confirm modal; CHORE-dialog-a11y: the shared ConfirmDialog owns focus, Escape and the pending state. */}
      {deleteTarget !== undefined && (
        <ConfirmDialog
          titleId="ad-delete-title"
          title={i18n.t('admin.transfers.deleteTitle', { linkId: deleteTarget.linkId })}
          error={deleteError}
          cancelLabel={i18n.t('admin.transfers.cancel')}
          confirmLabel={i18n.t('admin.transfers.delete')}
          busyLabel={i18n.t('admin.transfers.deleting')}
          confirmClassName="pf-modal-confirm"
          onClose={closeDelete}
          onConfirm={confirmDelete}
        >
          <p className="pf-modal-copy">
            {i18n.t('admin.transfers.deleteBody', { size: formatBytes(deleteTarget.totalBytes) })}
          </p>
        </ConfirmDialog>
      )}

      {/* Success state (EC-011-2): renders immediately after 204 — in-flight SAS may outlive the row. */}
      {toast !== null && <p role="status" className="dz-toast">{toast}</p>}
    </div>
  )
}

export default AdminTransfersPage
