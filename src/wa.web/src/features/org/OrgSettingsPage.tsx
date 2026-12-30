import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import MyOrgGate from './MyOrgGate'
import { planNameKey } from '../billing/planUsage'
import OrgSettingsShell from './OrgSettingsShell'
import { knownOrg } from './orgMemory'

interface OrgSettingsPageProps {
  userId: string
  orgId: string
  onNavigate: (path: string) => void
  onSessionExpired?: () => void
}

/**
 * T-040-01-02 (F-ENT-003, FR-040-1): /org/{orgId} Overview, read-only for every role (rename is a later task). The data comes
 * from the in-memory list of GET /orgs (T-040-01-03, loaded by MyOrgGate), so an organization the caller is not in shows the
 * "unavailable" panel.
 */
function OrgSettingsPageView({ userId, orgId, onNavigate }: OrgSettingsPageProps): ReactElement {
  const org = knownOrg(userId, orgId)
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
  const regionText = org.region === 'westeurope' ? i18n.t('org.region.westeurope') : org.region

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
