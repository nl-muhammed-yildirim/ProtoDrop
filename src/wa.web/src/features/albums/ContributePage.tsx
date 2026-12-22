import { useEffect, useRef, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import ErrorScreen from '../errors/ErrorScreen'
import AlbumUploader from './AlbumUploader'
import { loadContributeState, sendContribution } from './contribution'
import type { ContributeStateOutcome, ContributionOutcome } from './contribution'

/** ContributorToken.NameMaxLength (server). */
const NAME_MAX_LENGTH = 100

type Phase = { kind: 'loading' } | ContributeStateOutcome

function navigate(path: string): void {
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

/**
 * US-036-01 (F-ALB-003): the contributor page at /album/{linkId}/contribute/{token} — no account. States: form, closed
 * (AC-036-4), link updated (EC-036-4), not found, load error. The optional name is prefilled from the server (FR-036-5).
 */
export default function ContributePage({ linkId, token }: { linkId: string; token: string }): ReactElement {
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [name, setName] = useState('')
  const [nameError, setNameError] = useState<string | null>(null)
  const sectionRef = useRef<HTMLElement>(null)

  useEffect(() => {
    let cancelled = false
    setPhase({ kind: 'loading' })
    void loadContributeState(linkId, token).then((outcome) => {
      if (cancelled) return
      if (outcome.kind === 'found') setName(outcome.contributorName ?? '')
      setPhase(outcome)
    })
    return () => { cancelled = true }
  }, [linkId, token, attempt])

  const view = phase.kind === 'found' ? (phase.status === 'closed' ? 'closed' : 'form') : phase.kind
  useEffect(() => { // focus lands on the page, never <body>
    if (view === 'form' || view === 'closed' || view === 'linkUpdated') sectionRef.current?.focus()
  }, [view])

  if (phase.kind === 'loading') return <p role="status">{i18n.t('albums.contribute.loading')}</p>
  if (phase.kind === 'notFound') return <ErrorScreen titleKey="notFoundTitle" actionLabelKey="goHome" onAction={() => navigate('/')} />
  if (phase.kind === 'error') {
    return <ErrorScreen titleKey="somethingWrongTitle" actionLabelKey="tryAgain" correlationId={phase.correlationId} onAction={() => setAttempt((n) => n + 1)} />
  }
  if (phase.kind === 'linkUpdated') {
    return (
      <section className="cp" ref={sectionRef} tabIndex={-1}>
        <div className="cp-card">
          <h1 className="cp-heading">{i18n.t('albums.contribute.linkUpdated')}</h1>
        </div>
      </section>
    )
  }

  const heading = <h1 className="cp-heading">{i18n.t('albums.contribute.heading', { title: phase.title })}</h1>
  if (phase.status === 'closed') {
    return (
      <section className="cp" ref={sectionRef} tabIndex={-1}>
        <div className="cp-card">
          {heading}
          <p className="due-banner due-banner-closed">{i18n.t('albums.contribute.closed')}</p>
        </div>
      </section>
    )
  }

  const send = async (): Promise<ContributionOutcome> => {
    setNameError(null)
    const outcome = await sendContribution({ albumId: phase.albumId, token }, { name: name.trim() })
    if (outcome.kind === 'closed') setPhase((p) => (p.kind === 'found' ? { ...p, status: 'closed' } : p))
    else if (outcome.kind === 'linkUpdated' || outcome.kind === 'notFound') setPhase({ kind: outcome.kind })
    else if (outcome.kind === 'invalidName') {
      setNameError(outcome.details ?? i18n.t('albums.upload.failed'))
      document.getElementById('al-name')?.focus()
    }
    else if (outcome.kind === 'storageFull') return { kind: 'storageFull' } // the contributor gets this page's own text
    return outcome
  }

  return (
    <section className="cp cp-split" ref={sectionRef} tabIndex={-1}>
      <div className="cp-intro">
        {heading}
        <p className="cp-note">{i18n.t('albums.contribute.noAccount')}</p>
      </div>
      <AlbumUploader limits={phase.limits} onSend={send}>
        <div className="cp-field">
          <label className="pf-label" htmlFor="al-name">{i18n.t('albums.contribute.nameLabel')} <span className="cp-field-mode">{i18n.t('albums.contribute.optional')}</span></label>
          <input id="al-name" className="cc-input" type="text" autoComplete="name" maxLength={NAME_MAX_LENGTH} value={name}
            aria-invalid={nameError ? true : undefined} aria-describedby={nameError ? 'al-name-error' : undefined}
            onChange={(e) => { setName(e.target.value); setNameError(null) }} />
          {nameError && <p className="cp-field-error" id="al-name-error" role="alert">{nameError}</p>}
        </div>
      </AlbumUploader>
    </section>
  )
}
