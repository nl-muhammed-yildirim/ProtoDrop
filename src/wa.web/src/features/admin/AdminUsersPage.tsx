import { useEffect, useRef, useState } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import i18n from '../../core/i18n/init'
import { formatBytes } from '../../core/upload/formatBytes'
import type { AdminUserRowDto, SearchParams } from './usersData'
import { PLANS, buildSearchQuery, formatCreatedAt, parseSearchResponse, planIdForName } from './usersData'
import { getTraceParent } from '../../core/traceparent'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'

interface AdminUsersPageProps {
  role: 'SuperAdmin' | 'Operator'   // T-011-10 precedent — AdminShell narrows /auth/me's role and passes it down.
}

// T-011-03 (FR-011-2): fixed local port, no proxy, base from VITE_WA_API_BASE (CHORE-deploy-hardening) (AdminShell + FilesPage precedent).

/**
 * T-011-12 (FR-011-2): admin Users screen at /admin/users — endpoint 22.
 * Filter bar: ONE q box (email substring, server trims + lowercases and matches AppUser.Email CI).
 * Cursor pagination at 25 rows (TA-4.1.4): Next/Previous walk the opaque nextCursor; Previous is
 * disabled on page 0. §4.7 table: Email, Plan (<select>), Storage used, Active transfers, Created.
 * Plan change → PATCH /admin/users/{id}?planId={guid} (SuperAdmin-only via T-011-01 gate); the select
 * value derives from row data so it reverts automatically on failure (no optimistic update). Over-quota
 * downgrades are allowed in the UI — no client-side block (US-011-03 alternative flows). Force-delete →
 * DELETE /admin/users/{id} via the shared ConfirmDialog; success = 204 OR 404
 * NOT_FOUND (EC-009-2 idempotency — treat as success, no error). Operator role: every plan <select> AND
 * every Force-delete button disabled with a tooltip — NOT hidden.
 * T-069-03-01 (FR-069-3): mockup layout, i18n copy, Operator reason visible (EC-069-3.2); plan revert on
 * failure unchanged (EC-069-3.1).
 */
