import { useEffect, useRef, useState } from 'react'
import type { ReactElement } from 'react'

import { copyText } from '../../core/ui/copyText'
import i18n from '../../core/i18n/init'

/** UI-Reference §4.4: the Copy button reads "Copied" for 2 s after a successful copy. */
const COPIED_MS = 2000

/**
 * US-025-02 (UI-Reference §4.4, "verbatim from transfers"): the link + Copy field, same markup and classes as LinkScreen.
 * The label names the action ("Copy link", AC-068-1.3). `autoFocus` puts focus on it at mount (the primary action of the created view, T-016-03 D-7 precedent).
 */
export default function CollectLinkField({ url, autoFocus = false }: { url: string; autoFocus?: boolean }): ReactElement {
  const [copied, setCopied] = useState(false)
  const timeoutRef = useRef<number | null>(null)
  const btnRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    if (autoFocus) btnRef.current?.focus()
  }, [autoFocus])

  useEffect(() => {
    return () => {
      if (timeoutRef.current !== null) window.clearTimeout(timeoutRef.current)
    }
  }, [])

  async function handleCopy(): Promise<void> {
    if (!(await copyText(url))) return
    setCopied(true)
    if (timeoutRef.current !== null) window.clearTimeout(timeoutRef.current)
    timeoutRef.current = window.setTimeout(() => setCopied(false), COPIED_MS)
  }

  return (
    <>
      <div className="ls-field">
        <span className="ls-url">{url}</span>
        <button type="button" className="ls-copy-btn" ref={btnRef} onClick={() => void handleCopy()}>
          {copied ? i18n.t('link.ready.copied') : i18n.t('collect.dashboard.copyLink')}
        </button>
      </div>
      {copied && <p className="ls-copy-success" role="status">{i18n.t('link.ready.copied')}</p>}
    </>
  )
}
