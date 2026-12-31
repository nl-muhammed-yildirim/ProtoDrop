import { Suspense, lazy, useCallback, useEffect, useState } from 'react'
import type { ReactElement, ReactNode } from 'react'

import i18n from '../../core/i18n/init'
import { formatDate } from '../../core/i18n/format'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'
import { toastRole } from '../../core/ui/toastRole'
import { loadIdp, removeIdp, saveIdp, setIdpEnforced, setIdpRequiredGroup } from './idpApi'
import type { IdpConfig, IdpField } from './idpApi'
import MyOrgGate from './MyOrgGate'
import OrgSettingsShell from './OrgSettingsShell'
import { knownOrg } from './orgMemory'
import type { ScimState } from './scimApi'
import './securityStrings'
import { SSO_TEST_MESSAGE_TYPE, parseSsoOutcome, ssoOutcomeKey, ssoTestStartUrl } from './ssoTest'
import type { SsoOutcome } from './ssoTest'

/** US-039-03: the Provisioning card is its own chunk inside this already lazy page, so the landing bundle does not grow. */
const ProvisioningCard = lazy(() => import('./ProvisioningCard'))

interface OrgSecurityPageProps {
  userId: string
  orgId: string
  onNavigate: (path: string) => void
  onSessionExpired: () => void
}

type Banner = { text: string; error: boolean }
type Phase = 'loading' | 'ready' | 'forbidden' | 'failed'
type Dialog = 'connect' | 'remove' | 'enforce' | null

const GROUP_MARK = '\u0001'

/** US-038-05: "Only group X can sign in" with X in bold; the i18n string carries a marker that is split here, so no HTML string is needed. */
function groupStateText(group: string): ReactNode {
  const [before, after] = i18n.t('org.security.groupState', { group: GROUP_MARK }).split(GROUP_MARK)
  return <>{before}<strong>{group}</strong>{after ?? ''}</>
}

/**
 * T-038-01 (F-ENT-001, US-038-01, D10): /org/{orgId}/security. One Microsoft Entra ID row: status, tenant and client, and the
 * Connect/Edit, Test and Remove actions. No client secret exists (public client, PKCE). The server is the authority: this
 * screen only mirrors its answers. Test opens a popup on the API start route and shows the outcome the popup relays back.
 */
