import { useEffect, useRef, useState } from 'react'

import { useUploadEngine } from '../../core/upload/UploadEngine'
import { getPersonalMaxEmails } from '../../core/upload/planLimits'
import { parseRecipients, validateAddress } from './recipients'
import { NOTE_MAX_LENGTH } from './detailLimits'
import i18n from '../../core/i18n/init'
import ActiveTransfersLimit from './ActiveTransfersLimit'
import DetailsForm from './DetailsForm'
import SentScreen from './SentScreen'
import { checkSchedule, toUtcIso } from './schedule'
import type { ScheduleError, ScheduleWindow } from './schedule'
import { EMPTY_DETAILS, buildSendBody, postSend, resendMessage, sendKeyFor } from './sendRequest'
import type { Details, Intent, SentInfo } from './sendRequest'
import { formatBytes } from '../../core/upload/formatBytes'
import { fileBadge } from '../../core/ui/fileBadge'

interface LinkScreenProps {
  linkId: string
  senderName?: string
  transferId: string
  onSendAgain?: (entries: Array<{ name: string; size: number }>) => void
  // T-010-03 (FR-010-2/4): re-send pre-fill props — the screen is reused for the re-send flow.
  initialRecipients?: string
  initialNote?: string
  passwordRequired?: boolean
  sentHeading?: string
  /** T-064-04-01 (AC-064-4.1): re-send file summary — the original's files and total size; omitted on the normal send flow. */
  resendFiles?: { files: ReadonlyArray<{ fileId: string; name: string }>; totalBytes: number }
  /** T-064-04-01 (AC-064-4.1): the original's sender email, pre-filled and editable. */
  initialSenderEmail?: string
  /** T-064-03-01 (AC-064-3.3, EC-064-3.2): true only for a signed-out sender — the sent screen then adds one quiet account invitation. Omitted = never shown. */
  guest?: boolean
  /** US-040-04 (T-040-04-03): the org workspace this re-send is attributed to; omitted = no "Sending from" line and no toggle. */
  workspaceName?: string
  /** US-040-04: MAX_EMAILS of the workspace's org plan; omitted = no plan facts (personal cap applies). */
  workspaceMaxEmails?: number
}

type SendPhase = 'form' | 'sent'

/**
 * Link screen — since T-064-05-02 the RE-SEND screen only (`ReSendScreen`): the landing flow has its own page that sends while the
 * files upload. The form is `DetailsForm`, the sent card is `SentScreen`, the request is `sendRequest.ts`.
 * "Get a link without emailing" always posts `emails: []` and never a time: the typed recipients stay in the form but are not sent.
 * The send key is kept for the same body (spec 5.6), so a press that repeats a lost request replays instead of sending twice.
 */
