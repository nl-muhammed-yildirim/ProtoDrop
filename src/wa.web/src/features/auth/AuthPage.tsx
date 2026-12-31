import { lazy, Suspense, useEffect, useRef, useState } from 'react'
import type { KeyboardEvent } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import type { StoredProfile } from '../../core/auth/session'
import { writeSession } from '../../core/auth/session'
import { getTraceParent } from '../../core/traceparent'
import { getGuestLimits } from '../../core/upload/planLimits'
import i18n from '../../core/i18n/init'
import { RESEND_COOLDOWN_SECONDS } from './resendCooldown'
import { ssoEnforcedOrg, ssoLinkFailure } from './ssoLinkResult'
import type { SsoLinkFailure } from './ssoLinkResult'

// US-038-02: the work-account sign-in lives in its own chunk (strings and helpers included), loaded only when the address
// carries ?org= or ?sso= (TA-8.4 landing budget).
const SsoSignInPanel = lazy(() => import('./SsoSignInPanel'))
const SsoLinkNotice = lazy(() => import('./SsoSignInPanel').then((m) => ({ default: m.SsoLinkNotice })))

interface AuthPageProps {
  onSignedIn: (p: StoredProfile) => void
  /** US-038-02: called after a work-account sign-in came back signed in; only the /account route passes it. */
  onSsoSignedIn?: (p: StoredProfile) => void
}

type Tab = 'sign-in' | 'sign-up'
type Phase = 'form' | 'link-sent'
type LinkFlow = 'magic-link' | 'forgot-password'
interface FormError {
  message: string
  at: 'link' | 'password' // which action failed — the error renders under that button.
}

// T-008-03: fixed local port, no proxy, base from VITE_WA_API_BASE (CHORE-deploy-hardening) (StagingList DRAFT_ENDPOINT precedent).

/** Problem+JSON details verbatim → title → generic. No client code mapping; never says whether an account exists. */
function readProblemDetail(body: unknown): string {
  const b = body as { details?: string; title?: string } | null // null = non-JSON/unparseable response: generic fallback.
  return b?.details || b?.title || i18n.t('auth.error.generic')
}

