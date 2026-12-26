import { useEffect, useRef, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import AuditStatement from './AuditStatement'
import DeclineDialog from './DeclineDialog'
import DocumentPages from './DocumentPages'
import './voidStrings'
import { declineDocument, loadSignerState, signDocument } from './documents'
import type { SignMethodWire, SignerState, SignerStateOutcome } from './documents'
import SignaturePad from './SignaturePad'
import { formatSignedAt } from './signedAt'

type Phase = { kind: 'loading' } | SignerStateOutcome

type IconKind = 'check' | 'clock' | 'cross' | 'alert'

const ICON_PATHS: Record<IconKind, ReactElement> = {
  check: <><circle cx="12" cy="12" r="10" /><path d="M8 12.5l2.5 2.5L16 9.5" /></>,
  clock: <><circle cx="12" cy="12" r="10" /><path d="M12 7v5l3 2" /></>,
  cross: <><circle cx="12" cy="12" r="10" /><path d="M9 9l6 6M15 9l-6 6" /></>,
  alert: <><path d="M10.29 3.86L1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z" /><path d="M12 9v4M12 17h.01" /></>,
}

type SignedNote = { iso: string; text: string }

/** US-031-04: one card per state — icon, one sentence, optional extra lines, and Ref: {linkId} (UI-Reference 4.6 layout). */
function Screen({ icon, heading, lines, note, linkId, headingRef, action, audit }: {
  icon: IconKind
  heading: string
  lines: string[]
  note?: SignedNote
  linkId: string
  headingRef: React.RefObject<HTMLHeadingElement>
  action?: ReactElement
  audit?: boolean
}): ReactElement {
  return (
    <section className="es" aria-label={heading}>
      <div className="es-card">
        <span className="es-icon" aria-hidden="true">
          <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round">{ICON_PATHS[icon]}</svg>
        </span>
        <h1 className="es-heading" ref={headingRef} tabIndex={-1}>{heading}</h1>
        {lines.map((line) => <p className="es-sub" key={line}>{line}</p>)}
        {note && <p className="es-sub sg-signed-at"><time dateTime={note.iso}>{note.text}</time></p>}
        {audit && <AuditStatement />}
        {action}
        <p className="es-ref">{i18n.t('error.ref.label')} {linkId}</p>
      </div>
    </section>
  )
}

function describe(s: SignerState): { icon: IconKind; heading: string; lines: string[]; note?: SignedNote } {
  switch (s.state) {
    case 'active':
      return { icon: 'check', heading: i18n.t('documents.sign.yourTurn', { title: s.title }), lines: [] }
    case 'waiting':
      return { icon: 'clock', heading: i18n.t('documents.sign.waiting', { name: s.waitingFor ?? '' }), lines: [i18n.t('documents.sign.waitingNote')] }
    case 'signed':
      return {
        icon: 'check',
        heading: i18n.t('documents.sign.signed', { title: s.title }),
        lines: [],
        note: s.signedAt ? { iso: s.signedAt, text: i18n.t('documents.sign.signedOn', { date: formatSignedAt(s.signedAt) }) } : undefined,
      }
    case 'declined':
      return { icon: 'cross', heading: i18n.t('documents.sign.declined'), lines: [] }
    case 'voided':
      return { icon: 'cross', heading: s.senderName ? i18n.t('documents.void.signerVoidedBy', { name: s.senderName }) : i18n.t('documents.sign.voided'), lines: [] }
  }
}

/**
 * US-031-04 (F-SGN-002, FR-031-4): the signer's page at /sign/{linkId}/sign/{token} — no account. It shows one of five states:
 * your turn, not your turn yet (AC-031-3), already signed (EC-031-1), declined, voided (EC-031-5). In "your turn" it shows the signature
 * pad (US-031-01); every signer state shows the audit statement above the pad (US-032-03); the signed screen shows the server's sign instant, localized (US-031-02); the active state shows the PDF pages above the pad (T-031-01-02); Retry on a failed load re-reads the state for a fresh link. A 409 from the sign call bumps the attempt counter, which reloads the state.
 */
export default function SignerPage({ linkId, token }: { linkId: string; token: string }): ReactElement {
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [declining, setDeclining] = useState(false)
  const headingRef = useRef<HTMLHeadingElement>(null)

  useEffect(() => {
    let cancelled = false
    setPhase({ kind: 'loading' })
    void loadSignerState(linkId, token).then((outcome) => { if (!cancelled) setPhase(outcome) })
    return () => { cancelled = true }
  }, [linkId, token, attempt])

  const kind = phase.kind
  useEffect(() => { // focus lands on the page, never <body>
    if (kind !== 'loading') headingRef.current?.focus()
  }, [kind])

  if (phase.kind === 'loading') return <p role="status">{i18n.t('documents.sign.loading')}</p>
  if (phase.kind === 'linkChanged') {
    return <Screen icon="alert" heading={i18n.t('documents.sign.linkChanged')} lines={[]} linkId={linkId} headingRef={headingRef} />
  }
  if (phase.kind === 'error') {
    return (
      <Screen icon="alert" heading={i18n.t('error.title.somethingWrong')} lines={[i18n.t('error.explanation.somethingWrong')]} linkId={linkId} headingRef={headingRef}
        action={<button type="button" className="btn-primary es-action" onClick={() => setAttempt((n) => n + 1)}>{i18n.t('landing.staging.tryAgain')}</button>} />
    )
  }
  const view = describe(phase.signer)

  async function onSign(method: SignMethodWire, image: Blob): Promise<string | null> {
    const outcome = await signDocument(linkId, token, method, image)
    switch (outcome.kind) {
      case 'found': setPhase(outcome); return null
      case 'linkChanged': setPhase(outcome); return null
      case 'conflict': setAttempt((n) => n + 1); return null // EC-031-5: re-read the state (voided, not your turn, declined)
      case 'tooLarge': return 'documents.signPad.tooLarge'
      case 'error': return 'documents.signPad.failed'
    }
  }

  async function onDecline(reason: string): Promise<string | null> {
    const outcome = await declineDocument(linkId, token, reason)
    switch (outcome.kind) {
      case 'found': setDeclining(false); setPhase(outcome); return null // the pad unmounts with the declined screen
      case 'linkChanged': setDeclining(false); setPhase(outcome); return null
      case 'conflict': setDeclining(false); setAttempt((n) => n + 1); return null // re-read the state
      case 'invalid': return 'documents.decline.tooLong'
      case 'error': return 'documents.decline.failed'
    }
  }

  const action = phase.signer.state === 'active'
    ? (
      <>
        {phase.signer.documentUrl && <DocumentPages url={phase.signer.documentUrl} onRetry={() => setAttempt((n) => n + 1)} />}
        <SignaturePad onSign={onSign} onDecline={() => setDeclining(true)} />
        {declining && <DeclineDialog onClose={() => setDeclining(false)} onConfirm={onDecline} />}
      </>
    )
    : undefined
  return <Screen icon={view.icon} heading={view.heading} lines={view.lines} note={view.note} linkId={linkId} headingRef={headingRef} action={action} audit />
}
