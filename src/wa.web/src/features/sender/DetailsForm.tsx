import { useEffect, useRef, useState } from 'react'

import i18n from '../../core/i18n/init'
import { getMaxEmails } from '../../core/upload/planLimits'
import { NOTE_MAX_LENGTH, NOTE_WARN_AT, SENDER_NAME_MAX_LENGTH } from './detailLimits'
import { parseRecipients, validateAddress } from './recipients'
import ScheduleControl from './ScheduleControl'
import type { ScheduleError, ScheduleWindow, SchedulingInfo } from './schedule'
import type { Details } from './sendRequest'

interface DetailsFormProps {
  values: Details
  onChange: (patch: Partial<Details>) => void
  /** T-010-03: re-send only — the label notes that the original had a password. */
  passwordRequired?: boolean
  /** Set by the parent when the time was rejected (client window check or server 422); null = no error. */
  scheduleError: ScheduleError | null
  /** Re-send: the window of the control's own plan read. */
  onWindowChange?: (w: ScheduleWindow | null) => void
  /** The landing: permission and window from the send-flow store (the control then reads no plan itself). */
  schedulingPlan?: SchedulingInfo
  nowLabel?: string
  scheduleHint?: string
  /** Bumped by the parent on a rejected press: the sender-email error shows again for the current value. */
  showErrorsSeq?: number
  /** The first heading: the landing focuses it when the sender goes back to the form (S-07). */
  headingRef?: React.Ref<HTMLHeadingElement>
  /** US-040-04: the org workspace this send is attributed to; omitted = no line and no toggle. */
  workspaceName?: string
  /** Re-send: the recipient cap of the attribution chosen on this screen; omitted = getMaxEmails() (landing). */
  maxEmails?: number
}

const noWindow = (): void => {}

/**
 * T-064-05-02: the details form of the link screen (US-064-02) as a controlled component, cut out of `LinkScreen` without markup
 * changes so the landing (while files upload) and re-send show the same fields. The values live in the parent: the send-flow
 * store on the landing, component state on re-send. Recipient and note errors are derived from the values; the sender-email
 * error shows on blur and on a rejected press.
 */
