import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { toastRole } from '../../core/ui/toastRole'
import { planNameKey } from '../billing/planUsage'
import OrgSettingsShell from './OrgSettingsShell'
import { knownOrg } from './orgMemory'
import { loadSendingWorkspace } from './sendingWorkspace'
import type { SendingWorkspace } from './sendingWorkspace'
import './workspaceListStrings'
import { activeMeter, activeText, sentText, storageMeter, storageText } from './workspaceMeters'
import { WORKSPACE_NAME_MAX, createWorkspace, fetchWorkspaces } from './workspacesApi'
import type { WorkspaceRow } from './workspacesApi'
import { cachedWorkspaces, forgetWorkspaces, rememberWorkspaces } from './workspacesCache'

interface WorkspacesPageProps {
  userId: string
  orgId: string
  onNavigate: (path: string) => void
  onSessionExpired: () => void
}

type Banner = { text: string; error: boolean }

function planLabel(plan: string): string {
  const key = planNameKey(plan)
  return key === null ? plan : i18n.t(key)
}

interface MeterProps {
  label: string
  text: string
  state: ReturnType<typeof storageMeter>
  testId: string
  used: number
  /** null = unlimited. */
  allowed: number | null
}

function Meter({ label, text, state, testId, used, allowed }: MeterProps): ReactElement {
  const toneClass = state.tone === 'full' ? ' og-ws-meter-full' : state.tone === 'over' ? ' og-ws-meter-over' : ''
  const aria =
    allowed === null
      ? { 'aria-valuemin': 0, 'aria-valuetext': text }
      : { 'aria-valuemin': 0, 'aria-valuemax': allowed, 'aria-valuenow': Math.min(used, allowed), 'aria-valuetext': text }
  return (
    <div className={`og-ws-meter${toneClass}`} role="meter" aria-label={label} data-testid={testId} {...aria}>
      <div className="og-ws-meter-label">{label}</div>
      {!state.unlimited && <div className="og-ws-meter-bar"><div className="og-ws-meter-fill" style={{ width: `${state.percent}%` }} /></div>}
      <div className="og-ws-meter-text">{text}</div>
    </div>
  )
}

/**
 * T-043-01-02 (F-ENT-006, US-043-01/04): /org/{orgId}/workspaces. An OrgAdmin sees one row per workspace with member count,
 * storage and active-transfer meters and the 30-day sent line, and can create a workspace by name. Anyone else (or a 403 on the
 * list) sees only their own workspace from GET /auth/me. The server stays the authority; no client-side rule is invented.
 */