export function AdminUsersPage({ role }: AdminUsersPageProps) {
  // Filter bar input (uncontrolled until Search is pressed — the form owns the search lifecycle).
  const [q, setQ] = useState('')

  // The committed search — the form's submit writes it; pagination reuses it via the ref.
  const paramsRef = useRef<SearchParams>({})
  const cursorsRef = useRef<(string | null)[]>([null])   // cursorsRef[i] loads page i+1; page 0 is null.
  const pageIndexRef = useRef(0)                         // current page index — refetches hit THIS page, not page 0.

  const [rows, setRows] = useState<AdminUserRowDto[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [pageIndex, setPageIndex] = useState(0)
  const [hasNext, setHasNext] = useState(false)
  const [refreshTick, setRefreshTick] = useState(0)      // plan-change / force-delete success → refetch the current page.

  // Plan-change error (inline role=alert above the table — the select reverts automatically).
  const [planError, setPlanError] = useState<string | null>(null)

  // Force-delete ConfirmDialog state.
  const [deleteTargetId, setDeleteTargetId] = useState<string | null>(null)
  const deleteTargetIdRef = useRef<string | null>(null)   // review r1: the dialog's current target, read by a late answer (a captured id may be stale).
  const [deleteError, setDeleteError] = useState<string | null>(null)
  const [toast, setToast] = useState<string | null>(null)

  // Initial load + refetch after a successful plan-change / force-delete (refreshTick). Targets the
  // CURRENT page — a SuperAdmin on page 2+ must not be bounced back to page 1 when one row disappears.
  useEffect(() => {
    void fetchPage(pageIndexRef.current)
  }, [refreshTick])

  async function fetchPage(index: number): Promise<void> {
    const cursor = cursorsRef.current[index]   // null for page 0, opaque for later pages.
    setLoading(true)
    setError(null)
    try {
      const qs = buildSearchQuery({ ...paramsRef.current, cursor: cursor ?? undefined })
      const res = await fetch(`${API_BASE}/admin/users?${qs}`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
      if (!res.ok) throw new Error(i18n.t('admin.users.loadError'))
      const data = parseSearchResponse((await res.json()) as { items?: unknown[]; nextCursor?: string | null })
      // TA-4.1.4: the returned nextCursor becomes the cursor for the NEXT page past this one.
      cursorsRef.current[index + 1] = data.nextCursor
      setRows(data.rows)
      setPageIndex(index)
      pageIndexRef.current = index   // keep the ref in sync so refetches hit THIS page.
      setHasNext(data.nextCursor !== null)   // Next enabled only when the current page still has a next.
    } catch {
      setError(i18n.t('admin.users.loadError'))
    } finally {
      setLoading(false)
    }
  }

  function onSearchSubmit(e: React.FormEvent<HTMLFormElement>): void {
    e.preventDefault()   // no navigation — the screen owns its own fetch lifecycle.
    const next: SearchParams = {}
    if (q.trim()) next.q = q
    paramsRef.current = next
    cursorsRef.current = [null]   // a new search resets paging (FilesPage pill-change precedent).
    void fetchPage(0)
  }

  const deleteTarget = rows.find((r) => r.id === deleteTargetId)

  /**
   * FR-011-2: PATCH /api/v1/admin/users/{id}?planId={guid}. The planId comes from the QUERY STRING (not a
   * body). Success → 204 NoContent → refetch the current page (the select value derives from row data, so
   * it updates automatically). Any other status → inline role=alert above the table; the select reverts
   * automatically because its value derives from row data (no optimistic update). Over-quota downgrades
   * are allowed in the UI — no client-side block (US-011-03 alternative flows).
   */
  async function onPlanChange(row: AdminUserRowDto, planId: string): Promise<void> {
    setPlanError(null)
    try {
      const res = await fetch(`${API_BASE}/admin/users/${row.id}?planId=${planId}`, { method: 'PATCH', credentials: 'include', headers: { traceparent: getTraceParent() } })
      if (res.status !== 204) throw new Error(i18n.t('admin.users.planError'))
      setRefreshTick((t) => t + 1)   // refetch the current page — the planName is updated server-side.
    } catch {
      setPlanError(i18n.t('admin.users.planError'))   // role=alert; the select reverts automatically.
    }
  }

  /**
   * FR-011-2: DELETE /api/v1/admin/users/{id}. Success = 204 NoContent OR 404 with a problem body of
   * code === 'NOT_FOUND' (EC-009-2 idempotency: unknown/already soft-deleted — no error, render success).
   * Success → role=status toast + refetch the current page. Failure (anything else) → inline role=alert
   * error in the modal; the modal stays open.
   */
  async function confirmDelete(): Promise<void> {
    const id = deleteTargetId
    if (id === null) return
    setDeleteError(null)
    try {
      const res = await fetch(`${API_BASE}/admin/users/${id}`, { method: 'DELETE', credentials: 'include', headers: { traceparent: getTraceParent() } })
      const parsedBody = (await res.json().catch(() => null)) as { code?: string } | null
      const ok = res.status === 204 || (res.status === 404 && parsedBody?.code === 'NOT_FOUND')
      if (!ok) throw new Error(i18n.t('admin.users.deleteError'))
      if (deleteTargetIdRef.current === id) {   // a late answer must not close another row's dialog
        deleteTargetIdRef.current = null
        setDeleteTargetId(null)
      }
      setToast(i18n.t('admin.users.deleted'))
      setRefreshTick((t) => t + 1)   // refetch the current page — the row is gone server-side.
    } catch {
      if (deleteTargetIdRef.current === id) setDeleteError(i18n.t('admin.users.deleteError'))   // role=alert; modal stays open.
    }
  }

  function openDelete(row: AdminUserRowDto): void {
    setDeleteError(null)   // a fresh open must not show the previous failure.
    deleteTargetIdRef.current = row.id
    setDeleteTargetId(row.id)
  }

  function closeDelete(): void {
    deleteTargetIdRef.current = null
    setDeleteTargetId(null)
    setDeleteError(null)
  }

  const prevDisabled = pageIndex === 0
  const locked = role === 'Operator'   // EC-069-3.2: SuperAdmin-only controls — disabled with a visible reason, NOT hidden.
  const lockProps = {
    disabled: locked,
    title: locked ? i18n.t('admin.users.operatorReason') : undefined,
    'aria-describedby': locked ? 'ad-us-role-note' : undefined,
  }

  return (
    <div className="ad-users">
      <h1 id="ad-users-title" className="mf-h1">{i18n.t('admin.users.title')}</h1>
      {locked && <p id="ad-us-role-note" className="ad-hint">{i18n.t('admin.users.operatorReason')}</p>}

      {/* FR-011-2: the search dimension — one q box (email substring). */}
      <form className="ad-filter-bar ad-search" role="search" aria-label={i18n.t('admin.users.searchLabel')} onSubmit={onSearchSubmit}>
        <div className="field ad-search-q">
          <label className="field-label" htmlFor="ad-us-q">{i18n.t('admin.users.qLabel')}</label>
          <input id="ad-us-q" type="text" className="input" value={q} onChange={(e) => setQ(e.target.value)} />
        </div>
        <button type="submit" className="btn-primary">{i18n.t('admin.users.search')}</button>
      </form>

      {loading && <p className="ad-loading">{i18n.t('admin.users.loading')}</p>}

      {!loading && error && (
        <p role="alert" className="mf-error">
          {error}
          {' '}
          <button type="button" className="mf-retry" onClick={() => void fetchPage(pageIndex)}>{i18n.t('admin.users.retry')}</button>
        </p>
      )}

      {!loading && !error && rows.length > 0 && (
        <>
          {/* FR-011-2: plan-change error — inline role=alert above the table (the select reverts automatically). */}
          {planError && <p id="ad-us-plan-error" role="alert" className="mf-error">{planError}</p>}

          {/* §4.7 table — ad- classes; plan via a <select> populated from the TA-14.3 pinned PLANS constant. */}
          <div className="ad-scroll" tabIndex={0} aria-labelledby="ad-users-title">
          <table className="ad-table">
            <thead>
              <tr>
                <th scope="col">{i18n.t('admin.users.colEmail')}</th>
                <th scope="col">{i18n.t('admin.users.colPlan')}</th>
                <th scope="col">{i18n.t('admin.users.colStorage')}</th>
                <th scope="col">{i18n.t('admin.users.colTransfers')}</th>
                <th scope="col">{i18n.t('admin.users.colCreated')}</th>
                <th scope="col">{i18n.t('admin.users.colActions')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={row.id}>
                  <td>{row.email}</td>
                  {/* The select value derives from row data — it reverts automatically on a failed PATCH. */}
                  <td>
                    <select
                      className="input ad-row-action"
                      aria-label={i18n.t('admin.users.planLabel', { email: row.email })}
                      value={planIdForName(row.planName) ?? ''}
                      {...lockProps}
                      onChange={(e) => {
                        const planId = e.target.value
                        if (planId) void onPlanChange(row, planId)
                      }}
                    >
                      {/* null/unknown planName → a disabled "—" placeholder option (the wire allows null). */}
                      {planIdForName(row.planName) === null && <option value="" disabled>—</option>}
                      {PLANS.map((p) => (
                        <option key={p.planId} value={p.planId}>{p.name}</option>
                      ))}
                    </select>
                  </td>
                  <td>{formatBytes(row.storageBytesUsed)}</td>
                  <td>{row.activeTransferCount}</td>
                  <td>{formatCreatedAt(row.createdAtUtc)}</td>
                  {/* Operator: disabled with a visible reason — NOT hidden (EC-069-3.2). */}
                  <td className="ad-row-actions">
                    <button
                      type="button"
                      className="btn-danger ad-row-action"
                      aria-label={i18n.t('admin.users.deleteLabel', { email: row.email })}
                      {...lockProps}
                      onClick={(e) => { e.currentTarget.focus(); openDelete(row) }}
                    >
                      {i18n.t('admin.users.delete')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          </div>

          <div className="ad-pagination">
            <button type="button" className="mf-prev" disabled={prevDisabled} onClick={() => void fetchPage(pageIndex - 1)}>
              {i18n.t('admin.users.prev')}
            </button>
            <button type="button" className="mf-next" disabled={!hasNext} onClick={() => void fetchPage(pageIndex + 1)}>
              {i18n.t('admin.users.next')}
            </button>
          </div>
        </>
      )}

      {!loading && !error && rows.length === 0 && (
        <p className="ad-loading">{i18n.t('admin.users.empty')}</p>
      )}

      {/* FR-011-2: force-delete confirm modal; CHORE-dialog-a11y: the shared ConfirmDialog owns focus, Escape and the pending state. */}
      {deleteTarget !== undefined && (
        <ConfirmDialog
          titleId="ad-users-delete-title"
          title={i18n.t('admin.users.deleteTitle')}
          error={deleteError}
          cancelLabel={i18n.t('admin.users.cancel')}
          confirmLabel={i18n.t('admin.users.delete')}
          busyLabel={i18n.t('admin.users.deleting')}
          confirmClassName="pf-modal-confirm"
          onClose={closeDelete}
          onConfirm={confirmDelete}
        >
          <p className="pf-modal-copy">{i18n.t('admin.users.deleteBody', { email: deleteTarget.email })}</p>
        </ConfirmDialog>
      )}

      {/* Success state (EC-009-2): renders immediately after 204 / 404 NOT_FOUND. */}
      {toast !== null && <p role="status" className="dz-toast">{toast}</p>}
    </div>
  )
}

export default AdminUsersPage
