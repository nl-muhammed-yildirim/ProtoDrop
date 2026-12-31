import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import type { StoredProfile } from '../../core/auth/session'
import { writeSession } from '../../core/auth/session'
import i18n from '../../core/i18n/init'
import { getTraceParent } from '../../core/traceparent'
import type { SsoLinkFailure } from './ssoLinkResult'
import { parseSsoSignIn, ssoLinkFailureKey, ssoOutcomeKey, ssoSignInStartUrl } from './ssoSignIn'
import './ssoSignInStrings'

interface SsoSignInPanelProps {
  /** Called with the profile of the signed-in member after `?sso=signed_in`; App stores it and moves to My Files. */
  onSsoSignedIn?: (p: StoredProfile) => void
  /** US-038-04: the org slug of a 403 SSO_ENFORCED answer; replaces `?org=` and shows why only the work account works. */
  enforcedOrg?: string
}

/**
 * US-038-02 (F-ENT-001, FR-038-1): "Sign in with your organization account" on the /account sign-in page. The button shows
 * only when the address carries `?org=<slug>` (no org lookup exists yet, so the generic label is used). The callback comes
 * back here with `?sso=<outcome>`: `signed_in` loads the profile from GET /auth/me (the wa.session cookie is already set),
 * `link_required` explains the D-44 link step (a normal sign-in in this browser connects the work account), and every other
 * outcome shows a friendly inline panel with a retry button. Lazy chunk: loaded only when `org` or `sso` is present.
 */
export function SsoSignInPanel({ onSsoSignedIn, enforcedOrg }: SsoSignInPanelProps) {
  const parsed = parseSsoSignIn(window.location.search)
  const org = enforcedOrg ?? parsed.org
  const outcome = enforcedOrg === undefined ? parsed.outcome : null
  const [busy, setBusy] = useState(false)
  const [meFailed, setMeFailed] = useState(false)

  useEffect(() => {
    if (outcome !== 'signed_in') return
    let cancelled = false
    void (async () => {
      try {
        const res = await fetch(`${API_BASE}/auth/me`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
        if (!res.ok) throw new Error('me')
        const dto = (await res.json()) as StoredProfile
        const profile: StoredProfile = { userId: dto.userId, email: dto.email, displayName: dto.displayName, theme: dto.theme, planCode: dto.planCode }
        if (cancelled) return
        writeSession(profile)
        onSsoSignedIn?.(profile)
      } catch {
        if (!cancelled) setMeFailed(true)
      }
    })()
    return () => { cancelled = true }
  }, [outcome, onSsoSignedIn])

  const start = (): void => {
    if (org === null) return
    setBusy(true)
    window.location.assign(ssoSignInStartUrl(org))
  }

  const shown = outcome === 'signed_in' && meFailed ? 'state_mismatch' : outcome
  const button = org !== null && shown !== 'signed_in' && shown !== 'link_required' && (
    <button type="button" className="au-ghost-btn" disabled={busy} onClick={start}>
      {busy ? i18n.t('auth.sso.busy') : shown === null ? i18n.t('auth.sso.button') : i18n.t('auth.sso.retry')}
    </button>
  )

  let message: ReactNode = null
  if (enforcedOrg !== undefined) message = <p className="au-helper" role="status">{i18n.t('auth.sso.enforced')}</p>
  else if (shown === 'signed_in') message = <p className="au-helper" role="status">{i18n.t(ssoOutcomeKey('signed_in'))}</p>
  else if (shown === 'link_required') message = <p className="au-helper" role="status">{i18n.t(ssoOutcomeKey('link_required'))}</p>
  else if (shown !== null) message = <p className="au-error" role="alert">{i18n.t(ssoOutcomeKey(shown))}</p>

  return (
    <div className="au-sso">
      {message}
      {button}
    </div>
  )
}

interface SsoLinkNoticeProps {
  /** The failure value the sign-in returned in `ssoLink`. */
  result: SsoLinkFailure
  /** Leaves the notice and goes on as the signed-in person. */
  onContinue: () => void
}

/**
 * T-038-02 (D-44): shown after a password or magic-link sign-in whose wa.sso.link step did not connect the work account.
 * Generic copy only (no email, account or identity-provider detail); the person is already signed in and continues from here.
 */
export function SsoLinkNotice({ result, onContinue }: SsoLinkNoticeProps) {
  const continueRef = useRef<HTMLButtonElement>(null)
  useEffect(() => { continueRef.current?.focus() }, []) // The submit button that held focus is gone; keep focus in the page.
  return (
    <div className="au-sso">
      <p className="au-error" role="alert">{i18n.t(ssoLinkFailureKey(result))}</p>
      <button type="button" className="au-ghost-btn" ref={continueRef} onClick={onContinue}>{i18n.t('auth.sso.continue')}</button>
    </div>
  )
}

export default SsoSignInPanel
