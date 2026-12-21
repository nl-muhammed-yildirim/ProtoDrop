import { useEffect, useState } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import type { AuditRecentRowDto, FlagRowDto } from './adminData'
import { formatCreatedAt } from './adminData'
import i18n from '../../core/i18n/init'
import { getTraceParent } from '../../core/traceparent'
import { flagDomId, flagEffect } from './flagEffect'

interface AdminFlagsPageProps {
  role: 'SuperAdmin' | 'Operator'   // T-011-10 precedent — AdminShell narrows /auth/me's role and passes it down.
}

// T-011-03 (FR-011-2): fixed local port, no proxy, base from VITE_WA_API_BASE (CHORE-deploy-hardening) (AdminShell + FilesPage precedent).

// Plan segment / field part of a `limits.<plan>.<field>` key.
function planOf(key: string): string {
  return key.split('.')[1] ?? ''
}

/**
 * T-011-13 / US-044-01 (FR-011-2 / FR-011-5 / FR-044-5): admin Flags screen at /admin/flags — endpoints 23 + 25.
 * Limits group: one table per plan for the integer limit rows (type 'int') — effective value (text input,
 * per-key Save), the plan default and an "(overridden)" marker when the value differs from it.
 * US-044-02 (FR-044-7): Features group — bool rows whose key starts "feature." render as a switch (title = the
 * seeded description) with the same per-key Save; toggling sets the draft to 'true'/'false'.
 * Every other row stays in the generic key/value editor. Save PUTs the draft as the RAW body string
 * (NOT JSON.stringify'd — the server validates it). res.ok (200 {key,value}) → refetch BOTH /admin/flags and
 * /admin/audit-recent (AC-011-2). 400 FLAG_INVALID → inline per-row role=alert .mf-error; any other failure
 * → inline per-row role=alert; in both cases the old value stays live (EC-044-1 — no optimistic update).
 * Operator: every Save button and switch disabled with a visible reason (#ad-fl-role-note, EC-069-3.2) — NOT hidden.
 * T-069-03-02 (FR-069-3 / AC-069-3.2): mockup layout, i18n copy, visible key label and a live effect line per flag
 * (flagEffect.ts) before Save; save/audit behaviour unchanged.
 * Recent actions panel (a second .ad-table): last 50 rows newest-first via GET /admin/audit-recent.
 */
