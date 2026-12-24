import { lazy, Suspense, useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import ErrorScreen from '../errors/ErrorScreen'
import { fetchPublicAlbum, unlockAlbum } from './publicAlbum'
import type { PublicAlbumOutcome } from './publicAlbum'

// Loaded on demand: the grid is only needed once the album is open, and the landing payload has a budget (TA-8.4).
const loadGrid = (): Promise<typeof import('./AlbumGrid')> => import('./AlbumGrid')
const AlbumGrid = lazy(loadGrid)

type Phase = { kind: 'loading' } | PublicAlbumOutcome

function navigate(path: string): void {
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

/**
 * US-034-02 (F-ALB-001): the guest page at /album/{linkId}. A password album shows only the gate (same classes as the
 * transfer gate) until the right password; then the album grid (US-036-02, AlbumGrid.tsx). On a phone (US-037-01) the title bar sticks
 * to the top, pull-to-refresh is off, and the grid chunk loads in parallel with the album fetch.
 */
export default function AlbumPage({ linkId }: { linkId: string }): ReactElement {
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [password, setPassword] = useState('')
  const [show, setShow] = useState(false)
  const [sending, setSending] = useState(false)
  const [problem, setProblem] = useState<'wrong' | 'failed' | null>(null)
  const inputRef = useRef<HTMLInputElement>(null)
  const sendingRef = useRef(false)
  const sectionRef = useRef<HTMLElement>(null)

  useEffect(() => { // US-037-01: start the grid chunk now (not after the album reply) and turn pull-to-refresh off for this page
    void loadGrid().catch(() => undefined)
    document.documentElement.classList.add('al-no-pull')
    return () => document.documentElement.classList.remove('al-no-pull')
  }, [])

  useEffect(() => {
    let cancelled = false
    setPhase({ kind: 'loading' })
    setPassword('')
    setProblem(null)
    void fetchPublicAlbum(linkId).then((outcome) => {
      if (!cancelled) setPhase(outcome)
    })
    return () => { cancelled = true }
  }, [linkId, attempt])

  useEffect(() => { // the gate is gone after unlock, so focus moves to the album, never <body>
    if (phase.kind === 'found' && !phase.passwordRequired) sectionRef.current?.focus()
  }, [phase])

  useEffect(() => { // back to the field with the text selected, ready to retype
    if (problem === null) return
    inputRef.current?.focus()
    inputRef.current?.select()
  }, [problem])

  const handleSubmit = async (e: FormEvent<HTMLFormElement>): Promise<void> => {
    e.preventDefault()
    if (sendingRef.current || password.length === 0) return
    sendingRef.current = true
    setSending(true)
    setProblem(null) // removes the shake class so a second wrong try shakes again
    const result = await unlockAlbum(linkId, password)
    if (result.kind === 'unlocked') setPhase(await fetchPublicAlbum(linkId, result.token))
    else if (result.kind === 'notFound') setPhase({ kind: 'notFound' })
    else setProblem(result.kind === 'wrongPassword' ? 'wrong' : 'failed')
    sendingRef.current = false
    setSending(false)
  }

  if (phase.kind === 'loading') {
    return <p role="status">{i18n.t('albums.page.loading')}</p>
  }
  if (phase.kind === 'notFound') {
    return <ErrorScreen titleKey="notFoundTitle" actionLabelKey="goHome" onAction={() => navigate('/')} />
  }
  if (phase.kind === 'error') {
    return <ErrorScreen titleKey="somethingWrongTitle" actionLabelKey="tryAgain" correlationId={phase.correlationId} onAction={() => setAttempt((n) => n + 1)} />
  }

  if (!phase.passwordRequired) {
    return (
      <section className="rp rp-album" ref={sectionRef} tabIndex={-1}>
        <header className="al-bar">
          <h1 className="rp-heading">{phase.title}</h1>
          {phase.status === 'closed' && <p className="rp-sub">{i18n.t('albums.page.closed')}</p>}
        </header>
        <Suspense fallback={null}>
          <AlbumGrid key={attempt} linkId={linkId} onGated={() => setAttempt((n) => n + 1)} />
        </Suspense>
      </section>
    )
  }

  return (
    <section className="rp rp-gate">
      <span className="rp-icon rp-terminal-icon" aria-hidden="true">
        <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round">
          <rect x="3" y="11" width="18" height="11" rx="2" />
          <path d="M7 11V7a5 5 0 0 1 10 0v4" />
        </svg>
      </span>
      <h1 className="rp-heading">{i18n.t('albums.unlock.heading')}</h1>
      <p className="rp-sub">{i18n.t('albums.unlock.helper')}</p>
      <form className="rp-password-card field" onSubmit={(e) => void handleSubmit(e)}>
        <label className="field-label rp-password-label" htmlFor="album-password-input">{i18n.t('albums.unlock.passwordLabel')}</label>
        <div className={`rp-password-row${problem === 'wrong' ? ' rp-shake' : ''}`}>
          <input
            ref={inputRef}
            id="album-password-input"
            type={show ? 'text' : 'password'}
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            className="input rp-password-input"
            aria-invalid={problem === 'wrong'}
            aria-describedby={problem !== null ? 'album-password-error' : undefined}
            autoComplete="current-password"
          />
          <button
            type="button"
            className="rp-password-toggle"
            aria-label={show ? i18n.t('albums.unlock.hidePasswordAria') : i18n.t('albums.unlock.showPasswordAria')}
            aria-pressed={show}
            onClick={() => setShow((s) => !s)}
          >
            {show ? (
              <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                <path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94" />
                <path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19" />
                <path d="M14.12 14.12A3 3 0 1 1 10.9 10.9" />
                <line x1="1" y1="1" x2="23" y2="23" />
              </svg>
            ) : (
              <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" />
                <circle cx="12" cy="12" r="3" />
              </svg>
            )}
          </button>
        </div>
        {problem !== null && (
          <p id="album-password-error" className="field-error rp-password-error" role="alert">
            {problem === 'wrong' ? i18n.t('albums.unlock.wrongPassword') : i18n.t('albums.unlock.failed')}
          </p>
        )}
        <button type="submit" className="btn-primary rp-password-submit" disabled={sending || password.length === 0}>
          {i18n.t('albums.unlock.open')}
        </button>
      </form>
    </section>
  )
}
