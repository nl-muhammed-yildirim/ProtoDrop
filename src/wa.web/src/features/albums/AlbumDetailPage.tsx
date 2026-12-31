import { lazy, Suspense, useCallback, useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { formatBytes } from '../../core/upload/formatBytes'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'
import ErrorScreen from '../errors/ErrorScreen'
import AlbumShareSection from './AlbumShareSection'
import AlbumUploader from './AlbumUploader'
import { inviteContributor, loadMyAlbum, sendContribution, setAlbumStatus } from './contribution'
import type { ContributionOutcome, MyAlbumOutcome } from './contribution'

const AlbumGrid = lazy(() => import('./AlbumGrid')) // T-036-02-02: the grid chunk the guest page shares

/** The owner has no password gate, so the grid never gates. */
const noGate = (): void => undefined

type Phase = { kind: 'loading' } | MyAlbumOutcome

function navigate(path: string): void {
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

/**
 * US-036-01 (F-ALB-003): the owner's album page at /albums/{id}: status, counts, the add-contributor form (hidden while the
 * album is closed; a new link turns off the earlier one) and the owner's own upload (allowed also while closed).
 * US-036-04: Close album (confirm) / Re-open in the summary card.
 * US-035-01: the Share section (link + invite by email) for active and closed albums.
 * T-036-02-02: the album's items in the shared grid and lightbox (no password), with Set as cover.
 */
export default function AlbumDetailPage({ id }: { id: string }): ReactElement {
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' })
  const [email, setEmail] = useState('')
  const [emailError, setEmailError] = useState<string | null>(null)
  const [inviting, setInviting] = useState(false)
  const [invited, setInvited] = useState<string | null>(null) // the address the last link went to
  const [inviteProblem, setInviteProblem] = useState<string | null>(null)
  const [confirmClose, setConfirmClose] = useState(false)
  const [statusError, setStatusError] = useState<string | null>(null) // shown in the close dialog
  const [toggleProblem, setToggleProblem] = useState<string | null>(null) // a failed re-open
  const [toggling, setToggling] = useState(false)
  const [statusNote, setStatusNote] = useState('')
  const [gridKey, setGridKey] = useState(0) // a new upload reloads the grid
  const sectionRef = useRef<HTMLElement>(null)
  const toggleRef = useRef<HTMLButtonElement>(null)
  const refocusToggle = useRef(false)

  const load = useCallback(async (): Promise<void> => {
    setPhase({ kind: 'loading' })
    setPhase(await loadMyAlbum(id))
  }, [id])

  useEffect(() => { void load() }, [load])

  const found = phase.kind === 'found'
  useEffect(() => { if (found) sectionRef.current?.focus() }, [found]) // focus lands on the page, never <body>
  const status = phase.kind === 'found' ? phase.album.status : null
  useEffect(() => { // after a status change the toggle (same element) keeps focus
    if (status !== null && refocusToggle.current) {
      refocusToggle.current = false
      toggleRef.current?.focus()
    }
  }, [status])

  if (phase.kind === 'loading') return <p role="status">{i18n.t('albums.detail.loading')}</p>
  if (phase.kind === 'notFound') return <ErrorScreen titleKey="notFoundTitle" actionLabelKey="goHome" onAction={() => navigate('/')} />
  if (phase.kind === 'error') {
    return <ErrorScreen titleKey="somethingWrongTitle" actionLabelKey="tryAgain" correlationId={phase.correlationId} onAction={() => void load()} />
  }

  const { album } = phase
  const closed = album.status === 'closed'

  // A silent re-read: the page and the uploader stay mounted; a failed one keeps the old counts.
  const refresh = async (): Promise<void> => {
    const outcome = await loadMyAlbum(id)
    if (outcome.kind === 'found') setPhase(outcome)
  }

  // Returns false when the change failed and the caller must show its error line.
  const changeStatus = async (to: 'active' | 'closed'): Promise<boolean> => {
    const outcome = await setAlbumStatus(id, to)
    if (outcome.kind === 'error') return false
    if (outcome.kind === 'notFound') {
      setPhase({ kind: 'notFound' })
      return true
    }
    refocusToggle.current = true
    setPhase({ kind: 'found', album: { ...album, status: outcome.status } })
    setStatusNote(i18n.t(to === 'closed' ? 'albums.detail.closedAnnounce' : 'albums.detail.reopenedAnnounce'))
    setConfirmClose(false)
    return true
  }

  const openClose = (): void => {
    if (toggling) return
    setStatusError(null)
    setToggleProblem(null)
    setStatusNote('')
    setConfirmClose(true)
  }

  const confirmCloseAlbum = async (): Promise<void> => {
    if (!(await changeStatus('closed'))) setStatusError(i18n.t('albums.detail.statusFailed'))
  }

  const reopen = async (): Promise<void> => {
    if (toggling) return
    setToggleProblem(null)
    setStatusNote('')
    setToggling(true)
    const ok = await changeStatus('active')
    setToggling(false)
    if (!ok) setToggleProblem(i18n.t('albums.detail.statusFailed'))
  }

  const invite = async (e: FormEvent<HTMLFormElement>): Promise<void> => {
    e.preventDefault()
    if (inviting) return
    const to = email.trim()
    setInvited(null)
    setInviteProblem(null)
    if (to === '') {
      setEmailError(i18n.t('albums.detail.emailInvalid'))
      return
    }
    setEmailError(null)
    setInviting(true)
    const outcome = await inviteContributor(id, to)
    setInviting(false)
    if (outcome.kind === 'invited') {
      setInvited(to)
      setEmail('')
    }
    else if (outcome.kind === 'invalidEmail') setEmailError(i18n.t('albums.detail.emailInvalid'))
    else if (outcome.kind === 'closed') await refresh() // closed elsewhere: the form goes away
    else if (outcome.kind === 'notFound') setPhase({ kind: 'notFound' })
    else setInviteProblem(i18n.t('albums.detail.inviteFailed'))
  }

  const send = async (): Promise<ContributionOutcome> => {
    const outcome = await sendContribution({ albumId: id, token: null }, { name: '' })
    if (outcome.kind === 'added') {
      await refresh()
      setGridKey((k) => k + 1)
    }
    else if (outcome.kind === 'notFound') setPhase({ kind: 'notFound' })
    return outcome
  }

  return (
    <section className="cp al-detail" ref={sectionRef} tabIndex={-1}>
      <div className="cp-card">
        <h1 className="cp-heading">{album.title}</h1>
        <p className="al-summary">
          <span className={`mf-chip ${closed ? 'mf-chip-gray' : 'mf-chip-green'}`}>{i18n.t(closed ? 'files.albums.statusClosed' : 'files.albums.statusActive')}</span>
          <span className="ma-meta">{i18n.t('files.albums.itemCount', { count: album.itemCount })} · {formatBytes(album.sizeBytes)}</span>
        </p>
        {closed && <p className="cp-note al-closed-note">{i18n.t('albums.detail.closedNote')}</p>}
        <div className="cp-actions">
          <button ref={toggleRef} type="button" className="btn-quiet al-status-toggle" aria-disabled={toggling || undefined}
            onClick={closed ? () => void reopen() : openClose}>
            {i18n.t(closed ? 'albums.detail.reopen' : 'albums.detail.close')}
          </button>
        </div>
        {toggleProblem && <p className="cp-problem" role="alert">{toggleProblem}</p>}
        <p className="al-added" role="status">{statusNote}</p>
      </div>
      <AlbumShareSection albumId={id} linkId={album.linkId} maxEmails={album.maxEmails} onNotFound={() => setPhase({ kind: 'notFound' })} />
      {confirmClose && (
        <ConfirmDialog titleId="al-close-title" title={i18n.t('albums.detail.closeTitle')} error={statusError}
          cancelLabel={i18n.t('albums.detail.cancel')} confirmLabel={i18n.t('albums.detail.close')} busyLabel={i18n.t('albums.detail.closing')}
          confirmClassName="btn-primary" onClose={() => setConfirmClose(false)} onConfirm={confirmCloseAlbum}>
          <p className="pf-modal-copy">{i18n.t('albums.detail.closeBody')}</p>
        </ConfirmDialog>
      )}
      {!closed && (
        <form className="cp-form al-invite" noValidate onSubmit={(e) => void invite(e)}>
          <h2 className="mf-collections-heading">{i18n.t('albums.detail.inviteHeading')}</h2>
          <div className="cp-field">
            <label className="pf-label" htmlFor="al-email">{i18n.t('albums.detail.emailLabel')}</label>
            <input id="al-email" className="cc-input" type="email" autoComplete="off" value={email}
              aria-invalid={emailError ? true : undefined} aria-describedby={emailError ? 'al-email-error al-invite-note' : 'al-invite-note'}
              onChange={(e) => { setEmail(e.target.value); setEmailError(null) }} />
            {emailError && <p className="cp-field-error" id="al-email-error" role="alert">{emailError}</p>}
            <p className="cp-note" id="al-invite-note">{i18n.t('albums.detail.inviteNote')}</p>
          </div>
          {inviteProblem && <p className="cp-problem" role="alert">{inviteProblem}</p>}
          <p className="al-added" role="status">{invited === null ? '' : i18n.t('albums.detail.invited', { email: invited })}</p>
          <div className="cp-actions">
            <button type="submit" className="btn-secondary" disabled={inviting}>{i18n.t('albums.detail.inviteButton')}</button>
          </div>
        </form>
      )}
      {album.itemCount === 0
        ? <p className="al-empty">{i18n.t('albums.grid.empty')}</p>
        : <Suspense fallback={null}><AlbumGrid key={gridKey} linkId={album.linkId} onGated={noGate} owner={{ albumId: id }} /></Suspense>}
      <AlbumUploader limits={album.limits} cap={album.maxSizeBytes === null ? null : { maxSizeBytes: album.maxSizeBytes, usedBytes: album.sizeBytes }} onSend={send} />
    </section>
  )
}
