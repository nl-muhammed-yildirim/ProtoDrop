import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import MyOrgGate from './MyOrgGate'
import { formatDate } from '../../core/i18n/format'
import { toastRole } from '../../core/ui/toastRole'
import {
  AUDIT_ACTIONS, AUDIT_ENTITY_TYPES, AUDIT_EXPORT_MAX_ROWS, EMPTY_FILTER, actionLabel, auditFileName, entityLabel, filterRangeValid,
  formatCount, isFiltered, shortHash,
} from './auditLog'
import type { AuditFilter } from './auditLog'
import './auditLogStrings'
import OrgSettingsShell from './OrgSettingsShell'
import { exportAudit, fetchAuditPage } from './orgAuditApi'
import type { AuditRow } from './orgAuditApi'
import { knownOrg } from './orgMemory'

interface OrgAuditPageProps {
  userId: string
  orgId: string
  onNavigate: (path: string) => void
  onSessionExpired: () => void
}

type Banner = { text: string; error: boolean }

/**
 * T-040-03-02 (F-ENT-003, FR-040-3/6/7): /org/{orgId}/audit. Filter bar (person, action, item, date range), the table in server
 * order (newest first), Load more, and Export CSV with the applied filter. Not an orgAdmin: copy only, no control, no request
 * (cosmetic; the server stays the authority and answers 403/404 the same way).
 */