export function LinkScreen({ linkId, senderName, transferId, onSendAgain, initialRecipients, initialNote, passwordRequired, sentHeading, resendFiles, initialSenderEmail, guest, workspaceName, workspaceMaxEmails }: LinkScreenProps) {
  // T-016-03 (D-7): route-change focus — the form's heading; the link itself is offered on the sent screen.
  const headingRef = useRef<HTMLHeadingElement>(null)
  useEffect(() => { headingRef.current?.focus() }, [])

  // T-010-03 (AC-010-2 client half): pre-fill from the original transfer's snapshot — editable; the send body carries the form values.
  const [details, setDetails] = useState<Details>({ ...EMPTY_DETAILS, recipientsRaw: initialRecipients ?? '', fromName: senderName ?? '', senderEmail: initialSenderEmail ?? '', note: initialNote ?? '' })
  const maxEmails = details.personal !== true && workspaceMaxEmails !== undefined ? workspaceMaxEmails : getPersonalMaxEmails()
  const [phase, setPhase] = useState<SendPhase>('form')
  const [sending, setSending] = useState(false) // double-click guard
  const [sendError, setSendError] = useState<string | null>(null)
  const [activeLimit, setActiveLimit] = useState<{ details?: string } | null>(null) // US-020-02: ACTIVE_TRANSFERS_EXCEEDED paywall
  const [scheduleError, setScheduleError] = useState<ScheduleError | null>(null)
  const [scheduleWindow, setScheduleWindow] = useState<ScheduleWindow | null>(null) // US-022-03: served by GET /billing/plan
  const [sent, setSent] = useState<SentInfo | null>(null)
  const [copyOnMount, setCopyOnMount] = useState(false)
  const [errorsSeq, setErrorsSeq] = useState(0)
  const sendMemo = useRef<{ key: string; body: string; transferId: string } | null>(null)

  // EC-064-2.2: focus request — a fresh object per request so the same field can be focused twice; applied after commit
  // so the error text and aria-describedby are in the DOM before focus lands.
  const [focusRequest, setFocusRequest] = useState<{ id: string } | null>(null)
  useEffect(() => { if (focusRequest) document.getElementById(focusRequest.id)?.focus() }, [focusRequest])

  const change = (patch: Partial<Details>): void => {
    setDetails((d) => ({ ...d, ...patch }))
    if (patch.scheduleLocal !== undefined) setScheduleError(null)
  }

  // EC-064-2.2: first invalid field in DOM order, recomputed from the current values. Link only checks neither recipients nor time.
  const findFirstInvalid = (intent: Intent): string | null => {
    if (intent === 'email') {
      const parsed = parseRecipients(details.recipientsRaw)
      if (parsed.length > maxEmails || parsed.some((addr) => !validateAddress(addr))) return 'recipients-textarea'
    }
    const email = details.senderEmail.trim()
    if (email.length > 0 && !validateAddress(email)) return 'sender-email'
    if (details.note.length > NOTE_MAX_LENGTH) return 'note-textarea'
    return null
  }

  const send = async (intent: Intent): Promise<void> => {
    if (sending) return
    const first = findFirstInvalid(intent)
    if (first !== null) { setErrorsSeq((n) => n + 1); setFocusRequest({ id: first }); return }
    let iso: string | null = null
    if (intent === 'email' && details.sendMode === 'schedule') {
      // US-022-03 (FR-022-2): window check on submit; a missing window fails closed as 'required'. Non-null = inline error, nothing sent.
      const err = scheduleWindow ? checkSchedule(details.scheduleLocal, Date.now(), scheduleWindow) : 'required'
      iso = toUtcIso(details.scheduleLocal)
      if (err !== null || iso === null) { setScheduleError(err ?? 'required'); setFocusRequest({ id: 'schedule-at' }); return }
      setScheduleError(null)
    }
    const body = buildSendBody(details, intent, iso)
    const key = sendKeyFor(sendMemo.current, body, transferId)
    sendMemo.current = { key, body, transferId }
    setSending(true)
    setSendError(null)
    setActiveLimit(null)
    const outcome = await postSend(transferId, key, body)
    setSending(false)
    if (outcome.kind === 'sent') {
      setSent(outcome.info)
      setCopyOnMount(intent === 'linkOnly')
      setPhase('sent')
      return
    }
    const message = resendMessage(outcome)
    if (message === 'activeLimit' && outcome.kind === 'activeLimit') setActiveLimit({ details: outcome.details }) // FR-020-6: exact number + Upgrade CTA
    else if (message === 'scheduleWindow') setScheduleError('outOfWindow') // US-022-03: server re-validation — inline, not a generic failure
    else setSendError('Sending failed. Please try again.')
  }

  if (phase === 'sent' && sent !== null) {
    return (
      <SentScreen
        linkId={linkId}
        sent={sent}
        sentHeading={sentHeading}
        guest={guest}
        copyOnMount={copyOnMount}
        onSendAgain={() => onSendAgain?.(useUploadEngine.getState().files.map((f) => ({ name: f.name, size: f.size })))}
      />
    )
  }

  return (
    <section className="ls" aria-label={i18n.t('link.ready.linkReady')}>
      <div className="ls-card">
        <h1 className="ls-heading" ref={headingRef} tabIndex={-1}>{i18n.t('link.ready.linkReady')}</h1>
        {/* T-064-04-01 (AC-064-4.1, EC-010-3): re-send file summary in the sending look — total line + type-badge rows (all-or-nothing; no per-file selection). */}
        {resendFiles && (
          <div className="ls-files" role="group" aria-labelledby="ls-files-total">
            <p className="ls-banner">{i18n.t('link.ready.resendIntro')}</p>
            <p id="ls-files-total" className="sl-total">
              {resendFiles.files.length === 1
                ? i18n.t('landing.staging.totalSingle', { total: formatBytes(resendFiles.totalBytes) })
                : i18n.t('landing.staging.totalMany', { count: resendFiles.files.length, total: formatBytes(resendFiles.totalBytes) })}
            </p>
            <ul className="sl-list ls-files-list">
              {resendFiles.files.map((f) => (
                <li key={f.fileId} className="sl-row">
                  <span className="sl-icon" aria-hidden="true">{fileBadge(f.name)}</span>
                  <div className="sl-body"><span className="sl-name" title={f.name}>{f.name}</span></div>
                </li>
              ))}
            </ul>
          </div>
        )}
        <DetailsForm
          values={details}
          onChange={change}
          passwordRequired={passwordRequired}
          scheduleError={scheduleError}
          onWindowChange={setScheduleWindow}
          showErrorsSeq={errorsSeq}
          workspaceName={workspaceName}
          maxEmails={maxEmails}
        />
        {/* T-002-08 / EC-064-2.2: Send transfer + link-only — disabled only while in flight; an invalid form moves focus to the first invalid field. */}
        <div className="ls-actions">
          <button type="button" className="ls-send-btn" onClick={() => void send('email')} disabled={sending}>{i18n.t('link.ready.sendTransferButton')}</button>
          <button type="button" className="ls-copyonly-btn" onClick={() => void send('linkOnly')} disabled={sending}>{i18n.t('link.ready.copyLinkOnlyButton')}</button>
        </div>
        {sendError && (
          <p className="ls-send-error" role="alert">{sendError}</p>
        )}
        {activeLimit && <ActiveTransfersLimit details={activeLimit.details} />}
      </div>
    </section>
  )
}

export default LinkScreen
