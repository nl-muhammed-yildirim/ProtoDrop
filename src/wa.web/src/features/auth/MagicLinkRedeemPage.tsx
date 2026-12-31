import { lazy, Suspense, useEffect, useState } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import type { StoredProfile } from '../../core/auth/session'
import { writeSession } from '../../core/auth/session'
import { getTraceParent } from '../../core/traceparent'
import i18n from '../../core/i18n/init'
import { MAGIC_LINK_PATH } from './authRoute'
import { ssoEnforcedOrg, ssoLinkFailure } from './ssoLinkResult'
import type { SsoLinkFailure } from './ssoLinkResult'

// T-038-02 (D-44): the link-failure copy lives in the lazy SSO chunk (TA-8.4 landing budget).
const SsoLinkNotice = lazy(() => import('./SsoSignInPanel').then((m) => ({ default: m.SsoLinkNotice })))
const SsoSignInPanel = lazy(() => import('./SsoSignInPanel')) // US-038-04: the enforced screen

interface MagicLinkRedeemPageProps {
  token: string
  onSignedIn: (p: StoredProfile) => void
}

/** Why a redeem failed: the link itself (400 malformed, 410 used/expired/unknown) or anything else (network, 5xx, 429). */
type RedeemFailure = 'link' | 'error'

type RedeemOutcome = { ok: true; profile: StoredProfile; link: SsoLinkFailure | null } | { ok: false; message: string; failure: RedeemFailure }
  | { ok: false; enforcedOrg: string }

// Single-use tokens: a second POST would 410 and overwrite the success. React StrictMode double-runs effects in dev,
// so the request is memoised per token for the page lifetime (one entry per token per load; never re-POSTed).
const inflight = new Map<string, Promise<RedeemOutcome>>()

async function redeem(token: string): Promise<RedeemOutcome> {
  try {
    const res = await fetch(`${API_BASE}/auth/magic-link/redeem`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      // Cross-origin :5173 -> :8080 — the API's Set-Cookie (wa.session) is dropped without this.
      credentials: 'include',
      body: JSON.stringify({ token }),
    })
    if (res.ok) {
      const dto = (await res.json()) as StoredProfile
      return { ok: true, profile: dto, link: ssoLinkFailure(dto) }
    }

    // Non-2xx: Problem+JSON details verbatim (400 malformed, 410 LINK_EXPIRED) — same rule as AuthPage.
    let message = i18n.t('auth.error.generic')
    let enforcedOrg: string | null = null
    try {
      const body = (await res.json()) as { details?: string; title?: string }
      if (res.status === 403) enforcedOrg = ssoEnforcedOrg(body) // US-038-04 (FR-038-5): the org requires SSO.
      if (body.details) message = body.details
      else if (body.title) message = body.title
    } catch {
      // Non-JSON/unparseable body — keep the generic message.
    }
    if (enforcedOrg !== null) return { ok: false, enforcedOrg }
    return { ok: false, message, failure: res.status === 400 || res.status === 410 ? 'link' : 'error' }
  } catch {
    return { ok: false, message: i18n.t('auth.error.generic'), failure: 'error' }
  }
}

function redeemOnce(token: string): Promise<RedeemOutcome> {
  let p = inflight.get(token)
  if (!p) {
    p = redeem(token)
    inflight.set(token, p)
  }
  return p
}

/**
 * CHORE-magic-link-redeem (FR-008-1, EC-008-3): lands the emailed /auth?ml= link. Redeems the token once,
 * stores the session exactly like password login (writeSession + onSignedIn), and shows the server's error copy otherwise.
 * T-067-03-01 (US-067-03): "Signing you in" while redeeming; a failed link offers a new one; the token leaves the address bar on mount (EC-067-3.1).
 */
export function MagicLinkRedeemPage({ token, onSignedIn }: MagicLinkRedeemPageProps) {
  const [notice, setNotice] = useState<{ result: SsoLinkFailure; profile: StoredProfile } | null>(null)
  const [failure, setFailure] = useState<{ message: string; kind: RedeemFailure } | null>(null)
  const [enforcedOrg, setEnforcedOrg] = useState<string | null>(null)

  useEffect(() => {
    // EC-067-3.1: take the token out of the address bar before the request; App keeps its own `search` state, so this page stays mounted.
    if (new URLSearchParams(window.location.search).has('ml')) window.history.replaceState(null, '', MAGIC_LINK_PATH)
    let active = true
    void redeemOnce(token).then((r) => {
      if (!active) return
      // Outcome consumed: never replay it (a re-mount for the same token must not re-sign-in).
      inflight.delete(token)
      if (r.ok) {
        writeSession(r.profile)
        // Replace (not push) the /auth?ml=<token> entry so Back can't land on the consumed link.
        window.history.replaceState(null, '', '/')
        if (r.link !== null) setNotice({ result: r.link, profile: r.profile }) // D-44: tell why the work account is not connected.
        else onSignedIn(r.profile)
      } else if ('enforcedOrg' in r) {
        window.history.replaceState(null, '', '/auth')
        setEnforcedOrg(r.enforcedOrg)
      } else {
        // Drop the token from the address bar; App's `search` state only refreshes on popstate, so this error UI stays mounted.
        window.history.replaceState(null, '', '/auth')
        setFailure({ message: r.message, kind: r.failure })
      }
    })
    return () => { active = false }
  }, [token, onSignedIn])

  const goToAccount = (): void => {
    window.history.pushState('', '', '/account')
    window.dispatchEvent(new PopStateEvent('popstate'))
  }

  if (enforcedOrg !== null) {
    return (
      <section className="au au-state" aria-label={i18n.t('auth.page.ariaLabel')}>
        <div className="au-card">
          <Suspense fallback={null}><SsoSignInPanel enforcedOrg={enforcedOrg} /></Suspense>
        </div>
      </section>
    )
  }

  if (notice !== null) {
    return (
      <section className="au au-state" aria-label={i18n.t('auth.sso.noticeAria')}>
        <div className="au-card">
          <Suspense fallback={null}><SsoLinkNotice result={notice.result} onContinue={() => onSignedIn(notice.profile)} /></Suspense>
        </div>
      </section>
    )
  }

  if (failure === null) {
    return (
      <section className="au au-state" aria-labelledby="au-redeem-title" aria-busy="true">
        <div className="au-card">
          <h1 id="au-redeem-title" className="au-state-title">{i18n.t('auth.redeem.loadingTitle')}</h1>
          <p className="au-state-body" role="status">{i18n.t('auth.redeem.loadingBody')}</p>
        </div>
      </section>
    )
  }

  const linkFailed = failure.kind === 'link'
  return (
    <section className="au au-state" aria-labelledby="au-redeem-title">
      <div className="au-card">
        <h1 id="au-redeem-title" className="au-state-title">
          {linkFailed ? i18n.t('auth.redeem.failedTitle') : i18n.t('auth.redeem.errorTitle')}
        </h1>
        <p className="au-error" role="alert">{failure.message}</p>
        <p className="au-state-body">
          {linkFailed ? i18n.t('auth.redeem.failedBody') : i18n.t('auth.redeem.errorBody')}
        </p>
        <button type="button" className="btn-primary au-state-action" onClick={goToAccount}>
          {i18n.t('auth.redeem.newLink')}
        </button>
      </div>
    </section>
  )
}

export default MagicLinkRedeemPage
