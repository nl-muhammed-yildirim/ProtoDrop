import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { formatBytes } from '../../core/upload/formatBytes'
import { checkLimits, limitMessage } from '../../core/upload/planLimits'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import ErrorScreen from '../errors/ErrorScreen'
import DropZone from '../landing/DropZone'
import StagingRows from '../landing/StagingRows'
import { contributorFields } from './fieldSetup'
import { fetchPublicCollection } from './publicCollection'
import type { PublicCollectionOutcome } from './publicCollection'
import SubmissionConfirmation from './SubmissionConfirmation'
import { resetPendingSubmission, submitToCollection } from './submission'

type Phase = { kind: 'loading' } | PublicCollectionOutcome

function navigate(path: string): void {
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

/**
 * US-025-02 (F-COL-001, AC-025-2/3): the guest page at /collect/{linkId} — signed in or not: "Files for {title}" plus the
 * description, then (US-025-03) the name / email / files fields, each marked Required or Optional from the collection's field setup.
 * An unknown link and a switched-off gate both show the SPA not-found screen.
 * US-026-01 (F-COL-002): the files field is the landing drop zone plus the staged rows, checked against the OWNER's plan limits;
 * Send runs draft -> upload -> finalize (submission.ts) and the page swaps to the "Your files are in." confirmation.
 * The upload store is global, so the page empties it on mount and unmount: files staged on the landing page never leak in.
 */
export default function CollectPage({ linkId }: { linkId: string }): ReactElement {
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [name, setName] = useState('')
  const [email, setEmail] = useState('')
  const [sending, setSending] = useState(false)
  const [problem, setProblem] = useState<string | null>(null) // the inline line under the files after a refused or failed submission
  const [collectorName, setCollectorName] = useState<string | null>(null) // set = the confirmation shows
  const sectionRef = useRef<HTMLElement>(null)
  const files = useUploadEngine((s) => s.files)
  const overall = useUploadEngine((s) => s.overall)

  useEffect(() => {
    useUploadEngine.getState().reset()
    resetPendingSubmission()
    return () => { useUploadEngine.getState().reset(); resetPendingSubmission() }
  }, [])

  useEffect(() => {
    let cancelled = false
    setPhase({ kind: 'loading' })
    void fetchPublicCollection(linkId).then((outcome) => {
      if (!cancelled) setPhase(outcome)
    })
    return () => { cancelled = true }
  }, [linkId, attempt])

  const found = phase.kind === 'found'
  useEffect(() => { // EC-016-3 precedent: focus lands on the page, never <body>.
    if (found) sectionRef.current?.focus()
  }, [found])

  if (phase.kind === 'loading') {
    return <p role="status">{i18n.t('collect.guest.loading')}</p>
  }
  if (phase.kind === 'notFound') {
    return <ErrorScreen titleKey="notFoundTitle" actionLabelKey="goHome" onAction={() => navigate('/')} />
  }
  if (phase.kind === 'error') {
    return <ErrorScreen titleKey="somethingWrongTitle" actionLabelKey="tryAgain" correlationId={phase.correlationId} onAction={() => setAttempt((n) => n + 1)} />
  }

  if (collectorName !== null) {
    const sendAnother = (): void => { // a fresh form, no reload (US-026-03 alt flow)
      useUploadEngine.getState().reset()
      resetPendingSubmission()
      setName('')
      setEmail('')
      setProblem(null)
      setCollectorName(null)
    }
    return (
      <section className="cp">
        <SubmissionConfirmation collectorName={collectorName} onSendAnother={sendAnother} onDone={() => navigate('/')} />
      </section>
    )
  }

  // FR-026-4: the OWNER's plan limits (from the public read), never the guest's own plan.
  const check = checkLimits(files, phase.limits)
  const message = limitMessage(files, check, phase.limits)
  const filesMissing = phase.fieldSetup.requireFiles && files.length === 0

  const send = async (e: FormEvent<HTMLFormElement>): Promise<void> => {
    e.preventDefault()
    if (sending || message !== null || filesMissing) return
    setSending(true)
    setProblem(null)
    try {
      const outcome = await submitToCollection(linkId, { name, email })
      if (outcome.kind === 'submitted') setCollectorName(outcome.collectorName)
      else if (outcome.kind === 'notFound') setPhase({ kind: 'notFound' })
      else if (outcome.kind === 'closed') setProblem(i18n.t('collect.guest.closed'))
      else if (outcome.kind === 'tooLarge') setProblem(outcome.details ?? i18n.t('collect.guest.sendFailed')) // AC-026-3: the server names the limit
      else if (outcome.kind !== 'uploadIncomplete') setProblem(i18n.t('collect.guest.sendFailed')) // an incomplete upload already shows its failed rows with Retry
    } finally {
      setSending(false)
    }
  }

  return (
    <section className="cp" ref={sectionRef} tabIndex={-1}>
      <div className="cp-card">
        <h1 className="cp-heading">{i18n.t('collect.guest.heading', { title: phase.title })}</h1>
        {phase.description && <p className="cp-description">{phase.description}</p>}
        <form className="cp-form" onSubmit={(e) => void send(e)}>
          <div className="cp-fields">
            {contributorFields(phase.fieldSetup).map(({ key, required }) => {
              const mode = <span className="cp-field-mode">{i18n.t(required ? 'collect.guest.required' : 'collect.guest.optional')}</span>
              if (key === 'files') {
                return (
                  <div key={key} className="cp-field">
                    <p className="pf-label" id="cp-files">{i18n.t('collect.guest.filesLabel')} {mode}</p>
                    <DropZone titleAs="h2" />
                    {files.length > 0 && (
                      <>
                        <StagingRows files={files} overFileIds={check.overFileIds} />
                        <p className="sl-total">{files.length === 1
                          ? i18n.t('landing.staging.totalSingle', { total: formatBytes(overall.totalBytes) })
                          : i18n.t('landing.staging.totalMany', { count: files.length, total: formatBytes(overall.totalBytes) })}</p>
                      </>
                    )}
                    {message && <p className="sl-limit-msg" role="alert">{message}</p>}
                  </div>
                )
              }
              const value = key === 'name' ? name : email
              return (
                <div key={key} className="cp-field">
                  <label className="pf-label" htmlFor={`cp-${key}`}>{i18n.t(key === 'name' ? 'collect.guest.nameLabel' : 'collect.guest.emailLabel')} {mode}</label>
                  <input id={`cp-${key}`} className="cc-input" type={key === 'name' ? 'text' : 'email'} autoComplete={key}
                    required={required} aria-required={required} value={value}
                    onChange={(e) => (key === 'name' ? setName(e.target.value) : setEmail(e.target.value))} />
                </div>
              )
            })}
          </div>
          {problem && <p className="cp-problem" role="alert">{problem}</p>}
          <div className="cp-actions">
            {sending && files.length > 0 && (
              <p className="sl-overall" role="status">{i18n.t('landing.staging.uploading', { done: formatBytes(overall.sentBytes), total: formatBytes(overall.totalBytes) })}</p>
            )}
            <button type="submit" className="btn-primary sl-send cp-submit" disabled={sending || message !== null || filesMissing}>{i18n.t('collect.guest.send')}</button>
          </div>
        </form>
      </div>
    </section>
  )
}
