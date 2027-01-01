import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import type { StoredProfile } from '../../core/auth/session'
import i18n from '../../core/i18n/init'
import MyOrgGate from './MyOrgGate'
import './memberStrings'
import OrgMembersTable from './OrgMembersTable'
import type { MemberRow } from './OrgMembersTable'
import OrgSettingsShell from './OrgSettingsShell'
import { inviteMembers, listMembers } from './orgMembersApi'
import type { MemberRole, OrgMemberItem } from './orgMembersApi'
import { knownOrg, updateKnownRole } from './orgMemory'
import { fetchWorkspaces } from './workspacesApi'
import type { WorkspaceRow } from './workspacesApi'
import { cachedWorkspaces, rememberWorkspaces } from './workspacesCache'

interface OrgMembersPageProps {
  profile: StoredProfile
  orgId: string
  onNavigate: (path: string) => void
  onSessionExpired: () => void
}

type ListState =
  | { kind: 'loading' }
  | { kind: 'ready'; rows: MemberRow[] }
  | { kind: 'failed' }
  | { kind: 'forbidden' }
  | { kind: 'notFound' }

function toRow(item: OrgMemberItem, selfId: string): MemberRow {
  const expired = item.status === 'invited' && item.expiresAt !== null && Date.parse(item.expiresAt) <= Date.now()
  return {
    key: item.userId ?? `invite-${item.inviteId ?? ''}`, userId: item.userId, self: item.userId === selfId, name: item.name, email: item.email,
    role: item.role, status: expired ? 'expired' : item.status, joinedAt: item.joinedAt, lastActiveAt: null, expiresAt: item.expiresAt,
    workspaceId: item.workspaceId, provisioned: item.provisioned,
  }
}

/**
 * T-040-02-02 / T-040-02-03 (F-ENT-003, FR-040-2/3/4): /org/{orgId}/members. An orgAdmin reads the rows (members, left members and
 * open invites) from GET /orgs/{orgId}/members (TA-4.2 #52) and the page reads them again after an invite, a role change or a
 * remove. T-043-01-03: each active row also gets a workspace select (options from #68, cached 30 s; move = #71). Not an orgAdmin: copy only, no control and no request (cosmetic; the server stays the authority).
 */
function OrgMembersPageView({ profile, orgId, onNavigate, onSessionExpired }: OrgMembersPageProps): ReactElement {
  const userId = profile.userId
  const [, setTick] = useState(0)
  const [list, setList] = useState<ListState>({ kind: 'loading' })
  const [reloadKey, setReloadKey] = useState(0)
  const [emails, setEmails] = useState('')
  const [pending, setPending] = useState(false)
  const pendingRef = useRef(false) // double-submit guard that holds even before React re-renders
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null)
  const [alreadyLine, setAlreadyLine] = useState<string | null>(null)
  const [workspaces, setWorkspaces] = useState<WorkspaceRow[] | null>(null)

  const org = knownOrg(userId, orgId)
  const isAdmin = org !== null && org.role === 'orgAdmin'

  useEffect(() => {
    if (!isAdmin) return
    const ac = new AbortController()
    void listMembers(orgId, ac.signal).then((outcome) => {
      if (ac.signal.aborted) return
      if (outcome.kind === 'ok') setList({ kind: 'ready', rows: outcome.items.map((i) => toRow(i, userId)) })
      else if (outcome.kind === 'sessionExpired') onSessionExpired()
      else setList(outcome.kind === 'forbidden' ? { kind: 'forbidden' } : outcome.kind === 'notFound' ? { kind: 'notFound' } : { kind: 'failed' })
    })
    return () => ac.abort()
  }, [orgId, userId, isAdmin, reloadKey])

  useEffect(() => {
    if (!isAdmin) return
    let live = true
    const hit = cachedWorkspaces(userId, orgId)
    if (hit !== null) {
      setWorkspaces(hit)
    } else {
      void fetchWorkspaces(orgId).then((outcome) => {
        if (!live) return
        if (outcome.kind === 'list') {
          rememberWorkspaces(userId, orgId, outcome.items)
          setWorkspaces(outcome.items)
        } else {
          setWorkspaces(null) // a 401 is reported by the members list itself; no select without options
        }
      })
    }
    return () => { live = false }
  }, [orgId, userId, isAdmin])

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

  function onRowsChange(next: MemberRow[]): void {
    setList({ kind: 'ready', rows: next })
    setReloadKey((k) => k + 1)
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
      setReloadKey((k) => k + 1)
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
      {list.kind === 'loading' && <p className="og-members-note" role="status">{i18n.t('org.settings.loading')}</p>}
      {list.kind === 'failed' && <p className="pf-error" role="alert">{i18n.t('org.members.listFailed')}</p>}
      {list.kind === 'forbidden' && <p className="cc-gate">{i18n.t('org.members.noAccess')}</p>}
      {list.kind === 'notFound' && <p className="cc-gate">{i18n.t('org.settings.unavailable')}</p>}
      {list.kind === 'ready' && (
        <OrgMembersTable orgId={orgId} rows={list.rows} onRowsChange={onRowsChange} onSessionExpired={onSessionExpired} onOwnRoleChange={onOwnRoleChange} workspaces={workspaces} />
      )}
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
