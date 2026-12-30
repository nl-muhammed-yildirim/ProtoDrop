import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import MyOrgGate from './MyOrgGate'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'
import { toastRole } from '../../core/ui/toastRole'
import { fetchPlanCatalog } from '../billing/planCatalog'
import type { PlanCatalogItemDto } from '../billing/planCatalog'
import { planNameKey } from '../billing/planUsage'
import OrgSettingsShell from './OrgSettingsShell'
import { knownOrg } from './orgMemory'
import { loadSendingWorkspace } from './sendingWorkspace'
import type { SendingWorkspace } from './sendingWorkspace'
import './workspaceListStrings'
import {
  OVERRIDE_KEYS, fieldText, inheritedText, limitLabel, overrideCount, overrideSummary, parseFields, sendsDisabled, unitOf,
} from './workspaceLimits'
import type { OverrideKey } from './workspaceLimits'
import { activeMeter, activeText, sentText, storageMeter, storageText } from './workspaceMeters'
import { WORKSPACE_NAME_MAX, archiveWorkspace, createWorkspace, fetchWorkspaces, updateWorkspace } from './workspacesApi'
import type { WorkspaceRow } from './workspacesApi'
import { cachedWorkspaces, forgetWorkspaces, rememberWorkspaces } from './workspacesCache'

interface WorkspacesPageProps {
  userId: string
  orgId: string
  onNavigate: (path: string) => void
  onSessionExpired: () => void
}

type Banner = { text: string; error: boolean }

type Catalog = PlanCatalogItemDto[] | 'failed' | null

const GENERAL_NAME = 'General' // Workspace.GeneralName (wa.domain); it cannot be renamed (EC-043-6)

const blankTexts = (): Record<OverrideKey, string> => ({ maxTransferSize: '', maxZipSize: '', retentionDays: '', storageQuota: '', activeTransfersMax: '' })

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
 * T-043-02-04: an OrgAdmin can also edit a workspace's plan and limit overrides (inherited hints, "sends disabled" chip,
 * "plan · n overrides" marker) and archive a non-General workspace after a confirm step.
 *
 * T-043-01-02 (F-ENT-006, US-043-01/04): /org/{orgId}/workspaces. An OrgAdmin sees one row per workspace with member count,
 * storage and active-transfer meters and the 30-day sent line, and can create a workspace by name. Anyone else (or a 403 on the
 * list) sees only their own workspace from GET /auth/me. The server stays the authority; no client-side rule is invented.
 */
