import { useEffect, useRef, useState } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import { getTraceParent } from '../../core/traceparent'
import { getMaxEmails } from '../../core/upload/planLimits'
import { parseRecipients, validateAddress } from './recipients'
import { NOTE_MAX_LENGTH, NOTE_WARN_AT, SENDER_NAME_MAX_LENGTH } from './detailLimits'
import i18n from '../../core/i18n/init'
import { ACTIVE_TRANSFERS_EXCEEDED, SCHEDULE_OUT_OF_WINDOW, parseProblem } from '../../core/api/errorMap'
import ActiveTransfersLimit from './ActiveTransfersLimit'
import ScheduleControl from './ScheduleControl'
import type { SendMode } from './ScheduleControl'
import { checkSchedule, toUtcIso } from './schedule'
import type { ScheduleError, ScheduleWindow } from './schedule'
import { formatDate, formatTime } from '../../core/i18n/format'
import { copyText } from '../../core/ui/copyText'
import { DayStrip } from '../../core/ui/DayStrip'
import { fileBadge } from '../../core/ui/fileBadge'
import { formatBytes } from '../../core/upload/formatBytes'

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
}

type SendResponse = {
  id: string
  linkId: string
  status: string
  expiresAt: string
  totalBytes: number
  fileCount: number
  recipients: string[]
  // US-022-01 (FR-022-4): echoed due time (UTC ISO) when the transfer was scheduled; null/absent otherwise.
  scheduledSendAt?: string | null
}

type SendPhase = 'form' | 'sent'

// T-064-03-01 (D2): the response facts the sent screen shows; sentAtMs anchors the day strip (same convention as the recipient page).
type SentInfo = { expiresAt: string; recipientCount: number; scheduledSendAt: string | null; sentAtMs: number }

/** Outcome variant from the server's echo: no recipients = link only (even when a time was set), else scheduled, else sent. */
function sentVariant(sent: SentInfo): 'linkOnly' | 'scheduled' | 'sent' {
  if (sent.recipientCount === 0) return 'linkOnly'
  return sent.scheduledSendAt !== null ? 'scheduled' : 'sent'
}

function sentHeadingFor(variant: 'linkOnly' | 'scheduled' | 'sent'): string {
  if (variant === 'scheduled') return i18n.t('link.ready.scheduledHeading')
  if (variant === 'sent') return i18n.t('link.ready.sentHeading')
  return i18n.t('link.ready.linkOnlyHeading')
}

function sentSubFor(sent: SentInfo, variant: 'linkOnly' | 'scheduled' | 'sent'): string {
  if (variant === 'scheduled' && sent.scheduledSendAt !== null) {
    return i18n.t('link.ready.scheduledSub', { date: formatDate(sent.scheduledSendAt), time: formatTime(sent.scheduledSendAt) })
  }
  if (variant === 'sent') return i18n.t('link.ready.sentSub', { count: sent.recipientCount })
  return i18n.t('link.ready.linkOnlySub')
}

// T-002-04 (TA-4.2#3): endpoint 3 — activate the Draft transfer; {id} filled per component (same fixed-port style as StagingList's DRAFT_ENDPOINT).
const SEND_ENDPOINT = `${API_BASE}/transfers/{id}/send`

/**
 * T-002-03: Link screen — the hero card shown after finalize.
 * The form offers no link; after send the sent state displays the full public URL `{origin}/t/{linkId}` in a
 * read-only copy field with a Copy button (shared copyText: navigator.clipboard + execCommand fallback).
 * Success state shows "Copied ✓" in --success for 2 s, then reverts (UI-Reference §4.5).
 * T-002-08: "Copy link only" + confirmation screen (FR-002-6/7, AC-002-3, TA-4.2#3): zero-email send via endpoint 3 with an
 * Idempotency-Key; whitespace-only recipients follow the same path; after any successful send the card swaps to
 * "Transfer sent." — link + Copy + Send again (M0 client-side pre-fill; F-TRF-010's endpoint 16 later).
 */
