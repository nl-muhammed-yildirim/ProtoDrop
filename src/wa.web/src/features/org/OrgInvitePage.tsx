import { useRef, useState } from 'react'
import type { MouseEvent, ReactElement } from 'react'

import type { StoredProfile } from '../../core/auth/session'
import i18n from '../../core/i18n/init'
import { isPlainLeftClick } from '../../core/ui/linkClick'
import AuthPage from '../auth/AuthPage'
import { captureInviteToken, clearInviteToken, heldInviteToken } from './inviteToken'
import './memberStrings'
import { acceptInvite } from './orgMembersApi'
import { loadMyOrgs } from './orgMemory'
import { orgSettingsPath } from './orgRoute'

type Result = 'joined' | 'expired' | 'used' | 'wrongAccount' | 'error'

interface OrgInvitePageProps {
  session: StoredProfile | null
  onSignedIn: (p: StoredProfile) => void
  onSessionExpired: () => void
  onNavigate: (path: string) => void
}

const RESULT_KEY: Record<Exclude<Result, 'joined'>, string> = {
  expired: 'org.invite.expired',
  used: 'org.invite.used',
  wrongAccount: 'org.invite.wrongAccount',
  error: 'org.invite.failed',
}

/**
 * T-040-02-02 (F-ENT-003, FR-040-2; AC-040-2): /orgs/invite, the target of the invite email. The token was taken out of the
 * address bar by main.tsx and lives in module memory (inviteToken.ts); it is never rendered, logged or sent anywhere but the
 * accept body. A guest signs in or up inline (the same tab keeps the token); a signed-in user sees which account accepts and
 * clicks Accept (no auto-accept: the token is single-use). A magic-link sign-in opens a new page load and loses the token.
 */
export default function OrgInvitePage({ session, onSignedIn, onSessionExpired, onNavigate }: OrgInvitePageProps): ReactElement {
  const [token] = useState<string | null>(() => {
    captureInviteToken() // fallback when main.tsx did not run (idempotent)
    return heldInviteToken()
  })
  const [result, setResult] = useState<Result | null>(null)
  const [joinedOrgId, setJoinedOrgId] = useState<string | null>(null)
  const [pending, setPending] = useState(false)
  const pendingRef = useRef(false)

  async function onAccept(): Promise<void> {
    const held = heldInviteToken() ?? token
    if (pendingRef.current || held === null) return
    pendingRef.current = true
    setPending(true)
    const outcome = await acceptInvite(held)
    pendingRef.current = false
    setPending(false)
    if (outcome.kind === 'sessionExpired') {
      onSessionExpired() // the page falls back to the guest phase; the token stays held
      return
    }
    if (outcome.kind !== 'wrongAccount' && outcome.kind !== 'error') clearInviteToken()
    if (outcome.kind === 'joined') {
      setJoinedOrgId(outcome.orgId)
      if (session !== null) void loadMyOrgs(session.userId) // T-040-01-03: the account menu shows the new organization
    }
    setResult(outcome.kind)
  }

  const home = (e: MouseEvent<HTMLAnchorElement>): void => {
    if (!isPlainLeftClick(e)) return
    e.preventDefault()
    onNavigate('/')
  }

  const openOrg = (e: MouseEvent<HTMLAnchorElement>): void => {
    if (!isPlainLeftClick(e) || joinedOrgId === null) return
    e.preventDefault()
    onNavigate(orgSettingsPath(joinedOrgId))
  }

  let body: ReactElement
  if (result === 'joined') {
    body = (
      <>
        <p className="cc-gate" role="status">{i18n.t('org.invite.joined')}</p>
        {joinedOrgId !== null && (
          <a className="pf-plan-link" href={orgSettingsPath(joinedOrgId)} onClick={openOrg}>{i18n.t('org.invite.openOrg')}</a>
        )}
        <a className="pf-plan-link" href="/" onClick={home}>{i18n.t('org.invite.home')}</a>
      </>
    )
  } else if (result !== null && result !== 'error' && result !== 'wrongAccount') {
    body = <p className="cc-gate" role="alert">{i18n.t(RESULT_KEY[result])}</p>
  } else if (token === null && heldInviteToken() === null) {
    body = <p className="cc-gate">{i18n.t('org.invite.missing')}</p>
  } else if (session === null) {
    body = (
      <>
        <p className="cc-gate">{i18n.t('org.invite.signInFirst')}</p>
        <AuthPage onSignedIn={onSignedIn} />
      </>
    )
  } else {
    body = (
      <>
        <p className="cc-gate">{i18n.t('org.invite.signedInAs', { email: session.email })}</p>
        {result !== null && <p className="pf-error" role="alert">{i18n.t(RESULT_KEY[result])}</p>}
        <button type="button" className="mf-new-btn" disabled={pending} onClick={() => { void onAccept() }}>{i18n.t('org.invite.accept')}</button>
      </>
    )
  }

  return (
    <div className="cc">
      <div className="cc-card og-invite-card">
        <h1 className="cc-heading">{i18n.t('org.invite.heading')}</h1>
        {body}
      </div>
    </div>
  )
}
