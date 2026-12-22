import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import { formatDate } from '../../core/i18n/format'
import i18n from '../../core/i18n/init'
import { formatBytes } from '../../core/upload/formatBytes'
import { checkLimits, limitMessage } from '../../core/upload/planLimits'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import ErrorScreen from '../errors/ErrorScreen'
import DropZone from '../landing/DropZone'
import StagingRows from '../landing/StagingRows'
import { useFolderDrop } from '../landing/folderDrop'
import CollectionRequest from './CollectionRequest'
import { contributorFields, validateContributor } from './fieldSetup'
import type { ContributorErrors } from './fieldSetup'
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
 * US-025-02 (F-COL-001, AC-025-2/3): the guest page at /collect/{linkId} — signed in or not. US-068-04: the request block first (who asks, the
 * title as h1, description, due date, last day for late files), then the files, name and email fields, each marked Required or Optional from the
 * collection's field setup. The closed view keeps "Files for {title}", since "asks for files" would be untrue there.
 * An unknown link and a switched-off gate both show the SPA not-found screen.
 * US-026-01 (F-COL-002): the files field is the landing drop zone plus the staged rows, checked against the OWNER's plan limits;
 * Send runs draft -> upload -> finalize (submission.ts) and the page swaps to the "Your files are in." confirmation.
 * US-026-03: Send something else returns to the form with name and email kept and everything else fresh (a second submission = a new entry).
 * US-029-03: ?resubmit adds a one-line pre-title; nothing is pre-filled, the send is a new entry (EC-029-1).
 * US-028-01: a past-due collection shows the calm past-due line; the drop zone stays active (AC-026-5).
 * US-028-03: a closed collection shows only the title and a gray closed line (no form, no drop zone).
 * The upload store is global, so the page empties it on mount and unmount: files staged on the landing page never leak in.
 */