export default function WorkspacesPage({ userId, orgId, onNavigate, onSessionExpired }: WorkspacesPageProps): ReactElement {
  const org = knownOrg(userId, orgId)
  const tryAdmin = org !== null && org.role === 'orgAdmin'
  const [rows, setRows] = useState<WorkspaceRow[] | null>(null)
  const [own, setOwn] = useState<SendingWorkspace | null | undefined>(undefined)
  const [memberMode, setMemberMode] = useState(!tryAdmin)
  const [loadError, setLoadError] = useState(false)
  const [formOpen, setFormOpen] = useState(false)
  const [name, setName] = useState('')
  const [creating, setCreating] = useState(false)
  const [banner, setBanner] = useState<Banner | null>(null)
  const requestRef = useRef(0) // a newer request drops the answer of an older one
  const creatingRef = useRef(false) // double-submit guard that holds even before React re-renders

  async function loadOwn(): Promise<void> {
    const id = ++requestRef.current
    const ws = await loadSendingWorkspace(userId)
    if (id !== requestRef.current) return
    setOwn(ws)
  }

  async function load(fresh: boolean): Promise<void> {
    const cached = fresh ? null : cachedWorkspaces(userId, orgId)
    if (cached !== null) {
      setRows(cached)
      return
    }
    const id = ++requestRef.current
    setLoadError(false)
    const outcome = await fetchWorkspaces(orgId)
    if (id !== requestRef.current) return
    if (outcome.kind === 'list') {
      rememberWorkspaces(userId, orgId, outcome.items)
      setRows(outcome.items)
    } else if (outcome.kind === 'sessionExpired') {
      onSessionExpired()
    } else if (outcome.kind === 'forbidden') {
      setMemberMode(true)
      void loadOwn()
    } else {
      setLoadError(true)
    }
  }

  useEffect(() => {
    if (tryAdmin) void load(false)
    else void loadOwn()
    return () => { requestRef.current++ }
    // once per mount; the page is keyed by org id in App
  }, [])

  async function onCreate(e: FormEvent): Promise<void> {
    e.preventDefault()
    const trimmed = name.trim()
    if (creatingRef.current || trimmed === '') return
    creatingRef.current = true
    setCreating(true)
    setBanner(null)
    const outcome = await createWorkspace(orgId, trimmed)
    creatingRef.current = false
    setCreating(false)
    if (outcome.kind === 'created') {
      forgetWorkspaces()
      setName('')
      setFormOpen(false)
      setBanner({ text: i18n.t('org.workspaces.created', { name: outcome.workspace.name }), error: false })
      await load(true)
    } else if (outcome.kind === 'sessionExpired') {
      onSessionExpired()
    } else if (outcome.kind === 'nameTaken') {
      setBanner({ text: i18n.t('org.workspaces.nameTaken', { name: outcome.existingName }), error: true })
    } else if (outcome.kind === 'invalid') {
      setBanner({ text: i18n.t('org.workspaces.nameInvalid'), error: true })
    } else if (outcome.kind === 'forbidden') {
      setBanner({ text: i18n.t('org.workspaces.noAccess'), error: true })
    } else {
      setBanner({ text: i18n.t('org.workspaces.createError'), error: true })
    }
  }

  const form = (
    <form className="og-ws-form" aria-label={i18n.t('org.workspaces.create')} onSubmit={(e) => { void onCreate(e) }} noValidate>
      <div>
        <label className="pf-label" htmlFor="og-ws-name">{i18n.t('org.workspaces.nameLabel')}</label>
        <input id="og-ws-name" className="cc-input" type="text" value={name} maxLength={WORKSPACE_NAME_MAX} autoComplete="off"
          onChange={(e) => setName(e.target.value)} />
      </div>
      <button type="submit" className="mf-new-btn" disabled={creating}>{i18n.t('org.workspaces.create')}</button>
      <button type="button" className="btn-secondary" onClick={() => { setFormOpen(false); setBanner(null) }}>{i18n.t('org.workspaces.cancel')}</button>
    </form>
  )

  let content: ReactElement
  if (memberMode) {
    // GET /auth/me names no org: hide the row only on a proven mismatch (this tab remembers a different org for the user)
    const remembered = knownOrg(userId)
    const otherOrg = remembered !== null && remembered.id !== orgId
    content = own === undefined ? <></> : own === null || otherOrg ? (
      <p className="og-members-note">{i18n.t('org.workspaces.none')}</p>
    ) : (
      <ul className="og-ws-list">
        <li className="og-ws-row" data-testid="og-ws-row">
          <div className="og-ws-head">
            <h3 className="og-ws-name">{own.name}</h3>
            {own.plan !== null && <span className="og-ws-plan">{planLabel(own.plan.planCode)}</span>}
            <span className="og-ws-meta">{i18n.t('org.workspaces.yours')}</span>
          </div>
        </li>
      </ul>
    )
  } else if (loadError) {
    content = (
      <div role="alert">
        <p className="pf-error">{i18n.t('org.workspaces.loadError')}</p>
        <button type="button" className="btn-secondary" onClick={() => { void load(true) }}>{i18n.t('org.workspaces.retry')}</button>
      </div>
    )
  } else if (rows === null) {
    content = <></>
  } else if (rows.length === 0) {
    content = (
      <>
        <p className="og-members-note">{i18n.t('org.workspaces.empty')}</p>
        {formOpen ? form : <button type="button" className="mf-new-btn" onClick={() => setFormOpen(true)}>{i18n.t('org.workspaces.emptyCta')}</button>}
      </>
    )
  } else {
    content = (
      <>
        {formOpen ? form : (
          <div className="og-audit-actions">
            <button type="button" className="mf-new-btn" onClick={() => setFormOpen(true)}>{i18n.t('org.workspaces.new')}</button>
          </div>
        )}
        <ul className="og-ws-list">
          {rows.map((r) => (
            <li key={r.id} className="og-ws-row" data-testid="og-ws-row">
              <div className="og-ws-head">
                <h3 className="og-ws-name">{r.name}</h3>
                <span className="og-ws-plan">{planLabel(r.plan)}</span>
                <span className="og-ws-meta">{i18n.t('org.workspaces.members', { count: r.memberCount })}</span>
              </div>
              <div className="og-ws-meters">
                <Meter label={i18n.t('org.workspaces.storage')} text={storageText(r)} state={storageMeter(r)} testId="og-ws-storage" used={r.storageBytes} allowed={r.storageAllowedBytes} />
                <Meter label={i18n.t('org.workspaces.active')} text={activeText(r)} state={activeMeter(r)} testId="og-ws-active" used={r.activeTransfers} allowed={r.activeTransfersAllowed} />
              </div>
              <p className="og-ws-sent" data-testid="og-ws-sent">{sentText(r)}</p>
            </li>
          ))}
        </ul>
      </>
    )
  }

  const body = (
    <>
      <h2 className="og-section-heading">{i18n.t('org.workspaces.heading')}</h2>
      {banner !== null && <p className={banner.error ? 'pf-error' : 'og-members-note'} role={toastRole(banner.error ? 'error' : 'success')}>{banner.text}</p>}
      {content}
    </>
  )

  if (org === null) {
    return (
      <div className="cc">
        <div className="cc-card og-unavailable">{body}</div>
      </div>
    )
  }
  return <OrgSettingsShell org={org} section="workspaces" onNavigate={onNavigate}>{body}</OrgSettingsShell>
}
