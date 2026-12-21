import { useEffect, useRef, useState } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import type { SuppressionRowDto } from './adminData'
import { formatCreatedAt } from './adminData'
import i18n from '../../core/i18n/init'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'
import { getTraceParent } from '../../core/traceparent'

interface AdminSuppressionsPageProps {
  role: 'SuperAdmin' | 'Operator'   // T-011-10 precedent — AdminShell narrows /auth/me's role and passes it down.
}

// T-011-03 (FR-011-2): fixed local port, no proxy, base from VITE_WA_API_BASE (CHORE-deploy-hardening) (AdminShell + FilesPage precedent).

/**
 * T-011-13 (FR-011-2 / FR-011-5): admin Suppressions screen at /admin/suppressions — endpoint 24.
 * List (address, sender, date) + Remove per row → DELETE /api/v1/admin/suppressions/{id}.
 * Success = 200 OK (NOT NoContent — UnsubscribeEndpointTests pins it) → role=status toast .dz-toast +
 * refetch the list (the row is gone server-side). Failure (anything else) → role=alert in the dialog, row stays.
 * Operator: every Remove button disabled with a visible reason line — NOT hidden (endpoint 24 DELETE is
 * superadminOnly:true).
 * T-069-04-01 (FR-069-4): mockup layout, i18n copy, Remove confirmed in the shared ConfirmDialog (AC-069-4.1),
 * failure shown in the dialog, Operator reason visible; addresses rendered as the server sends them (EC-069-4.1).
 */
export function AdminSuppressionsPage({ role }: AdminSuppressionsPageProps) {
  const [rows, setRows] = useState<SuppressionRowDto[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [toast, setToast] = useState<string | null>(null)
  const [removeTargetId, setRemoveTargetId] = useState<string | null>(null)
  const removeTargetIdRef = useRef<string | null>(null)
  const [removeError, setRemoveError] = useState<string | null>(null)

  useEffect(() => {
    void loadRows()
  }, [])

  async function loadRows(): Promise<void> {
    setLoading(true)
    setError(null)
    try {
      const res = await fetch(`${API_BASE}/admin/suppressions`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
      if (!res.ok) throw new Error('load failed')
      setRows((await res.json()) as SuppressionRowDto[])
    } catch {
      setError(i18n.t('admin.suppressions.loadError'))
    } finally {
      setLoading(false)
    }
  }

  function openRemove(row: SuppressionRowDto): void {
    setRemoveError(null)
    removeTargetIdRef.current = row.id
    setRemoveTargetId(row.id)
  }

  function closeRemove(): void {
    removeTargetIdRef.current = null
    setRemoveTargetId(null)
    setRemoveError(null)
  }

  /**
   * FR-011-5: DELETE /api/v1/admin/suppressions/{id}. Success = 200 OK (KEEP 200 — NOT NoContent).
   * Success → close the dialog, role=status toast + refetch. Failure → role=alert in the dialog, row stays.
   */
  async function confirmRemove(): Promise<void> {
    const id = removeTargetId
    if (id === null) return
    setRemoveError(null)
    try {
      const res = await fetch(`${API_BASE}/admin/suppressions/${id}`, {
        method: 'DELETE',
        credentials: 'include',
        headers: { traceparent: getTraceParent() },
      })
      if (res.status !== 200) throw new Error('remove failed')   // KEEP 200 — NOT NoContent.
      if (removeTargetIdRef.current === id) {   // a late answer must not close another row's dialog
        removeTargetIdRef.current = null
        setRemoveTargetId(null)
      }
      setToast(i18n.t('admin.suppressions.removed'))
      void loadRows()   // refetch — the row is gone server-side.
    } catch {
      if (removeTargetIdRef.current === id) setRemoveError(i18n.t('admin.suppressions.removeError'))   // role=alert in the dialog; row stays.
    }
  }

  const removeTarget = rows.find((r) => r.id === removeTargetId)
  const locked = role === 'Operator'
  const lockProps = {
    disabled: locked,
    title: locked ? i18n.t('admin.suppressions.operatorReason') : undefined,
    'aria-describedby': locked ? 'ad-sp-role-note' : undefined,
  }

  return (
    <div className="ad-suppressions">
      <h1 id="ad-suppressions-title" className="mf-h1">{i18n.t('admin.suppressions.title')}</h1>
      <p className="ad-hint">{i18n.t('admin.suppressions.helper')}</p>
      {locked && <p id="ad-sp-role-note" className="ad-hint">{i18n.t('admin.suppressions.operatorReason')}</p>}

      {loading && <p className="ad-loading">{i18n.t('admin.suppressions.loading')}</p>}

      {!loading && error && (
        <p role="alert" className="mf-error">
          {error}
          {' '}
          <button type="button" className="mf-retry" onClick={() => void loadRows()}>{i18n.t('admin.suppressions.retry')}</button>
        </p>
      )}

      {!loading && !error && rows.length > 0 && (
        <div className="ad-scroll" tabIndex={0} aria-labelledby="ad-suppressions-title">
          <table className="ad-table">
            <thead>
              <tr>
                <th scope="col">{i18n.t('admin.suppressions.colAddress')}</th>
                <th scope="col">{i18n.t('admin.suppressions.colSender')}</th>
                <th scope="col">{i18n.t('admin.suppressions.colDate')}</th>
                <th scope="col">{i18n.t('admin.suppressions.colActions')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={row.id}>
                  <td>{row.address}</td>
                  <td>{row.senderEmail ?? '—'}</td>
                  <td>{formatCreatedAt(row.createdAtUtc)}</td>
                  <td className="ad-row-actions">
                    {/* Operator: disabled with a visible reason — NOT hidden (AC-011-3 UI half). */}
                    <button
                      type="button"
                      className="btn-secondary ad-row-action"
                      aria-label={i18n.t('admin.suppressions.removeLabel', { address: row.address })}
                      {...lockProps}
                      onClick={(e) => { e.currentTarget.focus(); openRemove(row) }}
                    >
                      {i18n.t('admin.suppressions.remove')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {!loading && !error && rows.length === 0 && (
        <p className="ad-loading">{i18n.t('admin.suppressions.empty')}</p>
      )}

      {removeTarget !== undefined && (
        <ConfirmDialog
          titleId="ad-sp-remove-title"
          title={i18n.t('admin.suppressions.removeTitle')}
          error={removeError}
          cancelLabel={i18n.t('admin.suppressions.cancel')}
          confirmLabel={i18n.t('admin.suppressions.remove')}
          busyLabel={i18n.t('admin.suppressions.removing')}
          confirmClassName="pf-modal-confirm"
          onClose={closeRemove}
          onConfirm={confirmRemove}
        >
          <p className="pf-modal-copy">{i18n.t('admin.suppressions.removeBody', { address: removeTarget.address })}</p>
        </ConfirmDialog>
      )}

      {/* Success state: renders immediately after 200 OK. */}
      {toast !== null && <p role="status" className="dz-toast">{toast}</p>}
    </div>
  )
}

export default AdminSuppressionsPage
