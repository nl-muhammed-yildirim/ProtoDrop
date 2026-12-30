import { useEffect, useRef, useState } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import LinkScreen from './LinkScreen'
import { getTraceParent } from '../../core/traceparent'
import i18n from '../../core/i18n/init'

interface ReSendScreenProps {
  originalTransferId: string
  onUpload: () => void
  /** T-040-04-03 (US-040-04): the member's sending workspace; omitted = not in an organization (no line, no toggle). */
  workspaceName?: string
  /** MAX_EMAILS of the workspace's org plan (US-040-04); omitted = personal cap. */
  workspaceMaxEmails?: number
}

// T-010-03 (endpoint 16): ResendTransferResult wire shape — mirrors Program.cs L254-268 exactly (id in 'n'-form, status as "Draft").
type ResendTransferResult = {
  id: string
  linkId: string
  status: string
  expiresAt: string
  totalBytes: number
  fileCount: number
  files: Array<{ fileId: string; name: string }>
  recipients: string[]
  note?: string | null
  senderName: string
  senderEmail?: string | null
  passwordRequired: boolean
}

// T-010-03 (FR-010-4): endpoint 16 — POST /api/v1/transfers/{id}/resend (same fixed-port style as existing endpoints).
const RESEND_ENDPOINT = `${API_BASE}/transfers/{id}/resend`

type ReSendState =
  | { phase: 'loading' }
  | { phase: 'filesGone' }
  | { phase: 'error' }
  | { phase: 'ready'; result: ResendTransferResult }

/**
 * T-010-03 (FR-010-2/4, AC-010-2 client half, EC-010-3): the re-send screen at /resend/{originalTransferId}.
 * On mount: POST endpoint 16 with cookie credentials. States: loading → filesGone (410 + code FILES_GONE — a
 * single-screen terminal state, no half-filled form) | error (non-410 failure — inline message + retry) |
 * ready (LinkScreen with the original's pre-filled values, all editable). The linkId/transferId passed to
 * LinkScreen are the NEW draft's minted values (endpoint 16 L68-74), not the original's.
 * T-064-04-01 (US-064-04): the ready state is the sending details form with every original value pre-filled plus a file summary
 * (total line + type-badge rows); filesGone / error are designed cards with focus placed on the heading / Try again. The password is never shown.
 * T-040-04-03 (US-040-04): an org member sees the 'Sending from' line and the personal-send toggle; the choice goes with the send body.
 */
export function ReSendScreen({ originalTransferId, onUpload, workspaceName, workspaceMaxEmails }: ReSendScreenProps) {
  const [state, setState] = useState<ReSendState>({ phase: 'loading' })
  // T-010-03: retry — bumping the key re-runs the mount effect (same pattern as RecipientPage's ?t= re-query).
  const [loadKey, setLoadKey] = useState(0)

  const headingRef = useRef<HTMLHeadingElement>(null)
  const retryRef = useRef<HTMLButtonElement>(null)
  // AC-064-4.2 / AC-064-4.3: entering a terminal state moves focus to its heading / Try again (each failed retry too).
  useEffect(() => {
    if (state.phase === 'filesGone') headingRef.current?.focus()
    else if (state.phase === 'error') retryRef.current?.focus()
  }, [state])

  useEffect(() => {
    let cancelled = false
    void (async () => {
      try {
        const res = await fetch(RESEND_ENDPOINT.replace('{id}', originalTransferId), {
          method: 'POST',
          credentials: 'include',
          headers: { traceparent: getTraceParent() },
        })
        if (res.status === 410) {
          // T-010-03 (FR-010-4): FILES_GONE — Problem+JSON body with code === "FILES_GONE" → single-screen state.
          const body = (await res.json().catch(() => null)) as { code?: string } | null
          if (!cancelled && body?.code === 'FILES_GONE') {
            setState({ phase: 'filesGone' })
            return
          }
        }
        if (!res.ok) {
          if (!cancelled) setState({ phase: 'error' })
          return
        }
        const result = (await res.json()) as ResendTransferResult
        if (!cancelled) setState({ phase: 'ready', result })
      } catch {
        if (!cancelled) setState({ phase: 'error' })
      }
    })()
    return () => {
      cancelled = true
    }
  }, [originalTransferId, loadKey])

  if (state.phase === 'loading') {
    return (
      <section className="ls rs-state" aria-busy="true">
        <div className="ls-card">
          <h1 className="ls-heading">{i18n.t('app.title.resend')}</h1>
          <p className="rs-loading" role="status">{i18n.t('link.resend.loading')}</p>
        </div>
      </section>
    )
  }

  if (state.phase === 'filesGone') {
    // T-010-03 (EC-010-3): FILES_GONE is a screen-level state — no LinkScreen, no form, no error toast.
    return (
      <section className="ls rs-state rs-filesgone" aria-label={i18n.t('link.resend.filesDeletedAria')}>
        <div className="ls-card">
          <h1 id="rs-filesgone-heading" className="ls-heading rs-filesgone-heading" ref={headingRef} tabIndex={-1}>{i18n.t('link.resend.filesDeletedHeading')}</h1>
          <p className="rs-body">{i18n.t('link.resend.filesDeletedBody')}</p>
          <button type="button" className="btn-primary rs-filesgone-upload" onClick={onUpload}>{i18n.t('link.resend.uploadButton')}</button>
        </div>
      </section>
    )
  }

  if (state.phase === 'error') {
    // T-010-03 / AC-064-4.3: generic error — non-410 failure → inline message + retry (focus lands on Try again).
    return (
      <section className="ls rs-state rs-error" aria-label={i18n.t('link.resend.errorAria')}>
        <div className="ls-card">
          <h1 className="ls-heading">{i18n.t('app.title.resend')}</h1>
          <p role="alert" className="rs-error-message">{i18n.t('link.resend.errorMessage')}</p>
          <button type="button" ref={retryRef} className="btn-primary rs-error-retry" onClick={() => { setState({ phase: 'loading' }); setLoadKey((k) => k + 1) }}>{i18n.t('link.resend.tryAgain')}</button>
        </div>
      </section>
    )
  }

  const { result } = state
  return (
    <LinkScreen
      linkId={result.linkId}
      transferId={result.id}
      senderName={result.senderName}
      initialSenderEmail={result.senderEmail ?? ''}
      initialRecipients={result.recipients.join('\n')}
      initialNote={result.note ?? ''}
      passwordRequired={result.passwordRequired}
      sentHeading={i18n.t('link.resend.newLinkReady')}
      resendFiles={{ files: result.files, totalBytes: result.totalBytes }}
      onSendAgain={() => onUpload()}
      workspaceName={workspaceName}
      workspaceMaxEmails={workspaceMaxEmails}
    />
  )
}

export default ReSendScreen
