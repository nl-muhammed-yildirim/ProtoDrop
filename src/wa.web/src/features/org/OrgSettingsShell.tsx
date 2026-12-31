import type { MouseEvent, ReactElement, ReactNode } from 'react'

import i18n from '../../core/i18n/init'
import { isPlainLeftClick } from '../../core/ui/linkClick'
import type { CreatedOrg } from './orgApi'
import './auditLogStrings'
import './memberStrings'
import './securityStrings'
import './workspaceListStrings'
import { orgAuditPath, orgMembersPath, orgSecurityPath, orgSettingsPath, orgWorkspacesPath } from './orgRoute'

/** The settings sections. */
export type OrgSection = 'overview' | 'members' | 'workspaces' | 'security' | 'audit'

/** Nav entries, in render order. `adminOnly` entries are hidden from a plain member (cosmetic; the server is the authority). */
export const ORG_SECTIONS: { section: OrgSection; labelKey: string; path: (orgId: string) => string; adminOnly: boolean }[] = [
  { section: 'overview', labelKey: 'org.settings.overview', path: orgSettingsPath, adminOnly: false },
  { section: 'members', labelKey: 'org.settings.members', path: orgMembersPath, adminOnly: true },
  { section: 'workspaces', labelKey: 'org.settings.workspaces', path: orgWorkspacesPath, adminOnly: false },
  { section: 'audit', labelKey: 'org.settings.audit', path: orgAuditPath, adminOnly: true },
  { section: 'security', labelKey: 'org.settings.security', path: orgSecurityPath, adminOnly: true },
]

interface OrgSettingsShellProps {
  org: CreatedOrg
  section: OrgSection
  onNavigate: (path: string) => void
  children: ReactNode
}

/**
 * T-040-01-02 (F-ENT-003): the organization settings frame, same layout as AdminShell: left nav + content. The header shows
 * the organization name and the caller's role chip. The role chip is cosmetic; the server stays the authority.
 */
export default function OrgSettingsShell({ org, section, onNavigate, children }: OrgSettingsShellProps): ReactElement {
  const follow = (path: string) => (e: MouseEvent<HTMLAnchorElement>) => {
    if (!isPlainLeftClick(e)) return
    e.preventDefault()
    onNavigate(path)
  }
  const roleKey = org.role === 'orgAdmin' ? 'org.settings.roleOrgAdmin' : 'org.settings.roleMember'

  return (
    <div className="og-layout">
      <nav className="og-nav" aria-label={i18n.t('org.settings.navLabel')}>
        {ORG_SECTIONS.filter((s) => !s.adminOnly || org.role === 'orgAdmin').map((s) => {
          const path = s.path(org.id)
          return (
            <a key={s.section} className="og-nav-item" href={path} aria-current={s.section === section ? 'page' : undefined} onClick={follow(path)}>
              {i18n.t(s.labelKey)}
            </a>
          )
        })}
      </nav>
      <div className="og-content">
        <div className="og-header">
          <h1 className="cc-heading">{org.name}</h1>
          <span className="og-role">{i18n.t(roleKey)}</span>
        </div>
        {children}
      </div>
    </div>
  )
}