export function DetailsForm({ values, onChange, passwordRequired, scheduleError, onWindowChange, schedulingPlan, nowLabel, scheduleHint, showErrorsSeq = 0, headingRef, workspaceName, maxEmails }: DetailsFormProps) {
  const max = maxEmails ?? getMaxEmails()
  const { recipientsRaw, fromName, senderEmail, note, password, sendMode, scheduleLocal } = values
  const [showPassword, setShowPassword] = useState(false)
  const [emailError, setEmailError] = useState(false)

  const parsed = parseRecipients(recipientsRaw)
  const invalidAddresses = parsed.filter((addr) => !validateAddress(addr))
  const capExceeded = parsed.length > max
  const noteTooLong = note.length > NOTE_MAX_LENGTH

  const handleEmailBlur = (): void => {
    // Read the DOM value directly — robust against tests that bypass React state via native setters.
    const input = document.getElementById('sender-email') as HTMLInputElement | null
    const value = (input?.value ?? '').trim()
    setEmailError(value.length > 0 && !validateAddress(value))
  }
  const blurRef = useRef(handleEmailBlur)
  blurRef.current = handleEmailBlur

  // React 18's synthetic blur handler can be swallowed by jsdom when the event is dispatched directly on the element
  // (instead of bubbling through the root). A native listener guarantees the validation runs in both real browsers and tests.
  useEffect(() => {
    const input = document.getElementById('sender-email') as HTMLInputElement | null
    if (!input) return
    const onBlur = (): void => { blurRef.current() }
    input.addEventListener('blur', onBlur)
    return () => { input.removeEventListener('blur', onBlur) }
  }, [])

  // A rejected press (S-01): show the email error for the value as it is now.
  useEffect(() => {
    if (showErrorsSeq === 0) return
    const email = senderEmail.trim()
    setEmailError(email.length > 0 && !validateAddress(email))
  }, [showErrorsSeq]) // only a new press shows errors again

  return (
    <div className="ls-form" role="group" aria-labelledby="ls-details-heading">
      <h2 id="ls-details-heading" className="ls-form-heading" ref={headingRef} tabIndex={-1}>{i18n.t('link.ready.detailsHeading')}</h2>
      {/* T-002-05: recipients field — per-address inline errors, no blocking modal */}
      <div className="ls-recipients">
        {invalidAddresses.length > 0 && (   // T-016-03 (EC-016-4): summary line for the bad addresses below.
          <p id="recipients-error-summary" role="alert" className="ls-recipients-summary">{i18n.t('link.ready.recipientErrorsSummary', { count: invalidAddresses.length })}</p>
        )}
        <label className="ls-recipients-label" htmlFor="recipients-textarea">{i18n.t('link.ready.recipientsLabel')}</label>
        <textarea
          id="recipients-textarea"
          className="ls-recipients-textarea"
          value={recipientsRaw}
          onChange={(e: React.ChangeEvent<HTMLTextAreaElement>) => onChange({ recipientsRaw: e.target.value })}
          placeholder={i18n.t('link.ready.recipientsPlaceholder')}
          aria-describedby={['recipients-helper', invalidAddresses.length > 0 ? 'recipients-error-summary' : null, capExceeded ? 'recipients-cap-error' : null].filter(Boolean).join(' ')}   // AC-064-2.1, T-016-03 (EC-016-4), T-061-03-01 (AC-061-3.2).
          aria-invalid={invalidAddresses.length > 0 || capExceeded ? true : undefined}
        />
        <p id="recipients-helper" className="ls-recipients-helper">{i18n.t('link.ready.helperText', { max })}</p>
        {invalidAddresses.map((addr) => (
          <p key={addr} className="ls-recipients-error">{addr}</p>
        ))}
        {capExceeded && (
          <p id="recipients-cap-error" className="ls-recipients-error">{i18n.t('link.ready.maxRecipients', { max })}</p>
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
          onChange={(e: React.ChangeEvent<HTMLInputElement>) => onChange({ fromName: e.target.value })}
          maxLength={SENDER_NAME_MAX_LENGTH}
          placeholder={i18n.t('link.ready.yourNamePlaceholder')}
          aria-describedby="from-name-helper"
        />
        <p id="from-name-helper" className="field-help">{i18n.t('link.ready.fromHelper')}</p>
        {workspaceName !== undefined && (
          <div className="ls-workspace">
            {values.personal !== true && (
              <p className="field-help">
                {i18n.t('org.sending.from', { name: '\u0001' }).split('\u0001').flatMap((part, i) => (i === 0 ? [part] : [<strong key="ws-name">{workspaceName}</strong>, part]))}
              </p>
            )}
            <button type="button" className="au-ghost-btn ls-personal-btn" onClick={() => onChange({ personal: values.personal !== true })}>
              {values.personal === true ? i18n.t('org.sending.work', { name: workspaceName }) : i18n.t('org.sending.personal')}
            </button>
          </div>
        )}
      </div>
      <div className="ls-sender">
        <label className="ls-sender-label" htmlFor="sender-email">{i18n.t('link.ready.emailLabel')}</label>
        <input
          id="sender-email"
          type="email"
          className="ls-sender-input"
          value={senderEmail}
          onChange={(e: React.ChangeEvent<HTMLInputElement>) => { onChange({ senderEmail: e.target.value }); setEmailError(false) }}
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
          onChange={(e: React.ChangeEvent<HTMLTextAreaElement>) => onChange({ note: e.target.value })}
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
            value={password}
            onChange={(e: React.ChangeEvent<HTMLInputElement>) => onChange({ password: e.target.value })}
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
        onModeChange={(m) => onChange({ sendMode: m })}
        value={scheduleLocal}
        onValueChange={(v) => onChange({ scheduleLocal: v })}
        error={scheduleError}
        onWindowChange={onWindowChange ?? noWindow}
        plan={schedulingPlan}
        nowLabel={nowLabel}
        hint={scheduleHint}
      />
    </div>
  )
}

export default DetailsForm
