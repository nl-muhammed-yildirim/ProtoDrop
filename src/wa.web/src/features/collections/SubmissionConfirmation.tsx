import { useEffect, useRef } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'

/**
 * US-026-01 (F-COL-002, FR-026-5): the card a contributor sees after a submission — "Your files are in." and "{collectorName} has been notified." (without a name: the nameless sentence, D-34)
 * with Send something else (secondary: a fresh form) and Done (ghost: home; US-026-03). Focus moves to the heading so a keyboard or screen-reader user lands on the result.
 */
export default function SubmissionConfirmation({ collectorName, onSendAnother, onDone }: {
  collectorName: string | null
  onSendAnother: () => void
  onDone: () => void
}): ReactElement {
  const headingRef = useRef<HTMLHeadingElement>(null)
  useEffect(() => { headingRef.current?.focus() }, [])

  return (
    <div className="cp-card cp-confirm">
      <h1 className="cp-heading" ref={headingRef} tabIndex={-1}>{i18n.t('collect.confirm.title')}</h1>
      <p className="cp-confirm-notified" role="status">
        {collectorName === null ? i18n.t('collect.confirm.notifiedNoName') : i18n.t('collect.confirm.notified', { collectorName })}
      </p>
      <div className="cp-confirm-actions">
        <button type="button" className="cp-confirm-another" onClick={onSendAnother}>{i18n.t('collect.confirm.sendAnother')}</button>
        <button type="button" className="cp-confirm-done" onClick={onDone}>{i18n.t('collect.confirm.done')}</button>
      </div>
    </div>
  )
}