export default function CollectPage({ linkId, resubmit = false }: { linkId: string; resubmit?: boolean }): ReactElement {
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [name, setName] = useState('')
  const [email, setEmail] = useState('')
  const [errors, setErrors] = useState<Partial<Record<'name' | 'email', string>>>({}) // resolved inline texts under the name / email fields
  const [sending, setSending] = useState(false)
  const [problem, setProblem] = useState<string | null>(null) // the inline line under the files after a refused or failed submission
  const [confirmation, setConfirmation] = useState<{ collectorName: string | null; withFiles: boolean } | null>(null) // set = the confirmation shows; the name in it may be null (D-34)
  const [showResubmit, setShowResubmit] = useState(resubmit) // the ?resubmit pre-title is for the first form view only
  const sectionRef = useRef<HTMLElement>(null)
  const sendRef = useRef<HTMLButtonElement>(null)
  const wasSending = useRef(false)
  const files = useUploadEngine((s) => s.files)
  const overall = useUploadEngine((s) => s.overall)
  const reading = useFolderDrop((s) => s.reading > 0) // a dropped folder is still being read: Send waits so its files are not left out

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

  useEffect(() => { // Send is disabled while it runs, which drops its focus to <body>; give it back when the form is still there
    if (wasSending.current && !sending && document.activeElement === document.body) sendRef.current?.focus()
    wasSending.current = sending
  }, [sending])

  const found = phase.kind === 'found'
  useEffect(() => { // EC-016-3 precedent: focus lands on the page, never <body>.
    if (found && confirmation === null) sectionRef.current?.focus() // also after Send something else (US-026-03): the clicked button unmounts
  }, [found, confirmation])

  if (phase.kind === 'loading') {
    return <p role="status">{i18n.t('collect.guest.loading')}</p>
  }
  if (phase.kind === 'notFound') {
    return <ErrorScreen titleKey="notFoundTitle" actionLabelKey="goHome" onAction={() => navigate('/')} />
  }
  if (phase.kind === 'error') {
    return <ErrorScreen titleKey="somethingWrongTitle" actionLabelKey="tryAgain" correlationId={phase.correlationId} onAction={() => setAttempt((n) => n + 1)} />
  }

  if (confirmation !== null) {
    // US-026-03: a fresh submission with no reload. Name and email stay (the same person sends more, held only in state, gone on Done or unmount);
    // files, the pending draft (new draft + idempotency key), inline errors and the problem line reset.
    const sendAnother = (): void => {
      useUploadEngine.getState().reset()
      resetPendingSubmission()
      setErrors({})
      setProblem(null)
      setConfirmation(null)
      setShowResubmit(false)
    }
    return (
      <section className="cp">
        <SubmissionConfirmation collectorName={confirmation.collectorName} withFiles={confirmation.withFiles} onSendAnother={sendAnother} onDone={() => navigate('/')} />
      </section>
    )
  }

  if (phase.closed) { // US-028-03 (AC-028-3): no form and no drop zone, only the state
    return (
      <section className="cp" ref={sectionRef} tabIndex={-1}>
        <div className="cp-card">
          <h1 className="cp-heading">{i18n.t('collect.guest.heading', { title: phase.title })}</h1>
          <p className="due-banner due-banner-closed">{i18n.t('collect.guest.closed')}</p>
        </div>
      </section>
    )
  }

  if (phase.full) { // D-37: the collection holds its maximum of entries — closed wins above; no form, no drop zone
    return (
      <section className="cp" ref={sectionRef} tabIndex={-1}>
        <div className="cp-card">
          <h1 className="cp-heading">{i18n.t('collect.guest.heading', { title: phase.title })}</h1>
          <p className="due-banner due-banner-closed">{i18n.t('collect.guest.full')}</p>
        </div>
      </section>
    )
  }

  // FR-026-4: the OWNER's plan limits (from the public read), never the guest's own plan.
  const check = checkLimits(files, phase.limits)
  const message = limitMessage(files, check, phase.limits)
  const filesMissing = phase.fieldSetup.requireFiles && files.length === 0

  const errorText = (field: 'name' | 'email', kind: NonNullable<ContributorErrors['name']>): string =>
    i18n.t(field === 'name' ? 'collect.guest.nameRequired' : kind === 'required' ? 'collect.guest.emailRequired' : 'collect.guest.emailInvalid')

  const send = async (e: FormEvent<HTMLFormElement>): Promise<void> => {
    e.preventDefault()
    if (sending || message !== null || filesMissing || useFolderDrop.getState().reading > 0) return
    // US-026-02 (EC-026-5): the same rules as the server, checked before the draft so nothing uploads for a form that would be refused.
    const found = validateContributor(phase.fieldSetup, { name, email })
    const next: Partial<Record<'name' | 'email', string>> = {}
    if (found.name) next.name = errorText('name', found.name)
    if (found.email) next.email = errorText('email', found.email)
    setErrors(next)
    if (next.name || next.email) {
      document.getElementById(next.name ? 'cp-name' : 'cp-email')?.focus()
      return
    }
    setSending(true)
    setProblem(null)
    try {
      const outcome = await submitToCollection(linkId, { name, email })
      if (outcome.kind === 'submitted') {
        // Every sent row is done; a row added meanwhile is queued. No done row = nothing to call "your files".
        setConfirmation({ collectorName: outcome.collectorName, withFiles: useUploadEngine.getState().files.some((f) => f.status === 'done') })
      }
      else if (outcome.kind === 'invalidField') { // the server refused a sender field the client let through; the draft is kept
        setErrors({ [outcome.field]: outcome.details ?? errorText(outcome.field, 'invalid') })
        document.getElementById(`cp-${outcome.field}`)?.focus()
      }
      else if (outcome.kind === 'notFound') setPhase({ kind: 'notFound' })
      else if (outcome.kind === 'closed') setProblem(i18n.t('collect.guest.closed'))
      else if (outcome.kind === 'full') setPhase((p) => (p.kind === 'found' ? { ...p, full: true } : p)) // D-37: swap the page to the full view
      else if (outcome.kind === 'storageFull') setProblem(i18n.t('collect.guest.storageFull')) // D-37: the form stays; the owner can free space
      else if (outcome.kind === 'tooLarge') setProblem(outcome.details ?? i18n.t('collect.guest.sendFailed')) // AC-026-3: the server names the limit
      else if (outcome.kind !== 'uploadIncomplete') setProblem(i18n.t('collect.guest.sendFailed')) // an incomplete upload already shows its failed rows with Retry
    } finally {
      setSending(false)
    }
  }

  const lateUntil = phase.dueAt !== null && phase.pastDueUntil === null ? phase.graceEndsAt : null // past due: the banner states this date

  return (
    <section className="cp cp-split" ref={sectionRef} tabIndex={-1}>
      <div className="cp-intro">
        {showResubmit && <p className="cp-pretitle">{i18n.t('collect.guest.resubmitPretitle', { title: phase.title })}</p>}
        <CollectionRequest collectorName={phase.collectorName} title={phase.title} description={phase.description}
          dueAt={phase.dueAt} lateUntil={lateUntil} titleAs="h1" />
        {phase.pastDueUntil && <p className="due-banner">{i18n.t('collect.guest.pastDue', { date: formatDate(phase.pastDueUntil) })}</p>}
        <p className="cp-note">{i18n.t('collect.guest.noAccount')}</p>
      </div>
      <form className="cp-form" noValidate onSubmit={(e) => void send(e)}>
        <div className="cp-fields">
          {contributorFields(phase.fieldSetup).map(({ key, required }) => {
            const mode = i18n.t(required ? 'collect.guest.required' : 'collect.guest.optional')
            if (key === 'files') {
              return (
                <div key={key} className="cp-field">
                  <DropZone titleAs="h2" title={i18n.t('collect.guest.dropTitle')} note={mode} />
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
            const error = errors[key]
            const change = (v: string): void => {
              if (key === 'name') setName(v)
              else setEmail(v)
              if (error) setErrors((prev) => ({ ...prev, [key]: undefined }))
            }
            const blur = (): void => { // a wrongly typed address shows before Send; a blank one waits for Send
              if (key !== 'email' || email.trim() === '') return
              const found = validateContributor(phase.fieldSetup, { name, email }).email
              if (found === 'invalid') setErrors((prev) => ({ ...prev, email: errorText('email', found) }))
            }
            return (
              <div key={key} className="cp-field">
                <label className="pf-label" htmlFor={`cp-${key}`}>{i18n.t(key === 'name' ? 'collect.guest.nameLabel' : 'collect.guest.emailLabel')} <span className="cp-field-mode">{mode}</span></label>
                <input id={`cp-${key}`} className="cc-input" type={key === 'name' ? 'text' : 'email'} autoComplete={key}
                  required={required} aria-required={required} value={value}
                  aria-invalid={error ? true : undefined} aria-describedby={error ? `cp-${key}-error` : undefined}
                  onChange={(e) => change(e.target.value)} onBlur={blur} />
                {error && <p className="cp-field-error" id={`cp-${key}-error`} role="alert">{error}</p>}
              </div>
            )
          })}
        </div>
        {problem && <p className="cp-problem" role="alert">{problem}</p>}
        <div className="cp-actions">
          {sending && files.length > 0 && (
            <p className="sl-overall" role="status">{i18n.t('landing.staging.uploading', { done: formatBytes(overall.sentBytes), total: formatBytes(overall.totalBytes) })}</p>
          )}
          <button ref={sendRef} type="submit" className="btn-primary sl-send cp-submit" disabled={sending || message !== null || filesMissing || reading}>
            {files.length > 0 ? i18n.t('collect.guest.sendFiles', { count: files.length }) : i18n.t('collect.guest.send')}
          </button>
        </div>
      </form>
    </section>
  )
}
