import { useEffect, useRef, useState } from 'react'

import i18n from '../../core/i18n/init'
import { formatDate, formatTime } from '../../core/i18n/format'
import { copyText } from '../../core/ui/copyText'
import { DayStrip } from '../../core/ui/DayStrip'
import type { SentInfo } from './sendRequest'

type Variant = 'linkOnly' | 'scheduled' | 'sent'

/** Outcome variant from the server's echo: no recipients = link only (even when a time was set), else scheduled, else sent. */
function sentVariant(sent: SentInfo): Variant {
  if (sent.recipientCount === 0) return 'linkOnly'
  return sent.scheduledSendAt !== null ? 'scheduled' : 'sent'
}

function sentHeadingFor(variant: Variant): string {
  if (variant === 'scheduled') return i18n.t('link.ready.scheduledHeading')
  if (variant === 'sent') return i18n.t('link.ready.sentHeading')
  return i18n.t('link.ready.linkOnlyHeading')
}

function sentSubFor(sent: SentInfo, variant: Variant): string {
  if (variant === 'scheduled' && sent.scheduledSendAt !== null) {
    return i18n.t('link.ready.scheduledSub', { date: formatDate(sent.scheduledSendAt), time: formatTime(sent.scheduledSendAt) })
  }
  if (variant === 'sent') return i18n.t('link.ready.sentSub', { count: sent.recipientCount })
  return i18n.t('link.ready.linkOnlySub')
}

interface SentScreenProps {
  linkId: string
  sent: SentInfo
  /** Re-send replaces the outcome heading. */
  sentHeading?: string
  /** T-064-03-01 (AC-064-3.3, EC-064-3.2): true only for a signed-out sender — adds one quiet account invitation. */
  guest?: boolean
  onSendAgain: () => void
  /** S-23: link only was pressed while the files were ready, so the browser still lets the page copy. */
  copyOnMount?: boolean
}

/**
 * T-064-05-02: the sent screen of the link screen (US-064-03) cut out without markup changes, so the landing flow and re-send show
 * the same card. Copy takes focus on mount (the form it replaces is gone); with `copyOnMount` the link is copied as well.
 */
export function SentScreen({ linkId, sent, sentHeading, guest, onSendAgain, copyOnMount }: SentScreenProps) {
  const [copied, setCopied] = useState(false)
  const timeoutRef = useRef<number | null>(null)
  const copyBtnRef = useRef<HTMLButtonElement>(null)
  const mountedRef = useRef(true)
  const url = `${window.location.origin}/t/${linkId}`
  const variant = sentVariant(sent)
  const title = sentHeading ?? sentHeadingFor(variant)

  // A copy that resolves after unmount must not start a timer nobody clears.
  useEffect(() => {
    mountedRef.current = true
    return () => {
      mountedRef.current = false
      if (timeoutRef.current !== null) window.clearTimeout(timeoutRef.current)
    }
  }, [])

  // A browser may refuse the write once the click's activation is gone: the screen then keeps Copy focused.
  const handleCopy = async (): Promise<void> => {
    const ok = await copyText(url)
    if (!mountedRef.current) return
    // copyText's fallback moves focus to a temporary textarea and removes it again: take focus back only when it was
    // left on nothing (body or null), never from a control the user moved to meanwhile.
    const active = document.activeElement
    if (active === null || active === document.body) copyBtnRef.current?.focus()
    if (ok) {
      setCopied(true)
      if (timeoutRef.current !== null) window.clearTimeout(timeoutRef.current) // a second copy restarts the 2 s window
      timeoutRef.current = window.setTimeout(() => setCopied(false), 2000)
    }
  }

  useEffect(() => {
    copyBtnRef.current?.focus() // T-016-04 (D-3): the form's focused button is gone; keyboard users stay in flow
    if (copyOnMount === true) void handleCopy()
  }, []) // once, on mount

  return (
    <section className="ls" aria-label={title}>
      <div className="ls-card">
        <h1 className="ls-heading">{title}</h1>
        <p className="ls-sent-sub">{sentSubFor(sent, variant)}</p>
        <div className="ls-link" role="group" aria-labelledby="ls-link-label">
          <span id="ls-link-label" className="ls-link-label">{i18n.t('link.ready.linkLabel')}</span>
          <div className="ls-field">
            <span className="ls-url">{url}</span>
            {/* T-016-04 (D-3): this is the SENT-state Copy — focus target after Send transfer swaps the form out. */}
            <button type="button" className="ls-copy-btn" ref={copyBtnRef} onClick={() => void handleCopy()}>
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
          <button type="button" className="ls-send-btn" onClick={onSendAgain}>
            {i18n.t('link.ready.sendAgain')}
          </button>
        </div>
      </div>
      {/* AC-064-3.3 / EC-064-3.2: guests only; a caller that omits `guest` never shows it. */}
      {guest === true && (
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

export default SentScreen