function OrgAuditPageView({ userId, orgId, onNavigate, onSessionExpired }: OrgAuditPageProps): ReactElement {
  const org = knownOrg(userId, orgId)
  const isAdmin = org !== null && org.role === 'orgAdmin'
  const [draft, setDraft] = useState<AuditFilter>(EMPTY_FILTER)
  const [applied, setApplied] = useState<AuditFilter>(EMPTY_FILTER)
  const [rows, setRows] = useState<AuditRow[]>([])
  const [nextCursor, setNextCursor] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)
  const [loaded, setLoaded] = useState(false)
  const [loadError, setLoadError] = useState(false)
  const [filterError, setFilterError] = useState(false)
  const [denied, setDenied] = useState(false)
  const [exportRows, setExportRows] = useState<number | null>(null)
  const exportingRef = useRef(false) // double-click guard that holds even before React re-renders
  const [banner, setBanner] = useState<Banner | null>(null)
  const requestRef = useRef(0) // a newer request drops the answer of an older one

  async function load(filter: AuditFilter, cursor: string | null): Promise<void> {
    const id = ++requestRef.current
    setLoading(true)
    setLoadError(false)
    const outcome = await fetchAuditPage(orgId, filter, cursor)
    if (id !== requestRef.current) return
    setLoading(false)
    if (outcome.kind === 'page') {
      setRows((prev) => (cursor === null ? outcome.rows : [...prev, ...outcome.rows]))
      setNextCursor(outcome.nextCursor)
      setLoaded(true)
    } else if (outcome.kind === 'sessionExpired') {
      onSessionExpired()
    } else if (outcome.kind === 'forbidden') {
      setDenied(true)
    } else if (outcome.kind === 'invalid') {
      setFilterError(true)
    } else {
      setLoadError(true)
    }
  }

  useEffect(() => {
    if (isAdmin) void load(EMPTY_FILTER, null)
    return () => { requestRef.current++ }
    // first page once per mount; the page is keyed by org id in App
  }, [])

  if (org === null) {
    return (
      <div className="cc">
        <div className="cc-card og-unavailable">
          <p className="cc-gate">{i18n.t('org.settings.unavailable')}</p>
        </div>
      </div>
    )
  }

  if (!isAdmin || denied) {
    return (
      <OrgSettingsShell org={org} section="audit" onNavigate={onNavigate}>
        <p className="cc-gate">{i18n.t('org.audit.noAccess')}</p>
      </OrgSettingsShell>
    )
  }

  function onApply(e: FormEvent): void {
    e.preventDefault()
    setBanner(null)
    if (!filterRangeValid(draft)) {
      setFilterError(true)
      return
    }
    setFilterError(false)
    setApplied(draft)
    setRows([])
    setNextCursor(null)
    setLoaded(false)
    void load(draft, null)
  }

  async function onExport(): Promise<void> {
    if (exportingRef.current || org === null) return
    exportingRef.current = true
    setExportRows(0)
    setBanner(null)
    const outcome = await exportAudit(orgId, applied, (n) => setExportRows(n))
    exportingRef.current = false
    setExportRows(null)
    if (outcome.kind === 'exported') {
      const url = URL.createObjectURL(outcome.blob)
      const a = document.createElement('a')
      a.href = url
      a.download = outcome.fileName ?? auditFileName(org.slug, applied, new Date())
      document.body.appendChild(a)
      a.click()
      a.remove()
      URL.revokeObjectURL(url)
      setBanner({ text: i18n.t('org.audit.exported', { count: outcome.rows, rows: formatCount(outcome.rows) }), error: false })
    } else if (outcome.kind === 'tooLarge') {
      const limit = formatCount(AUDIT_EXPORT_MAX_ROWS)
      setBanner({
        text: outcome.rows === null ? i18n.t('org.audit.tooLargeNoCount', { limit }) : i18n.t('org.audit.tooLarge', { rows: formatCount(outcome.rows), limit }),
        error: true,
      })
    } else if (outcome.kind === 'sessionExpired') {
      onSessionExpired()
    } else if (outcome.kind === 'forbidden') {
      setDenied(true)
    } else if (outcome.kind === 'invalid') {
      setFilterError(true)
    } else {
      setBanner({ text: i18n.t('org.audit.exportError'), error: true })
    }
  }

  const set = (patch: Partial<AuditFilter>): void => setDraft((d) => ({ ...d, ...patch }))
  const exporting = exportRows !== null
  const emptyKey = isFiltered(applied) ? 'org.audit.noMatch' : 'org.audit.empty'

  return (
    <OrgSettingsShell org={org} section="audit" onNavigate={onNavigate}>
      <h2 className="og-section-heading">{i18n.t('org.audit.heading')}</h2>
      <form className="og-audit-filters" aria-label={i18n.t('org.audit.filterLabel')} onSubmit={onApply} noValidate>
        <div className="og-audit-field">
          <label className="pf-label" htmlFor="og-audit-actor">{i18n.t('org.audit.filterActor')}</label>
          <input id="og-audit-actor" className="cc-input" type="text" value={draft.actor} autoComplete="off" spellCheck={false}
            aria-describedby="og-audit-actor-help" onChange={(e) => set({ actor: e.target.value })} />
          <span id="og-audit-actor-help" className="og-audit-sub">{i18n.t('org.audit.filterActorHelp')}</span>
        </div>
        <div className="og-audit-field">
          <label className="pf-label" htmlFor="og-audit-action">{i18n.t('org.audit.filterAction')}</label>
          <select id="og-audit-action" className="cc-input" value={draft.action} onChange={(e) => set({ action: e.target.value })}>
            <option value="">{i18n.t('org.audit.any')}</option>
            {AUDIT_ACTIONS.map((a) => <option key={a} value={a}>{actionLabel(a, null)}</option>)}
          </select>
        </div>
        <div className="og-audit-field">
          <label className="pf-label" htmlFor="og-audit-entity">{i18n.t('org.audit.filterEntity')}</label>
          <select id="og-audit-entity" className="cc-input" value={draft.entityType} onChange={(e) => set({ entityType: e.target.value })}>
            <option value="">{i18n.t('org.audit.any')}</option>
            {AUDIT_ENTITY_TYPES.map((t) => <option key={t.value} value={t.value}>{i18n.t(t.labelKey)}</option>)}
          </select>
        </div>
        <div className="og-audit-field">
          <label className="pf-label" htmlFor="og-audit-from">{i18n.t('org.audit.filterFrom')}</label>
          <input id="og-audit-from" className="cc-input" type="date" value={draft.from} onChange={(e) => set({ from: e.target.value })} />
        </div>
        <div className="og-audit-field">
          <label className="pf-label" htmlFor="og-audit-to">{i18n.t('org.audit.filterTo')}</label>
          <input id="og-audit-to" className="cc-input" type="date" value={draft.to} onChange={(e) => set({ to: e.target.value })} />
        </div>
        <button type="submit" className="mf-new-btn" disabled={loading}>{i18n.t('org.audit.apply')}</button>
      </form>
      {filterError && <p className="pf-error" role="alert">{i18n.t('org.audit.invalidFilter')}</p>}
      <div className="og-audit-actions">
        <button type="button" className="btn-secondary" disabled={exporting} aria-busy={exporting} onClick={() => { void onExport() }}>
          {exporting ? i18n.t('org.audit.exporting', { rows: formatCount(exportRows ?? 0) }) : i18n.t('org.audit.export')}
        </button>
      </div>
      {banner !== null && <p className={banner.error ? 'pf-error' : 'og-members-note'} role={toastRole(banner.error ? 'error' : 'success')}>{banner.text}</p>}
      {loadError && (
        <div role="alert">
          <p className="pf-error">{i18n.t('org.audit.loadError')}</p>
          <button type="button" className="btn-secondary" onClick={() => { void load(applied, nextCursor !== null && rows.length > 0 ? nextCursor : null) }}>
            {i18n.t('org.audit.retry')}
          </button>
        </div>
      )}
      {loaded && rows.length === 0 && <p className="og-members-note">{i18n.t(emptyKey)}</p>}
      {rows.length > 0 && (
        <div className="og-members-scroll">
          <table className="og-members og-audit-table">
            <caption className="og-members-caption">{i18n.t('org.audit.caption')}</caption>
            <thead>
              <tr>
                <th scope="col">{i18n.t('org.audit.colWhen')}</th>
                <th scope="col">{i18n.t('org.audit.colActor')}</th>
                <th scope="col">{i18n.t('org.audit.colAction')}</th>
                <th scope="col">{i18n.t('org.audit.colEntity')}</th>
                <th scope="col">{i18n.t('org.audit.colIp')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id}>
                  <td>{formatDate(r.atUtc, { timeZone: 'UTC', hour: '2-digit', minute: '2-digit' })}</td>
                  <td className="og-members-email">
                    {r.actorName !== null && r.actorName !== '' ? (
                      <>{r.actorName}{r.actorEmail !== null && <span className="og-audit-sub">{r.actorEmail}</span>}</>
                    ) : (r.actorEmail ?? i18n.t('org.audit.unknown'))}
                  </td>
                  <td title={r.action}>{actionLabel(r.action, r.details)}</td>
                  <td title={r.entityId ?? undefined}>{entityLabel(r.entityType)}</td>
                  <td title={r.ipHash ?? undefined}>{shortHash(r.ipHash)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {loading && <p className="og-members-note" role="status">{i18n.t('org.audit.loading')}</p>}
      {nextCursor !== null && !loading && (
        <div className="og-audit-actions">
          <button type="button" className="btn-secondary" onClick={() => { void load(applied, nextCursor) }}>{i18n.t('org.audit.loadMore')}</button>
        </div>
      )}
    </OrgSettingsShell>
  )
}

/** T-040-01-03: reads the caller's organizations from GET /orgs when this tab does not know them yet, then shows the page. */
export default function OrgAuditPage(props: OrgAuditPageProps): ReactElement {
  const { orgId, onSessionExpired } = props
  return (
    <MyOrgGate userId={props.userId} orgId={orgId} onSessionExpired={onSessionExpired}>
      <OrgAuditPageView {...props} />
    </MyOrgGate>
  )
}