function WorkspacesPageView({ userId, orgId, onNavigate, onSessionExpired }: WorkspacesPageProps): ReactElement {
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
  const [editId, setEditId] = useState<string | null>(null)
  const [editPlan, setEditPlan] = useState('')
  const [editTexts, setEditTexts] = useState<Record<OverrideKey, string>>(blankTexts)
  const [editInvalid, setEditInvalid] = useState<OverrideKey[]>([])
  const [saving, setSaving] = useState(false)
  const [catalog, setCatalog] = useState<Catalog>(null)
  const [archiveTarget, setArchiveTarget] = useState<WorkspaceRow | null>(null)
  const [archiveError, setArchiveError] = useState<string | null>(null)
  const savingRef = useRef(false)
  const catalogRequested = useRef(false) // the plan catalogue is fetched once, on the first Edit click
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

  function openEdit(r: WorkspaceRow): void {
    setBanner(null)
    setEditId(r.id)
    setEditPlan(r.plan)
    setEditInvalid([])
    const texts = blankTexts()
    for (const key of OVERRIDE_KEYS) texts[key] = fieldText(key, r.limitsOverrides[key])
    setEditTexts(texts)
    if (!catalogRequested.current) {
      catalogRequested.current = true
      fetchPlanCatalog().then(setCatalog, () => setCatalog('failed'))
    }
  }

  async function onSave(e: FormEvent, r: WorkspaceRow): Promise<void> {
    e.preventDefault()
    if (savingRef.current) return
    const parsed = parseFields(editTexts, r.limitsOverrides)
    if ('invalid' in parsed) {
      setEditInvalid(parsed.invalid)
      setBanner({ text: i18n.t('org.workspaces.valueInvalid'), error: true })
      return
    }
    setEditInvalid([])
    savingRef.current = true
    setSaving(true)
    setBanner(null)
    const outcome = await updateWorkspace(orgId, r.id, { plan: editPlan, limitsOverrides: parsed.overrides })
    savingRef.current = false
    setSaving(false)
    if (outcome.kind === 'saved') {
      forgetWorkspaces()
      setEditId(null)
      setBanner({ text: i18n.t('org.workspaces.saved', { name: r.name }), error: false })
      await load(true)
    } else if (outcome.kind === 'sessionExpired') {
      onSessionExpired()
    } else if (outcome.kind === 'invalid') {
      setBanner({ text: i18n.t('org.workspaces.saveInvalid'), error: true })
    } else if (outcome.kind === 'forbidden') {
      setBanner({ text: i18n.t('org.workspaces.noAccess'), error: true })
    } else {
      setBanner({ text: i18n.t('org.workspaces.saveError'), error: true })
    }
  }

  async function onArchive(): Promise<void> {
    const target = archiveTarget
    if (target === null) return
    setArchiveError(null)
    const outcome = await archiveWorkspace(orgId, target.id)
    if (outcome.kind === 'archived') {
      forgetWorkspaces()
      setArchiveTarget(null)
      setBanner({ text: i18n.t('org.workspaces.archivedDone', { name: target.name }), error: false })
      await load(true)
    } else if (outcome.kind === 'sessionExpired') {
      setArchiveTarget(null)
      onSessionExpired()
    } else {
      setArchiveError(i18n.t('org.workspaces.archiveError'))
    }
  }

  function editor(r: WorkspaceRow): ReactElement {
    const plans = Array.isArray(catalog) ? catalog : []
    const selected = plans.find((p) => p.code === editPlan)
    const planCodes = plans.length > 0 ? plans.map((p) => p.code) : [r.plan]
    return (
      <form className="og-ws-form" aria-label={`${i18n.t('org.workspaces.edit')} ${r.name}`} onSubmit={(e) => { void onSave(e, r) }} noValidate>
        <div>
          <label className="pf-label" htmlFor={`og-ws-plan-${r.id}`}>{i18n.t('org.workspaces.planLabel')}</label>
          <select id={`og-ws-plan-${r.id}`} className="cc-input" value={editPlan} onChange={(e) => setEditPlan(e.target.value)}>
            {planCodes.map((code) => <option key={code} value={code}>{planLabel(code)}</option>)}
          </select>
        </div>
        <p className="og-ws-meta">{i18n.t('org.workspaces.overridesLabel')}. {i18n.t('org.workspaces.overridesHelp')}</p>
        {OVERRIDE_KEYS.map((key) => {
          const unit = unitOf(key)
          const id = `og-ws-${key}-${r.id}`
          const bad = editInvalid.includes(key)
          const unitText = unit === 'gb' ? ` (${i18n.t('org.workspaces.unitGb')})` : unit === 'days' ? ` (${i18n.t('org.workspaces.unitDays')})` : ` (${i18n.t('org.workspaces.unlimitedHint')})`
          return (
            <div key={key}>
              <label className="pf-label" htmlFor={id}>{limitLabel(key)}{unitText}</label>
              <input id={id} className="cc-input" type="text" inputMode={unit === 'gb' ? 'decimal' : 'numeric'} autoComplete="off" value={editTexts[key]}
                aria-invalid={bad ? true : undefined} aria-describedby={`${id}-hint`}
                onChange={(e) => setEditTexts((t) => ({ ...t, [key]: e.target.value }))} />
              <span id={`${id}-hint`} className="og-ws-meta">{inheritedText(key, selected?.limits ?? null)}</span>
            </div>
          )
        })}
        <button type="submit" className="mf-new-btn" disabled={saving}>{saving ? i18n.t('org.workspaces.saving') : i18n.t('org.workspaces.save')}</button>
        <button type="button" className="btn-secondary" onClick={() => { setEditId(null); setBanner(null) }}>{i18n.t('org.workspaces.cancel')}</button>
      </form>
    )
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
                <span className="og-ws-plan">
                  {overrideCount(r.limitsOverrides) > 0
                    ? i18n.t('org.workspaces.planOverrides', { plan: planLabel(r.plan), count: overrideCount(r.limitsOverrides) })
                    : planLabel(r.plan)}
                </span>
                {r.status === 'active' && sendsDisabled(r.limitsOverrides) && (
                  <span className="chip chip-warn" data-testid="og-ws-disabled">{i18n.t('org.workspaces.sendsDisabled')}</span>
                )}
                <span className="og-ws-meta">{i18n.t('org.workspaces.members', { count: r.memberCount })}</span>
                {r.status !== 'active' && <span className="og-ws-meta">{i18n.t('org.workspaces.statusArchived')}</span>}
              </div>
              <div className="og-ws-meters">
                <Meter label={i18n.t('org.workspaces.storage')} text={storageText(r)} state={storageMeter(r)} testId="og-ws-storage" used={r.storageBytes} allowed={r.storageAllowedBytes} />
                <Meter label={i18n.t('org.workspaces.active')} text={activeText(r)} state={activeMeter(r)} testId="og-ws-active" used={r.activeTransfers} allowed={r.activeTransfersAllowed} />
              </div>
              <p className="og-ws-sent" data-testid="og-ws-sent">{sentText(r)}</p>
              {overrideCount(r.limitsOverrides) > 0 && <p className="og-ws-sent" data-testid="og-ws-overrides">{overrideSummary(r.limitsOverrides)}</p>}
              {r.status === 'active' && editId !== r.id && (
                <div className="og-audit-actions">
                  <button type="button" className="btn-secondary" onClick={() => openEdit(r)}>{i18n.t('org.workspaces.edit')}</button>
                  {r.name !== GENERAL_NAME && (
                    <button type="button" className="btn-secondary" onClick={() => { setArchiveError(null); setArchiveTarget(r) }}>{i18n.t('org.workspaces.archive')}</button>
                  )}
                </div>
              )}
              {r.status === 'active' && editId === r.id && editor(r)}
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
      {archiveTarget !== null && (
        <ConfirmDialog titleId="og-ws-archive-title" title={i18n.t('org.workspaces.archiveTitle', { name: archiveTarget.name })} error={archiveError}
          cancelLabel={i18n.t('org.workspaces.cancel')} confirmLabel={i18n.t('org.workspaces.archive')} busyLabel={i18n.t('org.workspaces.archiving')}
          confirmClassName="pf-modal-confirm" onClose={() => setArchiveTarget(null)} onConfirm={onArchive}>
          <p className="pf-modal-copy">{i18n.t('org.workspaces.archiveBody')}</p>
        </ConfirmDialog>
      )}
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

/** T-040-01-03: reads the caller's organizations from GET /orgs when this tab does not know them yet, then shows the page. */
export default function WorkspacesPage(props: WorkspacesPageProps): ReactElement {
  const { orgId, onSessionExpired } = props
  return (
    <MyOrgGate userId={props.userId} orgId={orgId} onSessionExpired={onSessionExpired}>
      <WorkspacesPageView {...props} />
    </MyOrgGate>
  )
}
