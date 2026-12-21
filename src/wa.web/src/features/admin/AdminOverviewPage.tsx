import { useEffect, useState } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import i18n from '../../core/i18n/init'
import { formatBytes } from '../../core/upload/formatBytes'
import { ADMIN_TRANSFERS_PATH } from './adminRoute'
import type { AttentionKind, OverviewDto } from './overviewData'
import { attentionItems, formatLastDelivery, formatUpdatedAt, safeCount, statusLabel, statusTone } from './overviewData'
import { getTraceParent } from '../../core/traceparent'

// T-011-03 (FR-011-2): fixed local port, no proxy, base from VITE_WA_API_BASE (CHORE-deploy-hardening) (AuthPage + FilesPage precedent).

type LoadState =
  | { kind: 'loading' }
  | { kind: 'error'; message: string }
  | { kind: 'ready'; data: OverviewDto }

const ATTENTION_TEXT_KEY: Record<AttentionKind, string> = {
  dlq: 'admin.overview.dlqText',
  failed: 'admin.overview.failedText',
  pending: 'admin.overview.pendingText',
}

/**
 * T-011-10 (FR-011-2/6): admin Overview screen — four stat cards + "Updated {time}" line + read-only
 * recent transfers table. Data comes from endpoint 20 (GET /admin/overview) fetched once on mount;
 * the 5-min staleness bound is server-side (T-011-03 cache) — the client states snapshotAtUtc, no math.
 */
export function AdminOverviewPage() {
  const [state, setState] = useState<LoadState>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0) // T-069-01-01 (D9): Retry bumps this so the load effect runs again.

  useEffect(() => {
    const load = async () => {
      try {
        const res = await fetch(`${API_BASE}/admin/overview`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
        if (!res.ok) {
          setState({ kind: 'error', message: i18n.t('admin.overview.loadError') })
          return
        }
        const data = (await res.json()) as OverviewDto
        setState({ kind: 'ready', data })
      } catch {
        setState({ kind: 'error', message: i18n.t('admin.overview.loadError') })
      }
    }
    void load()
  }, [attempt])

  const navigate = (path: string) => {
    window.history.pushState('', '', path)
    window.dispatchEvent(new PopStateEvent('popstate')) // App's popstate listener updates pathname.
  }

  const heading = <h1 id="ad-overview-title" className="mf-h1">{i18n.t('admin.overview.title')}</h1>

  if (state.kind !== 'ready') {
    // AC-070-1.1: loading and error keep the page h1 (WCAG 1.3.1 / 2.4.6).
    return (
      <section className="ad-overview" aria-labelledby="ad-overview-title">
        <div className="ad-overview-head">{heading}</div>
        {state.kind === 'loading'
          ? <div className="ad-loading">{i18n.t('admin.overview.loading')}</div>
          : (
            <div className="mf-error" role="alert">
              {state.message}{' '}
              <button type="button" className="mf-retry" onClick={() => { setState({ kind: 'loading' }); setAttempt((a) => a + 1) }}>
                {i18n.t('admin.overview.retry')}
              </button>
            </div>
          )}
      </section>
    )
  }

  const { data } = state
  const items = attentionItems(data)
  const failed7d = safeCount(data.emailsFailed7d)
  const deliveredAt = data.lastSuccessfulDeliveryAge
    ? i18n.t('admin.overview.lastDelivery', { time: formatLastDelivery(data.lastSuccessfulDeliveryAge) })
    : i18n.t('admin.overview.lastDeliveryNever')

  return (
    <section className="ad-overview" aria-labelledby="ad-overview-title">
      <div className="ad-overview-head">
        {heading}
        {/* FR-011-6: staleness stated on screen — the server's snapshot time, no client computation. */}
        <p className="ad-updated">{i18n.t('admin.overview.updated', { time: formatUpdatedAt(data.snapshotAtUtc) })}</p>
      </div>

      <section className="ad-attention" aria-labelledby="ad-attention-title">
        <h2 id="ad-attention-title" className="ad-h2">{i18n.t('admin.overview.attentionTitle')}</h2>
        {items.length === 0 ? (
          <p className="ad-attention-ok">{i18n.t('admin.overview.healthy')}</p>
        ) : (
          <ul className="ad-attention-list">
            {items.map((item) => (
              <li key={item.kind}>
                <span className={'chip chip-' + item.tone}>
                  {i18n.t(item.kind === 'dlq' ? 'admin.overview.dlqCount' : 'admin.overview.emailCount', { count: item.count })}
                </span>
                <span className="ad-attention-text">{i18n.t(ATTENTION_TEXT_KEY[item.kind])}</span>
              </li>
            ))}
          </ul>
        )}
      </section>

      <section className="ad-cards" aria-label={i18n.t('admin.overview.totalsLabel')}>
        <div className="ad-card">
          <div className="ad-card-value">{data.activeTransfers}</div>
          <div className="ad-card-label">{i18n.t('admin.overview.activeTransfers')}</div>
        </div>
        <div className="ad-card">
          <div className="ad-card-value">{formatBytes(data.storageBytesUsed)}</div>
          <div className="ad-card-label">{i18n.t('admin.overview.storageUsed')}</div>
        </div>
        <div className="ad-card">
          <div className="ad-card-value">{data.newUsersToday}</div>
          <div className="ad-card-label">{i18n.t('admin.overview.newUsers')}</div>
        </div>
        <div className="ad-card">
          <div className="ad-card-value">{data.emailsSent7d}</div>
          <div className={'ad-card-label' + (failed7d > 0 ? ' ad-danger' : '')}>
            {i18n.t('admin.overview.emailsSent', { failed: failed7d })}
          </div>
        </div>
      </section>

      {/* T-013-05 (AC-013-3): all-time pending/failed totals + last successful delivery stay visible. */}
      <p className="ad-health">
        {i18n.t('admin.overview.health', { pending: safeCount(data.emailPendingCount), failed: safeCount(data.emailFailedTotal) })} {deliveredAt}
      </p>

      <section className="ad-recent" aria-labelledby="ad-recent-title">
        <div className="ad-overview-head">
          <h2 id="ad-recent-title" className="ad-h2">{i18n.t('admin.overview.recentTitle')}</h2>
          <button type="button" className="btn-secondary" onClick={() => navigate(ADMIN_TRANSFERS_PATH)}>
            {i18n.t('admin.overview.viewAll')}
          </button>
        </div>
        <div className="ad-scroll" tabIndex={0} aria-labelledby="ad-recent-title">
          <table className="ad-table">
            <thead>
              <tr>
                <th scope="col">{i18n.t('admin.overview.colLink')}</th>
                <th scope="col">{i18n.t('admin.overview.colOwner')}</th>
                <th scope="col">{i18n.t('admin.overview.colStatus')}</th>
                <th scope="col">{i18n.t('admin.overview.colSize')}</th>
                <th scope="col">{i18n.t('admin.overview.colCreated')}</th>
              </tr>
            </thead>
            <tbody>
              {data.recentTransfers.map((row) => (
                <tr key={row.linkId}>
                  <td className="ad-linkid">{row.linkId}</td>
                  <td>{row.ownerEmail ?? '—'}</td>
                  <td>
                    <span className={`ad-chip ad-chip-${statusTone(row.status)}`}>{statusLabel(row.status)}</span>
                  </td>
                  <td>{formatBytes(row.totalBytes)}</td>
                  <td>{formatUpdatedAt(row.createdAtUtc)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </section>
  )
}

export default AdminOverviewPage