export function LinkScreen({ linkId, senderName, transferId, onSendAgain, initialRecipients, initialNote, passwordRequired, sentHeading, resendFiles, initialSenderEmail, guest }: LinkScreenProps) {
  const [copied, setCopied] = useState(false)
  const timeoutRef = useRef<number | null>(null)

  // T-016-03 (D-7): route-change focus — the form's heading; the link itself is offered on the sent screen.
  const headingRef = useRef<HTMLHeadingElement>(null)
  useEffect(() => { headingRef.current?.focus() }, [])

  // T-016-04 (D-3): sent-phase swap — after Send transfer the form unmounts and its focused button vanishes; focus
  // must land on the sent-state Copy button so keyboard users stay in flow. Runs AFTER the mount effect above.
  const sentCopyBtnRef = useRef<HTMLButtonElement>(null)

  // T-010-03 (AC-010-2 client half): pre-fill from the original transfer's snapshot — editable; the send body carries the form values.
  const [recipientsRaw, setRecipientsRaw] = useState(initialRecipients ?? '')
  const [invalidAddresses, setInvalidAddresses] = useState<string[]>([])
  const [capExceeded, setCapExceeded] = useState(false)

  // T-002-07: sender name, email, and note fields
  const [fromName, setFromName] = useState(senderName ?? '')
  const [senderEmail, setSenderEmail] = useState(initialSenderEmail ?? '')
  const [emailError, setEmailError] = useState(false)
  const [note, setNote] = useState(initialNote ?? '')
  const senderEmailRef = useRef(senderEmail)

  // T-010-03 (FR-010-2): password field — starts empty in all cases (PBKDF2 is one-way; the plaintext can't be recovered).
  const [passwordValue, setPasswordValue] = useState('')
  const [showPassword, setShowPassword] = useState(false)

  // T-002-08: send + confirmation state (FR-002-6/7) — phase plus only the facts the sent screen shows (D2).
  const [sendState, setSendState] = useState<SendPhase>('form')
  const [sending, setSending] = useState(false) // double-click guard — endpoint 3 is idempotent per key anyway (TA-4.1.5).
  const [sendError, setSendError] = useState<string | null>(null)
  const [activeLimit, setActiveLimit] = useState<{ details?: string } | null>(null) // US-020-02: ACTIVE_TRANSFERS_EXCEEDED paywall

  // US-022-01 (FR-022-1): send-time choice — 'now' (default) or a scheduled datetime-local value; the server's echoed due time lives in `sent`.
  const [sendMode, setSendMode] = useState<SendMode>('now')
  const [scheduleLocal, setScheduleLocal] = useState('')
  const [scheduleError, setScheduleError] = useState<ScheduleError | null>(null)
  const [scheduleWindow, setScheduleWindow] = useState<ScheduleWindow | null>(null)   // US-022-03: served by GET /billing/plan
  const [sent, setSent] = useState<SentInfo | null>(null)

  // T-016-04 (D-3): sent-phase swap focus — the form's focused button unmounts with it; land on the sent-state Copy.
  useEffect(() => { if (sendState === 'sent') sentCopyBtnRef.current?.focus() }, [sendState])

  const url = `${window.location.origin}/t/${linkId}`

  // A copy that resolves after unmount must not start a timer nobody clears.
  const mountedRef = useRef(true)
  useEffect(() => {
    mountedRef.current = true
    return () => {
      mountedRef.current = false
      if (timeoutRef.current !== null) window.clearTimeout(timeoutRef.current)
    }
  }, [])

  // Sent phase only. A browser may refuse the write once the click's activation is gone: the sent screen then keeps Copy focused.
  const handleCopy = async (): Promise<void> => {
    const ok = await copyText(url)
    if (!mountedRef.current) return
    // copyText's fallback moves focus to a temporary textarea and removes it again: take focus back only when it was
    // left on nothing (body or null), never from a control the user moved to meanwhile.
    const active = document.activeElement
    if (active === null || active === document.body) sentCopyBtnRef.current?.focus()
    if (ok) {
      setCopied(true)
      if (timeoutRef.current !== null) window.clearTimeout(timeoutRef.current) // a second copy restarts the 2 s window
      timeoutRef.current = window.setTimeout(() => setCopied(false), 2000)
    }
  }

  const validateRecipients = (raw: string): void => {
    const parsed = parseRecipients(raw)
    const invalid = parsed.filter((addr) => !validateAddress(addr))
    setInvalidAddresses(invalid)
    setCapExceeded(parsed.length > getMaxEmails())
  }

  const handleRecipientsChange = (event: React.ChangeEvent<HTMLTextAreaElement>): void => {
    const value = event.target.value
    setRecipientsRaw(value)
    validateRecipients(value)
  }

  const handleRecipientsBlur = (): void => {
    validateRecipients(recipientsRaw)
  }

  const handleEmailChange = (event: React.ChangeEvent<HTMLInputElement>): void => {
    setSenderEmail(event.target.value)
    senderEmailRef.current = event.target.value
    setEmailError(false)
  }

  const handleEmailBlur = (): void => {
    // Read the DOM value directly — robust against tests that bypass React state via native setters.
    const input = document.getElementById('sender-email') as HTMLInputElement | null
    const value = (input?.value ?? '').trim()
    if (value.length === 0) {
      setEmailError(false)
    } else {
      setEmailError(!validateAddress(value))
    }
  }

  // React 18's synthetic blur handler can be swallowed by jsdom when the event is dispatched
  // directly on the element (instead of bubbling through the root). A native listener guarantees
  // the validation runs in both real browsers and tests.
  useEffect(() => {
    const input = document.getElementById('sender-email') as HTMLInputElement | null
    if (!input) return

    const onBlur = (): void => {
      handleEmailBlur()
    }

    input.addEventListener('blur', onBlur)
    return () => {
      input.removeEventListener('blur', onBlur)
    }
  }, [])

  const noteTooLong = note.length > NOTE_MAX_LENGTH

  // EC-064-2.2: focus request — a fresh object per request so the same field can be focused twice; applied after commit
  // so the error text and aria-describedby are in the DOM before focus lands.
  const [focusRequest, setFocusRequest] = useState<{ id: string } | null>(null)
  useEffect(() => { if (focusRequest) document.getElementById(focusRequest.id)?.focus() }, [focusRequest])

  // EC-064-2.2: first invalid field in DOM order, recomputed from the current values (not from what is shown).
  const findFirstInvalid = (): string | null => {
    const parsed = parseRecipients(recipientsRaw)
    if (parsed.length > getMaxEmails() || parsed.some((addr) => !validateAddress(addr))) return 'recipients-textarea'
    const email = senderEmail.trim()
    if (email.length > 0 && !validateAddress(email)) return 'sender-email'
    if (note.length > NOTE_MAX_LENGTH) return 'note-textarea'
    return null
  }

  /** Shows the errors for the current values and moves focus to the first invalid field; false = nothing invalid. */
  const rejectInvalid = (): boolean => {
    const first = findFirstInvalid()
    if (first === null) return false
    validateRecipients(recipientsRaw)
    const email = senderEmail.trim()
    setEmailError(email.length > 0 && !validateAddress(email))
    setFocusRequest({ id: first })
    return true
  }

  const blankOr = (value: string): string | undefined => (value.trim() === '' ? undefined : value) // blank sender fields are omitted.

  // T-002-08 (AC-002-3): endpoint 3 — activate the transfer; emails [] is the link-only path (zero EmailRecipient rows).
  const sendTransfer = async (emails: string[], scheduledSendAt?: string): Promise<boolean> => {
    setSending(true)
    setSendError(null)
    setActiveLimit(null)
    try {
      let res: Response
      try {
        res = await fetch(SEND_ENDPOINT.replace('{id}', transferId), {
          method: 'POST',
          credentials: 'include',
          headers: {
            'Content-Type': 'application/json',
            'Idempotency-Key': crypto.randomUUID(),
            traceparent: getTraceParent(),
          },
          body: JSON.stringify({
            emails,
            senderName: blankOr(fromName),
            senderEmail: blankOr(senderEmail),
            note: blankOr(note),
            // T-010-03 (FR-010-2): password — only included when non-empty; the handler at Program.cs L217 reads it.
            password: blankOr(passwordValue),
            // US-022-01 (FR-022-4): UTC ISO instant — only present when scheduling; absent = send now.
            ...(scheduledSendAt !== undefined ? { scheduledSendAt } : {}),
          }),
        })
      } catch {
        // fetch() rejection (network down / CORS / dev server not up on :8080) — same inline error as the non-ok path.
        setSendError('Sending failed. Please try again.')
        return false
      }
      if (!res.ok) {
        const problem = parseProblem(await res.json().catch(() => null))
        if (problem?.code === ACTIVE_TRANSFERS_EXCEEDED) {
          setActiveLimit({ details: problem.details }) // FR-020-6: exact number + Upgrade CTA instead of the generic failure
          return false
        }
        if (problem?.code === SCHEDULE_OUT_OF_WINDOW) {
          setScheduleError('outOfWindow')   // US-022-03: server re-validation (clock skew / idle form) — inline, not a generic failure
          return false
        }
        setSendError('Sending failed. Please try again.')
        return false
      }
      const response = (await res.json()) as SendResponse
      setSent({
        expiresAt: response.expiresAt,
        recipientCount: response.recipients.length,
        scheduledSendAt: response.scheduledSendAt ?? null,   // US-022-01: drives the scheduled variant.
        sentAtMs: Date.now(),
      })
      setSendState('sent')
      return true
    } finally {
      setSending(false)
    }
  }

  // T-002-08 (FR-002-6): "Copy link only" — activate, then copy; nothing is copied when the send failed.
  const handleCopyLinkOnly = async (): Promise<void> => {
    if (sending || rejectInvalid()) return
    // Whitespace-only recipients ⇒ [] — the same link-only path.
    if (await sendTransfer(parseRecipients(recipientsRaw))) await handleCopy()
  }

  // T-002-08: "Send transfer" — non-empty parsed emails from the field.
  const handleSendTransfer = async (): Promise<void> => {
    if (sending || rejectInvalid()) return
    if (sendMode === 'schedule') {
      // US-022-03 (FR-022-2): window check on submit; a missing window fails closed as 'required'. Non-null = inline error, nothing sent.
      const err = scheduleWindow ? checkSchedule(scheduleLocal, Date.now(), scheduleWindow) : 'required'
      const iso = toUtcIso(scheduleLocal)
      if (err !== null || iso === null) { setScheduleError(err ?? 'required'); setFocusRequest({ id: 'schedule-at' }); return }
      setScheduleError(null)
      await sendTransfer(parseRecipients(recipientsRaw), iso)
      return
    }
    await sendTransfer(parseRecipients(recipientsRaw))
  }

  const variant = sent === null ? null : sentVariant(sent)
  const sentTitle = sentHeading ?? (variant === null ? '' : sentHeadingFor(variant))

  return (
    <section className="ls" aria-label={sendState === 'sent' ? sentTitle : i18n.t('link.ready.linkReady')}>
      <div className="ls-card">
        {sendState === 'sent' && sent !== null && variant !== null ? (
          // T-002-08 (FR-002-7): confirmation screen — in-place swap, no route navigation. T-064-03-01: outcome heading, link, day strip.
          <>
            <h1 className="ls-heading">{sentTitle}</h1>
            <p className="ls-sent-sub">{sentSubFor(sent, variant)}</p>
            <div className="ls-link" role="group" aria-labelledby="ls-link-label">
              <span id="ls-link-label" className="ls-link-label">{i18n.t('link.ready.linkLabel')}</span>
              <div className="ls-field">
                <span className="ls-url">{url}</span>
                {/* T-016-04 (D-3): this is the SENT-state Copy — focus target after Send transfer swaps the form out. */}
                <button type="button" className="ls-copy-btn" ref={sentCopyBtnRef} onClick={() => void handleCopy()}>
                  {copied ? i18n.t('link.ready.copied') : i18n.t('link.ready.copy')}
                </button>
              </div>
            </div>
            {copied && (
              <p className="ls-copy-success" role="status">{i18n.t('link.ready.copied')}</p>
            )}
            <DayStrip start={new Date(sent.sentAtMs)} end={new Date(sent.expiresAt)} size="large" className="ls-days" />
            <div className="ls-sent-actions">
              <a className="btn-secondary ls-view-link" href={url} target="_blank" rel="noopener noreferrer">{i18n.t('link.ready.viewAsRecipient')}</a>
              {/* M0: client-side pre-fill via onSendAgain — F-TRF-010's endpoint 16 does the re-draft later. */}
              <button
                type="button"
                className="ls-send-btn"
                onClick={() => onSendAgain?.(useUploadEngine.getState().files.map((f) => ({ name: f.name, size: f.size })))}
              >
                {i18n.t('link.ready.sendAgain')}
              </button>
            </div>
          </>
        ) : (
          <>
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
            <div className="ls-form" role="group" aria-labelledby="ls-details-heading">
              <h2 id="ls-details-heading" className="ls-form-heading">{i18n.t('link.ready.detailsHeading')}</h2>
              {/* T-002-05: recipients field — parse + validate on blur; per-address inline errors, no blocking modal */}
              <div className="ls-recipients">
                {invalidAddresses.length > 0 && (   // T-016-03 (EC-016-4): summary line for the bad addresses below.
                  <p id="recipients-error-summary" role="alert" className="ls-recipients-summary">{i18n.t('link.ready.recipientErrorsSummary', { count: invalidAddresses.length })}</p>
                )}
                <label className="ls-recipients-label" htmlFor="recipients-textarea">{i18n.t('link.ready.recipientsLabel')}</label>
                <textarea
                  id="recipients-textarea"
                  className="ls-recipients-textarea"
                  value={recipientsRaw}
                  onChange={handleRecipientsChange}
                  onBlur={handleRecipientsBlur}
                  placeholder={i18n.t('link.ready.recipientsPlaceholder')}
                  aria-describedby={['recipients-helper', invalidAddresses.length > 0 ? 'recipients-error-summary' : null, capExceeded ? 'recipients-cap-error' : null].filter(Boolean).join(' ')}   // AC-064-2.1, T-016-03 (EC-016-4), T-061-03-01 (AC-061-3.2).
                  aria-invalid={invalidAddresses.length > 0 || capExceeded ? true : undefined}
                />
                <p id="recipients-helper" className="ls-recipients-helper">{i18n.t('link.ready.helperText', { max: getMaxEmails() })}</p>
                {invalidAddresses.map((addr) => (
                  <p key={addr} className="ls-recipients-error">{addr}</p>
                ))}
                {capExceeded && (
                  <p id="recipients-cap-error" className="ls-recipients-error">{i18n.t('link.ready.maxRecipients', { max: getMaxEmails() })}</p>
                )}
              </div>
              {/* T-002-07: sender name, email, and note fields */}
              <div className="ls-sender">
                <label className="ls-sender-label" htmlFor="from-name">{i18n.t('link.ready.fromLabel')}</label>
                <input
                  id="from-name"
                  type="text"
                  className="ls-sender-input"
                  value={fromName}
                  onChange={(e: React.ChangeEvent<HTMLInputElement>) => setFromName(e.target.value)}
                  maxLength={SENDER_NAME_MAX_LENGTH}
                  placeholder={i18n.t('link.ready.yourNamePlaceholder')}
                  aria-describedby="from-name-helper"
                />
                <p id="from-name-helper" className="field-help">{i18n.t('link.ready.fromHelper')}</p>
              </div>
              <div className="ls-sender">
                <label className="ls-sender-label" htmlFor="sender-email">{i18n.t('link.ready.emailLabel')}</label>
                <input
                  id="sender-email"
                  type="email"
                  className="ls-sender-input"
                  value={senderEmail}
                  onChange={handleEmailChange}
                  onBlur={handleEmailBlur}
                  placeholder={i18n.t('link.ready.emailPlaceholder')}
                  aria-describedby={emailError ? 'sender-email-helper sender-email-error' : 'sender-email-helper'}   // T-016-03 (EC-016-4).
                  aria-invalid={emailError ? true : undefined}
                />
                <p id="sender-email-helper" className="field-help">{i18n.t('link.ready.emailHelper')}</p>
                {emailError && (
                  <p className="ls-sender-error" id="sender-email-error">{i18n.t('link.ready.emailError')}</p>
                )}
              </div>
              <div className="ls-sender">
                <label className="ls-sender-label" htmlFor="note-textarea">{i18n.t('link.ready.noteLabel')}</label>
                <textarea
                  id="note-textarea"
                  className="ls-note-textarea"
                  value={note}
                  onChange={(e: React.ChangeEvent<HTMLTextAreaElement>) => setNote(e.target.value)}
                  maxLength={NOTE_MAX_LENGTH}
                  placeholder={i18n.t('link.ready.addNotePlaceholder')}
                  aria-describedby={noteTooLong ? 'note-counter note-error' : 'note-counter'}
                  aria-invalid={noteTooLong ? true : undefined}
                />
                <p id="note-counter" className={`ls-char-counter${note.length >= NOTE_WARN_AT ? ' ls-char-counter--warning' : ''}`}>
                  {i18n.t('link.ready.noteCounter', { used: note.length, max: NOTE_MAX_LENGTH })}
                </p>
                {noteTooLong && (
                  <p id="note-error" className="ls-sender-error">{i18n.t('link.ready.noteTooLong')}</p>
                )}
              </div>
              {/* T-010-03 (FR-010-2, UI-Reference §5.2): password field — starts empty; the label notes a password was set on the original. */}
              <div className="ls-password-field">
                <label className="ls-sender-label" htmlFor="link-password">
                  {passwordRequired === true ? i18n.t('link.ready.passwordWasSet') : i18n.t('link.ready.passwordLabel')}
                </label>
                <div className="ls-password-row">
                  <input
                    id="link-password"
                    type={showPassword ? 'text' : 'password'}
                    className="ls-password-input"
                    value={passwordValue}
                    onChange={(e: React.ChangeEvent<HTMLInputElement>) => setPasswordValue(e.target.value)}
                    placeholder={i18n.t('link.ready.optionalPlaceholder')}
                    autoComplete="new-password"
                    aria-describedby="link-password-helper"
                  />
                  <button
                    type="button"
                    className="ls-password-toggle btn-secondary"
                    aria-label={showPassword ? i18n.t('link.ready.hidePasswordAria') : i18n.t('link.ready.showPasswordAria')}
                    aria-pressed={showPassword}
                    onClick={() => setShowPassword((s) => !s)}
                  >
                    {showPassword ? i18n.t('link.ready.hideButton') : i18n.t('link.ready.showButton')}
                  </button>
                </div>
                <p id="link-password-helper" className="field-help">{i18n.t('link.ready.passwordHelper')}</p>
              </div>
              {/* US-022-01 (FR-022-1): "When" radios — renders nothing while feature.scheduling is off. */}
              <ScheduleControl
                mode={sendMode}
                onModeChange={setSendMode}
                value={scheduleLocal}
                onValueChange={(v) => { setScheduleLocal(v); setScheduleError(null) }}
                error={scheduleError}
                onWindowChange={setScheduleWindow}
              />
            </div>
            {/* T-002-08 / EC-064-2.2: Send transfer + link-only — disabled only while in flight; an invalid form moves focus to the first invalid field. */}
            <div className="ls-actions">
              <button type="button" className="ls-send-btn" onClick={() => void handleSendTransfer()} disabled={sending}>{i18n.t('link.ready.sendTransferButton')}</button>
              <button type="button" className="ls-copyonly-btn" onClick={() => void handleCopyLinkOnly()} disabled={sending}>{i18n.t('link.ready.copyLinkOnlyButton')}</button>
            </div>
            {sendError && (
              <p className="ls-send-error" role="alert">{sendError}</p>
            )}
            {activeLimit && <ActiveTransfersLimit details={activeLimit.details} />}
          </>
        )}
      </div>
      {/* AC-064-3.3 / EC-064-3.2: guests only; a caller that omits `guest` never shows it. */}
      {sendState === 'sent' && guest === true && (
        <aside className="ls-invite" aria-labelledby="ls-invite-heading">
          <div className="ls-invite-text">
            <h2 id="ls-invite-heading" className="ls-invite-heading">{i18n.t('link.ready.inviteHeading')}</h2>
            <p className="ls-invite-body">{i18n.t('link.ready.inviteBody')}</p>
          </div>
          <a className="btn-secondary ls-invite-cta" href="/account">{i18n.t('link.ready.inviteCta')}</a>
        </aside>
      )}
    </section>
  )
}

export default LinkScreen