function OrgSecurityPageView({ userId, orgId, onNavigate, onSessionExpired }: OrgSecurityPageProps): ReactElement {
  const org = knownOrg(userId, orgId)
  const [phase, setPhase] = useState<Phase>('loading')
  const [entra, setEntra] = useState<IdpConfig | null>(null)
  const [redirectUri, setRedirectUri] = useState('')
  const [scim, setScim] = useState<ScimState | null>(null) // US-039-03: provisioning state from the same GET.
  const [unlinked, setUnlinked] = useState(0) // US-038-04 (D-6 A): active members not yet signed in with the org account.
  const [dialog, setDialog] = useState<Dialog>(null)
  const [tenant, setTenant] = useState('')
  const [client, setClient] = useState('')
  const [group, setGroup] = useState('') // US-038-05: required group as typed.
  const [groupError, setGroupError] = useState(false)
  const [fieldError, setFieldError] = useState<IdpField | null>(null)
  const [dialogError, setDialogError] = useState<string | null>(null)
  const [banner, setBanner] = useState<Banner | null>(null)
  const [outcome, setOutcome] = useState<SsoOutcome | null>(null)
  const [copied, setCopied] = useState(false)

  const load = useCallback(async () => {
    setPhase('loading')
    const res = await loadIdp(orgId)
    if (res.kind === 'ok') { setEntra(res.entra); setGroup(res.entra?.requiredGroup ?? ''); setRedirectUri(res.redirectUri); setUnlinked(res.unlinkedMembers); setScim(res.scim); setPhase('ready') }
    else if (res.kind === 'sessionExpired') onSessionExpired()
    else if (res.kind === 'forbidden' || res.kind === 'notFound') setPhase('forbidden')
    else setPhase('failed')
  }, [orgId, onSessionExpired])

  /** US-039-03: refreshes only the SCIM state after a change, so the rest of the page keeps its edit state. */
  const reloadScim = useCallback(async () => {
    const res = await loadIdp(orgId)
    if (res.kind === 'ok') setScim(res.scim)
    else if (res.kind === 'sessionExpired') onSessionExpired()
  }, [orgId, onSessionExpired])

  useEffect(() => { void load() }, [load])

  useEffect(() => {
    function onMessage(e: MessageEvent): void {
      if (e.origin !== window.location.origin) return // only our own result page may report
      const data = e.data as { type?: unknown; outcome?: unknown } | null
      if (data === null || typeof data !== 'object' || data.type !== SSO_TEST_MESSAGE_TYPE) return
      const parsed = parseSsoOutcome(data.outcome)
      if (parsed !== null) setOutcome(parsed)
    }
    window.addEventListener('message', onMessage)
    return () => window.removeEventListener('message', onMessage)
  }, [])

  function openConnect(): void {
    setTenant(entra?.tenantId ?? '')
    setClient(entra?.clientId ?? '')
    setFieldError(null)
    setDialogError(null)
    setCopied(false)
    setDialog('connect')
  }

  async function onSave(): Promise<void> {
    setFieldError(null)
    setDialogError(null)
    const res = await saveIdp(orgId, tenant.trim(), client.trim())
    if (res.kind === 'ok') {
      setEntra(res.config)
      setOutcome(null)
      setBanner({ text: i18n.t('org.security.savedBanner'), error: false })
      setDialog(null)
    } else if (res.kind === 'validation') {
      setFieldError(res.field)
      if (res.field !== 'tenantId' && res.field !== 'clientId') setDialogError(i18n.t('org.security.errGeneric'))
    } else if (res.kind === 'sessionExpired') {
      setDialog(null)
      onSessionExpired()
    } else {
      setDialogError(i18n.t('org.security.errGeneric'))
    }
  }

  async function onRemove(): Promise<void> {
    setDialogError(null)
    const res = await removeIdp(orgId)
    if (res.kind === 'ok' || res.kind === 'notFound') {
      setEntra(null)
      setOutcome(null)
      setBanner({ text: i18n.t('org.security.removedBanner'), error: false })
      setDialog(null)
    } else if (res.kind === 'sessionExpired') {
      setDialog(null)
      onSessionExpired()
    } else {
      setDialogError(i18n.t('org.security.removeError'))
    }
  }

  /** US-038-04 (FR-038-5): turn enforcement on (after the confirm dialog) or off. Resolves once the call settled; failures surface via the dialog error. */
  async function applyEnforced(enforced: boolean): Promise<void> {
    setDialogError(null)
    const res = await setIdpEnforced(orgId, enforced)
    if (res.kind === 'ok') {
      setEntra(res.config)
      setBanner({ text: i18n.t(enforced ? 'org.security.enforcedBanner' : 'org.security.unenforcedBanner'), error: false })
      setDialog(null)
    } else if (res.kind === 'validation') {
      setDialogError(i18n.t(res.field === 'enforced' ? 'org.security.errEnforceFirst' : 'org.security.errGeneric'))
      if (dialog === null) setBanner({ text: i18n.t(res.field === 'enforced' ? 'org.security.errEnforceFirst' : 'org.security.errGeneric'), error: true })
    } else if (res.kind === 'sessionExpired') {
      setDialog(null)
      onSessionExpired()
    } else {
      setDialogError(i18n.t('org.security.errGeneric'))
      if (dialog === null) setBanner({ text: i18n.t('org.security.errGeneric'), error: true })
    }
  }

  /** US-038-05 (FR-038-4): saves the required group on its own; an empty value clears it and re-opens the tenant. */
  async function onSaveGroup(): Promise<void> {
    setGroupError(false)
    setBanner(null)
    const res = await setIdpRequiredGroup(orgId, group.trim())
    if (res.kind === 'ok') {
      setEntra(res.config)
      setGroup(res.config.requiredGroup ?? '')
      setBanner({ text: i18n.t(res.config.requiredGroup === null ? 'org.security.groupClearedBanner' : 'org.security.groupSavedBanner'), error: false })
    } else if (res.kind === 'validation' && res.field === 'requiredGroup') {
      setGroupError(true)
    } else if (res.kind === 'sessionExpired') {
      onSessionExpired()
    } else {
      setBanner({ text: i18n.t('org.security.errGeneric'), error: true })
    }
  }

  function onTest(): void {
    if (org === null) return
    setOutcome(null)
    setBanner(null)
    const popup = window.open(ssoTestStartUrl(org.slug), 'wa-sso-test', 'popup,width=520,height=720')
    if (popup === null) setBanner({ text: i18n.t('org.security.popupBlocked'), error: true })
  }

  async function onCopy(): Promise<void> {
    try {
      await navigator.clipboard.writeText(redirectUri)
      setCopied(true)
    } catch {
      setCopied(false) // the URI stays selectable in its read-only field
    }
  }

  let content: ReactElement
  if (phase === 'loading') {
    content = <p className="og-members-note" role="status">{i18n.t('org.settings.loading')}</p>
  } else if (phase === 'forbidden') {
    content = <p className="og-members-note" role="alert">{i18n.t('org.security.noAccess')}</p>
  } else if (phase === 'failed') {
    content = (
      <div>
        <p className="pf-error" role="alert">{i18n.t('org.security.loadFailed')}</p>
        <button type="button" className="btn-secondary" onClick={() => { void load() }}>{i18n.t('org.security.retry')}</button>
      </div>
    )
  } else {
    content = (
      <div className="og-ws-row" data-testid="og-idp-entra">
        <div className="og-ws-head">
          <h3 className="og-ws-name">{i18n.t('org.security.entra')}</h3>
          <span className={entra === null ? 'chip' : 'chip chip-ok'} data-testid="og-idp-status">
            {entra === null ? i18n.t('org.security.notConnected') : i18n.t('org.security.connected', { date: formatDate(entra.createdAt) })}
          </span>
          {entra?.enforced === true && <span className="chip chip-info" data-testid="og-idp-enforced">{i18n.t('org.security.enforcedChip')}</span>}
          {entra !== null && !entra.enforced && unlinked > 0 && (
            <span className="chip chip-warn" data-testid="og-idp-unlinked">{i18n.t('org.security.unlinked', { count: unlinked })}</span>
          )}
        </div>
        {entra !== null && (
          <>
            <p className="og-ws-sent">{i18n.t('org.security.tenant', { tenant: entra.tenantId })}</p>
            <p className="og-ws-sent">{i18n.t('org.security.client', { client: entra.clientId })}</p>
          </>
        )}
        {entra !== null && (
          <div data-testid="og-idp-group">
            <label className="pf-label" htmlFor="og-idp-group-input">{i18n.t('org.security.groupLabel')}</label>
            <input id="og-idp-group-input" className="cc-input" type="text" value={group} maxLength={128} autoComplete="off" spellCheck={false}
              aria-invalid={groupError} aria-describedby={groupError ? 'og-idp-group-help og-idp-group-err' : 'og-idp-group-help'}
              onChange={(e) => setGroup(e.target.value)} />
            <p id="og-idp-group-help" className="og-members-note">{i18n.t('org.security.groupHelp')}</p>
            {groupError && <p id="og-idp-group-err" className="pf-error" role="alert">{i18n.t('org.security.errGroup')}</p>}
            <button type="button" className="btn-secondary" data-testid="og-idp-group-save" onClick={() => { void onSaveGroup() }}>{i18n.t('org.security.groupSave')}</button>
            {entra.requiredGroup !== null && (
              <p className="og-ws-sent" data-testid="og-idp-group-state">{groupStateText(entra.requiredGroup)}</p>
            )}
          </div>
        )}
        <div className="og-audit-actions">
          <button type="button" className="mf-new-btn" onClick={openConnect}>{i18n.t(entra === null ? 'org.security.connect' : 'org.security.edit')}</button>
          {entra !== null && <button type="button" className="btn-secondary" onClick={onTest}>{i18n.t('org.security.test')}</button>}
          {entra !== null && (
            <button type="button" className="btn-secondary" data-testid="og-idp-enforce-toggle"
              onClick={() => { if (entra.enforced) { void applyEnforced(false) } else { setDialogError(null); setDialog('enforce') } }}>
              {i18n.t(entra.enforced ? 'org.security.unenforce' : 'org.security.enforce')}
            </button>
          )}
          {entra !== null && (
            <button type="button" className="btn-secondary" onClick={() => { setDialogError(null); setDialog('remove') }}>{i18n.t('org.security.remove')}</button>
          )}
        </div>
        {outcome !== null && (
          <p className={outcome === 'ok' ? 'og-members-note' : 'pf-error'} role={toastRole(outcome === 'ok' ? 'success' : 'error')} data-testid="og-idp-outcome">
            {i18n.t(ssoOutcomeKey(outcome))}
          </p>
        )}
      </div>
    )
  }

  const body = (
    <>
      <h2 className="og-section-heading">{i18n.t('org.security.heading')}</h2>
      <p className="og-members-note">{i18n.t('org.security.intro')}</p>
      {banner !== null && <p className={banner.error ? 'pf-error' : 'og-members-note'} role={toastRole(banner.error ? 'error' : 'success')}>{banner.text}</p>}
      {content}
      {phase === 'ready' && (
        <Suspense fallback={null}>
          <ProvisioningCard orgId={orgId} scim={scim} onChanged={() => { void reloadScim() }} onSessionExpired={onSessionExpired} />
        </Suspense>
      )}
      {dialog === 'connect' && (
        <ConfirmDialog titleId="og-idp-connect-title" title={i18n.t('org.security.connectTitle')} error={dialogError}
          cancelLabel={i18n.t('org.security.cancel')} confirmLabel={i18n.t('org.security.save')} busyLabel={i18n.t('org.security.saving')}
          confirmClassName="btn-primary" onClose={() => setDialog(null)} onConfirm={onSave}>
          <p className="pf-modal-copy">{i18n.t('org.security.help')}</p>
          <div>
            <label className="pf-label" htmlFor="og-idp-tenant">{i18n.t('org.security.tenantLabel')}</label>
            <input id="og-idp-tenant" className="cc-input" type="text" value={tenant} autoComplete="off" spellCheck={false}
              aria-invalid={fieldError === 'tenantId'} aria-describedby={fieldError === 'tenantId' ? 'og-idp-tenant-err' : undefined}
              onChange={(e) => setTenant(e.target.value)} />
            {fieldError === 'tenantId' && <p id="og-idp-tenant-err" className="pf-error" role="alert">{i18n.t('org.security.errTenant')}</p>}
          </div>
          <div>
            <label className="pf-label" htmlFor="og-idp-client">{i18n.t('org.security.clientLabel')}</label>
            <input id="og-idp-client" className="cc-input" type="text" value={client} autoComplete="off" spellCheck={false}
              aria-invalid={fieldError === 'clientId'} aria-describedby={fieldError === 'clientId' ? 'og-idp-client-err' : undefined}
              onChange={(e) => setClient(e.target.value)} />
            {fieldError === 'clientId' && <p id="og-idp-client-err" className="pf-error" role="alert">{i18n.t('org.security.errClient')}</p>}
          </div>
          <div>
            <label className="pf-label" htmlFor="og-idp-redirect">{i18n.t('org.security.redirectLabel')}</label>
            <input id="og-idp-redirect" className="cc-input" type="text" readOnly value={redirectUri} />
            <button type="button" className="btn-secondary" onClick={() => { void onCopy() }}>{i18n.t(copied ? 'org.security.copied' : 'org.security.copy')}</button>
          </div>
        </ConfirmDialog>
      )}
      {dialog === 'remove' && (
        <ConfirmDialog titleId="og-idp-remove-title" title={i18n.t('org.security.removeTitle')} error={dialogError}
          cancelLabel={i18n.t('org.security.cancel')} confirmLabel={i18n.t('org.security.remove')} busyLabel={i18n.t('org.security.removing')}
          confirmClassName="pf-modal-confirm" onClose={() => setDialog(null)} onConfirm={onRemove}>
          <p className="pf-modal-copy">{i18n.t('org.security.removeBody')}</p>
          {entra?.enforced === true && <p className="pf-modal-copy">{i18n.t('org.security.removeEnforcedBody')}</p>}
        </ConfirmDialog>
      )}
      {dialog === 'enforce' && (
        <ConfirmDialog titleId="og-idp-enforce-title" title={i18n.t('org.security.enforceTitle')} error={dialogError}
          cancelLabel={i18n.t('org.security.cancel')} confirmLabel={i18n.t('org.security.enforceConfirm')} busyLabel={i18n.t('org.security.saving')}
          confirmClassName="btn-primary" onClose={() => setDialog(null)} onConfirm={() => applyEnforced(true)}>
          <p className="pf-modal-copy">{i18n.t('org.security.enforceBody')}</p>
          {unlinked > 0 && <p className="pf-modal-copy"><span className="chip chip-warn">{i18n.t('org.security.unlinked', { count: unlinked })}</span></p>}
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
  return <OrgSettingsShell org={org} section="security" onNavigate={onNavigate}>{body}</OrgSettingsShell>
}

/** T-040-01-03: reads the caller's organizations from GET /orgs when this tab does not know them yet, then shows the page. */
export default function OrgSecurityPage(props: OrgSecurityPageProps): ReactElement {
  return (
    <MyOrgGate userId={props.userId} orgId={props.orgId} onSessionExpired={props.onSessionExpired}>
      <OrgSecurityPageView {...props} />
    </MyOrgGate>
  )
}
