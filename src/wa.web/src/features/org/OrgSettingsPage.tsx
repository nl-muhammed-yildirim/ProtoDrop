import { useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import MyOrgGate from './MyOrgGate'
import { planNameKey } from '../billing/planUsage'
import OrgSettingsShell from './OrgSettingsShell'
import { ORG_NAME_MAX } from './orgApi'
import { knownOrg, rememberOrg } from './orgMemory'
import { renameOrganization } from './orgRenameApi'
import './overviewStrings'

interface OrgSettingsPageProps {
  userId: string
  orgId: string
  onNavigate: (path: string) => void
  onSessionExpired?: () => void
}

/**
 * T-040-01-02 (F-ENT-003, FR-040-1): /org/{orgId} Overview, read-only for a member; an OrgAdmin can rename (T-040-01-04). The data comes
 * from the in-memory list of GET /orgs (T-040-01-03, loaded by MyOrgGate), so an organization the caller is not in shows the
 * "unavailable" panel.
 */
function OrgSettingsPageView({ userId, orgId, onNavigate, onSessionExpired }: OrgSettingsPageProps): ReactElement {
  const org = knownOrg(userId, orgId)
  const [editing, setEditing] = useState(false)
  const [draft, setDraft] = useState('')
  const [saving, setSaving] = useState(false)
  const [message, setMessage] = useState<{ key: string; alert: boolean } | null>(null)
  if (org === null) {
    return (
      <div className="cc">
        <div className="cc-card og-unavailable">
          <p className="cc-gate">{i18n.t('org.settings.unavailable')}</p>
        </div>
      </div>
    )
  }

  const planKey = planNameKey(org.plan)
  const isAdmin = org.role === 'orgAdmin' // cosmetic; the server is the authority
  const regionText = org.region === 'westeurope' ? i18n.t('org.region.westeurope') : org.region

  const startEdit = (): void => {
    setDraft(org.name)
    setEditing(true)
    setMessage(null)
  }

  const onSave = async (e: FormEvent): Promise<void> => {
    e.preventDefault()
    if (saving) return
    const name = draft.replace(/[\r\n]+/g, ' ').trim()
    if (name.length === 0) { setMessage({ key: 'org.create.nameRequired', alert: true }); return }
    if (name.length > ORG_NAME_MAX) { setMessage({ key: 'org.create.nameTooLong', alert: true }); return }
    setSaving(true)
    setMessage(null)
    const outcome = await renameOrganization(orgId, name)
    setSaving(false)
    if (outcome.kind === 'saved') {
      rememberOrg(userId, outcome.org)
      setEditing(false)
      setMessage({ key: 'org.overview.saved', alert: false })
    } else if (outcome.kind === 'sessionExpired') {
      onSessionExpired?.()
    } else if (outcome.kind === 'forbidden') {
      setEditing(false)
      setMessage({ key: 'org.overview.noAccess', alert: true })
    } else if (outcome.kind === 'notFound') {
      setMessage({ key: 'org.settings.unavailable', alert: true })
    } else {
      setMessage({ key: 'org.overview.failed', alert: true })
    }
  }

  return (
    <OrgSettingsShell org={org} section="overview" onNavigate={onNavigate}>
      <dl className="og-overview">
        <dt>{i18n.t('org.overview.nameLabel')}</dt>
        <dd>{org.name}</dd>
        <dt>{i18n.t('org.overview.slugLabel')}</dt>
        <dd>{org.slug}</dd>
        <dt>{i18n.t('org.overview.planLabel')}</dt>
        <dd>{planKey ? i18n.t(planKey) : org.plan}</dd>
        <dt>{i18n.t('org.overview.regionLabel')}</dt>
        <dd>{regionText}</dd>
      </dl>
      {isAdmin && !editing && (
        <button type="button" className="btn-secondary" onClick={startEdit}>{i18n.t('org.overview.edit')}</button>
      )}
      {isAdmin && editing && (
        <form className="og-ws-form" aria-label={i18n.t('org.overview.edit')} noValidate onSubmit={(e) => { void onSave(e) }}>
          <label className="pf-label" htmlFor="og-org-name">{i18n.t('org.overview.nameLabel')}</label>
          <input
            id="og-org-name"
            className="cc-input"
            type="text"
            value={draft}
            maxLength={ORG_NAME_MAX}
            autoComplete="off"
            onChange={(e) => setDraft(e.target.value)}
          />
          <button type="submit" className="mf-new-btn" disabled={saving}>{i18n.t(saving ? 'org.overview.saving' : 'org.overview.save')}</button>
          <button type="button" className="btn-secondary" onClick={() => { setEditing(false); setMessage(null) }}>{i18n.t('org.overview.cancel')}</button>
        </form>
      )}
      {message !== null && (
        <p className="og-invite-help" role={message.alert ? 'alert' : 'status'}>{i18n.t(message.key, { max: ORG_NAME_MAX })}</p>
      )}
    </OrgSettingsShell>
  )
}

/** T-040-01-03: reads the caller's organizations from GET /orgs when this tab does not know them yet, then shows the page. */
export default function OrgSettingsPage(props: OrgSettingsPageProps): ReactElement {
  const { orgId, onSessionExpired } = props
  return (
    <MyOrgGate userId={props.userId} orgId={orgId} onSessionExpired={onSessionExpired}>
      <OrgSettingsPageView {...props} />
    </MyOrgGate>
  )
}
