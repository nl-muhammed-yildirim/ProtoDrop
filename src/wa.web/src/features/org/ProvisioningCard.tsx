import { useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { formatDate } from '../../core/i18n/format'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'
import { toastRole } from '../../core/ui/toastRole'
import './provisioningStrings'
import { revokeScimSecret, rotateScimSecret } from './scimApi'
import type { ScimState } from './scimApi'

interface ProvisioningCardProps {
  orgId: string
  scim: ScimState | null
  /** Reloads the Security page state after a change. */
  onChanged: () => void
  onSessionExpired: () => void
}

type Dialog = 'secret' | 'turnOff' | null

const HOUR_MS = 3_600_000

/** Whole hours left until the old secret stops working, rounded up, at least 1. */
export function hoursLeft(expiresAt: string, now: number = Date.now()): number {
  return Math.max(1, Math.ceil((new Date(expiresAt).getTime() - now) / HOUR_MS))
}

/**
 * T-039-03 (F-ENT-002, US-039-03): the Provisioning (SCIM) card on the Security page. Status line, copy of the SCIM base URL, a new
 * secret (shown once), "Revoke old" while a rotation runs, and "Turn off provisioning". The server is the authority; the secret is
 * held in state only while its dialog is open.
 */
export default function ProvisioningCard({ orgId, scim, onChanged, onSessionExpired }: ProvisioningCardProps): ReactElement {
  const [dialog, setDialog] = useState<Dialog>(null)
  const [secret, setSecret] = useState<string | null>(null)
  const [secretCopied, setSecretCopied] = useState(false)
  const [urlCopied, setUrlCopied] = useState(false)
  const [dialogError, setDialogError] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  const active = scim?.active === true
  const rotating = active && scim.previousExpiresAt !== null
  const rejectedNewer = active && scim.lastRejectedAt !== null && (scim.lastSyncAt === null || new Date(scim.lastRejectedAt) > new Date(scim.lastSyncAt))

  let status = i18n.t('org.provisioning.off')
  if (rotating) status = i18n.t('org.provisioning.rotating', { hours: hoursLeft(scim.previousExpiresAt as string) })
  else if (active) status = i18n.t('org.provisioning.active')

  function closeSecret(): void {
    setSecret(null) // the secret leaves memory with its dialog
    setSecretCopied(false)
    setDialog(null)
  }

  async function onNewSecret(): Promise<void> {
    setError(null)
    const res = await rotateScimSecret(orgId)
    if (res.kind === 'ok') {
      setSecret(res.secret)
      setSecretCopied(false)
      setDialog('secret')
      onChanged()
    } else if (res.kind === 'sessionExpired') {
      onSessionExpired()
    } else {
      setError(i18n.t('org.provisioning.error'))
    }
  }

  async function onRevokeOld(): Promise<void> {
    setError(null)
    const res = await revokeScimSecret(orgId, true)
    if (res.kind === 'ok' || res.kind === 'notFound') onChanged()
    else if (res.kind === 'sessionExpired') onSessionExpired()
    else setError(i18n.t('org.provisioning.error'))
  }

  async function onTurnOff(): Promise<void> {
    setDialogError(null)
    const res = await revokeScimSecret(orgId, false)
    if (res.kind === 'ok' || res.kind === 'notFound') {
      setDialog(null)
      onChanged()
    } else if (res.kind === 'sessionExpired') {
      setDialog(null)
      onSessionExpired()
    } else {
      setDialogError(i18n.t('org.provisioning.error'))
    }
  }

  async function copy(text: string, done: (v: boolean) => void): Promise<void> {
    try {
      await navigator.clipboard.writeText(text)
      done(true)
    } catch {
      done(false) // the text stays selectable in its read-only field
    }
  }

  return (
    <div className="og-ws-row" data-testid="og-scim-card">
      <div className="og-ws-head">
        <h3 className="og-ws-name">{i18n.t('org.provisioning.heading')}</h3>
        <span className={active ? 'chip chip-ok' : 'chip'} data-testid="og-scim-status">{status}</span>
        {scim?.stale === true && <span className="chip chip-warn" data-testid="og-scim-stale">{i18n.t('org.provisioning.stale')}</span>}
      </div>
      <p className="og-members-note">{i18n.t('org.provisioning.intro')}</p>
      {active && (
        <p className="og-ws-sent" data-testid="og-scim-last-sync">
          {scim.lastSyncAt === null ? i18n.t('org.provisioning.lastSyncNever') : i18n.t('org.provisioning.lastSync', { date: formatDate(scim.lastSyncAt) })}
        </p>
      )}
      {rejectedNewer && <p className="pf-error" role="alert" data-testid="og-scim-rejected">{i18n.t('org.provisioning.rejectedHint')}</p>}
      {error !== null && <p className="pf-error" role={toastRole('error')}>{error}</p>}
      <div className="og-audit-actions">
        {scim !== null && (
          <button type="button" className="btn-secondary" data-testid="og-scim-copy-url" onClick={() => { void copy(scim.baseUrl, setUrlCopied) }}>
            {i18n.t(urlCopied ? 'org.provisioning.copied' : 'org.provisioning.copyUrl')}
          </button>
        )}
        <button type="button" className="mf-new-btn" data-testid="og-scim-new" onClick={() => { void onNewSecret() }}>{i18n.t('org.provisioning.newSecret')}</button>
        {rotating && <button type="button" className="btn-secondary" data-testid="og-scim-revoke-old" onClick={() => { void onRevokeOld() }}>{i18n.t('org.provisioning.revokeOld')}</button>}
        {active && <button type="button" className="btn-secondary" data-testid="og-scim-off" onClick={() => { setDialogError(null); setDialog('turnOff') }}>{i18n.t('org.provisioning.turnOff')}</button>}
      </div>
      {dialog === 'secret' && secret !== null && (
        <ConfirmDialog titleId="og-scim-secret-title" title={i18n.t('org.provisioning.secretTitle')} error={null}
          cancelLabel={i18n.t('org.provisioning.secretDone')} confirmLabel={i18n.t(secretCopied ? 'org.provisioning.copied' : 'org.provisioning.secretCopy')}
          confirmClassName="btn-primary" onClose={closeSecret} onConfirm={() => copy(secret, setSecretCopied)}>
          <p className="pf-modal-copy">{i18n.t('org.provisioning.secretNote')}</p>
          <input className="cc-input" type="text" readOnly value={secret} aria-label={i18n.t('org.provisioning.secretTitle')} data-testid="og-scim-secret" />
        </ConfirmDialog>
      )}
      {dialog === 'turnOff' && (
        <ConfirmDialog titleId="og-scim-off-title" title={i18n.t('org.provisioning.turnOffTitle')} error={dialogError}
          cancelLabel={i18n.t('org.provisioning.cancel')} confirmLabel={i18n.t('org.provisioning.turnOffConfirm')} busyLabel={i18n.t('org.provisioning.working')}
          confirmClassName="pf-modal-confirm" onClose={() => setDialog(null)} onConfirm={onTurnOff}>
          <p className="pf-modal-copy">{i18n.t('org.provisioning.turnOffBody')}</p>
        </ConfirmDialog>
      )}
    </div>
  )
}