/** POST the email-only link request. Returns null on 2xx, else the message to show. Requests are unchanged since T-008-03. */
async function requestLink(flow: LinkFlow, address: string): Promise<string | null> {
  try {
    const res = await fetch(`${API_BASE}/auth/${flow}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
      // forgot-password has always sent credentials; magic-link never did — kept byte-for-byte.
      ...(flow === 'forgot-password' ? { credentials: 'include' as const } : {}),
      body: JSON.stringify({ email: address }),
    })
    return res.ok ? null : readProblemDetail(await res.json().catch(() => null))
  } catch {
    return i18n.t('auth.error.generic')
  }
}

/**
 * T-008-03 / T-067-01-01 (UI-Reference §5.5): auth screen at /account. Email + "Email me a sign-in link" come first,
 * password sign-in below (US-067-01 AC-067-1.1), next to a benefits column. Mode pills switch copy only (same fields,
 * FR-008-3). Inline email/password validation BEFORE any fetch (FR-008-5); password action → POST /auth/signup or
 * /auth/login, 2xx → writeSession(DTO) + onSignedIn (App navigates home via pushState+popstate — AuthPage never calls
 * location.assign); non-2xx Problem+JSON details rendered verbatim (no client code mapping, no "user not found").
 * Link flows (magic link, forgot password) → "Link sent to {email}" state with a working resend after the cooldown
 * (AC-067-1.2), form removed entirely. Enter binds to the action next to the focused field (EC-067-1.3).
 */
export function AuthPage({ onSignedIn, onSsoSignedIn }: AuthPageProps) {
  const showSso = new URLSearchParams(window.location.search).has('org') || new URLSearchParams(window.location.search).has('sso')
  const [tab, setTab] = useState<Tab>('sign-in')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [formError, setFormError] = useState<FormError | null>(null) // form-level message (non-2xx details verbatim).
  const [linkNotice, setLinkNotice] = useState<{ result: SsoLinkFailure; profile: StoredProfile } | null>(null) // D-44: signed in, work account not connected.
  const [enforcedOrg, setEnforcedOrg] = useState<string | null>(null) // US-038-04: 403 SSO_ENFORCED — only the work-account button remains.
  const [phase, setPhase] = useState<Phase>('form')
  const [sentEmail, setSentEmail] = useState('')
  const [sentFlow, setSentFlow] = useState<LinkFlow>('magic-link')
  const [forgotActive, setForgotActive] = useState(false) // email-only sub-phase hides the password block, shows "Send link".
  const [cooldownRemaining, setCooldownRemaining] = useState<number | null>(null)
  const cooldownRef = useRef<number | null>(null)

  // T-016-03 (D-7): route-change focus — the email field is this page's primary input; focus it on mount.
  const emailRef = useRef<HTMLInputElement>(null)
  const sentHeadingRef = useRef<HTMLHeadingElement>(null)
  useEffect(() => { emailRef.current?.focus() }, [])

  // The link-sent heading names the address; focus it when the state opens so focus does not drop to body.
  useEffect(() => {
    if (phase === 'link-sent') sentHeadingRef.current?.focus()
  }, [phase])

  // 1 s setInterval decrement; at 0 → null re-enables. Uses a ref so the interval is managed imperatively.
  const startCooldown = (): void => {
    setCooldownRemaining(RESEND_COOLDOWN_SECONDS)
    if (cooldownRef.current !== null) window.clearInterval(cooldownRef.current)
    cooldownRef.current = window.setInterval(() => {
      setCooldownRemaining((prev) => {
        if (prev === null) return null
        const next = prev - 1
        return next > 0 ? next : null // re-enable at the last tick boundary.
      })
    }, 1000)
  }

  // Only clean up the interval on unmount, not when phase changes.
  useEffect(() => {
    return () => {
      if (cooldownRef.current !== null) {
        window.clearInterval(cooldownRef.current)
      }
    }
  }, [])

  const isValidEmail = (value: string): boolean => {
    const trimmed = value.trim()
    return trimmed.length > 0 && trimmed.includes('@')
  }

  const isShortPassword = (value: string): boolean => value.length < 8 // FR-008-5.

  const sendLink = async (flow: LinkFlow): Promise<void> => {
    setFormError(null)
    if (!isValidEmail(email)) {
      setFormError({ message: i18n.t('auth.error.invalidEmail'), at: 'link' })
      return
    }
    const failure = await requestLink(flow, email)
    if (failure === null) {
      // Same state for every address — the client never branches on whether an account exists (AC-067-1.3).
      setSentEmail(email)
      setSentFlow(flow)
      setPhase('link-sent')
      startCooldown()
      return
    }
    setFormError({ message: failure, at: 'link' })
  }

  const submitPassword = async (): Promise<void> => {
    setFormError(null)
    if (!isValidEmail(email)) {
      setFormError({ message: i18n.t('auth.error.invalidEmail'), at: 'password' })
      return
    }
    if (isShortPassword(password)) {
      setFormError({ message: i18n.t('auth.error.shortPassword'), at: 'password' })
      return
    }

    try {
      const res = await fetch(tab === 'sign-up' ? `${API_BASE}/auth/signup` : `${API_BASE}/auth/login`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', traceparent: getTraceParent() },
        // Cross-origin :5173 → :8080 — the API's Set-Cookie (wa.session) is dropped without this.
        credentials: 'include',
        body: JSON.stringify({ email, password }),
      })
      if (res.ok) {
        const dto = (await res.json()) as StoredProfile
        writeSession(dto) // client persistence (T-008-03 NOTES).
        const failure = ssoLinkFailure(dto)
        if (failure !== null) { setLinkNotice({ result: failure, profile: dto }); return } // D-44: tell why before leaving.
        onSignedIn(dto) // App navigates home via pushState+popstate.
        return
      }
      // Non-2xx: render Problem+JSON details verbatim in the form-level region.
      const body: unknown = await res.json().catch(() => null)
      const enforced = res.status === 403 ? ssoEnforcedOrg(body) : null
      if (enforced !== null) { setEnforcedOrg(enforced); return } // US-038-04 (AC-038-3): password form hidden, org button only.
      setFormError({ message: readProblemDetail(body), at: 'password' })
    } catch {
      setFormError({ message: i18n.t('auth.error.generic'), at: 'password' })
    }
  }

  const resend = async (): Promise<void> => {
    setFormError(null)
    const failure = await requestLink(sentFlow, sentEmail)
    if (failure === null) {
      startCooldown()
      sentHeadingRef.current?.focus()
      return
    }
    setFormError({ message: failure, at: 'link' })
  }

  const switchTab = (next: Tab): void => {
    setTab(next)
    setForgotActive(false)
    setFormError(null)
  }

  // EC-067-1.3: Enter runs the action next to the focused field. Buttons are type="button"; native implicit submission
  // would always pick the first one, which is wrong for the password field.
  const onEmailKeyDown = (e: KeyboardEvent<HTMLInputElement>): void => {
    if (e.key !== 'Enter' || e.nativeEvent.isComposing) return
    e.preventDefault()
    void sendLink(forgotActive ? 'forgot-password' : 'magic-link')
  }

  const onPasswordKeyDown = (e: KeyboardEvent<HTMLInputElement>): void => {
    if (e.key !== 'Enter' || e.nativeEvent.isComposing) return
    e.preventDefault()
    void submitPassword()
  }

  const errorEl = formError && (
    <p className="au-error" role="alert" id="auth-form-error">{formError.message}</p>   // T-016-03 (EC-016-4): aria-describedby target for both inputs.
  )
  const describedBy = formError ? 'auth-form-error' : undefined   // T-016-03 (EC-016-4): link the form-level error to both inputs.

  if (linkNotice !== null) {
    return (
      <section className="au" aria-label={i18n.t('auth.sso.noticeAria')}>
        <div className="au-card">
          <Suspense fallback={null}><SsoLinkNotice result={linkNotice.result} onContinue={() => onSignedIn(linkNotice.profile)} /></Suspense>
        </div>
      </section>
    )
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

  if (phase === 'link-sent') {
    // "Link sent to {email}" state — form removed entirely (no double-submission possible).
    return (
      <section className="au" aria-label={i18n.t('auth.linkSent.sectionAria')}>
        <div className="au-card">
          <h1 className="au-heading" tabIndex={-1} ref={sentHeadingRef}>{i18n.t('auth.linkSent.heading', { email: sentEmail })}</h1>
          <button type="button" className="au-ghost-btn" disabled={cooldownRemaining !== null} onClick={() => void resend()}>
            {i18n.t('auth.resend.label')}{cooldownRemaining !== null ? ` (${cooldownRemaining})` : ''}
          </button>
          {errorEl}
        </div>
      </section>
    )
  }

  return (
    <section className="au au-split" aria-label={i18n.t('auth.page.ariaLabel')}>
      <form className="au-card" noValidate onSubmit={(e) => e.preventDefault()}>
        {/* Copy-only mode pills — same fields per FR-008-3 / EC-008-4. */}
        <div className="au-tabs">
          <button
            type="button"
            className={`au-tab${tab === 'sign-in' ? ' au-tab--active' : ''}`}
            onClick={() => switchTab('sign-in')}
            aria-pressed={tab === 'sign-in'}
          >
            {i18n.t('auth.signIn.tab')}
          </button>
          <button
            type="button"
            className={`au-tab${tab === 'sign-up' ? ' au-tab--active' : ''}`}
            onClick={() => switchTab('sign-up')}
            aria-pressed={tab === 'sign-up'}
          >
            {i18n.t('auth.signUp.tab')}
          </button>
        </div>

        <h1 className="au-heading">{tab === 'sign-in' ? i18n.t('auth.heading.signIn') : i18n.t('auth.heading.createAccount')}</h1>

        <label className="au-label" htmlFor="auth-email">{i18n.t('auth.field.emailLabel')}</label>
        <input
          id="auth-email"
          name="email"
          className="au-input"
          type="email"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
          onKeyDown={onEmailKeyDown}
          autoComplete="username"
          ref={emailRef}
          aria-describedby={describedBy}
        />

        {forgotActive ? (
          <button type="button" className="btn au-send-btn" onClick={() => void sendLink('forgot-password')}>
            {i18n.t('auth.button.sendLink')}
          </button>
        ) : (
          <>
            <button type="button" className="btn au-link-btn" aria-describedby="auth-link-hint" onClick={() => void sendLink('magic-link')}>
              {i18n.t('auth.link.button')}
            </button>
            <p className="au-helper" id="auth-link-hint">{i18n.t('auth.link.hint')}</p>
          </>
        )}
        {formError?.at === 'link' && errorEl}

        {!forgotActive && (
          <>
            <hr className="au-divider" />
            <div className="au-pw-row">
              <label className="au-label" htmlFor="auth-password">{i18n.t('auth.field.passwordLabel')}</label>
              {tab === 'sign-in' && (
                <button
                  type="button"
                  className="au-ghost-btn au-forgot-btn"
                  onClick={() => { setFormError(null); setForgotActive(true) }}
                >
                  {i18n.t('auth.ghost.forgotPassword')}
                </button>
              )}
            </div>
            <input
              id="auth-password"
              name="password"
              className="au-input"
              type="password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              onKeyDown={onPasswordKeyDown}
              autoComplete={tab === 'sign-up' ? 'new-password' : 'current-password'}
              aria-describedby={describedBy}
            />
            {tab === 'sign-up' && <p className="au-helper">{i18n.t('auth.helper.minChars')}</p>}
            <button type="button" className="au-continue-btn" onClick={() => void submitPassword()}>
              {tab === 'sign-up' ? i18n.t('auth.password.signUp') : i18n.t('auth.password.signIn')}
            </button>
            {formError?.at === 'password' && errorEl}
          </>
        )}
        {showSso && <Suspense fallback={null}><SsoSignInPanel onSsoSignedIn={onSsoSignedIn} /></Suspense>}
      </form>

      <section className="au-benefits" aria-labelledby="auth-benefits-heading">
        <h2 id="auth-benefits-heading" className="au-benefits-heading">{i18n.t('auth.benefits.heading')}</h2>
        <ul className="au-benefits-list">
          <li>
            <h3 className="au-benefits-title">{i18n.t('auth.benefits.historyTitle')}</h3>
            <p className="au-benefits-body">{i18n.t('auth.benefits.historyBody')}</p>
          </li>
          <li>
            <h3 className="au-benefits-title">{i18n.t('auth.benefits.resendTitle')}</h3>
            <p className="au-benefits-body">{i18n.t('auth.benefits.resendBody', { count: getGuestLimits().graceDays })}</p>
          </li>
          <li>
            <h3 className="au-benefits-title">{i18n.t('auth.benefits.freeTitle')}</h3>
            <p className="au-benefits-body">{i18n.t('auth.benefits.freeBody')}</p>
          </li>
        </ul>
      </section>
    </section>
  )
}

export default AuthPage
