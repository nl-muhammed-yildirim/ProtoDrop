import { useCallback, useEffect, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { toastRole } from '../../core/ui/toastRole'
import ErrorScreen from '../errors/ErrorScreen'
import { FILES_PATH } from '../files/filesRoute'
import AuditStatement from './AuditStatement'
import DocumentActivity from './DocumentActivity'
import FinalDocumentButton from './FinalDocumentButton'
import './declineStrings'
import './finalStrings'
import './voidStrings'
import { loadDocumentTracking, voidDocument } from './documents'
import type { DocumentTracking, TrackedSigner } from './documents'
import { formatSignedAt } from './signedAt'
import VoidDialog from './VoidDialog'

type State = { kind: 'loading' } | { kind: 'found'; document: DocumentTracking } | { kind: 'notFound' } | { kind: 'error' }

function navigate(path: string): void {
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

const cap = (s: string): string => s.charAt(0).toUpperCase() + s.slice(1)
const DOCUMENT_STATUSES = ['draft', 'sending', 'signed', 'completed', 'voided']
const SIGNER_STATUSES = ['pending', 'signed', 'declined']
const SIGN_METHODS = ['draw', 'type', 'upload']

function signerLabel(s: TrackedSigner): string {
  if (s.status === 'pending' && s.turn === 'active') return i18n.t('documents.track.signerActive')
  if (s.status === 'pending' && s.turn === 'stopped') return i18n.t('documents.track.signerStopped')
  return SIGNER_STATUSES.includes(s.status) ? i18n.t(`documents.track.signer${cap(s.status)}`) : s.status
}

/**
 * US-030-01 (F-SGN-001): the sender's tracking page at /sign/{linkId}: the title, the document status and each signer in order with
 * their status and whose turn it is (US-030-02), then the activity timeline (US-032-01) and the audit statement under it (US-032-03); a signed signer shows the localized sign time (US-031-02) and the signature method (US-033-03: drawn, typed or uploaded; never a "verified" claim). An unknown or foreign link reads as not found. App keys this page by link id, so a link change remounts it.
 */
export default function DocumentTrackingPage({ linkId }: { linkId: string }): ReactElement | null {
  const [state, setState] = useState<State>({ kind: 'loading' })

  const [voidOpen, setVoidOpen] = useState(false)
  const [toast, setToast] = useState<string | null>(null)

  /** Re-reads the tracking view; resolves to the new document status, or null when it could not be read. */
  const reload = useCallback(async (): Promise<string | null> => {
    const out = await loadDocumentTracking(linkId)
    setState(out.kind === 'found' ? { kind: 'found', document: out.document } : out)
    return out.kind === 'found' ? out.document.status : null
  }, [linkId])

  useEffect(() => {
    let cancelled = false
    void loadDocumentTracking(linkId).then((out) => { if (!cancelled) setState(out.kind === 'found' ? { kind: 'found', document: out.document } : out) })
    return () => { cancelled = true }
  }, [linkId])

  async function confirmVoid(id: string): Promise<string | null> {
    const out = await voidDocument(id)
    if (out.kind === 'voided') {
      setVoidOpen(false)
      await reload()
      return null
    }
    if (out.kind === 'conflict') {
      setVoidOpen(false)
      if ((await reload()) === 'completed') setToast('documents.void.alreadyCompleted')
      return null
    }
    return 'documents.void.failed'
  }

  if (state.kind === 'loading') return null
  if (state.kind === 'notFound') return <ErrorScreen titleKey="notFoundTitle" actionLabelKey="goHome" onAction={() => navigate('/')} />
  if (state.kind === 'error') return <ErrorScreen titleKey="somethingWrongTitle" actionLabelKey="goHome" onAction={() => navigate('/')} />

  const { document: doc } = state
  const docStatus = DOCUMENT_STATUSES.includes(doc.status) ? i18n.t(`documents.track.status${cap(doc.status)}`) : doc.status
  const canVoid = (doc.status === 'sending' || doc.status === 'signed') && doc.signers.some((s) => s.status === 'pending') && !doc.signers.some((s) => s.status === 'declined')
  return (
    <div className="cc">
      <div className="cc-card">
        <h1 className="cc-heading">{doc.title}</h1>
        <p className="cc-helper">
          {doc.status === 'completed'
            ? <span className="chip chip-ok">{i18n.t('documents.track.statusLine', { status: docStatus })}</span>
            : i18n.t('documents.track.statusLine', { status: docStatus })}
        </p>
        <ol className="cd-tracking">
          {doc.signers.map((s) => (
            <li key={s.order} className="cd-tracking-row">
              <span className="cd-tracking-order">{s.order}.</span>{' '}
              <span className="cd-tracking-email">{s.email}</span>{' '}
              <span className={s.status === 'declined' ? 'cd-tracking-status chip chip-bad' : 'cd-tracking-status'}>{signerLabel(s)}</span>
              {s.status === 'declined' && (
                <span className="cd-tracking-at doc-activity-time">
                  {s.declineReason ? i18n.t('documents.decline.trackReason', { reason: s.declineReason }) : i18n.t('documents.decline.trackNoReason')}
                </span>
              )}
              {s.signedAt && <time className="cd-tracking-at doc-activity-time" dateTime={s.signedAt}>{i18n.t('documents.sign.signedOn', { date: formatSignedAt(s.signedAt) })}</time>}
              {s.status === 'signed' && s.method && SIGN_METHODS.includes(s.method) && <span className="doc-activity-time">{' '}{i18n.t(`documents.final.method${cap(s.method)}`)}</span>}
            </li>
          ))}
        </ol>
        {doc.status === 'completed' && <FinalDocumentButton documentId={doc.id} />}
        <DocumentActivity entries={doc.activity ?? []} />
        <AuditStatement />
        {canVoid && <button type="button" className="btn-quiet" onClick={() => setVoidOpen(true)}>{i18n.t('documents.void.button')}</button>}
        {toast && <p role={toastRole('error')} className="dz-toast">{i18n.t(toast)}</p>}
        <button type="button" className="btn-quiet" onClick={() => navigate(FILES_PATH)}>{i18n.t('documents.sent.backToFiles')}</button>
      </div>
      {voidOpen && <VoidDialog onClose={() => setVoidOpen(false)} onConfirm={() => confirmVoid(doc.id)} />}
    </div>
  )
}
