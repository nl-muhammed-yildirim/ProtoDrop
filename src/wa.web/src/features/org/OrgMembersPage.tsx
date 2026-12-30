import { useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import type { StoredProfile } from '../../core/auth/session'
import i18n from '../../core/i18n/init'
import MyOrgGate from './MyOrgGate'
import './memberStrings'
import OrgMembersTable from './OrgMembersTable'
import type { MemberRow } from './OrgMembersTable'
import OrgSettingsShell from './OrgSettingsShell'
import { inviteMembers } from './orgMembersApi'
import type { MemberRole } from './orgMembersApi'
import { knownInvites, knownOrg, rememberInvites, updateKnownRole } from './orgMemory'

interface OrgMembersPageProps {
  profile: StoredProfile
  orgId: string
  onNavigate: (path: string) => void
  onSessionExpired: () => void
}

/**
 * T-040-02-02 (F-ENT-003, FR-040-2/3/4): /org/{orgId}/members. There is no member list route yet, so the rows are the caller
 * (session + remembered org), the invites sent from this tab and the rows removed in this tab; the list-gap note says so.
 * Not an orgAdmin: copy only, no control (cosmetic; the server stays the authority).
 */
function OrgMembersPageView({ profile, orgId, onNavigate, onSessionExpired }: OrgMembersPageProps): ReactElement {
  const userId = profile.userId
  const [, setTick] = useState(0)
  const [changes, setChanges] = useState<Record<string, MemberRow>>({})
  const [emails, setEmails] = useState('')
  const [pending, setPending] = useState(false)
  const pendingRef = useRef(false) // double-submit guard that holds even before React re-renders
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null)
  const [alreadyLine, setAlreadyLine] = useState<string | null>(null)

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

  if (org.role !== 'orgAdmin') {
    return (
      <OrgSettingsShell org={org} section="members" onNavigate={onNavigate}>
        <p className="cc-gate">{i18n.t('org.members.noAccess')}</p>
      </OrgSettingsShell>
    )
  }

  const now = Date.now()
  const selfRow: MemberRow = changes.self ?? {
    key: 'self', userId, self: true, name: profile.displayName, email: profile.email,
    role: org.role as MemberRole, status: 'active', joinedAt: null, lastActiveAt: null, expiresAt: null,
  }
  const inviteRows: MemberRow[] = knownInvites(userId, orgId).map((i) => changes[i.inviteId] ?? {
    key: i.inviteId, userId: null, self: false, name: null, email: i.email, role: null,
    status: Date.parse(i.expiresAt) <= now ? 'expired' : 'invited', joinedAt: null, lastActiveAt: null, expiresAt: i.expiresAt,
  })
  const rows = [selfRow, ...inviteRows]

  function onRowsChange(next: MemberRow[]): void {
    const map: Record<string, MemberRow> = {}
    for (const r of next) map[r.key] = r
    setChanges(map)
  }

  function onOwnRoleChange(role: MemberRole): void {
    updateKnownRole(userId, orgId, role)
    setTick((t) => t + 1)
  }

  async function onSubmit(e: FormEvent): Promise<void> {
    e.preventDefault()
    if (pendingRef.current || emails.trim() === '') return
    pendingRef.current = true
    setPending(true)
    setMessage(null)
    setAlreadyLine(null)
    const outcome = await inviteMembers(orgId, emails)
    pendingRef.current = false
    setPending(false)
    if (outcome.kind === 'sent') {
      rememberInvites(userId, orgId, outcome.invites)
      setEmails('')
      setMessage({ text: i18n.t('org.members.invitesSent', { count: outcome.invites.length }), error: false })
      if (outcome.alreadyMembers.length > 0) setAlreadyLine(i18n.t('org.members.alreadyMembers', { emails: outcome.alreadyMembers.join(', ') }))
    } else if (outcome.kind === 'sessionExpired') {
      onSessionExpired()
    } else {
      const key = outcome.kind === 'selfInvite' ? 'org.members.selfInvite' : outcome.kind === 'invalid' ? 'org.members.invalid'
        : outcome.kind === 'forbidden' ? 'org.members.noAccess' : 'org.members.failed'
      setMessage({ text: i18n.t(key), error: true })
    }
  }

  return (
    <OrgSettingsShell org={org} section="members" onNavigate={onNavigate}>
      <h2 className="og-section-heading">{i18n.t('org.members.heading')}</h2>
      <form className="og-invite" onSubmit={(e) => { void onSubmit(e) }} noValidate>
        <label className="pf-label" htmlFor="og-invite-emails">{i18n.t('org.members.inviteLabel')}</label>
        <div className="og-invite-row">
          <input id="og-invite-emails" className="cc-input" type="text" value={emails} autoComplete="off" spellCheck={false}
            aria-describedby="og-invite-help" onChange={(e) => setEmails(e.target.value)} />
          <button type="submit" className="mf-new-btn" disabled={pending}>{i18n.t('org.members.inviteSubmit')}</button>
        </div>
        <p id="og-invite-help" className="og-invite-help">{i18n.t('org.members.inviteHelp')}</p>
        {message !== null && (message.error
          ? <p className="pf-error" role="alert">{message.text}</p>
          : <p className="og-members-note" role="status">{message.text}</p>)}
        {alreadyLine !== null && <p className="og-members-note">{alreadyLine}</p>}
      </form>
      <p className="og-members-note">{i18n.t('org.members.listGap')}</p>
      <OrgMembersTable orgId={orgId} rows={rows} onRowsChange={onRowsChange} onSessionExpired={onSessionExpired} onOwnRoleChange={onOwnRoleChange} />
    </OrgSettingsShell>
  )
}

/** T-040-01-03: reads the caller's organizations from GET /orgs when this tab does not know them yet, then shows the page. */
export default function OrgMembersPage(props: OrgMembersPageProps): ReactElement {
  const { orgId, onSessionExpired } = props
  return (
    <MyOrgGate userId={props.profile.userId} orgId={orgId} onSessionExpired={onSessionExpired}>
      <OrgMembersPageView {...props} />
    </MyOrgGate>
  )
}