export function AdminFlagsPage({ role }: AdminFlagsPageProps) {
  const [rows, setRows] = useState<FlagRowDto[]>([])
  const [auditRows, setAuditRows] = useState<AuditRecentRowDto[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  // Per-key editable raw string (initial value = the wire value). The PUT body is this string verbatim.
  const [drafts, setDrafts] = useState<Record<string, string>>({})
  const [savingKey, setSavingKey] = useState<string | null>(null)
  const [saveError, setSaveError] = useState<{ key: string; message: string } | null>(null)

  useEffect(() => {
    void loadAll()
  }, [])

  async function loadAll(): Promise<void> {
    setLoading(true)
    setError(null)
    try {
      const [flagsRes, auditRes] = await Promise.all([
        fetch(`${API_BASE}/admin/flags`, { credentials: 'include', headers: { traceparent: getTraceParent() } }),
        fetch(`${API_BASE}/admin/audit-recent`, { credentials: 'include', headers: { traceparent: getTraceParent() } }),
      ])
      if (!flagsRes.ok || !auditRes.ok) throw new Error(i18n.t('admin.flags.loadError'))
      const flags = (await flagsRes.json()) as FlagRowDto[]
      const audit = (await auditRes.json()) as AuditRecentRowDto[]
      setRows(flags)
      setAuditRows(audit)
      setDrafts(Object.fromEntries(flags.map((f) => [f.key, f.value])))   // drafts mirror the wire values.
    } catch {
      setError(i18n.t('admin.flags.loadError'))
    } finally {
      setLoading(false)
    }
  }

  /**
   * FR-011-2 / FR-044-5: PUT /api/v1/admin/flags/{key} — the RAW BODY STRING is the new value (verbatim, NOT
   * JSON.stringify'd). Success = res.ok (200 {key,value}) → refetch BOTH lists (AC-011-2). 400 FLAG_INVALID →
   * inline per-row copy (EC-044-1); any other failure → inline role=alert; old value stays live.
   */
  async function saveKey(key: string): Promise<void> {
    setSavingKey(key)
    setSaveError(null)
    try {
      const res = await fetch(`${API_BASE}/admin/flags/${key}`, {
        method: 'PUT',
        credentials: 'include',
        headers: { traceparent: getTraceParent() },
        body: drafts[key] ?? '',   // the raw string, verbatim — the server reads it as the value.
      })
      if (res.status === 400) {
        setSaveError({ key, message: i18n.t('admin.flags.invalid') })   // EC-044-1 — the old value stays live.
        setDrafts((d) => {
          const rest = { ...d }   // drop the rejected draft so the field shows the live value again.
          delete rest[key]
          return rest
        })
        return
      }
      if (!res.ok) throw new Error(i18n.t('admin.flags.saveError'))
      await loadAll()   // AC-011-2: refetch BOTH /admin/flags and /admin/audit-recent.
    } catch {
      setSaveError({ key, message: i18n.t('admin.flags.saveError') })   // role=alert; old value stays live.
    } finally {
      setSavingKey(null)
    }
  }

  const locked = role === 'Operator'   // EC-069-3.2: SuperAdmin-only writes — disabled with a visible reason, NOT hidden.
  const reason = i18n.t('admin.flags.operatorReason')

  // US-044-01: integer limit rows grouped by plan (key order kept); everything else stays in the generic table.
  const limitRows = rows.filter((r) => r.type === 'int')
  // US-044-02: phase-gate switches (bool + "feature." prefix) get their own group.
  const featureRows = rows.filter((r) => r.type === 'bool' && r.key.startsWith('feature.'))
  const otherRows = rows.filter((r) => r.type !== 'int' && !featureRows.includes(r))
  const limitPlans: string[] = []
  for (const r of limitRows) {
    const plan = planOf(r.key)
    if (!limitPlans.includes(plan)) limitPlans.push(plan)
  }

  function rowError(key: string) {
    return saveError !== null && saveError.key === key
      ? <p role="alert" className="mf-error">{saveError.message}</p>
      : null
  }

  function keyLabel(key: string) {
    return <label className="ad-flag-key" htmlFor={flagDomId(key)}>{key}</label>
  }

  function effectLine(row: FlagRowDto) {
    return <p id={`${flagDomId(row.key)}-effect`} className="ad-hint ad-flag-effect">{flagEffect(row, drafts[row.key] ?? row.value)}</p>
  }

  function saveButton(key: string) {
    // Operator: disabled with a visible reason — NOT hidden (AC-011-3 UI half, EC-069-3.2).
    return (
      <button
        type="button"
        className="btn-secondary ad-row-action"
        aria-label={i18n.t('admin.flags.saveLabel', { key })}
        title={locked ? reason : undefined}
        aria-describedby={locked ? 'ad-fl-role-note' : undefined}
        disabled={locked || savingKey === key}
        onClick={() => void saveKey(key)}
      >
        {i18n.t('admin.flags.save')}
      </button>
    )
  }

  return (
    <div className="ad-flags">
      <h1 id="ad-flags-title" className="mf-h1">{i18n.t('admin.flags.title')}</h1>
      {locked && <p id="ad-fl-role-note" className="ad-hint">{reason}</p>}
      {/* Pinned copy (F-TRF-011-admin.md) — read before saving. */}
      <p className="ad-hint ad-flags-intro">{i18n.t('admin.flags.hintTtl')} {i18n.t('admin.flags.hintLogged')}</p>

      {loading && <p className="ad-loading">{i18n.t('admin.flags.loading')}</p>}

      {!loading && error && (
        <p role="alert" className="mf-error">
          {error}
          {' '}
          <button type="button" className="mf-retry" onClick={() => void loadAll()}>{i18n.t('admin.flags.retry')}</button>
        </p>
      )}

      {!loading && !error && rows.length > 0 && (
        <>
          {/* US-044-01 (FR-044-5): Limits group — one table per plan, effective value + plan default + overridden marker. */}
          {limitPlans.length > 0 && <h2 id="ad-fl-limits-title" className="ad-h2">{i18n.t('admin.flags.limitsTitle')}</h2>}
          {limitPlans.map((plan) => (
            <div className="ad-scroll" tabIndex={0} aria-labelledby={`ad-fl-cap-${plan}`} key={plan}>
              <table className="ad-table" data-plan={plan}>
                <caption id={`ad-fl-cap-${plan}`}>{plan}</caption>
                <thead>
                  <tr>
                    <th scope="col">{i18n.t('admin.flags.colKey')}</th>
                    <th scope="col">{i18n.t('admin.flags.colValue')}</th>
                    <th scope="col">{i18n.t('admin.flags.colDefault')}</th>
                    <th scope="col">{i18n.t('admin.flags.colActions')}</th>
                  </tr>
                </thead>
                <tbody>
                  {limitRows.filter((r) => planOf(r.key) === plan).map((row) => (
                    <tr key={row.key}>
                      <td>{keyLabel(row.key)}</td>
                      <td>
                        <input
                          id={flagDomId(row.key)}
                          type="text"
                          inputMode="numeric"
                          className="input"
                          aria-label={row.key}
                          aria-describedby={`${flagDomId(row.key)}-effect`}
                          value={drafts[row.key] ?? row.value}
                          onChange={(e) => setDrafts((d) => ({ ...d, [row.key]: e.target.value }))}
                        />
                        {row.overridden && <span className="ad-hint"> {i18n.t('admin.flags.overridden')}</span>}
                        {effectLine(row)}
                        {rowError(row.key)}
                      </td>
                      <td>{row.planDefault ?? ''}</td>
                      <td className="ad-row-actions ad-flag-actions">{saveButton(row.key)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ))}

          {/* US-044-02 (FR-044-7): Features group — one switch per phase gate, description visible under the key. */}
          {featureRows.length > 0 && (
            <>
              <h2 id="ad-fl-features-title" className="ad-h2">{i18n.t('admin.flags.featuresTitle')}</h2>
              <div className="ad-scroll" tabIndex={0} aria-labelledby="ad-fl-features-title">
                <table className="ad-table" data-group="features">
                  <thead>
                    <tr>
                      <th scope="col">{i18n.t('admin.flags.colFeature')}</th>
                      <th scope="col">{i18n.t('admin.flags.colEnabled')}</th>
                      <th scope="col">{i18n.t('admin.flags.colActions')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {featureRows.map((row) => (
                      <tr key={row.key}>
                        <td>
                          {keyLabel(row.key)}
                          {row.description && <p className="ad-hint">{row.description}</p>}
                        </td>
                        <td>
                          <label className="ad-flag-switch" htmlFor={flagDomId(row.key)}>
                            <input
                              id={flagDomId(row.key)}
                              type="checkbox"
                              role="switch"
                              aria-label={row.key}
                              aria-describedby={locked ? `${flagDomId(row.key)}-effect ad-fl-role-note` : `${flagDomId(row.key)}-effect`}
                              title={row.description ?? undefined}
                              checked={(drafts[row.key] ?? row.value) === 'true'}
                              disabled={locked}
                              onChange={(e) => setDrafts((d) => ({ ...d, [row.key]: e.target.checked ? 'true' : 'false' }))}
                            />
                            <span>{(drafts[row.key] ?? row.value) === 'true' ? i18n.t('admin.flags.on') : i18n.t('admin.flags.off')}</span>
                          </label>
                          {effectLine(row)}
                          {rowError(row.key)}
                        </td>
                        <td className="ad-row-actions ad-flag-actions">{saveButton(row.key)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </>
          )}

          {/* FR-011-2: key/value editor — the textarea holds the raw string; the preview shows it read-only. */}
          {otherRows.length > 0 && (
            <>
              <h2 id="ad-fl-other-title" className="ad-h2">{i18n.t('admin.flags.otherTitle')}</h2>
              <div className="ad-scroll" tabIndex={0} aria-labelledby="ad-fl-other-title">
                <table className="ad-table">
                  <thead>
                    <tr>
                      <th scope="col">{i18n.t('admin.flags.colKey')}</th>
                      <th scope="col">{i18n.t('admin.flags.colValue')}</th>
                      <th scope="col">{i18n.t('admin.flags.colPreview')}</th>
                      <th scope="col">{i18n.t('admin.flags.colActions')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {otherRows.map((row) => (
                      <tr key={row.key}>
                        <td>{keyLabel(row.key)}</td>
                        <td>
                          <textarea
                            id={flagDomId(row.key)}
                            className="input"
                            rows={2}
                            aria-label={row.key}
                            aria-describedby={`${flagDomId(row.key)}-effect`}
                            value={drafts[row.key] ?? row.value}
                            onChange={(e) => setDrafts((d) => ({ ...d, [row.key]: e.target.value }))}
                          />
                          {effectLine(row)}
                          {rowError(row.key)}
                        </td>
                        <td><span className="ad-json-preview">{row.value}</span></td>
                        <td className="ad-row-actions ad-flag-actions">{saveButton(row.key)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </>
          )}

          {/* FR-011-5: Recent actions panel — last 50 rows, newest first (endpoint 25). */}
          <h2 id="ad-fl-audit-title" className="ad-h2">{i18n.t('admin.flags.auditTitle')}</h2>
          {auditRows.length > 0 && (
            <div className="ad-scroll" tabIndex={0} aria-labelledby="ad-fl-audit-title">
              <table className="ad-table">
                <thead>
                  <tr>
                    <th scope="col">{i18n.t('admin.flags.colActor')}</th>
                    <th scope="col">{i18n.t('admin.flags.colAction')}</th>
                    <th scope="col">{i18n.t('admin.flags.colTarget')}</th>
                    <th scope="col">{i18n.t('admin.flags.colTime')}</th>
                  </tr>
                </thead>
                <tbody>
                  {auditRows.map((row) => (
                    <tr key={row.id}>
                      <td>{row.actorEmail}</td>
                      <td>{row.action}</td>
                      <td>{row.entityType} {row.entityId}</td>
                      {/* --fs-small via .ad-table tbody td (index.css L1374–L1379). */}
                      <td>{formatCreatedAt(row.createdAtUtc)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </>
      )}
    </div>
  )
}

export default AdminFlagsPage
